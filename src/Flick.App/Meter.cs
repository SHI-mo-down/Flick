using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Flick;

/// <summary>格数带迟滞，悬停时始终显示未经平滑的最新采样。</summary>
internal sealed class Meter
{
    private const double Hysteresis = 1.5; // 百分点
    private readonly Border[] _lights;
    private readonly FrameworkElement _group;
    private readonly TextBlock _label;
    private readonly string _title;
    private int _lit = -1;
    private double _percent;

    public Meter(FrameworkElement group, Panel stack, TextBlock label, int count, Brush empty, Brush rim, Brush lit)
    {
        _group = group;
        _label = label;
        _title = label.Text;
        group.MouseEnter += (_, _) => ShowLabel();
        group.MouseLeave += (_, _) => ShowLabel();
        _lights = new Border[count];
        for (var i = 0; i < count; i++)
        {
            var radius = new CornerRadius(2);
            var cell = new Grid { Width = 38, Height = 9, Margin = new Thickness(0, 0, 0, i == count - 1 ? 0 : 3) };
            cell.Children.Add(new Border { CornerRadius = radius, Background = empty });
            cell.Children.Add(new Border
            {
                CornerRadius = radius,
                BorderBrush = rim, BorderThickness = new Thickness(0.8),
            });
            _lights[i] = new Border { CornerRadius = radius, Background = lit, Opacity = 0 };
            cell.Children.Add(_lights[i]);
            stack.Children.Add(cell);
        }
    }

    private void ShowLabel() =>
        _label.Text = _group.IsMouseOver ? $"{_title} {_percent:0}%" : _title;

    public void Paint(double percent)
    {
        _percent = percent;
        if (_group.IsMouseOver) ShowLabel();
        var step = 100.0 / _lights.Length;
        var next = Math.Clamp((int)Math.Round(percent / step), 0, _lights.Length);
        if (_lit == next) return;
        if (_lit >= 0 && Math.Abs(percent - _lit * step) < step / 2 + Hysteresis) return;

        var rising = next > _lit;
        var first = Math.Max(0, Math.Min(_lit, next));
        for (var level = first; level < Math.Max(_lit, next); level++)
        {
            var light = _lights[_lights.Length - 1 - level];
            var order = rising ? level - first : _lit - 1 - level;
            var duration = _lit < 0 || !_group.IsVisible ? 0 : rising ? 100 : 160;
            Motion.To(light, UIElement.OpacityProperty, rising ? 1 : 0, duration, delay: order * 20);
        }
        _lit = next;
    }
}
