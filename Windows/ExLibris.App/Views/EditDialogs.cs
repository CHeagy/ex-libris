using ExLibris.App.Services;
using ExLibris.Core.Api;
using ExLibris.Core.Diagnostics;
using ExLibris.Core.Storage;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace ExLibris.App.Views;

/// <summary>The Match and Change Cover windows of the book editor (MatchView and CoverSearchView in EditItemView.swift).</summary>
public static class EditDialogs
{
    private static MatchProviders? _providers;

    private static async Task<MatchProviders> ProvidersAsync()
    {
        if (_providers is { Books.Count: > 0 } known) return known;
        try { return _providers = await AppServices.Api.MatchProvidersAsync(); }
        catch (Exception e)
        {
            Log.Info($"Couldn't load the match providers ({e.Message})");
            return new MatchProviders([], []);
        }
    }

    private sealed class Form
    {
        public required ContentDialog Dialog { get; init; }
        public required ComboBox Provider { get; init; }
        public required TextBox Title { get; init; }
        public required TextBox Author { get; init; }
        public required Button Search { get; init; }
        public required ProgressRing Busy { get; init; }
        public required TextBlock Status { get; init; }
        public required StackPanel Panel { get; init; }
        public CancellationTokenSource Closing { get; } = new();

        public string ProviderValue => (Provider.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
        public string ProviderName => (Provider.SelectedItem as ComboBoxItem)?.Content as string ?? ProviderValue;

        public void SetBusy(bool busy)
        {
            Busy.IsActive = busy;
            Busy.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            Search.IsEnabled = !busy && Title.Text.Trim().Length > 0;
        }

        public void Say(string? text, bool error = false)
        {
            Status.Text = text ?? "";
            Status.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
            Status.Foreground = (Brush)Application.Current.Resources[error ? "SystemFillColorCriticalBrush" : "TextFillColorSecondaryBrush"];
        }
    }

