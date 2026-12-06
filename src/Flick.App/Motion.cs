// 统一 WPF 动画的缓动和系统减少动态效果设置。
using System.Windows;
using System.Windows.Media.Animation;

namespace Flick;

internal static class Motion
{
    public static int Duration(int milliseconds) => SystemParameters.ClientAreaAnimation ? milliseconds : 0;

    public static void To(IAnimatable target, DependencyProperty property, double value, int milliseconds,
        EasingMode easing = EasingMode.EaseOut, Action? completed = null)
    {
        var duration = Duration(milliseconds);
        var element = (DependencyObject)target;
        if (duration == 0)
        {
            target.BeginAnimation(property, null);
            element.SetCurrentValue(property, value);
            completed?.Invoke();
            return;
        }

        var animation = new DoubleAnimation((double)element.GetValue(property), value,
            TimeSpan.FromMilliseconds(duration))
        {
            EasingFunction = new CubicEase { EasingMode = easing },
        };
        if (completed is not null) animation.Completed += (_, _) => completed();
        target.BeginAnimation(property, animation);
    }
}
