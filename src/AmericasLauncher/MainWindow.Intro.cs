// SPDX-License-Identifier: GPL-2.0-only
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace AmericasLauncher;

// The start intro. Everything runs from left to right, and the launcher's name moves with it: three neon stripes wipe in
// a sunset over the sea and throw the chrome letters of AMERICAS out behind them, and a spark writes Launcher under them
// like a neon sign. A second wipe turns the picture dark, lifts the letters in a wave and switches the sign on. The last
// one sweeps the name away and uncovers the launcher, which has been loading behind it. It takes about five seconds; a
// click or a key skips it.
// It is not shown when there is something else to see or do: the first-start welcome, a start with --play, --minimized
// or --tray, animations turned off in Windows, or Settings > General > Start intro off.
// The scene is drawn here, on a 1600 x 900 stage that is scaled to the window. There are no picture files.
public partial class MainWindow
{
    private const double StageWidth = 1600, StageHeight = 900, Horizon = 610;
    private const double Slant = 220;   // how far the top of a wipe is ahead of its foot
    private const double WipeStart = -Slant - 260, WipeEnd = StageWidth + 40;
    private const int SunsetTime = 900, NightAt = 2000, NightTime = 850, LeaveTime = 760;

    private static readonly Color
        IntroNight = Color.FromRgb(0x0C, 0x08, 0x1A), IntroViolet = Color.FromRgb(0x7B, 0x3F, 0xF2), IntroPink = Color.FromRgb(0xFF, 0x3D, 0x8B),
        IntroOrange = Color.FromRgb(0xFF, 0x8A, 0x4C), IntroYellow = Color.FromRgb(0xFF, 0xD0, 0x7A);

    private static readonly IEasingFunction
        IntroOut = Frozen(new QuarticEase { EasingMode = EasingMode.EaseOut }), IntroThrough = Frozen(new CubicEase { EasingMode = EasingMode.EaseInOut });

