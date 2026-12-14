using System.Net.Http;
using System.Text.Json;

namespace ExLibris.Core.Api;

public enum ApiErrorKind { NotConfigured, BadUrl, Unauthorized, Http }

/// <summary>A server call that didn't work, with a message fit to show.</summary>
public sealed class ApiException : Exception
{
    public ApiErrorKind Kind { get; }
    /// <summary>The HTTP status for <see cref="ApiErrorKind.Http"/>.</summary>
    public int Status { get; }

    private ApiException(ApiErrorKind kind, int status, string message) : base(message)
    {
        Kind = kind;
        Status = status;
    }

    public static ApiException NotConfigured() => new(ApiErrorKind.NotConfigured, 0, "Not signed in.");
    public static ApiException BadUrl() => new(ApiErrorKind.BadUrl, 0, "That server address doesn't look right.");
    public static ApiException Unauthorized() =>
        new(ApiErrorKind.Unauthorized, 401, "Your session expired. Please sign in again.");

    public static ApiException Http(int status, string? body)
    {
        var text = body?.Trim();
        // Use the server's own words when it sent a short plain message, not a web page.
        var usable = !string.IsNullOrEmpty(text) && text.Length <= 300 && !text.StartsWith('<') && !text.StartsWith('{');
        var message = usable ? text!
            : status == 401 ? "Wrong username or password."
            : $"Server error ({status}).";
        return new ApiException(ApiErrorKind.Http, status, message);
    }

    /// <summary>Plain words for any error from a server call.</summary>
    public static string Describe(Exception error) => error switch
    {
        ApiException api => api.Message,
        TimeoutException => "The server didn't answer in time.",
        HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError } =>
            "Couldn't find a server at that address.",
        HttpRequestException { HttpRequestError: HttpRequestError.SecureConnectionError } =>
            "Couldn't make a secure connection to the server. Its certificate may not be trusted by Windows.",
        HttpRequestException { HttpRequestError: HttpRequestError.ConnectionError } =>
            "Couldn't connect to the server. Check the address and that the server is running.",
        HttpRequestException => "The connection to the server failed.",
        JsonException => "The server's answer wasn't what Ex Libris expected. Is this an Audiobookshelf server?",
        _ => error.Message,
    };
}
