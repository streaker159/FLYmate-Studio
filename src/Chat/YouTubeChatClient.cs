using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using FlightStudio.Core.Chat;
using FlightStudio.Core.Diagnostics;

namespace FlightStudio.Chat;

/// <summary>
/// YouTube live chat connector using the official YouTube Data API v3
/// (liveChatMessages.list with incremental page tokens — no duplicates, spec §8).
/// Requires the creator's own API key (free Google Cloud key; read-only, no OAuth).
/// Respects the API's requested polling interval to conserve quota.
/// </summary>
public sealed class YouTubeChatClient : IAsyncDisposable
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    /// <summary>Minimum poll interval; higher saves quota, lower reacts faster.</summary>
    public TimeSpan MinPollInterval { get; set; } = TimeSpan.FromSeconds(5);

    public bool IsConnected { get; private set; }

    public event EventHandler<ChatMessage>? MessageReceived;

    public event EventHandler<string>? StatusChanged;

    private CancellationTokenSource? _cts;
    private Task? _loop;

    public Task StartAsync(string apiKey, string videoUrlOrId)
    {
        var videoId = ExtractVideoId(videoUrlOrId);
        if (videoId is null)
        {
            SetStatus("Could not read a video id from that URL");
            return Task.CompletedTask;
        }

        _cts = new CancellationTokenSource();
        _loop = Task.Run(() => RunAsync(apiKey.Trim(), videoId, _cts.Token));
        return Task.CompletedTask;
    }

    public async Task StopAsync()
    {
        var cts = _cts;
        if (cts is null)
        {
            return;
        }

        _cts = null;
        cts.Cancel();
        try
        {
            if (_loop is not null)
            {
                await _loop.ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }

        cts.Dispose();
        _loop = null;
        IsConnected = false;
        SetStatus("Disconnected");
    }

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);

    private async Task RunAsync(string apiKey, string videoId, CancellationToken token)
    {
        try
        {
            SetStatus("Looking up live chat…");

            var liveChatId = await GetLiveChatIdAsync(apiKey, videoId, token).ConfigureAwait(false);
            if (liveChatId is null)
            {
                SetStatus("That video is not live (or has chat disabled)");
                return;
            }

            IsConnected = true;
            SetStatus("Connected to YouTube live chat");
            Log.Info("YouTube", $"Connected to live chat of video {videoId}.");

            string? pageToken = null;
            bool first = true;

            while (!token.IsCancellationRequested)
            {
                var url = "https://www.googleapis.com/youtube/v3/liveChat/messages"
                    + $"?liveChatId={Uri.EscapeDataString(liveChatId)}"
                    + "&part=snippet,authorDetails&maxResults=200"
                    + (pageToken is null ? string.Empty : $"&pageToken={Uri.EscapeDataString(pageToken)}")
                    + $"&key={Uri.EscapeDataString(apiKey)}";

                using var response = await Http.GetAsync(url, token).ConfigureAwait(false);
                var json = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);

                if (!response.IsSuccessStatusCode)
                {
                    var reason = ParseErrorReason(json);
                    if (reason is "liveChatEnded" or "liveChatNotFound")
                    {
                        SetStatus("The live stream has ended");
                        return;
                    }

                    Log.Warn("YouTube", $"API error {(int)response.StatusCode}: {reason}");
                    SetStatus($"YouTube API error: {reason}");
                    await Task.Delay(TimeSpan.FromSeconds(30), token).ConfigureAwait(false);
                    continue;
                }

                var page = ParseMessagesPage(json);
                pageToken = page.NextPageToken;

                // The first page contains chat history — skip it so old
                // messages never re-trigger commands.
                if (!first)
                {
                    foreach (var message in page.Messages)
                    {
                        MessageReceived?.Invoke(this, message);
                    }
                }

                first = false;

                var wait = TimeSpan.FromMilliseconds(Math.Max(
                    page.PollingIntervalMillis, MinPollInterval.TotalMilliseconds));
                await Task.Delay(wait, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Log.Warn("YouTube", $"Chat loop failed: {ex.Message}");
            SetStatus($"Connection failed: {ex.Message}");
        }
        finally
        {
            IsConnected = false;
        }
    }

    private static async Task<string?> GetLiveChatIdAsync(string apiKey, string videoId, CancellationToken token)
    {
        var url = "https://www.googleapis.com/youtube/v3/videos"
            + $"?part=liveStreamingDetails&id={Uri.EscapeDataString(videoId)}"
            + $"&key={Uri.EscapeDataString(apiKey)}";

        var json = await Http.GetFromJsonAsync<JsonElement>(url, token).ConfigureAwait(false);

        if (!json.TryGetProperty("items", out var items) || items.GetArrayLength() == 0)
        {
            return null;
        }

        return items[0].TryGetProperty("liveStreamingDetails", out var details)
            && details.TryGetProperty("activeLiveChatId", out var chatId)
                ? chatId.GetString()
                : null;
    }

    internal sealed record MessagesPage(
        List<ChatMessage> Messages,
        string? NextPageToken,
        int PollingIntervalMillis);

    internal static MessagesPage ParseMessagesPage(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var messages = new List<ChatMessage>();

        if (root.TryGetProperty("items", out var items))
        {
            foreach (var item in items.EnumerateArray())
            {
                if (!item.TryGetProperty("snippet", out var snippet)
                    || !snippet.TryGetProperty("displayMessage", out var display))
                {
                    continue; // non-text events (memberships, deletions, …)
                }

                string author = item.TryGetProperty("authorDetails", out var details)
                    && details.TryGetProperty("displayName", out var name)
                        ? name.GetString() ?? "viewer"
                        : "viewer";

                messages.Add(new ChatMessage("YouTube", "live", author, display.GetString() ?? string.Empty));
            }
        }

        string? next = root.TryGetProperty("nextPageToken", out var tokenProp)
            ? tokenProp.GetString()
            : null;

        int interval = root.TryGetProperty("pollingIntervalMillis", out var pollProp)
            ? pollProp.GetInt32()
            : 5000;

        return new MessagesPage(messages, next, interval);
    }

    internal static string? ParseErrorReason(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.GetProperty("error").GetProperty("errors")[0]
                .GetProperty("reason").GetString();
        }
        catch (Exception)
        {
            return "unknown";
        }
    }

    /// <summary>Accepts full YouTube URLs (watch/live/share) or a raw 11-char video id.</summary>
    internal static string? ExtractVideoId(string input)
    {
        input = input.Trim();
        if (input.Length == 0)
        {
            return null;
        }

        // Raw video id.
        if (input.Length == 11 && input.All(c => char.IsLetterOrDigit(c) || c is '-' or '_'))
        {
            return input;
        }

        if (!Uri.TryCreate(input, UriKind.Absolute, out var uri))
        {
            return null;
        }

        // youtu.be/VIDEOID
        if (uri.Host.EndsWith("youtu.be", StringComparison.OrdinalIgnoreCase))
        {
            return Clean(uri.AbsolutePath.Trim('/'));
        }

        // youtube.com/watch?v=VIDEOID
        var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
        if (query["v"] is { Length: > 0 } v)
        {
            return Clean(v);
        }

        // youtube.com/live/VIDEOID
        var segments = uri.AbsolutePath.Trim('/').Split('/');
        if (segments.Length >= 2 && segments[0] is "live" or "shorts" or "embed")
        {
            return Clean(segments[1]);
        }

        return null;

        static string? Clean(string id) =>
            id.Length == 11 ? id : null;
    }

    private void SetStatus(string status) => StatusChanged?.Invoke(this, status);
}
