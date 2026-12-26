// SPDX-License-Identifier: GPL-2.0-only
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace AmericasLauncher;

// The start intro: the logo and the launcher's name light up for about two seconds while the launcher loads behind them.
// A click or a key skips it. It is not shown when there is something else to see or do: the first-start welcome, a start
// with --play, --minimized or --tray, animations turned off in Windows, or Settings > General > Start intro off.
public partial class MainWindow
{
    private void ShowIntroIfWanted()
    {
        if (!_config.ShowIntro || WelcomePending || _argPlay != null || _argMinimized || _argTray || !SystemParameters.ClientAreaAnimation) return;

        var pink = Color.FromRgb(0xFF, 0x4F, 0xA3);
        var violet = Color.FromRgb(0x7C, 0x5C, 0xFF);
        var colours = Frozen(new LinearGradientBrush(pink, violet, 0));

        var leftLight = IntroLight(pink, -190);
        var rightLight = IntroLight(violet, 190);

        var logo = new Image
        {
            Source = new BitmapImage(new Uri("pack://application:,,,/AmericasLauncher;component/assets/logo.png")),
            Width = 132,
            Opacity = 0,
        };
        RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);

        // The glow is a blurred copy behind the name, so the name itself stays sharp.
        var glow = IntroName(colours);
        glow.Effect = new BlurEffect { Radius = 34 };
        glow.Opacity = 0;
        var name = IntroName(Brushes.White);
        name.Opacity = 0;
        var words = new Grid { Margin = new Thickness(0, 20, 0, 0), Children = { glow, name } };

        var rule = new Rectangle { Width = 300, Height = 3, RadiusX = 1.5, RadiusY = 1.5, Fill = colours, Margin = new Thickness(0, 18, 0, 0) };
        var content = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { logo, words, rule },
        };

        var layer = new Grid
        {
            Background = Frozen(new SolidColorBrush(Color.FromRgb(0x0B, 0x0B, 0x10))),
            FlowDirection = FlowDirection.LeftToRight,
            Focusable = true,
            FocusVisualStyle = null,
            ClipToBounds = true,
            Children = { leftLight, rightLight, content },
        };
        Grid.SetRowSpan(layer, Math.Max(1, RootGrid.RowDefinitions.Count));
        Grid.SetColumnSpan(layer, Math.Max(1, RootGrid.ColumnDefinitions.Count));
        Panel.SetZIndex(layer, 1000);
        RootGrid.Children.Add(layer);

        var logoSize = IntroScale(logo, 0.6);
        var nameSize = IntroScale(words, 0.94);
        var ruleSize = IntroScale(rule, 0);
        var contentSize = IntroScale(content, 1);

        var leaving = false;
        void Leave()
        {
            if (leaving) return;
            leaving = true;
            layer.IsHitTestVisible = false;
            Grow(contentSize, 1.08, 0, 320, new CubicEase { EasingMode = EasingMode.EaseIn });
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(320));
            fade.Completed += (_, _) => RootGrid.Children.Remove(layer);
            layer.BeginAnimation(OpacityProperty, fade);
        }
        layer.MouseDown += (_, e) => { e.Handled = true; Leave(); };
        layer.KeyDown += (_, e) => { e.Handled = true; Leave(); };

        void Play()
        {
            layer.Focus();
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            foreach (var light in new[] { leftLight, rightLight })
            {
                Fade(light, 1, 0, 700);
                Grow((ScaleTransform)light.RenderTransform, 1.15, 0, 1900, ease);
            }
            Fade(logo, 1, 80, 320);
            Grow(logoSize, 1, 80, 560, new BackEase { Amplitude = 0.5, EasingMode = EasingMode.EaseOut });
            Fade(name, 1, 380, 420);
            Grow(nameSize, 1, 380, 700, ease);
            Grow(ruleSize, 1, 620, 600, ease, vertical: false);

            // The name lights up, flares once and settles.
            var flare = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromMilliseconds(420) };
            flare.KeyFrames.Add(new EasingDoubleKeyFrame(1, TimeSpan.FromMilliseconds(420), ease));
            flare.KeyFrames.Add(new EasingDoubleKeyFrame(0.45, TimeSpan.FromMilliseconds(760)));
            flare.KeyFrames.Add(new EasingDoubleKeyFrame(1, TimeSpan.FromMilliseconds(1080)));
            glow.BeginAnimation(OpacityProperty, flare);

            var stay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1750) };
            stay.Tick += (_, _) => { stay.Stop(); Leave(); };
            stay.Start();
        }
        // After the window's own loading work, so the first frames are not dropped.
        Loaded += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Background, Play);
    }

    private TextBlock IntroName(Brush colour) => new()
    {
        Text = "Americas Launcher",
        FontFamily = (FontFamily)FindResource("Font.Display"),
        FontSize = 62,
        FontWeight = FontWeights.SemiBold,
        Foreground = colour,
        HorizontalAlignment = HorizontalAlignment.Center,
    };

    /// <summary>A soft round light behind the name. A gradient, not a blur, so it costs next to nothing to draw.</summary>
    private static Ellipse IntroLight(Color colour, double x)
    {
        var light = new Ellipse
        {
            Width = 900,
            Height = 620,
            Margin = new Thickness(x * 2, 0, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = 0,
            Fill = Frozen(new RadialGradientBrush(Color.FromArgb(0x4D, colour.R, colour.G, colour.B), Color.FromArgb(0, colour.R, colour.G, colour.B))),
        };
        IntroScale(light, 0.5);
        return light;
    }

    private static ScaleTransform IntroScale(UIElement part, double from)
    {
        var scale = new ScaleTransform(from, from);
        part.RenderTransformOrigin = new Point(0.5, 0.5);
        part.RenderTransform = scale;
        return scale;
    }

    private static void Fade(UIElement part, double to, int delay, int time) =>
        part.BeginAnimation(OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(time)) { BeginTime = TimeSpan.FromMilliseconds(delay) });

    private static void Grow(ScaleTransform scale, double to, int delay, int time, IEasingFunction ease, bool vertical = true)
    {
        var grow = new DoubleAnimation(to, TimeSpan.FromMilliseconds(time)) { BeginTime = TimeSpan.FromMilliseconds(delay), EasingFunction = ease };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        if (vertical) scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
        else scale.ScaleY = 1;
    }

    private void ShowIntro_Changed(object sender, RoutedEventArgs e)
    {
        var enabled = ShowIntroToggle.IsChecked == true;
        if (_config.ShowIntro == enabled) return;
        _config.ShowIntro = enabled;
        _configService.Save(_config);
    }
}
