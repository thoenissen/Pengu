using Pengu.Features.Twitch.Api;
using Pengu.Features.Twitch.EventSub;

namespace Pengu.Features.Twitch;

/// <summary>
/// Knows since when the end of a channel's stream would certainly be received
/// </summary>
/// <remarks>
/// A connection alone proves nothing: the session can be unassigned or the subscription missing. Every doubt leads to a later
/// time, so that a stream is rather recorded twice than mistaken for the previous one. Only the loop of
/// <see cref="TwitchEventService"/> uses this class.
/// </remarks>
public sealed class TwitchCoverage
{
    #region Fields

    /// <summary>
    /// IDs of the <c>stream.offline</c> subscriptions and the time since which they deliver, by the user ID of the channel
    /// </summary>
    private readonly Dictionary<string, KeyValuePair<string, DateTimeOffset>> _channels = [];

    /// <summary>
    /// Time of the last event without an effect, by the user ID of the channel
    /// </summary>
    private readonly Dictionary<string, DateTimeOffset> _resets = [];

    /// <summary>
    /// Time of the last event without an effect whose channel is not known
    /// </summary>
    private DateTimeOffset _lastFullReset = DateTimeOffset.MinValue;

    /// <summary>
    /// Session of the coverage
    /// </summary>
    private EventSubSession? _session;

    #endregion // Fields

    #region Properties

    /// <summary>
    /// Session whose end was not settled yet, or <see langword="null"/> when there was no interruption
    /// </summary>
    public EventSubSession? InterruptedSession => _session is { HasEnded: true } ? _session : null;

    #endregion // Properties

    #region Methods

    /// <summary>
    /// Takes over the state of the subscriptions
    /// </summary>
    /// <param name="session">Running session</param>
    /// <param name="subscriptions">Subscriptions of its conduit</param>
    public void Update(EventSubSession session, IEnumerable<TwitchSubscription> subscriptions)
    {
        Clear();

        _session = session;

        foreach (var subscription in subscriptions)
        {
            if (subscription is { Status: TwitchApiClient.EnabledStatus, Type: EventSubTypes.StreamOffline, Condition.BroadcasterUserId: { } twitchUserId })
            {
                var since = new[]
                            {
                                session.AssignedAt,
                                subscription.CreatedAt,
                                _lastFullReset,
                                _resets.GetValueOrDefault(twitchUserId)
                            }.Max();

                // The database stores microseconds, and the times are compared with stored ones.
                _channels[twitchUserId] = new KeyValuePair<string, DateTimeOffset>(subscription.Id, since.AddTicks(-(since.Ticks % TimeSpan.TicksPerMicrosecond)));
            }
        }
    }

    /// <summary>
    /// Notes that an event of a channel had no effect, so that an end could have been missed
    /// </summary>
    /// <param name="twitchUserId">User ID of the channel, or <see langword="null"/> when it is not known</param>
    /// <param name="time">Current time</param>
    public void Reset(string? twitchUserId, DateTimeOffset time)
    {
        if (twitchUserId == null)
        {
            _lastFullReset = time;
            _channels.Clear();
        }
        else
        {
            _resets[twitchUserId] = time;
            _channels.Remove(twitchUserId);
        }
    }

    /// <summary>
    /// Forgets the session and its subscriptions
    /// </summary>
    public void Clear()
    {
        _session = null;
        _channels.Clear();
    }

    /// <summary>
    /// Checks whether the end of a stream would be received by the running session
    /// </summary>
    /// <param name="twitchUserId">User ID of the channel</param>
    /// <param name="lastSeenLiveAt">Latest time at which the stream was certainly live</param>
    /// <returns><see langword="true"/> when the stream is covered</returns>
    public bool IsCovered(string twitchUserId, DateTimeOffset lastSeenLiveAt)
    {
        return _session is { HasEnded: false } && FindSubscription(twitchUserId, lastSeenLiveAt) != null;
    }

    /// <summary>
    /// Finds the subscription that would have delivered the end of a stream, also after the session has ended
    /// </summary>
    /// <param name="twitchUserId">User ID of the channel</param>
    /// <param name="lastSeenLiveAt">Latest time at which the stream was certainly live</param>
    /// <returns>ID of the subscription, or <see langword="null"/> when the stream is not covered</returns>
    public string? FindSubscription(string twitchUserId, DateTimeOffset lastSeenLiveAt)
    {
        return _channels.TryGetValue(twitchUserId, out var channel) && lastSeenLiveAt >= channel.Value
                   ? channel.Key
                   : null;
    }

    #endregion // Methods
}