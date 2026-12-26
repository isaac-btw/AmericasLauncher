// SPDX-License-Identifier: GPL-2.0-only
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace AmericasLauncher;

// The start intro: over a sunset by the sea, the letters of AMERICAS LAUNCHER land one after the other from left to right.
// Each one flashes and lights up, a shine crosses the finished name, and the picture opens up to the launcher, which has
// been loading behind it. It takes about four seconds; a click or a key skips it. It is not shown when there is something
// else to see or do: the first-start welcome, a start with --play, --minimized or --tray, animations turned off in
// Windows, or Settings > General > Start intro off.
// The scene is drawn here, on a 1600 x 900 stage that is scaled to the window. There are no picture files.
// Parts come in by opacity and movement only. A moving Clip that starts outside the picture is never drawn on screen,
// although a RenderTargetBitmap of it looks right, so check changes in the real window.
public partial class MainWindow
{
    private const double StageWidth = 1600, StageHeight = 900, Horizon = 610;

    private static readonly Color
        IntroNight = Color.FromRgb(0x0C, 0x08, 0x1A), IntroPink = Color.FromRgb(0xFF, 0x3D, 0x8B), IntroOrange = Color.FromRgb(0xFF, 0x8A, 0x4C);

    private static readonly IEasingFunction
        IntroOut = Frozen(new QuarticEase { EasingMode = EasingMode.EaseOut }), IntroThrough = Frozen(new CubicEase { EasingMode = EasingMode.EaseInOut });

