using ExLibris.Core.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace ExLibris.App.Helpers;

/// <summary>
/// Test hook (--tab-walk=N, or a list of keys such as --tab-walk=TTTTTRRDD for Tab/Right/Left/Up/Down):
/// moves focus as those keys do and logs each stop with the name a screen reader would announce,
/// so the keyboard order can be checked without pressing keys.
/// </summary>
public static class TabWalk
{
    public static async Task RunAsync(XamlRoot root, string spec)
    {
        await Task.Delay(TimeSpan.FromSeconds(6));
        var options = new FindNextElementOptions { SearchRoot = root.Content };
        var first = FocusManager.FindFirstFocusableElement(root.Content);
        if (first is null) { Log.Info("Tab walk: nothing can take focus"); return; }
        await FocusManager.TryFocusAsync(first, FocusState.Keyboard);
        Log.Info("Tab 0: " + Describe(first));
        var seen = new HashSet<DependencyObject> { first };
        var keys = int.TryParse(spec, out var count) ? new string('T', count) : spec.ToUpperInvariant();
        for (var i = 1; i <= keys.Length; i++)
        {
            var direction = keys[i - 1] switch
            {
                'R' => FocusNavigationDirection.Right, 'L' => FocusNavigationDirection.Left,
                'U' => FocusNavigationDirection.Up, 'D' => FocusNavigationDirection.Down,
                'B' => FocusNavigationDirection.Previous, _ => FocusNavigationDirection.Next,
            };
            var next = FocusManager.FindNextElement(direction, options);
            if (next is null) { Log.Info($"Tab {i} ({keys[i - 1]}): nowhere to go"); continue; }
            var moved = await FocusManager.TryFocusAsync(next, FocusState.Keyboard);
            Log.Info($"Tab {i} ({keys[i - 1]}): {Describe(next)}{(moved.Succeeded ? "" : " (couldn't focus)")}{(seen.Add(next) ? "" : " (again)")}");
        }
    }

    /// <summary>
    /// Test hook (--headings): logs every heading in the screen reader's view of the window, in order,
    /// which is what Narrator's H key steps through in scan mode.
    /// </summary>
    public static async Task ListHeadingsAsync(XamlRoot root)
    {
        await Task.Delay(TimeSpan.FromSeconds(6));
        if (root.Content is null) return;
        var found = 0;
        void Visit(DependencyObject element)
        {
            if (element is UIElement { Visibility: Visibility.Collapsed }) return;
            if (element is UIElement ui &&
                (FrameworkElementAutomationPeer.FromElement(ui) ?? FrameworkElementAutomationPeer.CreatePeerForElement(ui)) is { } peer &&
                peer.GetHeadingLevel() is var level && level != AutomationHeadingLevel.None)
            {
                found++;
                Log.Info($"Heading {level.ToString().Replace("Level", "level ")}: {peer.GetName()}{(peer.IsOffscreen() ? " (scrolled out of view)" : "")}");
            }
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++) Visit(VisualTreeHelper.GetChild(element, i));
        }
        Visit(root.Content);
        Log.Info($"Headings: {found} found");
    }

    private static string Describe(DependencyObject element)
    {
        var name = "";
        var type = element.GetType().Name;
        if (element is UIElement ui)
        {
            var peer = FrameworkElementAutomationPeer.FromElement(ui) ?? FrameworkElementAutomationPeer.CreatePeerForElement(ui);
            name = peer?.GetName() ?? "";
            if (peer is not null) type = peer.GetAutomationControlType().ToString();
            if (ui.ActualSize.X <= 0 || ui.Visibility != Visibility.Visible) type += " HIDDEN";
        }
        else if (element is Hyperlink link)
        {
            name = string.Concat(link.Inlines.OfType<Run>().Select(r => r.Text));
        }
        var path = "";
        if (string.IsNullOrWhiteSpace(name))
        {
            var parts = new List<string>();
            for (var e = element; e is not null && parts.Count < 6; e = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(e))
                parts.Add(e.GetType().Name + (e is FrameworkElement { Name: { Length: > 0 } n } ? "#" + n : ""));
            path = " in " + string.Join(" < ", parts);
        }
        return $"{type}: {(string.IsNullOrWhiteSpace(name) ? "<<NO NAME>>" : name)}{path}";
    }
}
