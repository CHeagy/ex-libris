using System.Globalization;
using ExLibris.Core.Api;
using ExLibris.Core.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.System;

namespace ExLibris.App.Controls;

/// <summary>A bar for each day's listening. Point at a bar, or use the arrow keys, to see that day's total.</summary>
public sealed partial class DailyChart : UserControl
{
    private const double LeftGutter = 52, TopGutter = 44, BottomGutter = 24;

    private List<StatsDay> _days = [];
    private readonly List<Border> _bars = [];
    private int _selected = -1;
    private double _slot;

    public DailyChart()
    {
        InitializeComponent();
        SizeChanged += (_, _) => Redraw();
        ActualThemeChanged += (_, _) => Redraw();
        RegisterPropertyChangedCallback(ForegroundProperty, (_, _) => Redraw());
        BarBrush.RegisterPropertyChangedCallback(Border.BackgroundProperty, (_, _) => Redraw());
        GridBrush.RegisterPropertyChangedCallback(Border.BackgroundProperty, (_, _) => Redraw());
        GotFocus += (_, _) =>
        {
            if (_selected < 0 && FocusState == FocusState.Keyboard && _days.Count > 0) Select(_days.Count - 1, announce: true);
        };
        LostFocus += (_, _) => Select(-1);
    }

    public List<StatsDay> Days
    {
        get => _days;
        set
        {
            _days = value ?? [];
            if (_selected >= _days.Count) _selected = -1;
            Redraw();
        }
    }

    private void Redraw()
    {
        Plot.Children.Clear();
        _bars.Clear();
        double width = ActualWidth, height = ActualHeight;
        var plotWidth = width - LeftGutter - 4;
        var plotHeight = height - TopGutter - BottomGutter;
        if (_days.Count == 0 || plotWidth <= 0 || plotHeight <= 0)
        {
            ShowCallout();
            return;
        }

        var tick = ListeningStats.TickMinutes(_days);
        var most = _days.Max(d => d.Seconds) / 60;
        var top = Math.Max(tick, Math.Ceiling(most / tick) * tick);
        var bottom = TopGutter + plotHeight;
        var lineBrush = GridBrush.Background;

        for (var minutes = 0.0; minutes <= top + 0.001; minutes += tick)
        {
            var y = bottom - minutes / top * plotHeight;
            Plot.Children.Add(new Line { X1 = LeftGutter, X2 = width, Y1 = y, Y2 = y, Stroke = lineBrush, StrokeThickness = 1 });
            var label = new TextBlock
            {
                Text = minutes <= 0 ? "0" : TextFormat.ShortDuration(minutes * 60),
                FontSize = 11, Width = LeftGutter - 10, TextAlignment = TextAlignment.Right,
            };
            Canvas.SetTop(label, y - 8);
            Plot.Children.Add(label);
        }

        _slot = plotWidth / _days.Count;
        var barWidth = _slot * 0.7;
        for (var i = 0; i < _days.Count; i++)
        {
            var barHeight = _days[i].Seconds / 60 / top * plotHeight;
            if (_days[i].Seconds > 0) barHeight = Math.Max(barHeight, 2);
            var bar = new Border
            {
                Width = barWidth, Height = barHeight, Background = BarBrush.Background,
                CornerRadius = new CornerRadius(Math.Min(4, barWidth / 3), Math.Min(4, barWidth / 3), 0, 0),
            };
            Canvas.SetLeft(bar, LeftGutter + i * _slot + (_slot - barWidth) / 2);
            Canvas.SetTop(bar, bottom - barHeight);
            Plot.Children.Add(bar);
            _bars.Add(bar);
        }

        for (var i = 0; i < _days.Count; i += 7)
        {
            var label = new TextBlock { Text = _days[i].Date.ToString("MMM d", CultureInfo.CurrentCulture), FontSize = 11 };
            Canvas.SetLeft(label, LeftGutter + i * _slot + (_slot - barWidth) / 2);
            Canvas.SetTop(label, bottom + 5);
            Plot.Children.Add(label);
        }

        ShowCallout();
    }

    private void Select(int index, bool announce = false)
    {
        index = index < 0 || _days.Count == 0 ? -1 : Math.Clamp(index, 0, _days.Count - 1);
        if (index == _selected && !announce) return;
        _selected = index;
        ShowCallout();
        if (announce && index >= 0)
        {
            var day = _days[index];
            Announcer.Text = $"{day.Date.ToString("dddd, MMMM d", CultureInfo.CurrentCulture)}: {ListeningStats.Duration(day.Seconds)}";
            (FrameworkElementAutomationPeer.FromElement(Announcer) ?? FrameworkElementAutomationPeer.CreatePeerForElement(Announcer))
                ?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }

    private Line? _rule;

    private void ShowCallout()
    {
        for (var i = 0; i < _bars.Count; i++) _bars[i].Opacity = _selected < 0 || _selected == i ? 1 : 0.35;
        if (_rule is not null) Plot.Children.Remove(_rule);
        _rule = null;
        if (_selected < 0 || _selected >= _bars.Count)
        {
            Callout.Visibility = Visibility.Collapsed;
            return;
        }

        var day = _days[_selected];
        var center = LeftGutter + (_selected + 0.5) * _slot;
        _rule = new Line
        {
            X1 = center, X2 = center, Y1 = TopGutter - 4, Y2 = ActualHeight - BottomGutter,
            Stroke = GridBrush.Background, StrokeThickness = 1,
        };
        Canvas.SetZIndex(_rule, -1);
        Plot.Children.Add(_rule);

        CalloutDate.Text = day.Date.ToString("ddd, MMM d", CultureInfo.CurrentCulture);
        CalloutTime.Text = ListeningStats.Duration(day.Seconds);
        Callout.Visibility = Visibility.Visible;
        // The measured size includes the margin, so clear the last position first.
        Callout.Margin = new Thickness(0);
        Callout.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        var calloutWidth = Callout.DesiredSize.Width;
        var left = Math.Clamp(center - calloutWidth / 2, 0, Math.Max(0, ActualWidth - calloutWidth));
        Callout.Margin = new Thickness(left, 0, 0, 0);
    }

    private int IndexAt(PointerRoutedEventArgs e)
    {
        if (_slot <= 0) return -1;
        var x = e.GetCurrentPoint(Plot).Position.X;
        return x < LeftGutter ? -1 : (int)Math.Floor((x - LeftGutter) / _slot);
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e) => Select(IndexAt(e));

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e) => Select(IndexAt(e));

    private void OnPointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (FocusState != FocusState.Keyboard) Select(-1);
    }

    protected override void OnKeyDown(KeyRoutedEventArgs e)
    {
        var index = e.Key switch
        {
            VirtualKey.Left => Math.Max(0, (_selected < 0 ? _days.Count : _selected) - 1),
            VirtualKey.Right => _selected < 0 ? _days.Count - 1 : Math.Min(_days.Count - 1, _selected + 1),
            VirtualKey.Home => 0,
            VirtualKey.End => _days.Count - 1,
            VirtualKey.Escape => -2,
            _ => int.MinValue,
        };
        if (index == int.MinValue || _days.Count == 0)
        {
            base.OnKeyDown(e);
            return;
        }
        e.Handled = true;
        if (index == -2) Select(-1);
        else Select(index, announce: true);
    }
}
