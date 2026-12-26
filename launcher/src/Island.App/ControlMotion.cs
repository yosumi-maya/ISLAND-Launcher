using Island.Core;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Island.App;

public static class ControlMotion
{
    // Template triggers own the targets. Animate private brushes, never shared theme resources.
    public static readonly DependencyProperty FillProperty = DependencyProperty.RegisterAttached(
        "Fill", typeof(Brush), typeof(ControlMotion), new PropertyMetadata(null, ChangeBrush));
    public static readonly DependencyProperty OutlineProperty = DependencyProperty.RegisterAttached(
        "Outline", typeof(Brush), typeof(ControlMotion), new PropertyMetadata(null, ChangeBrush));
    public static Brush? GetFill(Border target) => (Brush?)target.GetValue(FillProperty);
    public static void SetFill(Border target, Brush? value) => target.SetValue(FillProperty, value);
    public static Brush? GetOutline(Border target) => (Brush?)target.GetValue(OutlineProperty);
    public static void SetOutline(Border target, Brush? value) => target.SetValue(OutlineProperty, value);

    private static bool Enabled(FrameworkElement element) =>
        element.IsLoaded && element.IsVisible && SystemParameters.ClientAreaAnimation;

    private static void ChangeBrush(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        var border = (Border)sender;
        var property = e.Property == FillProperty ? Border.BackgroundProperty : Border.BorderBrushProperty;
        var disabledCard = border is MaterialBorder { Area: SurfaceArea.Instances }
            && CardMotion.GetMode(border) == CardAnimationMode.Off;
        if (!disabledCard && Enabled(border) && border.GetValue(property) is SolidColorBrush current
            && e.NewValue is SolidColorBrush next && current.Color != next.Color
            && current.Opacity == 1 && next.Opacity == 1)
        {
            var from = current.Color;
            var to = next.Color;
            if (from.A == 0) from = Color.FromArgb(0, to.R, to.G, to.B);
            if (to.A == 0) to = Color.FromArgb(0, from.R, from.G, from.B);
            var brush = new SolidColorBrush(next.Color);
            brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(from, to, TimeSpan.FromMilliseconds(125))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            });
            border.SetValue(property, brush);
        }
        else border.SetValue(property, e.NewValue);
    }

    public static readonly DependencyProperty AlphaProperty = DependencyProperty.RegisterAttached(
        "Alpha", typeof(double), typeof(ControlMotion), new PropertyMetadata(1d, ChangeOpacity));
    public static double GetAlpha(FrameworkElement target) => (double)target.GetValue(AlphaProperty);
    public static void SetAlpha(FrameworkElement target, double value) => target.SetValue(AlphaProperty, value);

    private static void ChangeOpacity(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        var element = (FrameworkElement)sender;
        var from = element.Opacity;
        element.Opacity = (double)e.NewValue;
        element.BeginAnimation(UIElement.OpacityProperty, Enabled(element)
            ? new DoubleAnimation(from, (double)e.NewValue, TimeSpan.FromMilliseconds(110)) { FillBehavior = FillBehavior.Stop }
            : null);
    }

    public static readonly DependencyProperty AngleProperty = DependencyProperty.RegisterAttached(
        "Angle", typeof(double), typeof(ControlMotion), new PropertyMetadata(0d, Rotate));
    public static double GetAngle(FrameworkElement target) => (double)target.GetValue(AngleProperty);
    public static void SetAngle(FrameworkElement target, double value) => target.SetValue(AngleProperty, value);

    private static void Rotate(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        var icon = (FrameworkElement)sender;
        var from = (icon.RenderTransform as RotateTransform)?.Angle ?? 0;
        var rotation = new RotateTransform((double)e.NewValue);
        icon.RenderTransform = rotation;
        if (Enabled(icon)) rotation.BeginAnimation(RotateTransform.AngleProperty,
            new DoubleAnimation(from, rotation.Angle, TimeSpan.FromMilliseconds(155))
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
    }

    public static readonly DependencyProperty RevealProperty = DependencyProperty.RegisterAttached(
        "Reveal", typeof(bool), typeof(ControlMotion), new PropertyMetadata(false, WatchVisibility));
    public static bool GetReveal(FrameworkElement target) => (bool)target.GetValue(RevealProperty);
    public static void SetReveal(FrameworkElement target, bool value) => target.SetValue(RevealProperty, value);

    private static void WatchVisibility(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        var element = (FrameworkElement)sender;
        if ((bool)e.NewValue) element.IsVisibleChanged += Reveal;
        else element.IsVisibleChanged -= Reveal;
    }

    private static void Reveal(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true) Fade((FrameworkElement)sender);
    }

    internal static void Fade(FrameworkElement element, double from = .45, TimeSpan? lifetime = null)
    {
        if (!element.IsVisible || !SystemParameters.ClientAreaAnimation) return;
        if (element.Opacity < 1 && element.Opacity > from) from = element.Opacity;
        var fade = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(from, TimeSpan.Zero));
        fade.KeyFrames.Add(new EasingDoubleKeyFrame(1, TimeSpan.FromMilliseconds(155),
            new QuadraticEase { EasingMode = EasingMode.EaseOut }));
        if (lifetime is TimeSpan duration)
        {
            fade.FillBehavior = FillBehavior.HoldEnd;
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, duration - TimeSpan.FromMilliseconds(180)));
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, duration));
        }
        element.BeginAnimation(UIElement.OpacityProperty, fade);
    }
}
