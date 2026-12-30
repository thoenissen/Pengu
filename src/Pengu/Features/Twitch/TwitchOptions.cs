namespace Pengu.Features.Twitch;

/// <summary>
/// Addresses and times of the connection to Twitch. They are not bound to the configuration, so they are no settings of the application.
/// </summary>
public sealed class TwitchOptions
{
    #region Properties

    /// <summary>
    /// Address that issues the app access token
    /// </summary>
    public Uri TokenAddress { get; set; } = new("https://id.twitch.tv/oauth2/token");

    /// <summary>
    /// Base address of the Twitch API
    /// </summary>
    public Uri ApiAddress { get; set; } = new("https://api.twitch.tv/helix/");

    /// <summary>
    /// Address of the WebSocket
    /// </summary>
    public Uri EventSubAddress { get; set; } = new("wss://eventsub.wss.twitch.tv/ws");

    /// <summary>
    /// Base address of the preview images
    /// </summary>
    public Uri PreviewAddress { get; set; } = new("https://static-cdn.jtvnw.net/previews-ttv/");

    /// <summary>
    /// Longest duration of a request to the Twitch API
    /// </summary>
    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Longest time from connecting to the welcome message
    /// </summary>
    public TimeSpan WelcomeTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Time after the welcome message within which the session has to be assigned to the conduit; Twitch closes an unused session afterwards
    /// </summary>
    public TimeSpan AssignmentTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Time that a keepalive may be late, because Twitch sends it exactly at the announced limit
    /// </summary>
    public TimeSpan KeepaliveTolerance { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Longest time to close a connection properly
    /// </summary>
    public TimeSpan CloseTimeout { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Time before the first attempt to connect again; it doubles with every further one
    /// </summary>
    public TimeSpan MinimumReconnectDelay { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Longest time before an attempt to connect again
    /// </summary>
    public TimeSpan MaximumReconnectDelay { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Duration of a session after which the next delay starts at <see cref="MinimumReconnectDelay"/> again
    /// </summary>
    public TimeSpan StableSessionDuration { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Time before an event or the reconciliation is repeated for the first time; it doubles with every further failure
    /// </summary>
    public TimeSpan MinimumRetryDelay { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Longest time before an event or the reconciliation is repeated
    /// </summary>
    public TimeSpan MaximumRetryDelay { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Time after the receipt of a start during which the end of the previous stream may still arrive
    /// </summary>
    public TimeSpan EventOrderTolerance { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Time after the receipt of an event after which it is given up when it keeps failing
    /// </summary>
    public TimeSpan EventLifetime { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Number of failures before an event is given up
    /// </summary>
    public int MinimumEventAttempts { get; set; } = 3;

    /// <summary>
    /// Time after the receipt after which a processed event is deleted
    /// </summary>
    public TimeSpan EventRetention { get; set; } = TimeSpan.FromDays(1);

    /// <summary>
    /// Time after which a deleted notification is removed with its recorded streams; as long as the longest stream that Twitch allows,
    /// so the channel cannot be added again during the same stream afterwards
    /// </summary>
    public TimeSpan DeletionRetention { get; set; } = TimeSpan.FromDays(2);

    /// <summary>
    /// Time between two reconciliations
    /// </summary>
    public TimeSpan ReconciliationInterval { get; set; } = TimeSpan.FromHours(1);

    /// <summary>
    /// Time for which an answer of the Twitch API may still show an earlier state; an assumption, because Twitch does not document a limit
    /// </summary>
    public TimeSpan AnswerDelay { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Time after which the reconciliation is repeated when an outdated answer could have misled it; has to be as long as <see cref="AnswerDelay"/>
    /// </summary>
    public TimeSpan FollowUpDelay { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Time after the end of a stream during which a new one continues its record
    /// </summary>
    public TimeSpan RestartTolerance { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Time after a start during which a stream that no event told about is announced, and after which Twitch has to confirm that a
    /// stream is still live before it is announced
    /// </summary>
    public TimeSpan AnnouncementLimit { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>
    /// Time after which the message of a live stream is refreshed, which updates its preview image
    /// </summary>
    public TimeSpan PreviewInterval { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Longest duration of a request that sends a message to Discord or edits one
    /// </summary>
    public TimeSpan MessageTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Longest duration of the request that checks whether an image exists
    /// </summary>
    public TimeSpan ImageTimeout { get; set; } = TimeSpan.FromSeconds(5);

    #endregion // Properties
}