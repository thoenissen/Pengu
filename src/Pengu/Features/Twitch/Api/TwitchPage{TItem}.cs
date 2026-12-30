namespace Pengu.Features.Twitch.Api;

/// <summary>
/// Page of a list
/// </summary>
/// <typeparam name="TItem">Type of the entries</typeparam>
public sealed class TwitchPage<TItem>
{
    #region Properties

    /// <summary>
    /// Entries
    /// </summary>
    public required IReadOnlyList<TItem> Data { get; init; }

    /// <summary>
    /// Position of the next page
    /// </summary>
    public TwitchPagination? Pagination { get; init; }

    #endregion // Properties
}