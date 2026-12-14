using ExLibris.App.Services;
using Microsoft.UI.Xaml.Controls;

namespace ExLibris.App.Views;

public sealed partial class HomePage : Page
{
    public AppState State => AppServices.State;

    public HomePage()
    {
        InitializeComponent();
    }
}
