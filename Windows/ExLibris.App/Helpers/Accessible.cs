using ExLibris.Core.Api;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;

namespace ExLibris.App.Helpers;

public static class Accessible
{
    public static string Join(params string?[] parts) =>
        string.Join(", ", parts.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()));

    public static string Join2(string? a, string? b) => Join(a, b);
    public static string Join3(string? a, string? b, string? c) => Join(a, b, c);
    public static string Prefix(string action, string? title) => Join(action + " " + title);
    public static string Open(string? title) => Join("Open " + title);
    public static string Play(string? title) => Join("Play " + title);
    public static string Speed(string? rate) => Join("Speed", rate);
    public static string SleepTimer(string? left) => Join("Sleep timer", left);
    public static string Author(string? name, int? books) => Join(name, Cards.BookCount(books));
    public static string Series(string? name, List<LibraryItem> books) => Join(name, Cards.SeriesStatus(books));

    /// <summary>Asks screen readers to say a message that appears without taking focus (a passing confirmation).</summary>
    public static void Announce(UIElement near, string message, string kind)
    {
        var peer = FrameworkElementAutomationPeer.FromElement(near) ?? FrameworkElementAutomationPeer.CreatePeerForElement(near);
        peer?.RaiseNotificationEvent(AutomationNotificationKind.ActionCompleted,
            AutomationNotificationProcessing.ImportantMostRecent, message, kind);
    }
}
