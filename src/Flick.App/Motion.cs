// 统一 WPF 动画的缓动和系统减少动态效果设置。
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Flick;

internal static class Motion
{
    public static int Duration(int milliseconds) => SystemParameters.ClientAreaAnimation ? milliseconds : 0;

    public static void Tint(SolidColorBrush brush, Color color, int milliseconds)
    {
        if (Duration(milliseconds) == 0)
        {
            brush.BeginAnimation(SolidColorBrush.ColorProperty, null);
            brush.Color = color;
            return;
        }
        brush.BeginAnimation(SolidColorBrush.ColorProperty,
            new ColorAnimation(brush.Color, color, TimeSpan.FromMilliseconds(milliseconds))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
    }

    public static void To(IAnimatable target, DependencyProperty property, double value, int milliseconds,
        EasingMode easing = EasingMode.EaseOut, Action? completed = null, int delay = 0)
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
            BeginTime = TimeSpan.FromMilliseconds(delay),
            EasingFunction = new CubicEase { EasingMode = easing },
        };
        if (completed is not null) animation.Completed += (_, _) => completed();
        target.BeginAnimation(property, animation);
    }

    // 用在内容更新时，不占用父容器负责收起或拖动的透明度动画。
    public static void Reveal(UIElement element, double from = 0.25)
    {
        var duration = Duration(120);
        element.BeginAnimation(UIElement.OpacityProperty, duration == 0 ? null :
            new DoubleAnimation(from, 1, TimeSpan.FromMilliseconds(duration))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop,
            });
    }
}
