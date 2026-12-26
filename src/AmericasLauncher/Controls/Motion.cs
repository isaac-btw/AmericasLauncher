// SPDX-License-Identifier: GPL-2.0-only
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace AmericasLauncher.Controls;

/// <summary>
/// Eased versions of the values a template changes in its triggers. A trigger sets Motion.Fill instead of
/// Background (or Motion.Opacity instead of Opacity) and keeps its meaning: the same trigger decides the same state,
/// the part just moves there instead of jumping. When animations are turned off in Windows, or the part is not on screen
/// yet, it is put in the new state at once. No animation is held, so the part always rests on its real value.
/// </summary>
public static class Motion
{
    private static readonly Duration Time = TimeSpan.FromMilliseconds(140);
    private static readonly IEasingFunction Ease = CreateEase();

    /// <summary>The background of a <see cref="Border"/> or the fill of a shape. Unset, it returns to the one the template gives it.</summary>
    public static readonly DependencyProperty FillProperty = DependencyProperty.RegisterAttached(
        "Fill", typeof(Brush), typeof(Motion), new PropertyMetadata(null,
            (d, e) => ApplyBrush((UIElement)d, d is Shape ? Shape.FillProperty : Border.BackgroundProperty, e.Property)));

    /// <summary>The outline of a <see cref="Border"/> or a shape.</summary>
    public static readonly DependencyProperty LineProperty = DependencyProperty.RegisterAttached(
        "Line", typeof(Brush), typeof(Motion), new PropertyMetadata(null,
            (d, e) => ApplyBrush((UIElement)d, d is Shape ? Shape.StrokeProperty : Border.BorderBrushProperty, e.Property)));

    /// <summary>The colour of the text in the part.</summary>
    public static readonly DependencyProperty InkProperty = DependencyProperty.RegisterAttached(
        "Ink", typeof(Brush), typeof(Motion), new PropertyMetadata(null,
            (d, e) => ApplyBrush((UIElement)d, TextElement.ForegroundProperty, e.Property)));

    /// <summary>Opacity of a layer that is hidden at rest: the part starts with Opacity="0" and goes back to it.</summary>
    public static readonly DependencyProperty OpacityProperty = DependencyProperty.RegisterAttached(
        "Opacity", typeof(double), typeof(Motion), new PropertyMetadata(0.0,
            (d, e) => Move((UIElement)d, d, UIElement.OpacityProperty, (double)e.NewValue)));

    /// <summary>Size around the centre, 1 at rest.</summary>
    public static readonly DependencyProperty ScaleProperty = DependencyProperty.RegisterAttached(
        "Scale", typeof(double), typeof(Motion), new PropertyMetadata(1.0, (d, e) => ApplyScale((UIElement)d, (double)e.NewValue)));

    /// <summary>Horizontal shift in the reading direction (it mirrors for right-to-left), 0 at rest.</summary>
    public static readonly DependencyProperty ShiftProperty = DependencyProperty.RegisterAttached(
        "Shift", typeof(double), typeof(Motion), new PropertyMetadata(0.0,
            (d, e) => Move((UIElement)d, Parts((UIElement)d).Shift, TranslateTransform.XProperty, (double)e.NewValue)));

    /// <summary>Rotation around the centre in degrees, 0 at rest.</summary>
    public static readonly DependencyProperty AngleProperty = DependencyProperty.RegisterAttached(
        "Angle", typeof(double), typeof(Motion), new PropertyMetadata(0.0,
            (d, e) => Move((UIElement)d, Parts((UIElement)d).Rotate, RotateTransform.AngleProperty, (double)e.NewValue)));

    /// <summary>The part gives way under a press: about 1.5 px on each side, whether it is a small icon or a wide button.</summary>
    public static readonly DependencyProperty PressedProperty = DependencyProperty.RegisterAttached(
        "Pressed", typeof(bool), typeof(Motion), new PropertyMetadata(false,
            (d, _) => ApplyTouch((UIElement)d)));

