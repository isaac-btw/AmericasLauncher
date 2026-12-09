// SPDX-License-Identifier: GPL-2.0-only
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using AmericasLauncher.Services;

namespace AmericasLauncher;

/// <summary>
/// The glass sidebar: a frosted panel over the background picture that folds into an icon rail, filters its pages as
/// you type ("Find a page"), and slides a light to the page that is open.
/// </summary>
public partial class MainWindow
{
    private const double SidebarWideWidth = 252;
    private const double SidebarRailWidth = 68;
    private const double SidebarFrostBleed = 40;   // the frost rectangle reaches this far past the panel (XAML Margin="-40")

    private bool _sidebarExpanded = true;
    private bool _launchPagesOpen = true;
    private bool _sidebarReady;

    private const string DiscussionsUrl = "https://github.com/isaac-btw/AmericasLauncher/discussions";

    /// <summary>Top-level pages, in the order they are listed.</summary>
    private RadioButton[] SidebarRows =>
        [HomeNavButton, LaunchNavButton, SaveNavButton, ModsNavButton, FoldersNavButton, ReleaseNotesNavButton, PortStatusNavButton, SettingsNavButton];

    /// <summary>Sidebar actions that are not pages (Buy me a coffee, Quit): same look, no selection.</summary>
    private Button[] SidebarActions => [SidebarCoffeeButton, QuitButton];

    /// <summary>Launch's runner pages, listed under it on the guide line.</summary>
    private RadioButton[] LaunchPages => [CnfNavButton, NvidiaNavButton, FoxHoundNavButton, ReVIctoryNavButton];

    /// <summary>Windows' "Animation effects" setting (off = reduce motion).</summary>
    private static bool SidebarMotion => SystemParameters.ClientAreaAnimation;

