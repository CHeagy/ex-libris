using System.Collections.Specialized;
using ExLibris.App.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace ExLibris.App.Controls;

/// <summary>
/// Chooses the library, when there's more than one. A small drop-down button showing the
/// current library's name, like LibraryPicker in HomeView.swift.
/// </summary>
public sealed partial class LibraryPicker : DropDownButton
{
    private readonly MenuFlyout _menu = new() { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft };

    public LibraryPicker()
    {
        Content = new FontIcon { Glyph = "\uE8F1", FontSize = 14 };
        Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
        BorderThickness = new Thickness(0);
        ToolTipService.SetToolTip(this, "Choose a library");
        AutomationProperties.SetName(this, "Choose a library");
        Flyout = _menu;
        _menu.Opening += (_, _) => Build();
        Loaded += (_, _) =>
        {
            AppServices.State.Libraries.CollectionChanged += OnLibrariesChanged;
            UpdateVisibility();
        };
        Unloaded += (_, _) => AppServices.State.Libraries.CollectionChanged -= OnLibrariesChanged;
    }

    private void OnLibrariesChanged(object? sender, NotifyCollectionChangedEventArgs e) => UpdateVisibility();

    private void UpdateVisibility() =>
        Visibility = AppServices.State.Libraries.Count > 1 ? Visibility.Visible : Visibility.Collapsed;

    private void Build()
    {
        _menu.Items.Clear();
        var state = AppServices.State;
        foreach (var library in state.Libraries)
        {
            var item = new RadioMenuFlyoutItem
            {
                Text = library.Name,
                GroupName = "library",
                IsChecked = library.Id == state.SelectedLibrary?.Id,
            };
            var id = library.Id;
            item.Click += (_, _) => state.SelectLibrary(id);
            _menu.Items.Add(item);
        }
    }
}