    /// <summary>The part comes forward under the pointer: about 1.5 px on each side. A press wins over it.</summary>
    public static readonly DependencyProperty RaisedProperty = DependencyProperty.RegisterAttached(
        "Raised", typeof(bool), typeof(Motion), new PropertyMetadata(false, (d, _) => ApplyTouch((UIElement)d)));

    /// <summary>A band of light crosses the empty <see cref="Border"/> once when this is set.</summary>
    public static readonly DependencyProperty SheenProperty = DependencyProperty.RegisterAttached(
        "Sheen", typeof(bool), typeof(Motion), new PropertyMetadata(false, (d, e) => { if ((bool)e.NewValue) PlaySheen((Border)d); }));

    /// <summary>Set by the style of a primary button: a soft light in the button's own colour under the pointer.</summary>
    public static readonly DependencyProperty GlowProperty = DependencyProperty.RegisterAttached(
        "Glow", typeof(bool), typeof(Motion), new PropertyMetadata(false));

    /// <summary>
    /// The part fades in whenever it comes on screen, and moves up this many pixels to its place (down for a negative
    /// value). Parts inside it that have their own reveal wait for a change of their own.
    /// </summary>
    public static readonly DependencyProperty RevealProperty = DependencyProperty.RegisterAttached(
        "Reveal", typeof(double), typeof(Motion), new PropertyMetadata(0.0, (d, _) => WatchReveal((UIElement)d)));

    private static readonly DependencyProperty IsRevealingProperty = DependencyProperty.RegisterAttached(
        "IsRevealing", typeof(bool), typeof(Motion), new PropertyMetadata(false));

    /// <summary>The chosen option of a sliding switch, set by <see cref="Choose"/>.</summary>
    public static readonly DependencyProperty ChosenProperty = DependencyProperty.RegisterAttached(
        "Chosen", typeof(bool), typeof(Motion), new PropertyMetadata(false));

    public static Brush? GetFill(DependencyObject d) => (Brush?)d.GetValue(FillProperty);
    public static void SetFill(DependencyObject d, Brush? value) => d.SetValue(FillProperty, value);
    public static Brush? GetLine(DependencyObject d) => (Brush?)d.GetValue(LineProperty);
    public static void SetLine(DependencyObject d, Brush? value) => d.SetValue(LineProperty, value);
    public static Brush? GetInk(DependencyObject d) => (Brush?)d.GetValue(InkProperty);
    public static void SetInk(DependencyObject d, Brush? value) => d.SetValue(InkProperty, value);
    public static double GetReveal(DependencyObject d) => (double)d.GetValue(RevealProperty);
    public static void SetReveal(DependencyObject d, double value) => d.SetValue(RevealProperty, value);
    public static bool GetChosen(DependencyObject d) => (bool)d.GetValue(ChosenProperty);
    public static void SetChosen(DependencyObject d, bool value) => d.SetValue(ChosenProperty, value);
    public static double GetOpacity(DependencyObject d) => (double)d.GetValue(OpacityProperty);
    public static void SetOpacity(DependencyObject d, double value) => d.SetValue(OpacityProperty, value);
    public static double GetScale(DependencyObject d) => (double)d.GetValue(ScaleProperty);
    public static void SetScale(DependencyObject d, double value) => d.SetValue(ScaleProperty, value);
    public static double GetShift(DependencyObject d) => (double)d.GetValue(ShiftProperty);
    public static void SetShift(DependencyObject d, double value) => d.SetValue(ShiftProperty, value);
    public static double GetAngle(DependencyObject d) => (double)d.GetValue(AngleProperty);
    public static void SetAngle(DependencyObject d, double value) => d.SetValue(AngleProperty, value);
    public static bool GetPressed(DependencyObject d) => (bool)d.GetValue(PressedProperty);
    public static void SetPressed(DependencyObject d, bool value) => d.SetValue(PressedProperty, value);
    public static bool GetRaised(DependencyObject d) => (bool)d.GetValue(RaisedProperty);
    public static void SetRaised(DependencyObject d, bool value) => d.SetValue(RaisedProperty, value);
    public static bool GetSheen(DependencyObject d) => (bool)d.GetValue(SheenProperty);
    public static void SetSheen(DependencyObject d, bool value) => d.SetValue(SheenProperty, value);
    public static bool GetGlow(DependencyObject d) => (bool)d.GetValue(GlowProperty);
    public static void SetGlow(DependencyObject d, bool value) => d.SetValue(GlowProperty, value);

