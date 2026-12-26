// SPDX-License-Identifier: GPL-2.0-only
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AmericasLauncher.Controls;

// The control states are eased by code (Controls/Motion.cs). A mistake there does not fail the build: a part name or type
// that does not fit throws when the pointer first touches the control, and an interrupted fade can leave it half lit.
internal static class Program
{
    private static int _failed;

    [STAThread]
    private static int Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        foreach (var name in new[] { "DarkColors", "ModernTheme" })
            app.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri($"/AmericasLauncher;component/Themes/{name}.xaml", UriKind.Relative)
            });
        var host = new Border { Padding = new Thickness(24), Background = Brushes.Black };
        var window = new Window
        {
            Content = host, Width = 1600, Height = 1200, Left = -4000, Top = -4000, WindowStyle = WindowStyle.None,
            WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false
        };
        window.Show();

        FillReturnsToTheme(host);
        SwitchIsPlacedBeforeItIsShown(host);
        ThumbStopsUnderTheChosenOption(host);
        RevealEndsWhereItBelongs(host);
        StylesReturnToRest(host, ControlStyles(app.Resources.MergedDictionaries[1]));

        window.Close();
        Console.WriteLine(_failed == 0 ? "Button motion checks passed." : $"{_failed} button motion checks failed.");
        return _failed == 0 ? 0 : 1;
    }

    private static void FillReturnsToTheme(Border host)
    {
        // As in a template: the resting background is not a local value.
        var part = new Border
        {
            Style = new Style(typeof(Border)) { Setters = { new Setter(Border.BackgroundProperty, new DynamicResourceExtension("Surface.Card")) } }
        };
        host.Child = part;
        Wait(50);

        var hover = (Brush)Application.Current.FindResource("Surface.Hover");
        Motion.SetFill(part, hover);
        Check(Reaches(() => ReferenceEquals(part.Background, hover)), "a finished fade rests on the theme's own brush");

        Motion.SetFill(part, null);
        Wait(40);   // interrupted on the way back, then left again
        Motion.SetFill(part, hover);
        Wait(40);
        Motion.SetFill(part, null);
        Check(Reaches(() => part.ReadLocalValue(Border.BackgroundProperty) == DependencyProperty.UnsetValue),
            "an interrupted fade gives the background back to the theme");
    }

    private static void SwitchIsPlacedBeforeItIsShown(Border host)
    {
        var toggle = new ToggleButton { IsChecked = true };
        toggle.SetResourceReference(FrameworkElement.StyleProperty, "SettingsSwitchRow");
        host.Child = toggle;
        host.UpdateLayout();
        var knob = (UIElement)toggle.Template.FindName("Knob", toggle);
        Check(knob.RenderTransform.Value.OffsetX == 18, "a switch that is already on opens in the on position");
    }

    private static void ThumbStopsUnderTheChosenOption(Border host)
    {
        var options = new UniformGrid { Rows = 1, Children = { new Button(), new Button(), new Button() } };
        var thumb = new Border { Width = 74 };
        thumb.SetResourceReference(FrameworkElement.StyleProperty, "ConsoleThumb");
        var track = new Grid { Width = 240, Height = 44, HorizontalAlignment = HorizontalAlignment.Left, Children = { thumb, options } };

        Motion.Choose(options, thumb, 1);
        Check(thumb.RenderTransform.Value.OffsetX == 80, "a saved choice is in place before the switch is shown");
        host.Child = track;
        Wait(50);

        Motion.Choose(options, thumb, 2);
        Wait(40);   // a second click while the thumb is still moving, and the refresh that follows it
        Motion.Choose(options, thumb, 0);
        Motion.Choose(options, thumb, 0);
        Check(Reaches(() => thumb.RenderTransform.Value.IsIdentity), "the thumb ends under the last option clicked, in its own shape");
        Check(options.Children.Cast<UIElement>().Select(Motion.GetChosen).SequenceEqual([true, false, false]), "only that option is marked as chosen");
    }

    private static void RevealEndsWhereItBelongs(Border host)
    {
        var tab = new Border { Visibility = Visibility.Collapsed };
        Motion.SetReveal(tab, 10);
        host.Child = tab;
        Wait(50);
        tab.Visibility = Visibility.Visible;
        Wait(40);   // left and opened again before it has finished
        tab.Visibility = Visibility.Collapsed;
        tab.Visibility = Visibility.Visible;
        Check(Reaches(() => tab.Opacity == 1 && tab.RenderTransform.Value.IsIdentity), "a page that is opened twice quickly ends fully visible and in place");
    }

    /// <summary>All styles go through the states side by side, so the waits are shared.</summary>
    private static void StylesReturnToRest(Border host, IEnumerable<(string Key, Style Style)> styles)
    {
        var panel = new WrapPanel();
        host.Child = panel;
        var cells = new List<Cell>();
        foreach (var (key, style) in styles)
        {
            var control = (Control)Activator.CreateInstance(style.TargetType!)!;
            control.Style = style;
            if (control is ContentControl labelled) labelled.Content = "Label";
            var box = new Border { Padding = new Thickness(24), Background = Brushes.Black, Child = control };
            panel.Children.Add(box);
            cells.Add(new Cell(key, control, box));
        }
        Wait(300);
        foreach (var cell in cells) cell.Rest = Pixels(cell.Box);

        Each(cells, c => Hover(c.Control, true));
        Wait(30);
        Each(cells, c => Press(c.Control, true));
        Wait(30);
        Each(cells, c => { Press(c.Control, false); Hover(c.Control, false); });
        Each(cells, c => Check(Reaches(() => c.IsAtRest), $"{c.Key}: back at rest after a quick click"));

        cells.RemoveAll(c => c.Control is not (ToggleButton or ListBoxItem));
        Each(cells, c => TurnOn(c.Control, true));
        Each(cells, c => Check(Reaches(() => !c.IsAtRest), $"{c.Key}: shows that it is on"));
        Each(cells, c => TurnOn(c.Control, false));
        Wait(30);
        Each(cells, c => TurnOn(c.Control, true));
        Wait(30);
        Each(cells, c => TurnOn(c.Control, false));
        Each(cells, c => Check(Reaches(() => c.IsAtRest), $"{c.Key}: back at rest after it is switched off"));
    }

    private sealed record Cell(string Key, Control Control, Border Box)
    {
        public byte[] Rest { get; set; } = [];
        public bool IsAtRest => Rest.SequenceEqual(Pixels(Box));
    }

    private static void Each(List<Cell> cells, Action<Cell> action)
    {
        foreach (var cell in cells)
            try { action(cell); }
            catch (Exception ex) { Check(false, $"{cell.Key}: {(ex.InnerException ?? ex).Message}"); }
    }

    private static IEnumerable<(string Key, Style Style)> ControlStyles(ResourceDictionary theme) =>
        from object key in theme.Keys
        let style = theme[key] as Style
        where style?.TargetType != null
            && new[] { typeof(ButtonBase), typeof(ListBoxItem), typeof(TextBox) }.Any(type => type.IsAssignableFrom(style.TargetType))
        let name = key as string ?? style.TargetType.Name
        orderby name
        select (name, style);

    // The pointer states have no public setter.
    private static void Hover(Control control, bool on) => SetReadOnly(control, typeof(UIElement), "IsMouseOverPropertyKey", on);

    private static void Press(Control control, bool on)
    {
        if (control is ButtonBase) SetReadOnly(control, typeof(ButtonBase), "IsPressedPropertyKey", on);
    }

    private static void TurnOn(Control control, bool on)
    {
        if (control is ToggleButton toggle) toggle.IsChecked = on;
        else ((ListBoxItem)control).IsSelected = on;
    }

    private static void SetReadOnly(DependencyObject target, Type owner, string field, bool value) =>
        target.SetValue((DependencyPropertyKey)owner.GetField(field, BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!, value);

    /// <summary>The cell as it is drawn, wherever it is in the window.</summary>
    private static byte[] Pixels(FrameworkElement cell)
    {
        cell.UpdateLayout();
        var picture = new DrawingVisual();
        using (var context = picture.RenderOpen())
            context.DrawRectangle(new VisualBrush(cell) { Stretch = Stretch.None }, null, new Rect(cell.RenderSize));
        var (width, height) = ((int)cell.ActualWidth, (int)cell.ActualHeight);
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(picture);
        var pixels = new byte[width * height * 4];
        bitmap.CopyPixels(pixels, width * 4, 0);
        return pixels;
    }

    /// <summary>Waits for an end state instead of a fixed time: a busy build machine draws late.</summary>
    private static bool Reaches(Func<bool> state)
    {
        for (var tries = 0; tries < 60; tries++)
        {
            if (state()) return true;
            Wait(50);
        }
        return false;
    }

    private static void Wait(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(milliseconds), DispatcherPriority.Background, (_, _) => frame.Continue = false, Dispatcher.CurrentDispatcher);
        Dispatcher.PushFrame(frame);
        timer.Stop();
    }

    private static void Check(bool ok, string what)
    {
        if (ok) return;
        _failed++;
        Console.Error.WriteLine("FAILED: " + what);
    }
}
