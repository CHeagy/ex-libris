using Microsoft.UI.Xaml;

namespace ExLibris.App;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        AppWindow.SetIcon(System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "ExLibris.ico"));
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1200, 800));
    }
}
