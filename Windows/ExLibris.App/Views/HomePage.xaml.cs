using ExLibris.App.Services;
using ExLibris.App.ViewModels;
using Microsoft.UI.Xaml.Controls;

namespace ExLibris.App.Views;

public sealed partial class HomePage : Page
{
    public HomeViewModel ViewModel { get; } = new();
    public AppState State => AppServices.State;

    public HomePage()
    {
        InitializeComponent();
        Loaded += (_, _) => ViewModel.Attach();
        Unloaded += (_, _) => ViewModel.Detach();
    }
}
