using FlightStudio.Chat;
using Xunit;

namespace FlightStudio.Tests.Unit;

public class YouTubeChatClientTests
{
    [Theory]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ&t=30s", "dQw4w9WgXcQ")]
    [InlineData("https://youtu.be/dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/live/dQw4w9WgXcQ?feature=share", "dQw4w9WgXcQ")]
    [InlineData("dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("  dQw4w9WgXcQ  ", "dQw4w9WgXcQ")]
    public void ExtractsVideoIds(string input, string expected)
    {
        Assert.Equal(expected, YouTubeChatClient.ExtractVideoId(input));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not a url at all")]
    [InlineData("https://www.youtube.com/@somechannel")]
    [InlineData("https://example.com/watch?v=short")]
    public void RejectsInvalidInputs(string input)
    {
        Assert.Null(YouTubeChatClient.ExtractVideoId(input));
    }

    [Fact]
    public void ParsesMessagesPage()
    {
        const string json = """
            {
              "nextPageToken": "TOKEN123",
              "pollingIntervalMillis": 7000,
              "items": [
                {
                  "snippet": { "displayMessage": "!crash" },
                  "authorDetails": { "displayName": "SomeViewer" }
                },
                {
                  "snippet": { "type": "memberMilestoneChatEvent" }
                },
                {
                  "snippet": { "displayMessage": "hello" },
                  "authorDetails": { "displayName": "Other" }
                }
              ]
            }
            """;

        var page = YouTubeChatClient.ParseMessagesPage(json);

        Assert.Equal("TOKEN123", page.NextPageToken);
        Assert.Equal(7000, page.PollingIntervalMillis);
        Assert.Equal(2, page.Messages.Count); // the membership event is skipped
        Assert.Equal("YouTube", page.Messages[0].Platform);
        Assert.Equal("SomeViewer", page.Messages[0].User);
        Assert.Equal("!crash", page.Messages[0].Text);
    }

    [Fact]
    public void ParsesEmptyPageWithDefaults()
    {
        var page = YouTubeChatClient.ParseMessagesPage("{}");
        Assert.Empty(page.Messages);
        Assert.Null(page.NextPageToken);
        Assert.Equal(5000, page.PollingIntervalMillis);
    }

    [Fact]
    public void ParsesErrorReason()
    {
        const string json = """
            { "error": { "errors": [ { "reason": "liveChatEnded" } ] } }
            """;
        Assert.Equal("liveChatEnded", YouTubeChatClient.ParseErrorReason(json));
        Assert.Equal("unknown", YouTubeChatClient.ParseErrorReason("garbage"));
    }
}
