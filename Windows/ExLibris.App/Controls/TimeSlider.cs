using ExLibris.Core.Text;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;

namespace ExLibris.App.Controls;

/// <summary>
/// A slider over a span of seconds that tells screen readers the time in words
/// ("12 minutes 3 seconds of 40 minutes") rather than a bare number.
/// </summary>
public sealed partial class TimeSlider : Slider
{
    protected override AutomationPeer OnCreateAutomationPeer() => new TimeSliderPeer(this);

    protected override void OnValueChanged(double oldValue, double newValue)
    {
        base.OnValueChanged(oldValue, newValue);
        // Playback moves the slider every second; only a jump (keys or a click) is worth announcing.
        if (Math.Abs(newValue - oldValue) >= 2 && FrameworkElementAutomationPeer.FromElement(this) is TimeSliderPeer peer)
            peer.RaiseValueChanged(Spoken(oldValue, Maximum), Spoken(newValue, Maximum));
    }

    internal static string Spoken(double value, double maximum) => $"{TextFormat.Spoken(value)} of {TextFormat.Spoken(maximum)}";

    private sealed partial class TimeSliderPeer(TimeSlider owner) : SliderAutomationPeer(owner), IValueProvider
    {
        // Explicit, because the slider's own (numeric) Value and IsReadOnly share these names.
        bool IValueProvider.IsReadOnly => !owner.IsEnabled;

        string IValueProvider.Value => Spoken(owner.Value, owner.Maximum);

        void IValueProvider.SetValue(string value)
        {
            if (double.TryParse(value, out var seconds)) owner.Value = Math.Clamp(seconds, owner.Minimum, owner.Maximum);
        }

        protected override object GetPatternCore(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.Value ? this : base.GetPatternCore(patternInterface);

        public void RaiseValueChanged(string oldText, string newText) =>
            RaisePropertyChangedEvent(ValuePatternIdentifiers.ValueProperty, oldText, newText);
    }
}
