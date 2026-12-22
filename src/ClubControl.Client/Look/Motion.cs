using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace ClubControl.Client.Look;

/// <summary>Short movements when something changes. A PC where animations are turned off in Windows gets none.</summary>
public static class Motion
{
    private static readonly Duration Time = TimeSpan.FromMilliseconds(500);
    private static readonly IEasingFunction Easing = new CubicEase { EasingMode = EasingMode.EaseOut };

    public static bool IsWelcome => SystemParameters.ClientAreaAnimation;

    /// <summary>For movement that never ends. Without a graphics card (a virtual PC) the processor would have to draw it all day.</summary>
    public static bool IsCheap => IsWelcome && RenderCapability.Tier >> 16 > 0;

    public static void Fade(Animatable target, DependencyProperty property, Color to, bool animate) =>
        Change(target, property, to, animate ? new ColorAnimation(to, Time) { EasingFunction = Easing } : null);

    public static void Move(Animatable target, DependencyProperty property, Point to, bool animate) =>
        Change(target, property, to, animate ? new PointAnimation(to, Time) { EasingFunction = Easing } : null);

    private static void Change(Animatable target, DependencyProperty property, object to, AnimationTimeline? animation)
    {
        if (animation is not null && IsWelcome)
        {
            target.BeginAnimation(property, animation);
            return;
        }

        target.BeginAnimation(property, null); // a finished animation still holds its value and would win over the new one
        target.SetValue(property, to);
    }
}
