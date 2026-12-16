using System.ComponentModel;
using ExLibris.App.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace ExLibris.App.Controls;

/// <summary>
/// A speaker button showing the app's volume; it opens a panel with a mute button and a volume slider.
/// Used on the player bar and in the mini player.
/// </summary>
public sealed partial class VolumeButton : UserControl
{
    private static Player Player => AppServices.Player;
    private bool _updating;

    public VolumeButton()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            Player.PropertyChanged += OnPlayerChanged;
            Update();
        };
        Unloaded += (_, _) => Player.PropertyChanged -= OnPlayerChanged;
    }

    /// <summary>Size of the speaker icon: 16 on the player bar, 14 in the mini player.</summary>
    public double IconSize { get => Glyph.FontSize; set => Glyph.FontSize = value; }

    /// <summary>Padding around the icon, to match the buttons beside it.</summary>
    public Thickness ButtonPadding { get => Opener.Padding; set => Opener.Padding = value; }

    /// <summary>
    /// Turns the volume up or down by 5% and has screen readers say the new level.
    /// Returns false when nothing is playing, so the key is left for other uses.
    /// </summary>
    public static bool Step(UIElement near, int direction)
    {
        if (!Player.HasItem) return false;
        Player.ChangeVolume(0.05 * direction);
        Helpers.Accessible.Announce(near, "Volume " + Player.VolumeText, "Volume");
        return true;
    }

    private void OnPlayerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Player.Volume) or nameof(Player.IsMuted)) Update();
    }

    private void OnPanelOpened(object? sender, object e) => Level.Focus(FocusState.Programmatic);

    private void OnMute(object sender, RoutedEventArgs e) => Player.ToggleMute();

    private void OnLevelChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_updating) return;
        Player.SetVolume(e.NewValue / 100);
    }

    private void Update()
    {
        var muted = Player.IsMuted || Player.Volume == 0;
        Glyph.Glyph = muted ? "" : Player.Volume switch
        {
            < 0.34 => "",
            < 0.67 => "",
            _ => "",
        };
        AutomationProperties.SetName(Opener, "Volume, " + Player.VolumeText);

        MuteGlyph.Glyph = Player.IsMuted ? "" : "";
        var muteName = Player.IsMuted ? "Unmute" : "Mute";
        AutomationProperties.SetName(MuteButton, muteName);
        ToolTipService.SetToolTip(MuteButton, muteName);

        _updating = true;
        Level.Value = Math.Round(Player.Volume * 100);
        _updating = false;
        Level.Opacity = Player.IsMuted ? 0.5 : 1;
        LevelText.Text = Player.VolumeText;
    }
}
