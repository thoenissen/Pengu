using System.Text.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

using Pengu.Features.Twitch.Api;
using Pengu.Features.Twitch.EventSub;
using Pengu.Infrastructure.Database;

namespace Pengu.Features.Twitch;

/// <summary>
/// Records start, changes and end of the streams. The same rules apply to events and to the results of the reconciliation.
/// </summary>
public sealed class TwitchStreamRecorder
{
    #region Constants

    /// <summary>
    /// Type of the streams that count. The Twitch API lists no other type as live, so the reconciliation could not follow them.
    /// </summary>
    public const string LiveType = "live";

    #endregion // Constants

    #region Fields

    /// <summary>
    /// Database
    /// </summary>
    private readonly PenguDbContext _context;

    /// <summary>
    /// Knows which ends would be received
    /// </summary>
    private readonly TwitchCoverage _coverage;

    /// <summary>
    /// Provides the conduit in use
    /// </summary>
    private readonly TwitchConnection _connection;

    /// <summary>
    /// Twitch API
    /// </summary>
    private readonly TwitchApiClient _apiClient;

    /// <summary>
    /// Provides the credentials
    /// </summary>
    private readonly TwitchSettingsService _settingsService;

    /// <summary>
    /// Times
    /// </summary>
    private readonly TwitchOptions _options;

