using ExLibris.App.Services;
using ExLibris.Core.Api;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ExLibris.App.Controls;

/// <summary>A book (or podcast episode) as a card. Mirrors ItemCard in ExLibris/Views/Components.swift.</summary>
public sealed partial class ItemCard : UserControl
{
    public ItemCard()
    {
        InitializeComponent();
        CoverBox.SizeChanged += (_, _) => UpdateProgressWidth();
        // Redraw the badge and progress bar when progress changes (Mark as Finished, playback).
        Loaded += (_, _) => AppServices.State.ProgressChanged += Update;
        Unloaded += (_, _) => AppServices.State.ProgressChanged -= Update;
        ItemMenu.Attach(Root, () => Item is { } item ? new MenuTarget(item, item.RecentEpisode?.Id) : null);
    }

    public static readonly DependencyProperty ItemProperty = DependencyProperty.Register(
        nameof(Item), typeof(LibraryItem), typeof(ItemCard), new PropertyMetadata(null, (d, _) => ((ItemCard)d).Update()));

    public LibraryItem? Item
    {
        get => (LibraryItem?)GetValue(ItemProperty);
        set => SetValue(ItemProperty, value);
    }

    /// <summary>Width of the cover (and so the card).</summary>
    public static readonly DependencyProperty CoverSizeProperty = DependencyProperty.Register(
        nameof(CoverSize), typeof(double), typeof(ItemCard), new PropertyMetadata(150.0, (d, _) => ((ItemCard)d).Resize()));

    public double CoverSize
    {
        get => (double)GetValue(CoverSizeProperty);
        set => SetValue(CoverSizeProperty, value);
    }

    private double _progress;

    private void Resize()
    {
        Cover.Width = Cover.Height = CoverSize;
        TitleText.Width = SubtitleText.Width = CoverSize;
    }

    public void Update()
    {
        Resize();
        if (Item is not { } item) return;
        var episode = item.RecentEpisode;
        Cover.ItemId = item.Id;
        TitleText.Text = episode?.DisplayTitle ?? item.Title;
        SubtitleText.Text = episode is not null ? item.Title : item.Author ?? "";
        ToolTipService.SetToolTip(Root, TitleText.Text);

        var progress = AppServices.State.Progress(item.Id, episode?.Id);
        var finished = progress?.IsFinished == true;
        // A book you're reading rather than listening to shows how far you've read.
        _progress = finished ? 0 : Math.Max(progress?.Progress ?? 0, progress?.EbookProgress ?? 0);
        FinishedBadge.Visibility = finished ? Visibility.Visible : Visibility.Collapsed;
        ProgressTrack.Visibility = _progress > 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateProgressWidth();
    }

    private void UpdateProgressWidth()
    {
        var width = ProgressTrack.ActualWidth > 0 ? ProgressTrack.ActualWidth : CoverSize - 12;
        // Any progress at all shows at least a dot, so "just started" is still visible.
        ProgressFill.Width = Math.Max(4, width * Math.Clamp(_progress, 0, 1));
    }

    private void OnClick(object sender, RoutedEventArgs e)
    {
        if (Item is { } item) Navigation.OpenItem(item);
    }
}