    private void InitSidebar()
    {
        if (_sidebarReady) return;
        _sidebarExpanded = !_config.SidebarCollapsed;
        SidebarBackdropBrush.Visual = BackdropLayer;

        foreach (var row in SidebarRows.Concat(LaunchPages))
        {
            row.Checked += (_, _) => MoveSidebarSelection(animate: true);
            // Folded, each icon names its page on hover.
            var label = NavLabel(row);
            row.ToolTip = label?.Text;
            ToolTipService.SetPlacement(row, PlacementMode.Right);
            ToolTipService.SetInitialShowDelay(row, 250);
            row.ToolTipOpening += (_, e) =>
            {
                if (_sidebarExpanded) { e.Handled = true; return; }
                row.ToolTip = NavLabel(row)?.Text;
            };
        }
        foreach (var action in SidebarActions)
        {
            ToolTipService.SetPlacement(action, PlacementMode.Right);
            ToolTipService.SetInitialShowDelay(action, 250);
            action.ToolTipOpening += (_, e) =>
            {
                if (_sidebarExpanded) { e.Handled = true; return; }
                action.ToolTip = NavLabel(action)?.Text;
            };
            action.ToolTip = NavLabel(action)?.Text;
        }
        SidebarItemsHost.SizeChanged += (_, _) => MoveSidebarSelection(animate: false);
        SidebarSurface.SizeChanged += (_, _) => UpdateSidebarMaterial();
        BackdropLayer.SizeChanged += (_, _) => UpdateSidebarMaterial();

        _sidebarReady = true;
        ApplySidebarState(animate: false);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { UpdateSidebarMaterial(); MoveSidebarSelection(animate: false); });
    }

    // ---- Expanded / folded ----------------------------------------------------------------------------------------

    private void SidebarToggle_Click(object sender, RoutedEventArgs e) => SetSidebarExpanded(!_sidebarExpanded);

    private void SetSidebarExpanded(bool expanded)
    {
        if (_sidebarExpanded == expanded) return;
        _sidebarExpanded = expanded;
        if (!expanded) SidebarSearchBox.Text = "";   // folded, there is no search field: show every page again
        ApplySidebarState(animate: true);
        _config.SidebarCollapsed = !expanded;
        _configService.Save(_config);
    }

    /// <summary>
    /// Shows the sidebar wide (names, search, groups, sub-pages) or as an icon rail. Icons keep their place in both, so
    /// only the width moves while it folds.
    /// </summary>
    private void ApplySidebarState(bool animate)
    {
        if (!_sidebarReady) return;
        var wide = _sidebarExpanded;
        var shown = wide ? Visibility.Visible : Visibility.Collapsed;

        SidebarBrandCopy.Visibility = shown;
        SidebarBrand.Margin = wide ? new Thickness(0, 0, 0, 12) : new Thickness(4, 0, 4, 12);
        Grid.SetRow(SidebarToggleButton, wide ? 0 : 1);
        Grid.SetColumn(SidebarToggleButton, wide ? 2 : 0);
        SidebarToggleButton.Margin = wide ? new Thickness(0) : new Thickness(0, 6, 0, 0);
        SidebarToggleButton.Content = wide ? "" : "";   // ClosePane / OpenPane
        var toggleText = Localizer.T(wide ? "Collapse navigation" : "Expand navigation");
        SidebarToggleButton.ToolTip = toggleText;
        AutomationPropertiesHelper.SetName(SidebarToggleButton, toggleText);

        SidebarScroll.Tag = wide ? null : "rail";   // the page rows centre their icons (GlassNavRow)
        SidebarSearchField.Visibility = shown;
        SidebarGroupPlayLabel.Visibility = SidebarGroupLauncherLabel.Visibility = shown;
        LanguageBox.Visibility = shown;
        SidebarLanguageButton.Visibility = wide ? Visibility.Collapsed : Visibility.Visible;
        SidebarHelpCopy.Visibility = SidebarHelpChevron.Visibility = shown;

        foreach (var row in SidebarRows.Cast<ContentControl>().Concat(SidebarActions))
            if (row.Content is Panel panel)
                foreach (var text in panel.Children.OfType<TextBlock>().Where(t => Equals(t.Tag, "NavLabel") || Equals(t.Tag, "NavBadge")))
                    text.Visibility = shown;
        // Folded, the update dot sits on the Settings icon like a badge.
        SettingsUpdateDot.Margin = wide ? new Thickness(8, 1, 0, 0) : new Thickness(-5, -15, 0, 0);

        var radius = wide ? 24 : 30;
        SidebarEdge.CornerRadius = SidebarShadow.CornerRadius = new CornerRadius(radius);

        ApplySidebarSearch();

        var target = wide ? SidebarWideWidth : SidebarRailWidth;
        if (animate && SidebarMotion && SidebarPanel.IsLoaded)
        {
            var slide = new DoubleAnimation(SidebarPanel.ActualWidth, target, TimeSpan.FromMilliseconds(450))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
            };
            slide.Completed += (_, _) =>
            {
                if (_sidebarExpanded != wide) return;   // clicked again while it moved
                SidebarPanel.BeginAnimation(WidthProperty, null);
                SidebarPanel.Width = target;
            };
            SidebarPanel.BeginAnimation(WidthProperty, slide);
        }
        else
        {
            SidebarPanel.BeginAnimation(WidthProperty, null);
            SidebarPanel.Width = target;
        }
        UpdateSidebarMaterial();
    }

    /// <summary>Keeps the frost lined up with the picture behind the panel, and clips it to the panel's rounded shape.</summary>
    private void UpdateSidebarMaterial()
    {
        if (!_sidebarReady || SidebarSurface.ActualWidth <= 0 || SidebarSurface.ActualHeight <= 0) return;
        var radius = SidebarEdge.CornerRadius.TopLeft;
        SidebarSurface.Clip = new RectangleGeometry(new Rect(SidebarSurface.RenderSize), radius, radius);
        try
        {
            var box = SidebarSurface.TransformToVisual(BackdropLayer).TransformBounds(new Rect(SidebarSurface.RenderSize));
            box.Inflate(SidebarFrostBleed, SidebarFrostBleed);
            SidebarBackdropBrush.Viewbox = box;
        }
        catch (InvalidOperationException) { /* not in the same tree yet */ }
    }

    // ---- Launch's runner pages --------------------------------------------------------------------------------------

    private void SidebarLaunchDisclosure_Click(object sender, RoutedEventArgs e)
    {
        _launchPagesOpen = !_launchPagesOpen;
        UpdateLaunchPagesVisibility();
    }

    /// <summary>Wide and open (or while searching): the runner pages show under Launch. Otherwise Launch stands for them.</summary>
    private void UpdateLaunchPagesVisibility()
    {
        var searching = SidebarQuery.Length > 0;
        var anyPage = LaunchPages.Any(p => p.Visibility == Visibility.Visible);
        var open = _sidebarExpanded && (searching || _launchPagesOpen) && anyPage;
        SidebarLaunchChildren.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        SidebarLaunchDisclosure.Visibility = _sidebarExpanded && !searching ? Visibility.Visible : Visibility.Collapsed;
        SidebarLaunchChevronTurn.Angle = _launchPagesOpen ? 0 : -90;
        SidebarLaunchDisclosure.ToolTip = Localizer.T(_launchPagesOpen ? "Hide the runner pages" : "Show the runner pages");
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => MoveSidebarSelection(animate: false));
    }

    // ---- Find a page ------------------------------------------------------------------------------------------------

    private string SidebarQuery => _sidebarExpanded ? SidebarSearchBox.Text.Trim() : "";

    private static TextBlock? NavLabel(ContentControl row) => row.Content switch
    {
        TextBlock t when Equals(t.Tag, "NavLabel") => t,
        Panel p => p.Children.OfType<TextBlock>().FirstOrDefault(t => Equals(t.Tag, "NavLabel")),
        _ => null
    };

    private bool NavMatches(ContentControl row, string query) =>
        query.Length == 0 || (NavLabel(row)?.Text ?? "").Contains(query, StringComparison.CurrentCultureIgnoreCase);

    /// <summary>The element that holds a top-level row (Launch shares a line with its sub-page toggle).</summary>
    private FrameworkElement SidebarRowHost(RadioButton row) =>
        row == LaunchNavButton && row.Parent is FrameworkElement line ? line : row;

    private void SidebarSearch_TextChanged(object sender, TextChangedEventArgs e) => ApplySidebarSearch();

    /// <summary>Shows only the pages whose name contains the search. A matching runner page keeps Launch in view.</summary>
    private void ApplySidebarSearch()
    {
        if (!_sidebarReady) return;
        var query = SidebarQuery;
        var hasText = SidebarSearchBox.Text.Length > 0;
        SidebarSearchPlaceholder.Visibility = hasText ? Visibility.Collapsed : Visibility.Visible;
        SidebarSearchClear.Visibility = hasText ? Visibility.Visible : Visibility.Collapsed;

        var launchMatches = NavMatches(LaunchNavButton, query);
        var anyPageMatches = false;
        foreach (var page in LaunchPages)
        {
            var show = launchMatches || NavMatches(page, query);
            page.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            anyPageMatches |= show && !launchMatches;
        }

        var playRows = new[] { HomeNavButton, LaunchNavButton, SaveNavButton, ModsNavButton, FoldersNavButton };
        var launcherRows = new[] { ReleaseNotesNavButton, PortStatusNavButton, SettingsNavButton };
        bool ShowRow(RadioButton row)
        {
            var show = NavMatches(row, query) || (row == LaunchNavButton && anyPageMatches);
            SidebarRowHost(row).Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            return show;
        }
        var play = playRows.Select(ShowRow).ToArray().Any(v => v);
        var launcher = launcherRows.Select(ShowRow).ToArray().Any(v => v);
        foreach (var action in SidebarActions)
        {
            var show = NavMatches(action, query);
            action.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            launcher |= show;
        }
        SidebarGroupPlay.Visibility = play ? Visibility.Visible : Visibility.Collapsed;
        SidebarGroupLauncher.Visibility = launcher ? Visibility.Visible : Visibility.Collapsed;
        SidebarGroupLine.Visibility = play ? Visibility.Visible : Visibility.Collapsed;
        SidebarNoMatch.Visibility = play || launcher ? Visibility.Collapsed : Visibility.Visible;

        UpdateLaunchPagesVisibility();
    }

    private void SidebarSearch_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && SidebarSearchBox.Text.Length > 0)
        {
            SidebarSearchBox.Text = "";
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            // Enter opens the first page whose own name matches.
            var query = SidebarQuery;
            if (query.Length == 0) return;
            var ordered = new[] { HomeNavButton, LaunchNavButton }.Concat(LaunchPages)
                .Concat([SaveNavButton, ModsNavButton, FoldersNavButton, ReleaseNotesNavButton, PortStatusNavButton, SettingsNavButton]);
            if (ordered.FirstOrDefault(r => NavMatches(r, query)) is { } first)
            {
                first.IsChecked = true;
                e.Handled = true;
            }
        }
    }

    private void SidebarSearchClear_Click(object sender, RoutedEventArgs e)
    {
        SidebarSearchBox.Text = "";
        SidebarSearchBox.Focus();
    }

    // ---- Selection light --------------------------------------------------------------------------------------------

    /// <summary>
    /// Slides the selection light to the open page. While a runner page is hidden (folded, or its list closed),
    /// Launch carries the light and the dot for it.
    /// </summary>
    private void MoveSidebarSelection(bool animate)
    {
        if (!_sidebarReady) return;
        var open = SidebarRows.Concat(LaunchPages).FirstOrDefault(r => r.IsChecked == true);
        // A runner page that is folded away or filtered out by the search: Launch stands in for it.
        var pageHidden = open != null && LaunchPages.Contains(open)
            && (SidebarLaunchChildren.Visibility != Visibility.Visible || open.Visibility != Visibility.Visible);
        LaunchNavButton.Tag = pageHidden ? "current" : null;
        var target = pageHidden ? LaunchNavButton : open;

        if (target == null || !target.IsVisible || target.ActualWidth <= 0)
        {
            SidebarSelection.Opacity = 0;
            return;
        }

        Rect box;
        try { box = target.TransformToAncestor(SidebarItemsHost).TransformBounds(new Rect(target.RenderSize)); }
        catch (InvalidOperationException) { return; }

        var wasShown = SidebarSelection.Opacity > 0;
        if (animate && wasShown && SidebarMotion)
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var time = TimeSpan.FromMilliseconds(400);
            SidebarSelectionMove.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(box.X, time) { EasingFunction = ease });
            SidebarSelectionMove.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(box.Y, time) { EasingFunction = ease });
            SidebarSelection.BeginAnimation(WidthProperty, new DoubleAnimation(box.Width, time) { EasingFunction = ease });
            SidebarSelection.BeginAnimation(HeightProperty, new DoubleAnimation(box.Height, time) { EasingFunction = ease });
        }
        else
        {
            SidebarSelectionMove.BeginAnimation(TranslateTransform.XProperty, null);
            SidebarSelectionMove.BeginAnimation(TranslateTransform.YProperty, null);
            SidebarSelection.BeginAnimation(WidthProperty, null);
            SidebarSelection.BeginAnimation(HeightProperty, null);
            SidebarSelectionMove.X = box.X;
            SidebarSelectionMove.Y = box.Y;
            SidebarSelection.Width = box.Width;
            SidebarSelection.Height = box.Height;
        }
        SidebarSelection.Opacity = 1;
    }

    // ---- Scroll edges -----------------------------------------------------------------------------------------------

    /// <summary>When the pages scroll, their top and bottom edges fade where more is hidden.</summary>
    private void SidebarScroll_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        var view = SidebarScroll;
        var height = view.ActualHeight;
        if (height <= 0 || view.ScrollableHeight <= 1)
        {
            view.OpacityMask = null;
            return;
        }
        var top = view.VerticalOffset > 1 ? Math.Min(0.3, 12 / height) : 0;
        var bottom = view.ScrollableHeight - view.VerticalOffset > 1 ? Math.Min(0.3, 16 / height) : 0;
        var mask = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        mask.GradientStops.Add(new GradientStop(top > 0 ? Colors.Transparent : Colors.Black, 0));
        mask.GradientStops.Add(new GradientStop(Colors.Black, top));
        mask.GradientStops.Add(new GradientStop(Colors.Black, 1 - bottom));
        mask.GradientStops.Add(new GradientStop(bottom > 0 ? Colors.Transparent : Colors.Black, 1));
        mask.Freeze();
        view.OpacityMask = mask;
    }

    // ---- Bottom rows ------------------------------------------------------------------------------------------------

    /// <summary>Folded: the globe opens the sidebar and then the language list.</summary>
    private async void SidebarLanguage_Click(object sender, RoutedEventArgs e)
    {
        SetSidebarExpanded(true);
        if (SidebarMotion) await Task.Delay(480);
        LanguageBox.Focus();
        LanguageBox.IsDropDownOpen = true;
    }

    private void SidebarHelp_Click(object sender, RoutedEventArgs e) => OpenSite(DiscussionsUrl);
}

/// <summary>Sets the name screen readers announce for a control.</summary>
internal static class AutomationPropertiesHelper
{
    public static void SetName(DependencyObject element, string name) =>
        System.Windows.Automation.AutomationProperties.SetName(element, name);
}
