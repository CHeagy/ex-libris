using ExLibris.Core.Text;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI.Core;

namespace ExLibris.App.Controls;

/// <summary>
/// A playback position slider that screen readers hear as a time in words
/// ("12 minutes 3 seconds of 40 minutes") and that stays quiet while playback moves it.
/// </summary>
/// <remarks>
/// The built-in Slider reports every change of its value to screen readers, so Narrator would read
/// the position twice a second during playback; and it fails fast if given an automation peer
/// that isn't a slider peer. So the visible slider here has no peer at all and only draws and
/// takes the mouse, while this outer control takes keyboard focus, handles the keys and speaks.
/// </remarks>
public sealed partial class TimeSlider : ContentControl
{
    private readonly Slider _bar = new SilentSlider
    {
        Minimum = 0,
        StepFrequency = 1,
        IsTabStop = false,
        VerticalAlignment = VerticalAlignment.Center,
    };

    private bool _quiet;

    public TimeSlider()
    {
        Content = _bar;
        IsTabStop = true;
        UseSystemFocusVisuals = true;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Center;
        _bar.ValueChanged += OnBarChanged;
    }

    /// <summary>Raised for every change, whether from playback, the mouse or the keys.</summary>
    public event RangeBaseValueChangedEventHandler? ValueChanged;

    public double Value => _bar.Value;
    public double Maximum => _bar.Maximum;
    public double SmallChange { get; set; } = 15;
    public double LargeChange { get; set; } = 60;
    public IValueConverter ThumbToolTipValueConverter { set => _bar.ThumbToolTipValueConverter = value; }

    /// <summary>Moves the slider to follow playback without telling screen readers.</summary>
    public void Follow(double value, double maximum)
    {
        _quiet = true;
        try
        {
            _bar.Maximum = maximum;
            _bar.Value = value;
        }
        finally
        {
            _quiet = false;
        }
    }

    private void MoveTo(double value) => _bar.Value = Math.Clamp(value, _bar.Minimum, _bar.Maximum);

    private void OnBarChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        ValueChanged?.Invoke(this, e);
        if (!_quiet && FrameworkElementAutomationPeer.FromElement(this) is TimeSliderPeer peer)
            peer.RaiseValueChanged(Spoken(e.OldValue, Maximum), Spoken(e.NewValue, Maximum));
    }

    protected override void OnKeyDown(KeyRoutedEventArgs e)
    {
        // Ctrl and Alt combinations belong to the app's shortcuts (Ctrl+Left skips back, Alt+Left goes back).
        if (Down(VirtualKey.Control) || Down(VirtualKey.Menu))
        {
            base.OnKeyDown(e);
            return;
        }
        double? to = e.Key switch
        {
            VirtualKey.Left or VirtualKey.Down => Value - SmallChange,
            VirtualKey.Right or VirtualKey.Up => Value + SmallChange,
            VirtualKey.PageDown => Value - LargeChange,
            VirtualKey.PageUp => Value + LargeChange,
            VirtualKey.Home => _bar.Minimum,
            VirtualKey.End => Maximum,
            _ => null,
        };
        if (to is { } value)
        {
            MoveTo(value);
            e.Handled = true;
        }
        else
        {
            base.OnKeyDown(e);
        }
    }

    private static bool Down(VirtualKey key) =>
        InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

    internal static string Spoken(double value, double maximum) => $"{TextFormat.Spoken(value)} of {TextFormat.Spoken(maximum)}";

    protected override AutomationPeer OnCreateAutomationPeer() => new TimeSliderPeer(this);

    private sealed partial class SilentSlider : Slider
    {
        protected override AutomationPeer? OnCreateAutomationPeer() => null;
    }

    private sealed partial class TimeSliderPeer(TimeSlider owner) : FrameworkElementAutomationPeer(owner), IValueProvider
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;

        protected override string GetClassNameCore() => nameof(Slider);

        // The thumb and track inside are drawing only.
        protected override IList<AutomationPeer>? GetChildrenCore() => null;

        protected override object? GetPatternCore(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.Value ? this : base.GetPatternCore(patternInterface);

        public bool IsReadOnly => !owner.IsEnabled;

        public string Value => Spoken(owner.Value, owner.Maximum);

        public void SetValue(string value)
        {
            if (double.TryParse(value, out var seconds)) owner.MoveTo(seconds);
        }

        public void RaiseValueChanged(string oldText, string newText) =>
            RaisePropertyChangedEvent(ValuePatternIdentifiers.ValueProperty, oldText, newText);
    }
}
