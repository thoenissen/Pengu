using Pengu.Features.Twitch;

namespace Pengu.Tests.Features.Twitch;

/// <summary>
/// Tests for <see cref="TwitchAnnouncementText"/>
/// </summary>
public class TwitchAnnouncementTextTests
{
    #region Methods

    /// <summary>
    /// The default text is the one of the concept and can be stored
    /// </summary>
    [Fact]
    public void DefaultTextIsValid()
    {
        Assert.Equal("{streamer} is now live on Twitch!", TwitchAnnouncementText.Default);
        Assert.Empty(TwitchAnnouncementText.FindUnknownPlaceholders(TwitchAnnouncementText.Default));
    }

    /// <summary>
    /// The four placeholders are known, and a single brace is plain text
    /// </summary>
    /// <param name="text">Text</param>
    [Theory]
    [InlineData("{streamer} plays {game}: {title}, {url} {url}")]
    [InlineData("} and { or {title} }")]
    [InlineData("{{title}}")]
    [InlineData("")]
    public void KnownPlaceholdersAreAccepted(string text)
    {
        Assert.Empty(TwitchAnnouncementText.FindUnknownPlaceholders(text));
    }

    /// <summary>
    /// Everything else in braces is unknown
    /// </summary>
    /// <param name="text">Text</param>
    /// <param name="expected">Unknown placeholders</param>
    [Theory]
    [InlineData("{foo}", "{foo}")]
    [InlineData("{Title}", "{Title}")]
    [InlineData("{ title }", "{ title }")]
    [InlineData("{}", "{}")]
    [InlineData("{title} {foo} {bar} {foo}", "{foo}", "{bar}")]
    public void UnknownPlaceholdersAreFound(string text, params string[] expected)
    {
        Assert.Equal(expected, TwitchAnnouncementText.FindUnknownPlaceholders(text));
    }

    #endregion // Methods
}