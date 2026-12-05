using System;
using System.Windows;
using System.Windows.Media.Animation;

namespace UpLive.App.Animation;

/// <summary>
/// Animates a <see cref="GridLength"/> between two pixel values. WPF has no built-in
/// GridLength animation, so this supplies the interpolation used by the windowed
/// fullscreen transition.
/// </summary>
public sealed class GridLengthAnimation : AnimationTimeline
{
    public static readonly DependencyProperty FromProperty = DependencyProperty.Register(
        nameof(From), typeof(GridLength), typeof(GridLengthAnimation),
        new PropertyMetadata(new GridLength(0)));

    public static readonly DependencyProperty ToProperty = DependencyProperty.Register(
        nameof(To), typeof(GridLength), typeof(GridLengthAnimation),
        new PropertyMetadata(new GridLength(0)));

    public GridLength From
    {
        get => (GridLength)GetValue(FromProperty);
        set => SetValue(FromProperty, value);
    }

    public GridLength To
    {
        get => (GridLength)GetValue(ToProperty);
        set => SetValue(ToProperty, value);
    }

    public override Type TargetPropertyType => typeof(GridLength);

    protected override Freezable CreateInstanceCore() => new GridLengthAnimation();

    public override object GetCurrentValue(
        object defaultOriginValue,
        object defaultDestinationValue,
        AnimationClock animationClock)
    {
        var progress = animationClock.CurrentProgress ?? 0d;
        var eased = 1d - Math.Pow(1d - progress, 3d); // ease-out cubic
        var value = From.Value + (To.Value - From.Value) * eased;
        return new GridLength(Math.Max(0d, value), GridUnitType.Pixel);
    }
}
