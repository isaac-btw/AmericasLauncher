// SPDX-License-Identifier: GPL-2.0-only
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using AmericasLauncher.Services;

namespace AmericasLauncher;

/// <summary>
/// Launch > Game settings: the settings of the runner the card shows, folded under it. They are the runner page's own
/// settings (CNF and LarpCity, Darner, FoxHound): while this section is open the page's block is shown here, and it goes
/// back to its page when the section closes or Launch is left. Nothing is duplicated, so both places always agree.
/// </summary>
public partial class MainWindow
{
    private FrameworkElement? _spotSettingsShown;
    private Expander? _spotSettingsFrom;
    private SpotTarget? _spotSettingsTarget;

    /// <summary>The runner page's settings block for a runner, with what loads it; null for runners without one here.</summary>
    private (Expander From, FrameworkElement Content, Action Load)? SpotSettingsSource(SpotTarget t) => t.Kind switch
    {
        SpotKind.Cnf => (CnfSettingsExpander, CnfSettingsContent, LoadCnfSettings),
        SpotKind.Darner => (NvSettingsExpander, NvSettingsContent, LoadNvidiaSettings),
        SpotKind.FoxHound => (FoxSettingsExpander, FoxSettingsContent, LoadFoxSettings),
        _ => null,
    };

    private void InitSpotSettings()
    {
        // Leaving Launch gives the block back, so the runner page has it whenever it is open.
        LaunchView.IsVisibleChanged += (_, _) =>
        {
            if (!LaunchView.IsVisible) ReturnSpotSettings();
            else if (SpotSettingsExpander.IsExpanded) ShowSpotSettings();
        };
    }

    private void SpotSettings_Expanded(object sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(sender, e.OriginalSource)) ShowSpotSettings();
    }

    private void SpotSettings_Collapsed(object sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(sender, e.OriginalSource)) ReturnSpotSettings();
    }

    /// <summary>Called by DrawFeatured: shows the section for an installed runner that has settings, and follows the runner.</summary>
    private void DrawSpotSettings(SpotTarget? t, bool isInstalled)
    {
        var source = t != null && isInstalled ? SpotSettingsSource(t) : null;
        SpotSettingsCard.Visibility = source != null ? Visibility.Visible : Visibility.Collapsed;
        if (source == null)
        {
            if (SpotSettingsExpander.IsExpanded) SpotSettingsExpander.IsExpanded = false;
            ReturnSpotSettings();
            return;
        }
        var page = t!.Kind switch { SpotKind.Darner => "Darner", SpotKind.FoxHound => "FoxHound", _ => "CNF" };
        SpotSettingsSub.Text = string.Format(CultureInfo.CurrentCulture,
            Localizer.T("{0}: the same settings as on the {1} page. The game reads them the next time it starts."),
            SpotLauncherName(t, _spotFeaturedEntry), page);
        // Another runner took the card while the section is open: show its settings instead.
        if (SpotSettingsExpander.IsExpanded && LaunchView.IsVisible && !Equals(_spotSettingsTarget, t)) ShowSpotSettings();
    }

    /// <summary>Brings the card runner's settings block here and loads it.</summary>
    private void ShowSpotSettings()
    {
        if (_spotFeatured is not { } t || SpotSettingsSource(t) is not { } source)
        {
            ReturnSpotSettings();
            return;
        }
        SpotSettingsNote.Visibility = Visibility.Collapsed;
        if (t.Kind == SpotKind.Cnf && CnfActive != t.Cnf)
        {
            // The CNF settings follow the CNF runner the CNF page has open; it cannot switch while CNF is working.
            if (_cnfBusy || _cnfRunning)
            {
                ReturnSpotSettings();
                SpotSettingsNote.Text = Localizer.T("These settings can be shown once CNF has finished what it is doing.");
                SpotSettingsNote.Visibility = Visibility.Visible;
                return;
            }
            _spotSettingsTarget = t;   // set first: switching the runner redraws the card
            OpenCnfSection(t.Cnf, navigate: false);
        }
        if (!ReferenceEquals(_spotSettingsShown, source.Content))
        {
            ReturnSpotSettings();
            source.From.Content = null;
            SpotSettingsHost.Child = source.Content;
            _spotSettingsShown = source.Content;
            _spotSettingsFrom = source.From;
            SpotSettingsScroll.ScrollToTop();
        }
        _spotSettingsTarget = t;
        try { source.Load(); }
        catch (Exception ex) { SpotSettingsNote.Text = ex.Message; SpotSettingsNote.Visibility = Visibility.Visible; }
    }

    /// <summary>Gives the settings block back to its runner page.</summary>
    private void ReturnSpotSettings()
    {
        _spotSettingsTarget = null;
        if (_spotSettingsShown == null || _spotSettingsFrom == null) return;
        SpotSettingsHost.Child = null;
        _spotSettingsFrom.Content = _spotSettingsShown;
        _spotSettingsShown = null;
        _spotSettingsFrom = null;
    }
}