    private static bool CanAnimate(UIElement part) => part.IsVisible && SystemParameters.ClientAreaAnimation;

    /// <summary>Puts <paramref name="to"/> on the property and, on screen, plays the way there from what is shown now.</summary>
    private static void Move(UIElement part, DependencyObject target, DependencyProperty property, double to)
    {
        var from = (double)target.GetValue(property);
        target.SetValue(property, to);
        var animation = CanAnimate(part) && from != to
            ? new DoubleAnimation(from, to, Time, FillBehavior.Stop) { EasingFunction = Ease }
            : null;
        ((IAnimatable)target).BeginAnimation(property, animation);
    }

    private static void ApplyScale(UIElement part, double to)
    {
        var scale = Parts(part).Scale;
        Move(part, scale, ScaleTransform.ScaleXProperty, to);
        Move(part, scale, ScaleTransform.ScaleYProperty, to);
    }

    private static void ApplyTouch(UIElement part)
    {
        var side = Math.Max(part.RenderSize.Width, part.RenderSize.Height);
        var change = side > 0 ? Math.Min(0.15, 3 / side) : 0;
        ApplyScale(part, GetPressed(part) ? 1 - change : GetRaised(part) ? 1 + change : 1);
    }

    private static void PlaySheen(Border part)
    {
        if (!CanAnimate(part)) return;
        var clear = Color.FromArgb(0, 255, 255, 255);
        var move = new TranslateTransform(1, 0);
        var band = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 0.3),
            RelativeTransform = move,
            GradientStops = { new GradientStop(clear, 0.3), new GradientStop(Color.FromArgb(0x80, 255, 255, 255), 0.5), new GradientStop(clear, 0.7) }
        };
        var cross = new DoubleAnimation(-1, 1, TimeSpan.FromMilliseconds(650), FillBehavior.Stop) { EasingFunction = Ease };
        cross.Completed += (_, _) =>
        {
            if (ReferenceEquals(part.Background, band)) part.ClearValue(Border.BackgroundProperty);
        };
        part.Background = band;
        move.BeginAnimation(TranslateTransform.XProperty, cross);
    }

    /// <summary>
    /// Shows option <paramref name="index"/> of a switch as chosen and slides the thumb under it. The options share the
    /// track equally, and the thumb with its side margins is as wide as one of them.
    /// </summary>
    public static void Choose(Panel options, FrameworkElement thumb, int index, bool animate = true)
    {
        for (var i = 0; i < options.Children.Count; i++) SetChosen(options.Children[i], i == index);

        var to = index * (thumb.Width + thumb.Margin.Left + thumb.Margin.Right);
        var (scale, _, shift) = Parts(thumb);
        var from = shift.X;
        // The pages refresh their switches often: a thumb that is already on its way there keeps moving.
        if ((double)shift.GetAnimationBaseValue(TranslateTransform.XProperty) == to && animate) return;
        shift.X = to;
        if (!animate || !CanAnimate(thumb))
        {
            foreach (var property in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty }) scale.BeginAnimation(property, null);
            shift.BeginAnimation(TranslateTransform.XProperty, null);
            return;
        }
        var time = TimeSpan.FromMilliseconds(320);
        shift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(from, to, time, FillBehavior.Stop) { EasingFunction = Ease });
        // It stretches a little on the way, like a drop, and is round again when it arrives.
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, Swell(1.16, time));
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, Swell(0.9, time));
    }

    private static DoubleAnimationUsingKeyFrames Swell(double peak, TimeSpan time) => new()
    {
        FillBehavior = FillBehavior.Stop,
        KeyFrames =
        {
            new EasingDoubleKeyFrame(peak, KeyTime.FromTimeSpan(time * 0.3), Ease),
            new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(time), Ease),
        }
    };

    /// <summary>Lets every dialog's content fade in. The main window has its own start (MainWindow.Intro.cs).</summary>
    public static void RevealDialogs() =>
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, _) =>
        {
            if (sender is Window { Owner: not null, Content: UIElement content }) PlayReveal(content, 10);
        }));

    /// <summary>Fades the part in and moves it up (down for a negative distance) to its place.</summary>
    public static void PlayReveal(UIElement part, double distance)
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        Duration time = TimeSpan.FromMilliseconds(240);
        var fade = new DoubleAnimation(0, (double)part.GetAnimationBaseValue(UIElement.OpacityProperty), time, FillBehavior.Stop) { EasingFunction = Ease };
        fade.Completed += (_, _) => part.ClearValue(IsRevealingProperty);
        part.SetValue(IsRevealingProperty, true);
        part.BeginAnimation(UIElement.OpacityProperty, fade);
        Parts(part).Shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(distance, 0, time, FillBehavior.Stop) { EasingFunction = Ease });
    }

    private static void WatchReveal(UIElement part)
    {
        part.IsVisibleChanged -= Reveal;
        if (GetReveal(part) != 0) part.IsVisibleChanged += Reveal;
    }

    private static void Reveal(object sender, DependencyPropertyChangedEventArgs e)
    {
        var part = (UIElement)sender;
        if (!(bool)e.NewValue) return;
        for (var at = VisualTreeHelper.GetParent(part); at != null; at = VisualTreeHelper.GetParent(at))
            if ((bool)at.GetValue(IsRevealingProperty)) return;   // it already comes in with the page around it
        PlayReveal(part, GetReveal(part));
    }

    /// <summary>Fades <paramref name="property"/> of the part to the brush in <paramref name="wanted"/>, or back to the template's own.</summary>
    private static void ApplyBrush(UIElement part, DependencyProperty property, DependencyProperty wanted)
    {
        var from = (Brush?)part.GetValue(property);
        part.ClearValue(property);
        var to = (Brush?)part.GetValue(wanted) ?? (Brush?)part.GetValue(property);
        if (CanAnimate(part) && Colour(from) is { } start && Colour(to) is { } end && start != end)
        {
            // A see-through colour has no hue of its own ("Transparent" is white): fade in the hue of the other one.
            if (start.A == 0) start = Color.FromArgb(0, end.R, end.G, end.B);
            if (end.A == 0) end = Color.FromArgb(0, start.R, start.G, start.B);
            var brush = new SolidColorBrush(end);
            var animation = new ColorAnimation(start, end, Time, FillBehavior.Stop) { EasingFunction = Ease };
            animation.Completed += (_, _) =>
            {
                if (ReferenceEquals(part.GetValue(property), brush)) Rest(part, property, wanted);
            };
            part.SetValue(property, brush);
            brush.BeginAnimation(SolidColorBrush.ColorProperty, animation);
            return;
        }
        Rest(part, property, wanted);
    }

    /// <summary>The end of a fade: the theme's own brush, or the template's when none is wanted.</summary>
    private static void Rest(UIElement part, DependencyProperty property, DependencyProperty wanted)
    {
        if (part.GetValue(wanted) is Brush brush) part.SetValue(property, brush);
        else part.ClearValue(property);
    }

    private static Color? Colour(Brush? brush) => brush switch
    {
        null => Colors.Transparent,
        SolidColorBrush { Opacity: 1 } solid => solid.Color,
        _ => null,   // a gradient is shown at once
    };

    private static (ScaleTransform Scale, RotateTransform Rotate, TranslateTransform Shift) Parts(UIElement part)
    {
        if (part.RenderTransform is TransformGroup { IsFrozen: false, Children: [ScaleTransform s, RotateTransform r, TranslateTransform t] })
            return (s, r, t);
        var (scale, rotate, shift) = (new ScaleTransform(), new RotateTransform(), new TranslateTransform());
        part.RenderTransformOrigin = new Point(0.5, 0.5);
        part.RenderTransform = new TransformGroup { Children = { scale, rotate, shift } };
        return (scale, rotate, shift);
    }

    private static IEasingFunction CreateEase()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        ease.Freeze();
        return ease;
    }
}
