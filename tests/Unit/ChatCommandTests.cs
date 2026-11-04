using FlightStudio.Chat;
using FlightStudio.Core.Chat;
using Xunit;

namespace FlightStudio.Tests.Unit;

public class CommandEngineTests : IDisposable
{
    private readonly string _path = Path.Combine(
        Path.GetTempPath(), $"flystudio-chat-{Guid.NewGuid():N}.json");

    private readonly ChatStore _store;
    private readonly CommandEngine _engine;
    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    public CommandEngineTests()
    {
        _store = new ChatStore(_path);
        _store.Settings.Commands.Add(new ChatCommand
        {
            Trigger = "!crash",
            ActionType = CommandActionType.PlaySoundPad,
            SoundPadId = "pad1",
            CooldownSeconds = 10,
        });
        _store.Settings.Commands.Add(new ChatCommand
        {
            Trigger = "!camera1",
            ActionType = CommandActionType.CameraView,
            CameraView = 1,
            CooldownSeconds = 0,
        });
        _engine = new CommandEngine(_store);
    }

    public void Dispose()
    {
        if (File.Exists(_path))
        {
            File.Delete(_path);
        }
    }

    private static ChatMessage Msg(string text) => new("Twitch", "chan", "viewer", text);

    [Fact]
    public void MatchesTriggerCaseInsensitively()
    {
        var match = _engine.Process(Msg("!CRASH"), T0);
        Assert.NotNull(match);
        Assert.Equal("!crash", match.Command.Trigger);
    }

    [Fact]
    public void MatchesTriggerWithTrailingText()
    {
        Assert.NotNull(_engine.Process(Msg("!crash now please"), T0));
    }

    [Fact]
    public void IgnoresUnknownAndPartialTriggers()
    {
        Assert.Null(_engine.Process(Msg("!unknown"), T0));
        Assert.Null(_engine.Process(Msg("!crashing"), T0));
        Assert.Null(_engine.Process(Msg("hello world"), T0));
    }

    [Fact]
    public void EnforcesCooldown()
    {
        Assert.NotNull(_engine.Process(Msg("!crash"), T0));
        Assert.Null(_engine.Process(Msg("!crash"), T0.AddSeconds(5)));
        Assert.NotNull(_engine.Process(Msg("!crash"), T0.AddSeconds(11)));
    }

    [Fact]
    public void MasterKillSwitchBlocksEverything()
    {
        _store.Settings.CommandsEnabled = false;
        Assert.Null(_engine.Process(Msg("!crash"), T0));
        Assert.Null(_engine.Process(Msg("!camera1"), T0));
    }

    [Fact]
    public void CategoryTogglesBlockOnlyTheirKind()
    {
        _store.Settings.SoundCommandsEnabled = false;
        Assert.Null(_engine.Process(Msg("!crash"), T0));
        Assert.NotNull(_engine.Process(Msg("!camera1"), T0));

        _store.Settings.SoundCommandsEnabled = true;
        _store.Settings.CameraCommandsEnabled = false;
        Assert.NotNull(_engine.Process(Msg("!crash"), T0.AddMinutes(5)));
        Assert.Null(_engine.Process(Msg("!camera1"), T0.AddMinutes(5)));
    }

    [Fact]
    public void DisabledCommandDoesNotFire()
    {
        _store.Settings.Commands[0].Enabled = false;
        Assert.Null(_engine.Process(Msg("!crash"), T0));
    }
}

public class TwitchIrcParserTests
{
    [Fact]
    public void ParsesStandardPrivmsg()
    {
        var m = TwitchChatClient.ParsePrivmsg(
            ":somefan!somefan@somefan.tmi.twitch.tv PRIVMSG #pigchannel :!crash now");

        Assert.NotNull(m);
        Assert.Equal("Twitch", m.Platform);
        Assert.Equal("pigchannel", m.Channel);
        Assert.Equal("somefan", m.User);
        Assert.Equal("!crash now", m.Text);
    }

    [Fact]
    public void ParsesPrivmsgWithIrcV3Tags()
    {
        var m = TwitchChatClient.ParsePrivmsg(
            "@badge-info=;color=#FF0000 :fan!fan@fan.tmi.twitch.tv PRIVMSG #chan :hello");

        Assert.NotNull(m);
        Assert.Equal("fan", m.User);
        Assert.Equal("hello", m.Text);
    }

    [Theory]
    [InlineData("PING :tmi.twitch.tv")]
    [InlineData(":tmi.twitch.tv 001 justinfan123 :Welcome, GLHF!")]
    [InlineData(":fan!fan@host JOIN #chan")]
    [InlineData("")]
    public void IgnoresNonChatLines(string line)
    {
        Assert.Null(TwitchChatClient.ParsePrivmsg(line));
    }
}
