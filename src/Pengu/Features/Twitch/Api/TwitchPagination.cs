namespace Pengu.Features.Twitch.Api;

/// <summary>
/// Position within a list that has several pages
/// </summary>
public sealed class TwitchPagination
{
    #region Properties

    /// <summary>
    /// Position of the next page, or <see langword="null"/> on the last one
    /// </summary>
    public string? Cursor { get; init; }

    #endregion // Properties
}