    private static Form MakeForm(XamlRoot root, string heading, string title, string author, Func<Task> search)
    {
        var provider = new ComboBox { Header = "Provider", MinWidth = 220 };
        var titleBox = new TextBox { Header = "Title", Text = title };
        var authorBox = new TextBox { Header = "Author", Text = author };
        var searchButton = new Button
        {
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Children = { new FontIcon { Glyph = "", FontSize = 14 }, new TextBlock { Text = "Search" } },
            },
            VerticalAlignment = VerticalAlignment.Bottom,
        };
        AutomationProperties.SetName(searchButton, "Search");
        var busy = new ProgressRing { Width = 20, Height = 20, IsActive = false, Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 6) };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);

        var fields = new Grid { ColumnSpacing = 10 };
        fields.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        fields.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(authorBox, 1);
        fields.Children.Add(titleBox);
        fields.Children.Add(authorBox);

        var searchRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { provider, searchButton, busy } };
        var panel = new StackPanel { Spacing = 12, Width = 620, Children = { searchRow, fields, status } };
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = heading,
            Content = new ScrollViewer { Content = panel, Padding = new Thickness(0, 0, 14, 0) },
            CloseButtonText = "Cancel",
        };
        dialog.Resources["ContentDialogMaxWidth"] = 760.0;
        dialog.Resources["ContentDialogMaxHeight"] = 900.0;

        var form = new Form
        {
            Dialog = dialog, Provider = provider, Title = titleBox, Author = authorBox, Search = searchButton,
            Busy = busy, Status = status, Panel = panel,
        };
        dialog.Closed += (_, _) => form.Closing.Cancel();
        searchButton.Click += (_, _) => _ = search();
        titleBox.TextChanged += (_, _) => form.SetBusy(busy.IsActive);
        foreach (var box in new[] { titleBox, authorBox })
            box.KeyDown += (_, e) =>
            {
                if (e.Key != Windows.System.VirtualKey.Enter || !searchButton.IsEnabled) return;
                e.Handled = true;
                _ = search();
            };
        return form;
    }

    private static void FillProviders(Form form, List<MatchProvider> providers, string settingKey, string fallback)
    {
        var chosen = AppServices.Settings.GetString(settingKey) ?? fallback;
        var list = providers.Count > 0 ? providers : [new MatchProvider(fallback, fallback)];
        if (list.All(p => p.Value != chosen)) list = [.. list, new MatchProvider(chosen, chosen)];
        foreach (var p in list)
        {
            var entry = new ComboBoxItem { Content = p.Text, Tag = p.Value };
            form.Provider.Items.Add(entry);
            if (p.Value == chosen) form.Provider.SelectedItem = entry;
        }
        form.Provider.SelectionChanged += (_, _) => AppServices.Settings.Set(settingKey, form.ProviderValue);
    }

    public static async Task<(BookMatch Match, string Provider)?> MatchAsync(XamlRoot root, string itemId, string title, string author)
    {
        (BookMatch, string)? chosen = null;
        var results = new ListView { SelectionMode = ListViewSelectionMode.None, IsItemClickEnabled = true, MaxHeight = 460 };
        AutomationProperties.SetName(results, "Matches");
        Form form = null!;
        async Task Search()
        {
            var text = form.Title.Text.Trim();
            if (text.Length == 0) return;
            form.SetBusy(true);
            form.Say(null);
            results.Items.Clear();
            try
            {
                var matches = await AppServices.Api.SearchBooksAsync(text, form.Author.Text.Trim(), form.ProviderValue, itemId, form.Closing.Token);
                foreach (var match in matches) results.Items.Add(MatchRow(match));
                form.Say(matches.Count == 0 ? "No matches. Try a shorter title or another provider."
                                            : matches.Count == 1 ? "1 match. Choose it to fill in the details." : $"{matches.Count} matches. Choose one to fill in the details.");
            }
            catch (OperationCanceledException) when (form.Closing.IsCancellationRequested) { }
            catch (Exception e)
            {
                Log.Info($"Match search failed ({e.Message})");
                form.Say(ApiException.Describe(e), error: true);
            }
            finally
            {
                if (!form.Closing.IsCancellationRequested) form.SetBusy(false);
            }
        }
        form = MakeForm(root, "Match", title, author, Search);
        form.Panel.Children.Add(results);
        results.ItemClick += (_, e) =>
        {
            if (e.ClickedItem is FrameworkElement { Tag: BookMatch match })
            {
                chosen = (match, form.ProviderName);
                form.Dialog.Hide();
            }
        };
        FillProviders(form, (await ProvidersAsync()).Books, SettingKeys.MatchProvider, "audible");
        form.Dialog.Opened += (_, _) => _ = Search();
        await form.Dialog.ShowAsync();
        return chosen;
    }

    private static FrameworkElement MatchRow(BookMatch match)
    {
        var series = match.Series.FirstOrDefault() is { } s ? (s.Sequence.Length == 0 ? s.Name : $"{s.Name} #{s.Sequence}") : null;
        var extra = string.Join(" · ", new[] { match.Narrator is { } n ? $"Narrated by {n}" : null, series, match.PublishedYear }.OfType<string>());
        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = match.Title ?? "Untitled", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, MaxLines = 2 });
        if (match.Author is { } author) text.Children.Add(new TextBlock { Text = author, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis });
        if (extra.Length > 0)
            text.Children.Add(new TextBlock
            {
                Text = extra, FontSize = 12, TextWrapping = TextWrapping.Wrap, MaxLines = 2,
                Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
            });
        var row = new Grid { ColumnSpacing = 12, Padding = new Thickness(0, 6, 0, 6), Tag = match };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.Children.Add(Picture(match.Cover, 56));
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        AutomationProperties.SetName(row, Helpers.Accessible.Join(match.Title ?? "Untitled", match.Author, extra));
        return row;
    }

    private static FrameworkElement Picture(string? url, double size)
    {
        var frame = new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(6),
            Background = (Brush)Application.Current.Resources["ControlFillColorSecondaryBrush"],
        };
        if (url is not null && Uri.TryCreate(url, UriKind.Absolute, out var uri))
            frame.Child = new Image { Source = new BitmapImage(uri) { DecodePixelWidth = (int)(size * 2) }, Stretch = Stretch.Uniform };
        else
            frame.Child = new FontIcon { Glyph = "", FontSize = 20, Foreground = (Brush)Application.Current.Resources["TextFillColorTertiaryBrush"] };
        return frame;
    }

    public static async Task<string?> CoverAsync(XamlRoot root, string title, string author)
    {
        string? chosen = null;
        var covers = new GridView { SelectionMode = ListViewSelectionMode.None, IsItemClickEnabled = true, MaxHeight = 400 };
        AutomationProperties.SetName(covers, "Covers");
        Form form = null!;
        async Task Search()
        {
            var text = form.Title.Text.Trim();
            if (text.Length == 0) return;
            form.SetBusy(true);
            form.Say(null);
            covers.Items.Clear();
            try
            {
                var found = await AppServices.Api.SearchCoversAsync(text, form.Author.Text.Trim(), form.ProviderValue, form.Closing.Token);
                var number = 0;
                foreach (var url in found)
                {
                    var picture = Picture(url, 120);
                    picture.Tag = url;
                    AutomationProperties.SetName(picture, $"Cover {++number} of {found.Count}");
                    ToolTipService.SetToolTip(picture, new Uri(url).Host);
                    covers.Items.Add(picture);
                }
                form.Say(found.Count == 0 ? "No covers found. Try another provider." : "Choose a cover. It's used when you save.");
            }
            catch (OperationCanceledException) when (form.Closing.IsCancellationRequested) { }
            catch (Exception e)
            {
                Log.Info($"Cover search failed ({e.Message})");
                form.Say(ApiException.Describe(e), error: true);
            }
            finally
            {
                if (!form.Closing.IsCancellationRequested) form.SetBusy(false);
            }
        }
        form = MakeForm(root, "Change Cover", title, author, Search);
        form.Panel.Children.Add(covers);
        covers.ItemClick += (_, e) =>
        {
            if (e.ClickedItem is FrameworkElement { Tag: string url })
            {
                chosen = url;
                form.Dialog.Hide();
            }
        };

        var address = new TextBox { PlaceholderText = "https://…", IsSpellCheckEnabled = false };
        AutomationProperties.SetName(address, "Picture web address");
        var use = new Button { Content = "Use", IsEnabled = false, MinWidth = 72 };
        static bool IsWebAddress(string text) =>
            Uri.TryCreate(text.Trim(), UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);
        address.TextChanged += (_, _) => use.IsEnabled = IsWebAddress(address.Text);
        void UseAddress()
        {
            if (!IsWebAddress(address.Text)) return;
            chosen = address.Text.Trim();
            form.Dialog.Hide();
        }
        use.Click += (_, _) => UseAddress();
        address.KeyDown += (_, e) =>
        {
            if (e.Key != Windows.System.VirtualKey.Enter) return;
            e.Handled = true;
            UseAddress();
        };
        var addressRow = new Grid { ColumnSpacing = 8 };
        addressRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        addressRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(use, 1);
        addressRow.Children.Add(address);
        addressRow.Children.Add(use);
        form.Panel.Children.Add(new TextBlock { Text = "Or use a picture's web address", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 0) });
        form.Panel.Children.Add(addressRow);

        FillProviders(form, (await ProvidersAsync()).Covers, SettingKeys.CoverProvider, "best");
        form.Dialog.Opened += (_, _) => _ = Search();
        await form.Dialog.ShowAsync();
        return chosen;
    }
}
