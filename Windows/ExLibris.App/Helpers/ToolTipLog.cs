using ExLibris.Core.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace ExLibris.App.Helpers;

/// <summary>
/// Test hook (--log-tooltips): logs each tooltip as it opens ("Tooltip: Alt+Left"), so stray tooltips can be
/// found without taking pictures of the screen.
/// </summary>
public static class ToolTipLog
{
    public static void Start(XamlRoot root)
    {
        var timer = root.Content.DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(250);
        string? last = null;
        timer.Tick += (_, _) =>
        {
            var open = VisualTreeHelper.GetOpenPopupsForXamlRoot(root)
                .Select(p => p.Child).OfType<ToolTip>()
                .Select(t => t.Content switch { string s => s, TextBlock b => b.Text, var c => c?.ToString() })
                .FirstOrDefault();
            if (open != last && open is not null) Log.Info($"Tooltip: {open}");
            last = open;
        };
        timer.Start();
        Log.Info("Logging tooltips");
    }
}
