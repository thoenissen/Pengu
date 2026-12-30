using Pengu.Features.Twitch;

namespace Pengu.Tests.Features.Twitch;

/// <summary>
/// Tests for <see cref="TwitchChannelName"/>
/// </summary>
public class TwitchChannelNameTests
{
    #region Methods

    /// <summary>
    /// A name and the address of a channel lead to the login name
    /// </summary>
    /// <param name="input">Input</param>
    /// <param name="expected">Login name</param>
    [Theory]
    [InlineData("name", "name")]
    [InlineData(" Some_Name1 ", "some_name1")]
    [InlineData("@name", "name")]
    [InlineData("a", "a")]
    [InlineData("abcdefghijklmnopqrstuvwxy", "abcdefghijklmnopqrstuvwxy")]
    [InlineData("https://www.twitch.tv/Name", "name")]
    [InlineData("http://twitch.tv/name", "name")]
    [InlineData("HTTPS://WWW.TWITCH.TV/name", "name")]
    [InlineData("https://m.twitch.tv/name", "name")]
    [InlineData("twitch.tv/name", "name")]
    [InlineData("www.twitch.tv/name/", "name")]
    [InlineData("https://www.twitch.tv/name?referrer=raid", "name")]
    [InlineData("https://www.twitch.tv/name/?a=b/c#d", "name")]
    [InlineData("https://www.twitch.tv/name#chat", "name")]
    public void NameAndAddressAreAccepted(string input, string expected)
    {
        Assert.True(TwitchChannelName.TryParse(input, out var login));
        Assert.Equal(expected, login);
    }

    /// <summary>
    /// Everything else is rejected, especially addresses whose first segment is no channel
    /// </summary>
    /// <param name="input">Input</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("two names")]
    [InlineData("name\nname")]
    [InlineData("näme")]
    [InlineData("name/")]
    [InlineData("name?a=b")]
    [InlineData("@@name")]
    [InlineData("abcdefghijklmnopqrstuvwxyz")]
    [InlineData("twitch.tv")]
    [InlineData("https://www.twitch.tv/")]
    [InlineData("https://www.twitch.tv/@name")]
    [InlineData("https://www.twitch.tv/abcdefghijklmnopqrstuvwxyz")]
    [InlineData("https://www.twitch.tv/videos/123")]
    [InlineData("https://www.twitch.tv/popout/name/chat")]
    [InlineData("https://twitch.tv.example.com/name")]
    [InlineData("https://example.com/twitch.tv/name")]
    [InlineData("https://clips.twitch.tv/name")]
    [InlineData("ftp://twitch.tv/name")]
    public void OtherInputIsRejected(string? input)
    {
        Assert.False(TwitchChannelName.TryParse(input, out var login));
        Assert.Null(login);
    }

    #endregion // Methods
}