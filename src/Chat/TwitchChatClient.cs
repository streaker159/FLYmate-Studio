using System.Net.Security;
using System.Net.Sockets;
using FlightStudio.Core.Chat;
using FlightStudio.Core.Diagnostics;

namespace FlightStudio.Chat;

/// <summary>
/// Twitch chat connector using the official anonymous IRC interface
/// (irc.chat.twitch.tv, read-only "justinfan" login — no account required).
/// Receives every viewer message in the channel; sending replies will arrive
/// with full account linking (OAuth) later.
/// Auto-reconnects and answers keepalive PINGs (spec §8).
/// </summary>
public sealed class TwitchChatClient : IAsyncDisposable
{
    private const string Host = "irc.chat.twitch.tv";
    private const int Port = 6697;

    public string Channel { get; private set; } = string.Empty;

    public bool IsConnected { get; private set; }

    public event EventHandler<ChatMessage>? MessageReceived;

    public event EventHandler<string>? StatusChanged;

    private CancellationTokenSource? _cts;
    private Task? _loop;

    public Task StartAsync(string channel)
    {
        Channel = channel.Trim().TrimStart('#').ToLowerInvariant();
        if (Channel.Length == 0)
        {
            return Task.CompletedTask;
        }

        _cts = new CancellationTokenSource();
        _loop = Task.Run(() => RunAsync(_cts.Token));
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

    private async Task RunAsync(CancellationToken token)
    {
        var random = new Random();

        while (!token.IsCancellationRequested)
        {
            try
            {
                SetStatus($"Connecting to #{Channel}…");

                using var tcp = new TcpClient();
                await tcp.ConnectAsync(Host, Port, token).ConfigureAwait(false);

                await using var ssl = new SslStream(tcp.GetStream());
                await ssl.AuthenticateAsClientAsync(Host).ConfigureAwait(false);

                using var reader = new StreamReader(ssl);
                await using var writer = new StreamWriter(ssl) { AutoFlush = true, NewLine = "\r\n" };

                // Anonymous read-only login (official Twitch mechanism).
                await writer.WriteLineAsync($"NICK justinfan{random.Next(10000, 99999)}").ConfigureAwait(false);
                await writer.WriteLineAsync($"JOIN #{Channel}").ConfigureAwait(false);

                IsConnected = true;
                SetStatus($"Connected to #{Channel}");
                Log.Info("Twitch", $"Joined #{Channel} (anonymous read-only).");

                while (!token.IsCancellationRequested)
                {
                    var line = await reader.ReadLineAsync(token).ConfigureAwait(false);
                    if (line is null)
                    {
                        break; // server closed connection
                    }

                    if (line.StartsWith("PING", StringComparison.Ordinal))
                    {
                        await writer.WriteLineAsync(line.Replace("PING", "PONG")).ConfigureAwait(false);
                        continue;
                    }

                    var message = ParsePrivmsg(line);
                    if (message is not null)
                    {
                        MessageReceived?.Invoke(this, message);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                Log.Warn("Twitch", $"Chat connection error: {ex.Message}");
            }

            IsConnected = false;

            if (!token.IsCancellationRequested)
            {
                SetStatus("Reconnecting…");
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(5), token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
    }

    private void SetStatus(string status) => StatusChanged?.Invoke(this, status);

    /// <summary>Parses an IRC PRIVMSG line: ":nick!user@host PRIVMSG #channel :text".</summary>
    internal static ChatMessage? ParsePrivmsg(string line)
    {
        // Strip IRCv3 tags if present.
        if (line.StartsWith('@'))
        {
            int space = line.IndexOf(' ');
            if (space < 0)
            {
                return null;
            }

            line = line[(space + 1)..];
        }

        if (!line.StartsWith(':'))
        {
            return null;
        }

        int bang = line.IndexOf('!');
        int privmsg = line.IndexOf(" PRIVMSG #", StringComparison.Ordinal);
        if (bang < 0 || privmsg < 0 || bang > privmsg)
        {
            return null;
        }

        string user = line[1..bang];

        int channelStart = privmsg + " PRIVMSG #".Length;
        int colon = line.IndexOf(" :", channelStart, StringComparison.Ordinal);
        if (colon < 0)
        {
            return null;
        }

        string channel = line[channelStart..colon];
        string text = line[(colon + 2)..];

        return new ChatMessage("Twitch", channel, user, text);
    }
}
