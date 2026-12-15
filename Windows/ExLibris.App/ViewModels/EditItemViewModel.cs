using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using ExLibris.App.Services;
using ExLibris.Core.Api;
using ExLibris.Core.Diagnostics;
using ExLibris.Core.Text;

namespace ExLibris.App.ViewModels;

public sealed partial class SeriesRow : ObservableObject
{
    [ObservableProperty] public partial string Name { get; set; } = "";
    [ObservableProperty] public partial string Sequence { get; set; } = "";
}

/// <summary>The book editor, as in EditItemView.swift.</summary>
public sealed partial class EditItemViewModel(LibraryItem shown) : ObservableObject
{
    private AppState State => AppServices.State;

    public string ItemId { get; } = shown.Id;
    public string BookTitle { get; } = shown.Title;
    public bool CanChangeCover => State.MayUpload;

    [ObservableProperty] public partial bool IsLoading { get; private set; } = true;
    [ObservableProperty] public partial string? LoadError { get; private set; }
    [ObservableProperty] public partial bool IsSaving { get; private set; }
    [ObservableProperty] public partial string? SaveError { get; private set; }
    [ObservableProperty] public partial string MatchedFrom { get; private set; } = "";
    [ObservableProperty] public partial string? NewCoverUrl { get; set; }

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanSave))]
    public partial string Title { get; set; } = "";
    [ObservableProperty] public partial string Subtitle { get; set; } = "";
    [ObservableProperty] public partial string Authors { get; set; } = "";
    [ObservableProperty] public partial string Narrators { get; set; } = "";
    [ObservableProperty] public partial string Genres { get; set; } = "";
    [ObservableProperty] public partial string Tags { get; set; } = "";
    [ObservableProperty] public partial string PublishedYear { get; set; } = "";
    [ObservableProperty] public partial string Publisher { get; set; } = "";
    [ObservableProperty] public partial string Language { get; set; } = "";
    [ObservableProperty] public partial string Isbn { get; set; } = "";
    [ObservableProperty] public partial string Asin { get; set; } = "";
    [ObservableProperty] public partial string Description { get; set; } = "";
    [ObservableProperty] public partial bool Explicit { get; set; }
    [ObservableProperty] public partial bool Abridged { get; set; }
    public ObservableCollection<SeriesRow> Series { get; } = [];

    public bool CanSave => !IsLoading && LoadError is null && !IsSaving && Title.Trim().Length > 0;
    public string FirstAuthor => BookEdit.Split(Authors).FirstOrDefault() ?? "";

    partial void OnIsLoadingChanged(bool value) => OnPropertyChanged(nameof(CanSave));
    partial void OnLoadErrorChanged(string? value) => OnPropertyChanged(nameof(CanSave));
    partial void OnIsSavingChanged(bool value) => OnPropertyChanged(nameof(CanSave));

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            Fill(BookEdit.From(await AppServices.Api.ItemAsync(ItemId)));
            LoadError = null;
        }
        catch (Exception e)
        {
            Log.Error($"Couldn't load {ItemId} for editing", e);
            LoadError = ApiException.Describe(e);
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void Fill(BookEdit edit)
    {
        Title = edit.Title;
        Subtitle = edit.Subtitle;
        Authors = BookEdit.Join(edit.Authors);
        Narrators = BookEdit.Join(edit.Narrators);
        Genres = BookEdit.Join(edit.Genres);
        Tags = BookEdit.Join(edit.Tags);
        PublishedYear = edit.PublishedYear;
        Publisher = edit.Publisher;
        Language = edit.Language;
        Isbn = edit.Isbn;
        Asin = edit.Asin;
        Description = edit.Description;
        Explicit = edit.Explicit;
        Abridged = edit.Abridged;
        SetSeries(edit.Series);
    }

    private void SetSeries(IEnumerable<BookEdit.SeriesEntry> series)
    {
        Series.Clear();
        foreach (var s in series) Series.Add(new SeriesRow { Name = s.Name, Sequence = s.Sequence });
    }

    public SeriesRow AddSeries()
    {
        var row = new SeriesRow();
        Series.Add(row);
        return row;
    }

    public void RemoveSeries(SeriesRow row) => Series.Remove(row);

    public void Apply(BookMatch match, string provider)
    {
        if (match.Title is { } title) Title = title;
        if (match.Subtitle is { } subtitle) Subtitle = subtitle;
        if (match.Author is { } author) Authors = BookEdit.Join(BookEdit.Split(author));
        if (match.Narrator is { } narrator) Narrators = BookEdit.Join(BookEdit.Split(narrator));
        if (match.Series.Count > 0) SetSeries(match.Series);
        if (match.Genres.Count > 0) Genres = BookEdit.Join(match.Genres);
        if (match.Tags.Count > 0) Tags = BookEdit.Join(match.Tags);
        if (match.PublishedYear is { } year) PublishedYear = year;
        if (match.Publisher is { } publisher) Publisher = publisher;
        if (match.Language is { } language) Language = language;
        if (match.Isbn is { } isbn) Isbn = isbn;
        if (match.Asin is { } asin) Asin = asin;
        if (match.Description is { } description) Description = TextFormat.StripHtml(description);
        if (match.Explicit is { } isExplicit) Explicit = isExplicit;
        if (match.Abridged is { } abridged) Abridged = abridged;
        if (CanChangeCover && match.Cover is { } cover) NewCoverUrl = cover;
        MatchedFrom = $"Filled in from {provider}. Check the details, then save.";
    }

    private BookEdit Current() => new()
    {
        Title = Title,
        Subtitle = Subtitle,
        Authors = BookEdit.Split(Authors),
        Narrators = BookEdit.Split(Narrators),
        Series = [.. Series.Select(s => new BookEdit.SeriesEntry(s.Name, s.Sequence))],
        Genres = BookEdit.Split(Genres),
        Tags = BookEdit.Split(Tags),
        PublishedYear = PublishedYear,
        Publisher = Publisher,
        Description = Description,
        Isbn = Isbn,
        Asin = Asin,
        Language = Language,
        Explicit = Explicit,
        Abridged = Abridged,
    };

    /// <summary>Saves; true when everything (details and any new cover) was saved.</summary>
    public async Task<bool> SaveAsync()
    {
        if (!CanSave) return false;
        IsSaving = true;
        SaveError = null;
        try
        {
            try
            {
                await AppServices.Api.UpdateItemAsync(ItemId, Current());
                Log.Info($"Edit: saved the details of {ItemId}");
            }
            catch (Exception e)
            {
                Log.Error($"Couldn't save the details of {ItemId}", e);
                SaveError = ApiException.Describe(e);
                return false;
            }

            string? coverError = null;
            if (NewCoverUrl is { } url)
            {
                try
                {
                    await AppServices.Api.SetCoverAsync(ItemId, url);
                    Log.Info($"Edit: changed the cover of {ItemId}");
                    await CoverLoader.RefreshAsync(ItemId);
                }
                catch (Exception e)
                {
                    Log.Error($"Couldn't change the cover of {ItemId}", e);
                    coverError = ApiException.Describe(e);
                }
            }
            State.RaiseItemChanged(ItemId);
            State.RaiseLiveRefresh(LiveTargets.All);
            if (coverError is null) return true;
            NewCoverUrl = null;
            SaveError = $"The details were saved, but the cover couldn't be changed: {coverError}";
            return false;
        }
        finally
        {
            IsSaving = false;
        }
    }
}
