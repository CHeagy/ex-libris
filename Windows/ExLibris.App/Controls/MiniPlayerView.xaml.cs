using System.ComponentModel;
using ExLibris.App.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace ExLibris.App.Controls;

/// <summary>The contents of the mini player window: what's playing and the main playback buttons.</summary>
public sealed partial class MiniPlayerView : UserControl
{
    public Player Player { get; } = AppServices.Player;

    /// <summary>The strip along the top that the window is dragged by.</summary>
    public UIElement DragArea => DragRegion;

    public MiniPlayerView()
    {
        InitializeComponent();
        KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;   // no "Ctrl+P" tooltip over the whole window
        var ctrl = VirtualKeyModifiers.Control;
        var ctrlShift = VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift;
        Shortcut(VirtualKey.P, ctrl, () => Player.TogglePlayPause());
        Shortcut(VirtualKey.Left, ctrl, () => Player.SkipBack());
        Shortcut(VirtualKey.Right, ctrl, () => Player.SkipForward());
        Shortcut(VirtualKey.Left, ctrlShift, () => Player.PreviousChapter());
        Shortcut(VirtualKey.Right, ctrlShift, () => Player.NextChapter());
        Shortcut(VirtualKey.M, ctrlShift, () => MiniPlayer.Close(showMain: true));
        Shortcut(VirtualKey.Up, ctrl, () => VolumeButton.Step(this, +1));
        Shortcut(VirtualKey.Down, ctrl, () => VolumeButton.Step(this, -1));

        Loaded += (_, _) =>
        {
            Player.PropertyChanged += OnPlayerChanged;
            Preferences.Changed += OnPreferenceChanged;
            UpdatePlayButton();
            UpdateProgress();
            UpdateSkipButtons();
        };
        Unloaded += (_, _) =>
        {
            Player.PropertyChanged -= OnPlayerChanged;
            Preferences.Changed -= OnPreferenceChanged;
        };
    }

    /// <summary>Starts on Play/Pause, the button most often wanted.</summary>
    public void FocusPlayButton() => PlayButton.Focus(FocusState.Programmatic);

    private void Shortcut(VirtualKey key, VirtualKeyModifiers modifiers, Action action)
    {
        var accelerator = new KeyboardAccelerator { Key = key, Modifiers = modifiers };
        accelerator.Invoked += (_, e) =>
        {
            if (!Player.HasItem) return;
            action();
            e.Handled = true;
        };
        KeyboardAccelerators.Add(accelerator);
    }

    private void OnPlayerChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(Player.IsPlaying):
                UpdatePlayButton();
                break;
            case nameof(Player.CurrentTime):
            case nameof(Player.Current):
                UpdateProgress();
                break;
        }
    }

    private void OnPreferenceChanged(string key) => UpdateSkipButtons();

    private void UpdatePlayButton()
    {
        PlayGlyph.Glyph = Player.IsPlaying ? "" : "";
        var label = Player.IsPlaying ? "Pause" : "Play";
        ToolTipService.SetToolTip(PlayButton, $"{label} (Ctrl+P)");
        AutomationProperties.SetName(PlayButton, label);
    }

    private void UpdateProgress()
    {
        Progress.Maximum = Math.Max(1, Player.SpanLength);
        Progress.Value = Player.SpanPosition;
    }

    private void UpdateSkipButtons()
    {
        var back = (int)Player.SkipBackSeconds;
        var forward = (int)Player.SkipForwardSeconds;
        SkipBackText.Text = back.ToString();
        SkipForwardText.Text = forward.ToString();
        ToolTipService.SetToolTip(SkipBackButton, $"Back {back} seconds (Ctrl+Left)");
        ToolTipService.SetToolTip(SkipForwardButton, $"Forward {forward} seconds (Ctrl+Right)");
        AutomationProperties.SetName(SkipBackButton, $"Back {back} seconds");
        AutomationProperties.SetName(SkipForwardButton, $"Forward {forward} seconds");
    }

    private void OnPlayPause(object sender, RoutedEventArgs e) => Player.TogglePlayPause();
    private void OnSkipBack(object sender, RoutedEventArgs e) => Player.SkipBack();
    private void OnSkipForward(object sender, RoutedEventArgs e) => Player.SkipForward();
    private void OnPreviousChapter(object sender, RoutedEventArgs e) => Player.PreviousChapter();
    private void OnNextChapter(object sender, RoutedEventArgs e) => Player.NextChapter();
    private void OnBackToFull(object sender, RoutedEventArgs e) => MiniPlayer.Close(showMain: true);
}