    private void ShowIntroIfWanted()
    {
        if (!_config.ShowIntro || WelcomePending || _argPlay != null || _argMinimized || _argTray || !SystemParameters.ClientAreaAnimation) return;

        var farPalm = IntroPalm(1330, 810, 0.95, lean: -1);
        var nearPalm = IntroPalm(250, 860, 1.25, lean: 1);
        var dusk = new Rectangle
        {
            Width = StageWidth, Height = StageHeight,   // darkens the picture a little, so the name stands out
            Fill = Frozen(new RadialGradientBrush(Color.FromArgb(0x48, 0x0C, 0x08, 0x1A), Color.FromArgb(0x10, 0x0C, 0x08, 0x1A)))
        };
        var scene = IntroStage(DrawnOnce(IntroStage(IntroSky(), IntroSea())), DrawnOnce(farPalm), DrawnOnce(nearPalm), dusk);
        scene.Opacity = 0;

        // The name: first word in chrome, second one as a neon sign over its lower right.
        var shapes = IntroLetters();
        var name = Frozen(new GeometryGroup { FillRule = FillRule.Nonzero, Children = new GeometryCollection(shapes) });
        var signShapes = IntroSign();
        var sign = Frozen(new GeometryGroup { FillRule = FillRule.Nonzero, Children = new GeometryCollection(signShapes) });

        var streak = new Ellipse
        {
            Width = 900, Height = 420, Opacity = 0,
            Fill = Frozen(new RadialGradientBrush([new(Color.FromArgb(0xE0, 0xFF, 0xF1, 0xD8), 0), new(Color.FromArgb(0x80, 0xFF, 0x8A, 0xB8), 0.35), new(Color.FromArgb(0, 0xFF, 0x3D, 0x8B), 1)]))
        };
        Canvas.SetTop(streak, 330 - 210);
        var glow = IntroGlow(name, 24, 70);
        var signGlow = IntroGlow(sign, 26, 60);

        // Every letter is a look with a white flash over it. They move together, and the flash fades.
        var looks = shapes.Select(s => IntroLetter(s, name.Bounds)).Concat(signShapes.Select(s => IntroStage(
            IntroTube(s, 20, Color.FromRgb(0x4A, 0x10, 0x5C)), IntroTube(s, 5, IntroPink, Brushes.White))));
        var letters = looks.Zip(shapes.Concat(signShapes), (look, s) =>
            (Look: IntroStage(DrawnOnce(look), DrawnOnce(IntroStage(IntroTube(s, 9, Colors.White)))), Box: s.Bounds)).ToList();
        foreach (var letter in letters) letter.Look.Opacity = 0;

        var clear = Color.FromArgb(0, 255, 255, 255);
        var shine = new TranslateTransform(-1, 0);
        var glint = new Path
        {
            Data = name,
            Fill = new LinearGradientBrush([new(clear, 0.38), new(Color.FromArgb(0xE0, 255, 255, 255), 0.5), new(clear, 0.62)], new Point(0, 0), new Point(1, 0.3))
            {
                RelativeTransform = shine
            }
        };
        // The glint lies on the chrome letters, below the sign.
        var title = IntroStage([streak, glow, .. letters.Take(shapes.Count).Select(l => l.Look), glint, signGlow, .. letters.Skip(shapes.Count).Select(l => l.Look)]);

        var layer = new Grid
        {
            Background = Frozen(new SolidColorBrush(IntroNight)),
            FlowDirection = FlowDirection.LeftToRight,
            Focusable = true,
            FocusVisualStyle = null,
            ClipToBounds = true,
            Children =
            {
                // The scene fills any window; the name always fits in it.
                new Viewbox { Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = scene },
                new Viewbox { Child = title },
            },
        };
        Grid.SetRowSpan(layer, Math.Max(1, RootGrid.RowDefinitions.Count));
        Grid.SetColumnSpan(layer, Math.Max(1, RootGrid.ColumnDefinitions.Count));
        Panel.SetZIndex(layer, 1000);
        RootGrid.Children.Add(layer);

        var leaving = false;
        void Leave()
        {
            if (leaving) return;
            leaving = true;
            layer.IsHitTestVisible = false;
            Zoom(title, new Point(StageWidth / 2, StageHeight / 2), 1, 1.35, 0, 520, new CubicEase { EasingMode = EasingMode.EaseIn });
            var fade = Eased(1, 0, 60, 460, IntroThrough);
            fade.Completed += (_, _) => RootGrid.Children.Remove(layer);
            layer.BeginAnimation(OpacityProperty, fade);
        }
        layer.MouseDown += (_, e) => { e.Handled = true; Leave(); };
        layer.KeyDown += (_, e) => { e.Handled = true; Leave(); };

        void Play()
        {
            layer.Focus();
            Show(scene, 0, 500);
            // The near palm travels further than the far one, which gives the still picture some depth.
            Slide(farPalm, 40, 0, 0, 3600, IntroOut);
            Slide(nearPalm, -120, 0, 0, 3600, IntroOut);

            const int first = 250, step = 85;
            for (var i = 0; i < letters.Count; i++)
            {
                var (delay, box) = (first + i * step, letters[i].Box);
                Show(letters[i].Look, delay, 110);
                Land(letters[i].Look, box, delay, 480);
                letters[i].Look.Children[1].BeginAnimation(OpacityProperty, Eased(1, 0, delay + 130, 420, IntroOut));
            }
            var landed = first + letters.Count * step + 300;

            // The light runs along with the letters of the first word.
            Slide(streak, name.Bounds.Left - 700, name.Bounds.Right - 300, first - 150, shapes.Count * step + 500, IntroThrough);
            Flicker(streak, first - 150, (1, 200), (1, shapes.Count * step + 200), (0, shapes.Count * step + 600));
            Flicker(glow, first + 200, (0.55, shapes.Count * step), (1, shapes.Count * step + 250), (0.6, shapes.Count * step + 900));
            // The sign starts like a neon tube: two false starts, then it stays on.
            Flicker(signGlow, landed - 250, (0.9, 40), (0.1, 110), (0.8, 190), (0.15, 260), (1, 360));
            shine.BeginAnimation(TranslateTransform.XProperty, Eased(-1, 1, landed + 150, 900, IntroThrough));

            var stay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(landed + 1500) };
            stay.Tick += (_, _) => { stay.Stop(); Leave(); };
            stay.Start();
        }
        // After the window's own loading work, so the first frames are not dropped.
        Loaded += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Background, Play);
    }

    // ---- Movement -------------------------------------------------------------------------------------------------

    private static void Show(UIElement part, int delay, int time) => part.BeginAnimation(OpacityProperty, Eased(0, 1, delay, time, IntroOut));

    private static void Slide(UIElement part, double from, double to, int delay, int time, IEasingFunction ease)
    {
        var shift = new TranslateTransform(from, 0);
        part.RenderTransform = shift;
        shift.BeginAnimation(TranslateTransform.XProperty, Eased(from, to, delay, time, ease));
    }

    /// <summary>A letter comes in from the left and from the front, and settles with a small bounce.</summary>
    private static void Land(UIElement letter, Rect box, int delay, int time)
    {
        var bounce = new BackEase { Amplitude = 0.35, EasingMode = EasingMode.EaseOut };
        var size = new ScaleTransform(1.9, 1.9, (box.Left + box.Right) / 2, (box.Top + box.Bottom) / 2);
        var shift = new TranslateTransform(-150, 0);
        letter.RenderTransform = new TransformGroup { Children = { size, shift } };
        size.BeginAnimation(ScaleTransform.ScaleXProperty, Eased(1.9, 1, delay, time, bounce));
        size.BeginAnimation(ScaleTransform.ScaleYProperty, Eased(1.9, 1, delay, time, bounce));
        shift.BeginAnimation(TranslateTransform.XProperty, Eased(-150, 0, delay, time, IntroOut));
    }

    private static void Zoom(UIElement part, Point centre, double from, double to, int delay, int time, IEasingFunction ease)
    {
        var size = new ScaleTransform(from, from, centre.X, centre.Y);
        part.RenderTransform = size;
        size.BeginAnimation(ScaleTransform.ScaleXProperty, Eased(from, to, delay, time, ease));
        size.BeginAnimation(ScaleTransform.ScaleYProperty, Eased(from, to, delay, time, ease));
    }

    /// <summary>Takes the light of a part through these levels, each at its time in milliseconds after the delay.</summary>
    private static void Flicker(UIElement light, int delay, params (double Level, int At)[] levels)
    {
        var play = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromMilliseconds(delay) };
        foreach (var (level, at) in levels) play.KeyFrames.Add(new LinearDoubleKeyFrame(level, TimeSpan.FromMilliseconds(at)));
        light.BeginAnimation(OpacityProperty, play);
    }

    private static DoubleAnimation Eased(double from, double to, int delay, int time, IEasingFunction ease) =>
        new(from, to, TimeSpan.FromMilliseconds(time)) { BeginTime = TimeSpan.FromMilliseconds(delay), EasingFunction = ease };

    // ---- Drawing --------------------------------------------------------------------------------------------------

    private static Canvas IntroStage(params UIElement[] parts)
    {
        var stage = new Canvas { Width = StageWidth, Height = StageHeight };
        foreach (var part in parts) stage.Children.Add(part);
        return stage;
    }

    /// <summary>Kept as a picture that is only moved and faded. Drawn anew for every frame, the scene is far too slow.</summary>
    private static UIElement DrawnOnce(UIElement part, double scale = 2)
    {
        part.CacheMode = new BitmapCache(scale);
        return part;
    }

    private static UIElement IntroGlow(Geometry shape, double width, double blur)
    {
        var light = IntroTube(shape, width, IntroPink);
        light.Effect = new BlurEffect { Radius = blur };
        var glow = DrawnOnce(IntroStage(light), 0.5);   // it is soft anyway
        glow.Opacity = 0;
        return glow;
    }

    /// <summary>AMERICAS, one shape per letter, large in the middle of the stage.</summary>
    private static List<Geometry> IntroLetters() =>
        IntroWord("AMERICAS", "Impact, Segoe UI Black, Segoe UI", FontWeights.Black, FontStyles.Italic, gap: 14, box =>
        {
            const double width = 1000, height = 262, left = 290, top = 225;
            return new Matrix(width / box.Width, 0, 0, height / box.Height, left - box.Left * width / box.Width, top - box.Top * height / box.Height);
        });

    /// <summary>Launcher in handwriting, rising a little, over the lower right of the first word.</summary>
    private static List<Geometry> IntroSign() =>
        IntroWord("Launcher", "Brush Script MT, Segoe Script, Segoe Print", FontWeights.Bold, FontStyles.Normal, gap: 0, box =>
        {
            var fit = Matrix.Identity;
            fit.Translate(-box.Left - box.Width / 2, -box.Top - box.Height / 2);
            fit.Scale(670 / box.Width, 670 / box.Width);
            fit.Rotate(-7);
            fit.Translate(1010, 562);
            return fit;
        });

    /// <summary>The outlines of a word, letter by letter. It is fitted by its real size, so any font of the list fills the same place.</summary>
    private static List<Geometry> IntroWord(string text, string fonts, FontWeight weight, FontStyle style, double gap, Func<Rect, Matrix> place)
    {
        var (x, shapes) = (0.0, new List<Geometry>());
        foreach (var c in text)
        {
            var glyph = new FormattedText(c.ToString(), System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily(fonts), style, weight, FontStretches.Normal), 200, Brushes.White, 1);
            shapes.Add(glyph.BuildGeometry(new Point(x, 0)));
            x += glyph.WidthIncludingTrailingWhitespace + gap;
        }
        var fit = new MatrixTransform(place(new GeometryGroup { Children = new GeometryCollection(shapes) }.Bounds));
        return shapes.Select(shape =>
        {
            var copy = shape.Clone();
            copy.Transform = fit;
            return (Geometry)Frozen(copy.GetOutlinedPathGeometry());   // strokes that cross inside a letter would show in the neon line
        }).ToList();
    }

    /// <summary>A letter with depth: a violet block behind it, a white edge, and a sunset with a bright horizon as chrome.</summary>
    private static Canvas IntroLetter(Geometry shape, Rect line)
    {
        const int depth = 18;
        var block = new GeometryGroup { FillRule = FillRule.Nonzero };
        for (var step = 2; step <= depth; step += 2)
        {
            var copy = shape.Clone();
            copy.Transform = new TranslateTransform(step, step);
            block.Children.Add(copy);
        }
        var side = Frozen(new LinearGradientBrush(Color.FromRgb(0x8E, 0x2C, 0xD8), Color.FromRgb(0x4A, 0x14, 0x86), new Point(0, line.Top), new Point(0, line.Bottom)) { MappingMode = BrushMappingMode.Absolute });
        var chrome = Frozen(new LinearGradientBrush(
            [new(Color.FromRgb(0x3B, 0x1C, 0x8C), 0), new(Color.FromRgb(0xB2, 0x3A, 0xC8), 0.28), new(Color.FromRgb(0xFF, 0x5A, 0x9E), 0.47),
             new(Color.FromRgb(0xFF, 0xF1, 0xC4), 0.53), new(IntroOrange, 0.57), new(IntroPink, 1)],
            new Point(0, line.Top), new Point(0, line.Bottom)) { MappingMode = BrushMappingMode.Absolute });
        return IntroStage(
            new Path { Data = Frozen(block), Fill = side, Stroke = side, StrokeThickness = 9, StrokeLineJoin = PenLineJoin.Round },
            new Path { Data = shape, Stroke = Brushes.White, StrokeThickness = 9, StrokeLineJoin = PenLineJoin.Round },
            new Path { Data = shape, Fill = chrome });
    }

    private static Path IntroTube(Geometry sign, double width, Color edge, Brush? core = null)
    {
        var colour = Frozen(new SolidColorBrush(edge));
        return new Path { Data = sign, Fill = core ?? colour, Stroke = colour, StrokeThickness = width, StrokeLineJoin = PenLineJoin.Round };
    }

    /// <summary>The evening sky, the low sun and the skyline in front of it.</summary>
    private static Canvas IntroSky()
    {
        var sky = new Rectangle
        {
            Width = StageWidth,
            Height = Horizon,
            Fill = Frozen(new LinearGradientBrush(
                [new(Color.FromRgb(0x23, 0x12, 0x4F), 0), new(Color.FromRgb(0x7A, 0x2A, 0x9A), 0.38), new(IntroPink, 0.72), new(IntroOrange, 1)], new Point(0, 0), new Point(0.12, 1)))
        };
        var halo = new Ellipse
        {
            Width = 1100, Height = 1100,
            Fill = Frozen(new RadialGradientBrush(Color.FromArgb(0xB0, 0xFF, 0xC0, 0x80), Color.FromArgb(0, 0xFF, 0x8A, 0x4C)))
        };
        Canvas.SetLeft(halo, 1010 - 550);
        Canvas.SetTop(halo, Horizon - 90 - 550);
        var sun = new Ellipse { Width = 330, Height = 330, Fill = Frozen(new LinearGradientBrush(Color.FromRgb(0xFF, 0xD9, 0x82), Color.FromRgb(0xFF, 0x4F, 0x7A), 90)) };
        Canvas.SetLeft(sun, 1010 - 165);
        Canvas.SetTop(sun, Horizon - 90 - 165);

        var skyline = new GeometryGroup();
        double[] heights = [46, 70, 38, 96, 58, 120, 84, 44, 150, 72, 104, 52, 34, 66, 40, 28, 48, 88, 60, 132, 76, 110, 54, 90, 42, 64, 36];
        for (var i = 0; i < heights.Length; i++)
            skyline.Children.Add(new RectangleGeometry(new Rect(i * 60, Horizon - heights[i], i % 3 == 0 ? 62 : 48, heights[i])));
        var city = new Path { Data = Frozen(skyline), Fill = Frozen(new SolidColorBrush(Color.FromRgb(0x5A, 0x1D, 0x6E))) };

        return IntroStage(sky, halo, sun, city);   // the sea is drawn over what hangs below the horizon
    }

    /// <summary>The sea with the sun's reflection, and the dark beach the palms stand on.</summary>
    private static Canvas IntroSea()
    {
        var sea = new Rectangle
        {
            Width = StageWidth,
            Height = StageHeight - Horizon,
            Fill = Frozen(new LinearGradientBrush(Color.FromRgb(0xC8, 0x3A, 0x86), Color.FromRgb(0x24, 0x10, 0x4A), 90))
        };
        Canvas.SetTop(sea, Horizon);
        var light = new GeometryGroup();
        for (var i = 0; i < 9; i++)
        {
            var width = 300 - i * 26 + i % 2 * 50;
            light.Children.Add(new RectangleGeometry(new Rect(1010 - width / 2.0 + (i % 3 - 1) * 14, Horizon + 10 + i * (15 + i), width, 4 + i * 0.5), 3, 3));
        }
        var beach = new Path
        {
            Data = Geometry.Parse("M0,840 C300,780 520,850 820,858 S1360,760 1600,800 V900 H0 Z"),
            Fill = Frozen(new SolidColorBrush(IntroNight))
        };
        return IntroStage(sea, new Path { Data = Frozen(light), Fill = Frozen(new SolidColorBrush(Color.FromArgb(0xB0, 0xFF, 0xC2, 0x8A))) }, beach);
    }

    /// <summary>A palm in silhouette with its foot at the given point; <paramref name="lean"/> is 1 to the right, -1 to the left.</summary>
    private static Path IntroPalm(double x, double foot, double size, int lean)
    {
        var palm = new GeometryGroup { FillRule = FillRule.Nonzero };
        palm.Children.Add(Geometry.Parse("M-15,0 C-4,-160 14,-330 62,-452 L74,-448 C36,-326 20,-160 15,0 Z"));
        // Each frond: where it ends and how high it arches, from the crown at (68,-450).
        (double X, double Y, double Arch)[] fronds =
            [(-215, -372, -150), (-182, -500, -120), (-70, -615, -70), (170, -628, -60), (232, -570, -110), (322, -450, -150), (268, -330, -150), (-120, -290, -110)];
        foreach (var (endX, endY, arch) in fronds)
        {
            var (crown, end) = (new Point(68, -450), new Point(endX, endY));
            var top = new Point((crown.X + end.X) / 2, Math.Min(crown.Y, end.Y) + arch * 0.75);
            var frond = new PathFigure { StartPoint = crown, IsClosed = true, Segments = { new QuadraticBezierSegment(top, end, false) } };
            // The underside goes back to the crown in notches, which reads as leaves.
            for (var i = 1; i <= 7; i++)
            {
                var t = 1 - i / 7.0;
                var spine = new Point((1 - t) * (1 - t) * crown.X + 2 * (1 - t) * t * top.X + t * t * end.X, (1 - t) * (1 - t) * crown.Y + 2 * (1 - t) * t * top.Y + t * t * end.Y);
                var drop = 46 * Math.Sin(Math.PI * Math.Min(1, t + 0.12));
                frond.Segments.Add(new LineSegment(new Point(spine.X + (end.X - crown.X) * 0.07, spine.Y + drop), false));
                frond.Segments.Add(new LineSegment(new Point(spine.X, spine.Y + 7), false));
            }
            palm.Children.Add(new PathGeometry([frond]));
        }
        palm.Transform = new MatrixTransform(size * lean, 0, 0, size, x, foot);
        return new Path { Data = Frozen(palm), Fill = Frozen(new SolidColorBrush(IntroNight)) };
    }

    private void ShowIntro_Changed(object sender, RoutedEventArgs e)
    {
        var enabled = ShowIntroToggle.IsChecked == true;
        if (_config.ShowIntro == enabled) return;
        _config.ShowIntro = enabled;
        _configService.Save(_config);
    }
}
