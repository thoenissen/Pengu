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

    /// <summary>
    /// All placeholders are replaced in one pass, so a value that looks like a placeholder is kept
    /// </summary>
    [Fact]
    public void PlaceholdersAreReplacedOnce()
    {
        Assert.Equal("Name: {game} {url} | Chess {unknown} https://www.twitch.tv/some_name https://www.twitch.tv/some_name",
                     TwitchAnnouncementText.Format("{streamer}: {title} | {game} {unknown} {url} {url}", "Name", "{game} {url}", "Chess", "https://www.twitch.tv/some_name"));
    }

    /// <summary>
    /// A title or game that is empty is replaced by a description
    /// </summary>
    [Fact]
    public void MissingValuesAreDescribed()
    {
        Assert.Equal("Untitled, an unknown game", TwitchAnnouncementText.Format("{title}, {game}", "Name", string.Empty, " ", "url"));
    }

    /// <summary>
    /// Values are shown literally: they neither format the text nor mention somebody nor add a link or a line
    /// </summary>
    /// <param name="value">Value</param>
    /// <param name="expected">Text for Discord</param>
    [Theory]
    [InlineData("@everyone <@&1> <#2>", @"\@everyone \<\@&1\> \<\#2\>")]
    [InlineData("**a** __b__ ~~c~~ `d` ||e||", @"\*\*a\*\* \_\_b\_\_ \~\~c\~\~ \`d\` \|\|e\|\|")]
    [InlineData("[text](https://example.com)", @"\[text\]\(https\://example.com\)")]
    [InlineData("- a\r\n# b\nc", @"\- a \# b c")]
    [InlineData(@"\", @"\\")]
    public void ValuesAreEscaped(string value, string expected)
    {
        Assert.Equal($"{expected}|{expected}|{expected}", TwitchAnnouncementText.Format("{streamer}|{title}|{game}", value, value, value, "url"));
    }

    /// <summary>
    /// The formatting and the line breaks of the text itself are kept
    /// </summary>
    [Fact]
    public void FormattingOfTextIsKept()
    {
        Assert.Equal("**Name**\n[Watch](https://www.twitch.tv/some_name) @here",
                     TwitchAnnouncementText.Format("**{streamer}**\n[Watch]({url}) @here", "Name", "Title", "Game", "https://www.twitch.tv/some_name"));
    }

    /// <summary>
    /// A text that is too long ends with an ellipsis and splits neither an escaped character nor a surrogate pair
    /// </summary>
    /// <param name="value">Title, which is repeated until the text is too long</param>
    /// <param name="prefix">Text before the titles</param>
    /// <param name="ending">Last characters before the ellipsis</param>
    /// <param name="length">Expected length</param>
    [Theory]
    [InlineData("a", "", "aa", 2000)]
    [InlineData("*", "", @"\*", 1999)]
    [InlineData("*", "a", @"\*", 2000)]
    [InlineData(@"\", "", @"\\", 1999)]
    [InlineData("😀", "", "😀", 1999)]
    [InlineData("😀", "a", "😀", 2000)]
    public void LongTextIsCut(string value, string prefix, string ending, int length)
    {
        var title = string.Concat(Enumerable.Repeat(value, 140));
        var result = TwitchAnnouncementText.Format(prefix + string.Concat(Enumerable.Repeat("{title}", 70)), "Name", title, "Game", "url");

        Assert.EndsWith($"{ending}…", result, StringComparison.Ordinal);
        Assert.Equal(length, result.Length);
    }

    /// <summary>
    /// A text with exactly the highest length is not cut
    /// </summary>
    [Fact]
    public void LongestTextIsKept()
    {
        var text = new string('a', TwitchAnnouncementText.MaximumFormattedLength);

        Assert.Equal(text, TwitchAnnouncementText.Format(text, "Name", "Title", "Game", "url"));
    }

    #endregion // Methods
}