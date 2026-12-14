using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace ExLibris.App.Controls;

/// <summary>
/// Lays its children out left to right, starting a new line when one doesn't fit, so a row of
/// buttons wraps in a narrow window instead of being cut off. Collapsed children take no room.
/// </summary>
public sealed partial class WrapPanel : Panel
{
    public double Spacing { get; set; } = 8;
    public double LineSpacing { get; set; } = 8;

    protected override Size MeasureOverride(Size available)
    {
        double x = 0, y = 0, lineHeight = 0, width = 0;
        foreach (var child in Children)
        {
            child.Measure(new Size(available.Width, double.PositiveInfinity));
            var size = child.DesiredSize;
            if (size.Width == 0 && size.Height == 0) continue;
            if (x > 0 && x + size.Width > available.Width)
            {
                y += lineHeight + LineSpacing;
                x = lineHeight = 0;
            }
            x += size.Width + Spacing;
            lineHeight = Math.Max(lineHeight, size.Height);
            width = Math.Max(width, x - Spacing);
        }
        return new Size(width, y + lineHeight);
    }

    protected override Size ArrangeOverride(Size final)
    {
        double x = 0, y = 0, lineHeight = 0;
        var line = new List<UIElement>();
        void Place()
        {
            // Children of a line share its height and sit in its middle.
            double left = 0;
            foreach (var c in line)
            {
                var s = c.DesiredSize;
                c.Arrange(new Rect(left, y + (lineHeight - s.Height) / 2, s.Width, s.Height));
                left += s.Width + Spacing;
            }
            line.Clear();
        }
        foreach (var child in Children)
        {
            var size = child.DesiredSize;
            if (size.Width == 0 && size.Height == 0) { child.Arrange(new Rect(0, 0, 0, 0)); continue; }
            if (x > 0 && x + size.Width > final.Width)
            {
                Place();
                y += lineHeight + LineSpacing;
                x = lineHeight = 0;
            }
            line.Add(child);
            x += size.Width + Spacing;
            lineHeight = Math.Max(lineHeight, size.Height);
        }
        Place();
        return final;
    }
}
