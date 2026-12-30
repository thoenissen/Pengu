namespace Pengu.Features.Twitch.EventSub;

/// <summary>
/// Types of the events that the application subscribes to
/// </summary>
public static class EventSubTypes
{
    #region Constants

    /// <summary>
    /// A stream started
    /// </summary>
    public const string StreamOnline = "stream.online";

    /// <summary>
    /// A stream ended
    /// </summary>
    public const string StreamOffline = "stream.offline";

    /// <summary>
    /// Title or game changed
    /// </summary>
    public const string ChannelUpdate = "channel.update";

    #endregion // Constants

    #region Properties

    /// <summary>
    /// Version of every type
    /// </summary>
    public static IReadOnlyDictionary<string, string> Versions { get; } = new Dictionary<string, string>
                                                                          {
                                                                              [StreamOnline] = "1",
                                                                              [StreamOffline] = "1",
                                                                              [ChannelUpdate] = "2"
                                                                          };

    #endregion // Properties
}