    private void ShowIntroIfWanted()
    {
        if (!_config.ShowIntro || WelcomePending || _argPlay != null || _argMinimized || _argTray || !SystemParameters.ClientAreaAnimation) return;

        var letters = IntroLetters();
        var name = Frozen(new GeometryGroup { FillRule = FillRule.Nonzero, Children = new GeometryCollection(letters) });
        var sign = IntroSign();

        // First picture: the sunset with the name. Each letter has three neon echoes that catch up with it.
        var farPalm = IntroPalm(1330, 810, 0.95, lean: -1);
        var nearPalm = IntroPalm(250, 860, 1.25, lean: 1);
        var dayLetters = letters.Select(l => IntroLetter(l, name.Bounds)).ToList();
        foreach (var letter in dayLetters) letter.Opacity = 0;
        var echoes = new[] { IntroYellow, IntroPink, IntroViolet }
            .Select(c => letters.Select(l => new Path { Data = l, Fill = Frozen(new SolidColorBrush(c)), Opacity = 0 }).ToList()).ToList();
        var daySign = IntroStage(IntroTube(sign, 20, Color.FromRgb(0x4A, 0x10, 0x5C)), IntroTube(sign, 5, IntroPink, Brushes.White));
        var spark = new Ellipse
        {
            Width = 150, Height = 150, Opacity = 0,
            Fill = Frozen(new RadialGradientBrush([new(Colors.White, 0), new(Color.FromArgb(0xE0, 0xFF, 0xC8, 0xE4), 0.18), new(Color.FromArgb(0, 0xFF, 0x3D, 0x8B), 1)]))
        };
        var sunset = IntroStage(
            [IntroSky(), IntroSea(), farPalm, nearPalm, .. Enumerable.Reverse(echoes).SelectMany(e => e), .. dayLetters, daySign, spark]);

        // Second picture: night. The sunset stays in the letters and flows through the light around them.
        var flow = new TranslateTransform(-name.Bounds.Width, 0);
        var colours = new LinearGradientBrush([new(IntroViolet, 0), new(IntroPink, 0.38), new(IntroOrange, 0.72), new(IntroYellow, 1)],
            name.Bounds.TopLeft, new Point(name.Bounds.Right, name.Bounds.Top + 60))
        {
            MappingMode = BrushMappingMode.Absolute, SpreadMethod = GradientSpreadMethod.Reflect, Transform = flow
        };
        var glow = new Path { Data = name, Fill = colours, Stroke = colours, StrokeThickness = 26, Effect = new BlurEffect { Radius = 70 }, Opacity = 0.35 };
        var nightLetters = letters.Select(l => IntroLetter(l, name.Bounds)).ToList();
        // The sign is a dark tube until it is switched on.
        var signGlow = IntroTube(sign, 26, IntroPink);
        signGlow.Effect = new BlurEffect { Radius = 60 };
        var signLight = IntroStage(signGlow, IntroTube(sign, 5, IntroPink, Brushes.White));
        signLight.Opacity = 0;
        var nightSign = IntroStage(IntroTube(sign, 14, IntroNight), IntroTube(sign, 5, Color.FromRgb(0x5E, 0x1B, 0x4C), Frozen(new SolidColorBrush(Color.FromRgb(0x8A, 0x3A, 0x6E)))), signLight);
        var shine = new TranslateTransform(-1, 0);
        var clear = Color.FromArgb(0, 255, 255, 255);
        var glint = new Path
        {
            Data = name,
            Fill = new LinearGradientBrush([new(clear, 0.35), new(Color.FromArgb(0xD0, 255, 255, 255), 0.5), new(clear, 0.65)], new Point(0, 0), new Point(1, 0.3))
            {
                RelativeTransform = shine
            }
        };
        var night = IntroStage(
            [new Rectangle { Width = StageWidth, Height = StageHeight, Fill = Frozen(new SolidColorBrush(IntroNight)) }, glow, .. nightLetters, glint, nightSign]);

        var stripes = IntroStage();
        var stage = IntroStage(new Rectangle { Width = StageWidth, Height = StageHeight, Fill = Frozen(new SolidColorBrush(IntroNight)) }, sunset, night, stripes);
        sunset.Clip = night.Clip = Geometry.Empty;

        var layer = new Grid
        {
            Background = Brushes.Transparent,   // also takes the clicks where the stage has gone already
            FlowDirection = FlowDirection.LeftToRight,
            Focusable = true,
            FocusVisualStyle = null,
            ClipToBounds = true,
            Children = { new Viewbox { Stretch = Stretch.UniformToFill, Child = stage } },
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
            // The stripes push the letters along and catch up with them near the edge.
            glow.BeginAnimation(OpacityProperty, Eased(glow.Opacity, 0, 0, 260, IntroOut));
            glint.Visibility = Visibility.Collapsed;
            for (var i = 0; i < letters.Count; i++)
                Throw(nightLetters[i], letters[i].Bounds, 0, 760, 0, -24, Math.Max(0, WhenPassing(letters[i].Bounds, LeaveTime) - 170), 520, new CubicEase { EasingMode = EasingMode.EaseIn });
            Throw(nightSign, sign.Bounds, 0, 760, 0, -24, 330, 460, new CubicEase { EasingMode = EasingMode.EaseIn });
            Wipe(stage, stripes, 0, LeaveTime, uncover: true, () => RootGrid.Children.Remove(layer));
        }
        layer.MouseDown += (_, e) => { e.Handled = true; Leave(); };
        layer.KeyDown += (_, e) => { e.Handled = true; Leave(); };

        void Play()
        {
            layer.Focus();
            Wipe(sunset, stripes, 0, SunsetTime);
            // The near palm travels further than the far one, which gives the still picture some depth.
            Slide(farPalm, -40, 0, 0, 2600, IntroOut);
            Slide(nearPalm, -170, 0, 0, 2600, IntroOut);
            var land = new BackEase { Amplitude = 0.45, EasingMode = EasingMode.EaseOut };
            for (var i = 0; i < letters.Count; i++)
            {
                var (box, delay) = (letters[i].Bounds, WhenPassing(letters[i].Bounds, SunsetTime));
                Throw(dayLetters[i], box, -420, 0, -32, 0, delay, 760, land);
                dayLetters[i].BeginAnimation(OpacityProperty, Eased(0, 1, delay, 160, IntroOut));
                for (var e = 0; e < echoes.Count; e++)
                {
                    var (echo, late) = (echoes[e][i], delay + 45 * (e + 1));
                    Throw(echo, box, -420 - 60 * (e + 1), 0, -32, 0, late, 760, IntroOut);
                    var trail = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromMilliseconds(late) };
                    trail.KeyFrames.Add(new LinearDoubleKeyFrame(0.9, TimeSpan.FromMilliseconds(120)));
                    trail.KeyFrames.Add(new LinearDoubleKeyFrame(0.9, TimeSpan.FromMilliseconds(420)));
                    trail.KeyFrames.Add(new LinearDoubleKeyFrame(0, TimeSpan.FromMilliseconds(800)));
                    echo.BeginAnimation(OpacityProperty, trail);
                }
            }
            Write(daySign, sign.Bounds, spark, 1050, 720);

            Wipe(night, stripes, NightAt, NightTime);
            for (var i = 0; i < letters.Count; i++) Hop(nightLetters[i], letters[i].Bounds, NightAt + WhenPassing(letters[i].Bounds, NightTime));
            // Two false starts, as a neon tube has, then it stays on.
            var start = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromMilliseconds(NightAt + 640) };
            foreach (var (light, at) in new[] { (0.9, 0), (0.15, 70), (0.75, 170), (0.1, 240), (1.0, 380) })
                start.KeyFrames.Add(new DiscreteDoubleKeyFrame(light, TimeSpan.FromMilliseconds(at)));
            signLight.BeginAnimation(OpacityProperty, start);
            flow.BeginAnimation(TranslateTransform.XProperty, Eased(-name.Bounds.Width, name.Bounds.Width, NightAt, 2300, IntroOut));
            shine.BeginAnimation(TranslateTransform.XProperty, Eased(-1, 1, 3000, 750, IntroThrough));
            var flare = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromMilliseconds(2700) };
            flare.KeyFrames.Add(new EasingDoubleKeyFrame(1, TimeSpan.FromMilliseconds(350), IntroOut));
            flare.KeyFrames.Add(new EasingDoubleKeyFrame(0.6, TimeSpan.FromMilliseconds(800), IntroOut));
            glow.BeginAnimation(OpacityProperty, flare);

            var stay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(3800) };
            stay.Tick += (_, _) => { stay.Stop(); Leave(); };
            stay.Start();
        }
        // After the window's own loading work, so the first frames are not dropped.
        Loaded += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Background, Play);
    }

    // ---- Movement -------------------------------------------------------------------------------------------------

    /// <summary>
    /// A slanted edge crosses the stage from left to right behind three neon stripes. The picture appears behind the
    /// edge, or with <paramref name="uncover"/> it is taken away behind it.
    /// </summary>
    private static void Wipe(UIElement picture, Canvas stripes, int delay, int time, bool uncover = false, Action? done = null)
    {
        var edge = new TranslateTransform(WipeStart, 0);
        var move = Eased(WipeStart, WipeEnd, delay, time, IntroThrough);
        if (done != null) move.Completed += (_, _) => done();
        picture.Clip = new PathGeometry([Slanted(uncover ? 0 : -StageWidth * 2, uncover ? StageWidth * 2 : 0)]) { Transform = edge };
        edge.BeginAnimation(TranslateTransform.XProperty, move);

        var (at, widths) = (0.0, new[] { 120.0, 70, 26 });
        foreach (var (width, colour) in widths.Zip([IntroViolet, IntroPink, IntroYellow]))
        {
            var stripe = new Path { Data = new PathGeometry([Slanted(at, at + width)]), Fill = Frozen(new SolidColorBrush(colour)) };
            at += width;
            stripes.Children.Add(stripe);
            Slide(stripe, WipeStart, WipeEnd, delay, time, IntroThrough);
        }
    }

    /// <summary>When the edge of a wipe that takes <paramref name="time"/> reaches the middle of the letter, in milliseconds.</summary>
    private static int WhenPassing(Rect letter, int time)
    {
        var (x, y) = ((letter.Left + letter.Right) / 2, (letter.Top + letter.Bottom) / 2);
        var way = (x - Slant * (1 - y / StageHeight) - WipeStart) / (WipeEnd - WipeStart);
        // The way back through IntroThrough, a cubic ease in and out.
        return (int)(time * (way < 0.5 ? Math.Cbrt(way / 4) : 1 - Math.Cbrt((1 - way) / 4)));
    }

    /// <summary>Moves a letter while it leans with its speed and straightens up again, or the other way round.</summary>
    private static void Throw(UIElement letter, Rect box, double from, double to, double leanFrom, double leanTo, int delay, int time, IEasingFunction ease)
    {
        var (lean, shift) = (new SkewTransform(leanFrom, 0, 0, box.Bottom), new TranslateTransform(from, 0));
        letter.RenderTransform = new TransformGroup { Children = { lean, shift } };
        lean.BeginAnimation(SkewTransform.AngleXProperty, Eased(leanFrom, leanTo, delay, time, ease));
        shift.BeginAnimation(TranslateTransform.XProperty, Eased(from, to, delay, time, ease));
    }

    /// <summary>Lifts a letter and sets it down again. One after the other, the letters make a wave.</summary>
    private static void Hop(UIElement letter, Rect box, int delay)
    {
        var (size, shift) = (new ScaleTransform(1, 1, (box.Left + box.Right) / 2, box.Bottom), new TranslateTransform());
        letter.RenderTransform = new TransformGroup { Children = { size, shift } };
        size.BeginAnimation(ScaleTransform.ScaleXProperty, Bounce(1, 1.12));
        size.BeginAnimation(ScaleTransform.ScaleYProperty, Bounce(1, 1.28));
        shift.BeginAnimation(TranslateTransform.YProperty, Bounce(0, -34));

        DoubleAnimationUsingKeyFrames Bounce(double rest, double peak) => new()
        {
            BeginTime = TimeSpan.FromMilliseconds(delay),
            KeyFrames =
            {
                new EasingDoubleKeyFrame(peak, TimeSpan.FromMilliseconds(170), IntroOut),
                new EasingDoubleKeyFrame(rest, TimeSpan.FromMilliseconds(620), new BackEase { Amplitude = 0.7, EasingMode = EasingMode.EaseOut }),
            }
        };
    }

    /// <summary>Uncovers the sign from left to right behind a spark that rises with the line of the writing.</summary>
    private static void Write(UIElement sign, Rect box, Ellipse spark, int delay, int time)
    {
        var (pen, start, end) = (new TranslateTransform(), box.Left - 60, box.Right + 40);
        sign.Clip = new RectangleGeometry(new Rect(-StageWidth, 0, StageWidth, StageHeight)) { Transform = pen };
        pen.X = start;
        pen.BeginAnimation(TranslateTransform.XProperty, Eased(start, end, delay, time, IntroThrough));

        var (foot, top) = (box.Bottom - 70 - spark.Height / 2, box.Top + 70 - spark.Height / 2);
        var move = new TranslateTransform();
        spark.RenderTransform = move;
        move.BeginAnimation(TranslateTransform.XProperty, Eased(start - spark.Width / 2, end - spark.Width / 2, delay, time, IntroThrough));
        move.BeginAnimation(TranslateTransform.YProperty, Eased(foot, top, delay, time, IntroThrough));
        var light = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromMilliseconds(delay) };
        light.KeyFrames.Add(new LinearDoubleKeyFrame(1, TimeSpan.FromMilliseconds(100)));
        light.KeyFrames.Add(new LinearDoubleKeyFrame(1, TimeSpan.FromMilliseconds(time - 80)));
        light.KeyFrames.Add(new LinearDoubleKeyFrame(0, TimeSpan.FromMilliseconds(time + 160)));
        spark.BeginAnimation(OpacityProperty, light);
    }

    private static PathFigure Slanted(double left, double right) => new(new Point(left + Slant, 0),
        [new PolyLineSegment([new(right + Slant, 0), new(right, StageHeight), new(left, StageHeight)], false)], true);

    private static void Slide(UIElement part, double from, double to, int delay, int time, IEasingFunction ease)
    {
        var shift = new TranslateTransform(from, 0);
        part.RenderTransform = shift;
        shift.BeginAnimation(TranslateTransform.XProperty, Eased(from, to, delay, time, ease));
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

    /// <summary>AMERICAS, one shape per letter, large in the middle of the stage.</summary>
    private static List<Geometry> IntroLetters()
    {
        const double width = 880, height = 236, left = 352, top = 212, gap = 9;
        var glyphs = "AMERICAS".Select(c => IntroText(c.ToString(), "Impact, Segoe UI Black, Segoe UI", FontWeights.Black, FontStyles.Italic)).ToList();
        var (tall, x) = (glyphs.Max(g => g.Height), 0.0);
        var own = glyphs.Sum(g => g.WidthIncludingTrailingWhitespace);
        var shapes = new List<Geometry>();
        foreach (var glyph in glyphs)
        {
            shapes.Add(glyph.BuildGeometry(new Point(x, 0)));
            x += glyph.WidthIncludingTrailingWhitespace + gap * own / width;
        }
        // Fitted by its real outline, so another font from the list still fills the same place.
        var all = new GeometryGroup { Children = new GeometryCollection(shapes) }.Bounds;
        var fit = new Matrix(width / all.Width, 0, 0, height / all.Height, left - all.Left * width / all.Width, top - all.Top * height / all.Height);
        return shapes.Select(s => Fitted(s, fit)).ToList();
    }

    /// <summary>Launcher in handwriting, rising a little, over the lower right of the letters.</summary>
    private static Geometry IntroSign()
    {
        var shape = IntroText("Launcher", "Brush Script MT, Segoe Script, Segoe Print", FontWeights.Bold, FontStyles.Normal).BuildGeometry(new Point());
        var box = shape.Bounds;
        var size = 590 / box.Width;
        var fit = Matrix.Identity;
        fit.Translate(-box.Left - box.Width / 2, -box.Top - box.Height / 2);
        fit.Scale(size, size);
        fit.Rotate(-7);
        fit.Translate(985, 520);
        return Fitted(shape, fit);
    }

    private static FormattedText IntroText(string text, string fonts, FontWeight weight, FontStyle style) =>
        new(text, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily(fonts), style, weight, FontStretches.Normal), 200, Brushes.White, 1);

    /// <summary>One clean outline: strokes that cross inside a letter would show up in the neon line.</summary>
    private static Geometry Fitted(Geometry shape, Matrix fit)
    {
        var copy = shape.Clone();
        copy.Transform = new MatrixTransform(fit);
        return Frozen(copy.GetOutlinedPathGeometry());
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

        var picture = IntroStage(sky, halo, sun, city);
        picture.Clip = Frozen(new RectangleGeometry(new Rect(0, 0, StageWidth, Horizon)));
        return picture;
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