    /// <summary>
    /// Clock
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger
    /// </summary>
    private readonly ILogger<TwitchStreamRecorder> _logger;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchStreamRecorder"/> class
    /// </summary>
    /// <param name="context">Database</param>
    /// <param name="coverage">Knows which ends would be received</param>
    /// <param name="connection">Provides the conduit in use</param>
    /// <param name="apiClient">Twitch API</param>
    /// <param name="settingsService">Provides the credentials</param>
    /// <param name="options">Times</param>
    /// <param name="timeProvider">Clock</param>
    /// <param name="logger">Logger</param>
    public TwitchStreamRecorder(PenguDbContext context,
                                TwitchCoverage coverage,
                                TwitchConnection connection,
                                TwitchApiClient apiClient,
                                TwitchSettingsService settingsService,
                                IOptions<TwitchOptions> options,
                                TimeProvider timeProvider,
                                ILogger<TwitchStreamRecorder> logger)
    {
        _context = context;
        _coverage = coverage;
        _connection = connection;
        _apiClient = apiClient;
        _settingsService = settingsService;
        _options = options.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// Reads the latest record of a channel
    /// </summary>
    /// <param name="notification">Notification of the channel</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Record, or <see langword="null"/> when there is none</returns>
    public Task<TwitchStream?> GetLastStreamAsync(TwitchNotification notification, CancellationToken cancellationToken)
    {
        return _context.TwitchStreams.Where(stream => stream.NotificationId == notification.Id)
                                     .OrderByDescending(stream => stream.LiveSince)
                                     .ThenByDescending(stream => stream.Id)
                                     .FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>
    /// Records a start and saves it together with the processed event. A new record is announced afterwards; the origin of the
    /// start decides until when.
    /// </summary>
    /// <param name="notification">Notification of the channel</param>
    /// <param name="twitchStreamId">ID of the stream</param>
    /// <param name="startedAt">Start</param>
    /// <param name="mayWait">Value indicating whether the end of the previous stream may still arrive</param>
    /// <param name="channel">Title and game, or <see langword="null"/> to read them when they are needed</param>
    /// <param name="startEvent">Event that is marked as processed, or <see langword="null"/> for a start found by the reconciliation</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns><see langword="false"/> when nothing was changed, because the end of the previous stream should arrive first</returns>
    public async Task<bool> StartAsync(TwitchNotification notification,
                                       string twitchStreamId,
                                       DateTimeOffset startedAt,
                                       bool mayWait,
                                       TwitchChannel? channel,
                                       TwitchEvent? startEvent,
                                       CancellationToken cancellationToken)
    {
        var last = await GetLastStreamAsync(notification, cancellationToken);
        var isOutdated = startedAt < last?.LiveSince
                         || await _context.TwitchStreams.AnyAsync(stream => stream.NotificationId == notification.Id && stream.TwitchStreamId == twitchStreamId, cancellationToken);

        if (isOutdated)
        {
            if (startEvent != null)
            {
                await FinishRecordedStartAsync(last, twitchStreamId, startEvent, cancellationToken);
            }

            return true;
        }

        var storedEnd = last is { EndedAt: null }
                            ? await FindStoredEndAsync(last.TwitchStreamId, cancellationToken)
                            : null;

        if (storedEnd == null && last is { IsLive: true })
        {
            await SettleInterruptionAsync(cancellationToken);

            if (mayWait && _coverage.IsCovered(notification.TwitchUserId, last.LastSeenLiveAt))
            {
                return false;
            }
        }

        channel ??= await ReadChannelAsync(notification.TwitchUserId, cancellationToken);

        // A stream that an event told about is announced as long as it is live.
        DateTimeOffset? announcementDeadline = startEvent != null || await HasGivenUpStartAsync(notification.Id, twitchStreamId, cancellationToken)
                                                   ? null
                                                   : startedAt + _options.AnnouncementLimit;

        await using (var transaction = await _context.Database.BeginTransactionAsync(cancellationToken))
        {
            if (last is { EndedAt: null })
            {
                await EndPreviousAsync(last, storedEnd, cancellationToken);
            }

            ContinueOrAddRecord(notification, last, twitchStreamId, startedAt, channel, announcementDeadline);

            startEvent?.ProcessedAt = _timeProvider.GetUtcNow();

            await _context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        return true;
    }

    /// <summary>
    /// Changes title and game of the live stream without saving. Without a live stream it has no effect.
    /// </summary>
    /// <param name="notification">Notification of the channel</param>
    /// <param name="title">Title</param>
    /// <param name="game">Name of the game</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    public async Task ChangeAsync(TwitchNotification notification, string title, string game, CancellationToken cancellationToken)
    {
        var stream = await _context.TwitchStreams.SingleOrDefaultAsync(stream => stream.NotificationId == notification.Id && stream.IsLive, cancellationToken);

        if (stream != null)
        {
            stream.Title = title;
            stream.Game = game;
        }
    }

    /// <summary>
    /// Records an end without saving. It has no effect when the end is known already or when the record was continued by another stream.
    /// </summary>
    /// <param name="notification">Notification of the channel</param>
    /// <param name="twitchStreamId">ID of the stream</param>
    /// <param name="endedAt">End</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    public async Task EndAsync(TwitchNotification notification, string twitchStreamId, DateTimeOffset endedAt, CancellationToken cancellationToken)
    {
        var stream = await _context.TwitchStreams.FirstOrDefaultAsync(stream => stream.NotificationId == notification.Id && stream.TwitchStreamId == twitchStreamId,
                                                                      cancellationToken);

        if (stream is { EndedAt: null })
        {
            stream.IsLive = false;
            stream.EndedAt = endedAt;
        }
    }

    /// <summary>
    /// Settles an interruption of the event reception after asking Twitch for the subscriptions
    /// </summary>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    public async Task SettleInterruptionAsync(CancellationToken cancellationToken)
    {
        if (_coverage.InterruptedSession is not { } session)
        {
            return;
        }

        var credentials = await ReadCredentialsAsync(cancellationToken);
        IReadOnlyList<TwitchSubscription> subscriptions = [];

        // The subscriptions of another conduit do not tell anything about the interrupted session.
        if (_connection.Conduit?.Id == session.ConduitId && credentials.ClientId == session.ClientId)
        {
            try
            {
                subscriptions = await _apiClient.GetSubscriptionsAsync(credentials, session.ConduitId, cancellationToken);
            }
            catch (TwitchApiException exception) when (exception.IsTemporary == false)
            {
                _logger.LogWarning("The Twitch subscriptions could not be listed: {Reason}", exception.Message);
            }
        }

        await SettleInterruptionAsync(subscriptions, cancellationToken);
    }

    /// <summary>
    /// Settles an interruption of the event reception: a stream whose end would have been received was live until the last message
    /// </summary>
    /// <param name="subscriptions">Current subscriptions of the conduit of the interrupted session; empty when it does not exist anymore</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    public async Task SettleInterruptionAsync(IReadOnlyList<TwitchSubscription> subscriptions, CancellationToken cancellationToken)
    {
        if (_coverage.InterruptedSession is not { } session)
        {
            return;
        }

        var enabledIds = subscriptions.Where(subscription => subscription.Status == TwitchApiClient.EnabledStatus)
                                      .Select(subscription => subscription.Id)
                                      .ToHashSet();
        var lastMessageAt = session.LastMessageAt;
        var receivedStarts = await ReadReceivedStartsAsync(lastMessageAt, cancellationToken);
        var streams = await _context.TwitchStreams.Where(stream => stream.IsLive)
                                                  .Join(_context.TwitchNotifications,
                                                        stream => stream.NotificationId,
                                                        notification => notification.Id,
                                                        (stream, notification) => new
                                                                                  {
                                                                                      Stream = stream,
                                                                                      notification.TwitchUserId
                                                                                  })
                                                  .ToListAsync(cancellationToken);

        foreach (var entry in streams)
        {
            var stream = entry.Stream;

            // When the session delivered the start of the next stream, the end was lost before its last message.
            var isReplaced = receivedStarts.Any(start => start.BroadcasterUserId == entry.TwitchUserId
                                                         && start.Id != stream.TwitchStreamId
                                                         && start.StartedAt >= stream.LiveSince);

            if (isReplaced == false
                && lastMessageAt > stream.LastSeenLiveAt
                && _coverage.FindSubscription(entry.TwitchUserId, stream.LastSeenLiveAt) is { } subscriptionId
                && enabledIds.Contains(subscriptionId))
            {
                stream.LastSeenLiveAt = lastMessageAt;
            }
        }

        await _context.SaveChangesAsync(cancellationToken);

        _coverage.Clear();
    }

    /// <summary>
    /// Reads a stored event
    /// </summary>
    /// <param name="twitchEvent">Stored event</param>
    /// <returns>Event, or <see langword="null"/> when it cannot be read; its processing reports that</returns>
    private static EventSubEvent? TryParseEvent(TwitchEvent twitchEvent)
    {
        try
        {
            return EventSubMessage.Parse(twitchEvent.Content).ParseEvent();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Records a start in the latest record when the stream restarted shortly after its end, otherwise in a new one, without saving
    /// </summary>
    /// <param name="notification">Notification of the channel</param>
    /// <param name="last">Latest record</param>
    /// <param name="twitchStreamId">ID of the stream</param>
    /// <param name="startedAt">Start</param>
    /// <param name="channel">Title and game</param>
    /// <param name="announcementDeadline">Time until which the stream can be announced, or <see langword="null"/> for no limit</param>
    private void ContinueOrAddRecord(TwitchNotification notification, TwitchStream? last, string twitchStreamId, DateTimeOffset startedAt, TwitchChannel channel, DateTimeOffset? announcementDeadline)
    {
        if (last != null && startedAt - (last.EndedAt ?? last.LastSeenLiveAt) <= _options.RestartTolerance)
        {
            last.TwitchStreamId = twitchStreamId;
            last.LiveSince = startedAt;
            last.LastSeenLiveAt = startedAt;
            last.IsLive = true;
            last.EndedAt = null;
            last.Title = channel.Title;
            last.Game = channel.GameName;
            last.AnnouncementDeadline = announcementDeadline;
        }
        else
        {
            _context.TwitchStreams.Add(new TwitchStream
                                       {
                                           NotificationId = notification.Id,
                                           TwitchStreamId = twitchStreamId,
                                           StartedAt = startedAt,
                                           LiveSince = startedAt,
                                           LastSeenLiveAt = startedAt,
                                           IsLive = true,
                                           Title = channel.Title,
                                           Game = channel.GameName,
                                           Announcement = TwitchAnnouncementState.Pending,
                                           AnnouncementDeadline = announcementDeadline
                                       });
        }
    }

    /// <summary>
    /// Marks the event of a start as processed that is outdated or that the reconciliation recorded already
    /// </summary>
    /// <param name="last">Latest record</param>
    /// <param name="twitchStreamId">ID of the stream</param>
    /// <param name="startEvent">Event</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task FinishRecordedStartAsync(TwitchStream? last, string twitchStreamId, TwitchEvent startEvent, CancellationToken cancellationToken)
    {
        // The reconciliation was faster, but the start came from an event after all.
        if (last?.TwitchStreamId == twitchStreamId)
        {
            last.AnnouncementDeadline = null;
        }

        startEvent.ProcessedAt = _timeProvider.GetUtcNow();

        await _context.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Ends the record before a new start is recorded
    /// </summary>
    /// <param name="stream">Record without an end</param>
    /// <param name="storedEnd">Received end that was not processed yet, or <see langword="null"/> when it was missed</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task EndPreviousAsync(TwitchStream stream, TwitchEvent? storedEnd, CancellationToken cancellationToken)
    {
        stream.IsLive = false;

        if (storedEnd != null)
        {
            stream.EndedAt = EventSubMessage.Parse(storedEnd.Content).Metadata.MessageTimestamp;
            storedEnd.ProcessedAt = _timeProvider.GetUtcNow();
        }

        // The new record is added separately, because a channel never has two live streams.
        await _context.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Finds the received end of a stream that was not processed yet
    /// </summary>
    /// <param name="twitchStreamId">ID of the stream</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Event, or <see langword="null"/> when there is none</returns>
    private async Task<TwitchEvent?> FindStoredEndAsync(string twitchStreamId, CancellationToken cancellationToken)
    {
        var events = await _context.TwitchEvents.Where(twitchEvent => twitchEvent.ProcessedAt == null && twitchEvent.Type == EventSubTypes.StreamOffline)
                                                .OrderBy(twitchEvent => twitchEvent.ReceivedAt)
                                                .ToListAsync(cancellationToken);

        return events.FirstOrDefault(twitchEvent => TryParseEvent(twitchEvent)?.Id == twitchStreamId);
    }

    /// <summary>
    /// Checks whether the event of a start was received for a notification, but given up. The reconciliation then only does what
    /// the event could not. An event that was processed does not count, because it had no effect while the notification was paused
    /// or deleted. An event that was given up before the notification was deleted does not count either, because adding the channel
    /// again clears its ID.
    /// </summary>
    /// <param name="notificationId">ID of the notification</param>
    /// <param name="twitchStreamId">ID of the stream</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns><see langword="true"/> when there is such an event</returns>
    private async Task<bool> HasGivenUpStartAsync(int notificationId, string twitchStreamId, CancellationToken cancellationToken)
    {
        var events = await _context.TwitchEvents.AsNoTracking()
                                                .Where(twitchEvent => twitchEvent.GivenUpNotificationId == notificationId && twitchEvent.Type == EventSubTypes.StreamOnline)
                                                .ToListAsync(cancellationToken);

        return events.Any(twitchEvent => TryParseEvent(twitchEvent)?.Id == twitchStreamId);
    }

    /// <summary>
    /// Reads the starts that were received until a time and are not processed yet
    /// </summary>
    /// <param name="time">Time</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Events</returns>
    private async Task<List<EventSubEvent>> ReadReceivedStartsAsync(DateTimeOffset time, CancellationToken cancellationToken)
    {
        var events = await _context.TwitchEvents.AsNoTracking()
                                                .Where(twitchEvent => twitchEvent.ProcessedAt == null
                                                                      && twitchEvent.Type == EventSubTypes.StreamOnline
                                                                      && twitchEvent.ReceivedAt <= time)
                                                .ToListAsync(cancellationToken);

        return [.. events.Select(TryParseEvent).OfType<EventSubEvent>()];
    }

    /// <summary>
    /// Reads title and game of a channel
    /// </summary>
    /// <param name="twitchUserId">User ID of the channel</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Title and game</returns>
    private async Task<TwitchChannel> ReadChannelAsync(string twitchUserId, CancellationToken cancellationToken)
    {
        var channels = await _apiClient.GetChannelsAsync(await ReadCredentialsAsync(cancellationToken), [twitchUserId], cancellationToken);

        return channels.FirstOrDefault(channel => channel.BroadcasterId == twitchUserId)
                   ?? throw new InvalidOperationException($"Twitch does not know the channel {twitchUserId}.");
    }

    /// <summary>
    /// Reads the credentials
    /// </summary>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Credentials</returns>
    private async Task<TwitchCredentials> ReadCredentialsAsync(CancellationToken cancellationToken)
    {
        return await _settingsService.GetCredentialsAsync(cancellationToken)
                   ?? throw new InvalidOperationException("The Twitch credentials are not complete.");
    }

    #endregion // Methods
}