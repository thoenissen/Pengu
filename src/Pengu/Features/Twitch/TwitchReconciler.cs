using System.Net;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

using Pengu.Features.Twitch.Api;
using Pengu.Features.Twitch.EventSub;
using Pengu.Infrastructure.Database;

namespace Pengu.Features.Twitch;

/// <summary>
/// Compares session, subscriptions, live state, names and profile images of the channels with Twitch and corrects what events did not tell
/// </summary>
/// <remarks>
/// A failure of one step does not prevent the others. One instance serves one run.
/// </remarks>
public sealed class TwitchReconciler
{
    #region Fields

    /// <summary>
    /// Database
    /// </summary>
    private readonly PenguDbContext _context;

    /// <summary>
    /// Records the streams
    /// </summary>
    private readonly TwitchStreamRecorder _recorder;

    /// <summary>
    /// Knows which ends would be received
    /// </summary>
    private readonly TwitchCoverage _coverage;

    /// <summary>
    /// Provides session and conduit
    /// </summary>
    private readonly TwitchConnection _connection;

    /// <summary>
    /// Reports an unusable session
    /// </summary>
    private readonly TwitchSignals _signals;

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
    private readonly ILogger<TwitchReconciler> _logger;

    /// <summary>
    /// Result of the run
    /// </summary>
    private TwitchReconciliationResult _result;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchReconciler"/> class
    /// </summary>
    /// <param name="context">Database</param>
    /// <param name="recorder">Records the streams</param>
    /// <param name="coverage">Knows which ends would be received</param>
    /// <param name="connection">Provides session and conduit</param>
    /// <param name="signals">Reports an unusable session</param>
    /// <param name="apiClient">Twitch API</param>
    /// <param name="settingsService">Provides the credentials</param>
    /// <param name="options">Times</param>
    /// <param name="timeProvider">Clock</param>
    /// <param name="logger">Logger</param>
    public TwitchReconciler(PenguDbContext context,
                            TwitchStreamRecorder recorder,
                            TwitchCoverage coverage,
                            TwitchConnection connection,
                            TwitchSignals signals,
                            TwitchApiClient apiClient,
                            TwitchSettingsService settingsService,
                            IOptions<TwitchOptions> options,
                            TimeProvider timeProvider,
                            ILogger<TwitchReconciler> logger)
    {
        _context = context;
        _recorder = recorder;
        _coverage = coverage;
        _connection = connection;
        _signals = signals;
        _apiClient = apiClient;
        _settingsService = settingsService;
        _options = options.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// Runs all steps. Without credentials nothing is compared.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Reasons to repeat the run</returns>
    public async Task<TwitchReconciliationResult> RunAsync(CancellationToken cancellationToken)
    {
        await RunStepAsync("Deleting old events", () => DeleteEventsAsync(cancellationToken), cancellationToken);
        await RunStepAsync("Deleting old notifications", () => DeleteNotificationsAsync(cancellationToken), cancellationToken);

        if (await _settingsService.GetCredentialsAsync(cancellationToken) is not { } credentials)
        {
            return _result;
        }

        if (_connection.Session is { HasEnded: false } session)
        {
            // Twitch may still answer with the state during the interruption.
            RequireFollowUpAfter(session.LastAssignedAt);
        }

        try
        {
            var isSessionUsable = true;

            await RunStepAsync("Checking the session", async () => isSessionUsable = await CheckSessionAsync(credentials, cancellationToken), cancellationToken);

            if (isSessionUsable)
            {
                await RunStepAsync("Comparing the subscriptions", () => CompareSubscriptionsAsync(credentials, cancellationToken), cancellationToken);
            }

            await RunStepAsync("Comparing the live state", () => CompareStreamsAsync(credentials, cancellationToken), cancellationToken);

            // Names and profile images are the least urgent, so a slow answer must not delay the other steps.
            await RunStepAsync("Refreshing the names and profile images of the channels", () => RefreshChannelsAsync(credentials, cancellationToken), cancellationToken);
        }
        catch (TwitchCredentialsRejectedException)
        {
            // No step can succeed before other credentials are saved, which requests the next run.
            _logger.LogWarning("The reconciliation with Twitch was not completed, because Twitch rejected the credentials.");
        }

        return _result;
    }

    /// <summary>
    /// Runs a step and notes its failure
    /// </summary>
    /// <param name="description">Description for the log</param>
    /// <param name="step">Step</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns><see langword="true"/> when the step was completed</returns>
    private async Task<bool> RunStepAsync(string description, Func<Task> step, CancellationToken cancellationToken)
    {
        try
        {
            await step();

            return true;
        }
        catch (Exception exception) when (exception is not TwitchCredentialsRejectedException && cancellationToken.IsCancellationRequested == false)
        {
            // Everything else is only repeated with the regular run, because it does not pass on its own.
            if (TwitchFailures.IsTemporary(exception))
            {
                _result |= TwitchReconciliationResult.TemporaryFailure;
            }

            _logger.LogWarning(exception is TwitchApiException ? null : exception, "{Step} failed during the reconciliation with Twitch: {Reason}", description, exception.Message);

            // Changes that could not be saved must not be saved with the next step.
            _context.ChangeTracker.Clear();

            return false;
        }
    }

    /// <summary>
    /// Deletes the events that were processed and are old enough
    /// </summary>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task DeleteEventsAsync(CancellationToken cancellationToken)
    {
        var limit = _timeProvider.GetUtcNow() - _options.EventRetention;

        await _context.TwitchEvents.Where(twitchEvent => twitchEvent.ProcessedAt != null && twitchEvent.ReceivedAt < limit)
                                   .ExecuteDeleteAsync(cancellationToken);
    }

    /// <summary>
    /// Removes the notifications that were deleted long enough ago, together with their records. One whose message still has to be
    /// closed is kept.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task DeleteNotificationsAsync(CancellationToken cancellationToken)
    {
        var limit = _timeProvider.GetUtcNow() - _options.DeletionRetention;

        await _context.TwitchNotifications.IgnoreQueryFilters()
                                          .Where(notification => notification.DeletedAt < limit
                                                                 && _context.TwitchStreams.Any(stream => stream.NotificationId == notification.Id
                                                                                                         && stream.Announcement == TwitchAnnouncementState.Sent
                                                                                                         && stream.IsMessageLive) == false)
                                          .ExecuteDeleteAsync(cancellationToken);
    }

    /// <summary>
    /// Checks whether the running session still receives the events of the conduit, and reports it otherwise
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns><see langword="false"/> when the session has to be replaced</returns>
    private async Task<bool> CheckSessionAsync(TwitchCredentials credentials, CancellationToken cancellationToken)
    {
        // An answer right after the assignment could still show the state before it.
        if (_connection.Session is not { HasEnded: false } session
            || session.ClientId != credentials.ClientId
            || IsRecent(session.LastAssignedAt))
        {
            return true;
        }

        var sessionId = session.SessionId;
        TwitchShard? shard = null;

        try
        {
            shard = await _apiClient.GetShardAsync(credentials, session.ConduitId, cancellationToken);
        }
        catch (TwitchApiException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            // The conduit does not exist anymore.
        }

        if ((shard is { Status: TwitchApiClient.EnabledStatus } && shard.Transport?.SessionId == sessionId)
            || session.HasEnded
            || session.SessionId != sessionId)
        {
            return true;
        }

        _logger.LogWarning("The Twitch session does not receive events anymore and is replaced; status of its shard: {Status}", shard?.Status ?? "missing");

        _coverage.Clear();
        _signals.NotifySessionUnusable(sessionId);

        return false;
    }

    /// <summary>
    /// Settles an interruption, creates the missing subscriptions and deletes the ones without a notification
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task CompareSubscriptionsAsync(TwitchCredentials credentials, CancellationToken cancellationToken)
    {
        if (_connection.Conduit is not { } conduit || conduit.ClientId != credentials.ClientId)
        {
            // The conduit of an interrupted session is not in use anymore.
            await _recorder.SettleInterruptionAsync([], cancellationToken);

            return;
        }

        IReadOnlyList<TwitchSubscription> subscriptions;

        try
        {
            subscriptions = await _apiClient.GetSubscriptionsAsync(credentials, conduit.Id, cancellationToken);
        }
        catch (TwitchApiException exception) when (exception.IsTemporary == false)
        {
            await _recorder.SettleInterruptionAsync([], cancellationToken);

            throw;
        }

        await _recorder.SettleInterruptionAsync(_coverage.InterruptedSession?.ConduitId == conduit.Id ? subscriptions : [], cancellationToken);

        // Subscriptions that are not enabled do not deliver anything. Twitch lists them for some days, so they are ignored.
        var enabled = subscriptions.Where(subscription => subscription.Status == TwitchApiClient.EnabledStatus)
                                   .ToList();
        var twitchUserIds = await _context.TwitchNotifications.Where(notification => notification.IsPaused == false)
                                                              .Select(notification => notification.TwitchUserId)
                                                              .ToListAsync(cancellationToken);
        var missing = twitchUserIds.SelectMany(_ => EventSubTypes.Versions, (twitchUserId, version) => (TwitchUserId: twitchUserId, Type: version.Key, Version: version.Value))
                                   .ToHashSet();

        foreach (var subscription in enabled.ToList())
        {
            // The remaining entries are missing at Twitch.
            if (missing.Remove((subscription.Condition.BroadcasterUserId ?? string.Empty, subscription.Type, subscription.Version)) == false)
            {
                enabled.Remove(subscription);

                await RunStepAsync($"Deleting the subscription {subscription.Type} of the channel {subscription.Condition.BroadcasterUserId}",
                                   () => _apiClient.DeleteSubscriptionAsync(credentials, subscription.Id, cancellationToken),
                                   cancellationToken);
            }
        }

        foreach (var entry in missing)
        {
            await RunStepAsync($"Creating the subscription {entry.Type} of the channel {entry.TwitchUserId}",
                               async () =>
                               {
                                   if (await _apiClient.CreateSubscriptionAsync(credentials, conduit.Id, entry.Type, entry.Version, entry.TwitchUserId, cancellationToken) is { } subscription)
                                   {
                                       enabled.Add(subscription);

                                       // The events between the last listing and the creation were not received.
                                       _result |= TwitchReconciliationResult.FollowUpRequired;
                                   }
                               },
                               cancellationToken);
        }

        if (_connection.Session is { HasEnded: false } session && session.ConduitId == conduit.Id)
        {
            _coverage.Update(session, enabled);
        }
    }

    /// <summary>
    /// Compares the recorded streams of all active notifications with the live state
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task CompareStreamsAsync(TwitchCredentials credentials, CancellationToken cancellationToken)
    {
        var notifications = await _context.TwitchNotifications.AsNoTracking()
                                                              .Where(notification => notification.IsPaused == false)
                                                              .ToListAsync(cancellationToken);

        if (notifications.Count == 0)
        {
            return;
        }

        var requestedAt = _timeProvider.GetUtcNow();
        var answer = await _apiClient.GetStreamsAsync(credentials, [.. notifications.Select(notification => notification.TwitchUserId)], cancellationToken);
        var streams = answer.Where(stream => stream.Type == TwitchStreamRecorder.LiveType)
                            .DistinctBy(stream => stream.UserId)
                            .ToDictionary(stream => stream.UserId);
        var channels = new Dictionary<string, TwitchChannel>();
        var hasChannels = await RunStepAsync("Reading title and game",
                                             async () =>
                                             {
                                                 foreach (var channel in await _apiClient.GetChannelsAsync(credentials, streams.Keys, cancellationToken))
                                                 {
                                                     channels[channel.BroadcasterId] = channel;
                                                 }
                                             },
                                             cancellationToken);
        var changedChannels = await ReadChangedChannelsAsync(cancellationToken);

        foreach (var notification in notifications)
        {
            var stream = streams.GetValueOrDefault(notification.TwitchUserId);
            var channel = channels.GetValueOrDefault(notification.TwitchUserId);

            await RunStepAsync($"Comparing the live state of the channel {notification.TwitchUserId}",
                               async () =>
                               {
                                   var record = await _recorder.GetLastStreamAsync(notification, cancellationToken);

                                   if (stream == null)
                                   {
                                       await CompareOfflineAsync(record, cancellationToken);
                                   }
                                   else if (record?.TwitchStreamId == stream.Id)
                                   {
                                       await CompareRecordedAsync(record, requestedAt, channel, changedChannels.Contains(notification.TwitchUserId), cancellationToken);
                                   }
                                   else if (hasChannels)
                                   {
                                       await CompareUnknownAsync(notification, record, stream, channel, cancellationToken);
                                   }

                                   if (record is { IsLive: true })
                                   {
                                       // An answer could have shown the state before this start.
                                       RequireFollowUpAfter(record.LiveSince);
                                   }
                               },
                               cancellationToken);

            _context.ChangeTracker.Clear();
        }
    }

    /// <summary>
    /// Reads the channels whose title or game changed so recently that an answer of Twitch could still show the old values
    /// </summary>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>User IDs of the channels</returns>
    private async Task<HashSet<string>> ReadChangedChannelsAsync(CancellationToken cancellationToken)
    {
        var limit = _timeProvider.GetUtcNow() - _options.AnswerDelay;
        var contents = await _context.TwitchEvents.Where(twitchEvent => twitchEvent.Type == EventSubTypes.ChannelUpdate && twitchEvent.ReceivedAt > limit)
                                                  .Select(twitchEvent => twitchEvent.Content)
                                                  .ToListAsync(cancellationToken);
        var twitchUserIds = new HashSet<string>();

        foreach (var content in contents)
        {
            try
            {
                twitchUserIds.Add(EventSubMessage.Parse(content).ParseEvent().BroadcasterUserId);
            }
            catch (JsonException)
            {
                // An event that cannot be read changed nothing.
            }
        }

        return twitchUserIds;
    }

    /// <summary>
    /// Records a missed end when a channel is not live
    /// </summary>
    /// <param name="record">Latest record</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task CompareOfflineAsync(TwitchStream? record, CancellationToken cancellationToken)
    {
        // Twitch may not list a new stream yet, and an interruption that is not settled would be lost with the end.
        if (record is { IsLive: true }
            && IsRecent(record.LiveSince) == false
            && _coverage.InterruptedSession == null)
        {
            record.IsLive = false;

            await _context.SaveChangesAsync(cancellationToken);
        }
    }

    /// <summary>
    /// Updates a recorded stream that is live
    /// </summary>
    /// <param name="record">Record</param>
    /// <param name="requestedAt">Time at which Twitch was asked</param>
    /// <param name="channel">Title and game, or <see langword="null"/> when they could not be read</param>
    /// <param name="hasChanged">Value indicating whether title or game changed so recently that the answer could still show the old values</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task CompareRecordedAsync(TwitchStream record, DateTimeOffset requestedAt, TwitchChannel? channel, bool hasChanged, CancellationToken cancellationToken)
    {
        if (record is { IsLive: false, EndedAt: { } endedAt } && IsRecent(endedAt))
        {
            // The answer can be older than the end.
            _result |= TwitchReconciliationResult.FollowUpRequired;

            return;
        }

        record.IsLive = true;
        record.EndedAt = null;

        var evidence = requestedAt - _options.AnswerDelay;

        if (evidence > record.LastSeenLiveAt && _coverage.InterruptedSession == null)
        {
            record.LastSeenLiveAt = evidence;
        }

        if (hasChanged)
        {
            _result |= TwitchReconciliationResult.FollowUpRequired;
        }
        else if (channel != null)
        {
            record.Title = channel.Title;
            record.Game = channel.GameName;
        }

        await _context.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Records the start of a stream that is live and not the latest recorded one
    /// </summary>
    /// <param name="notification">Notification of the channel</param>
    /// <param name="record">Latest record</param>
    /// <param name="stream">Stream that is live</param>
    /// <param name="channel">Title and game</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task CompareUnknownAsync(TwitchNotification notification, TwitchStream? record, TwitchLiveStream stream, TwitchChannel? channel, CancellationToken cancellationToken)
    {
        if (record is { IsLive: true } && _coverage.InterruptedSession != null)
        {
            // The start would end the record before the interruption is settled.
            return;
        }

        // The start can be left to its event, which may still wait for the end of the previous stream.
        RequireFollowUpAfter(stream.StartedAt);

        await _recorder.StartAsync(notification, stream.Id, stream.StartedAt, IsRecent(stream.StartedAt), channel, null, cancellationToken);
    }

    /// <summary>
    /// Stores the names and profile images of the channels that changed at Twitch, including the ones of paused notifications but
    /// not of deleted ones. A channel that Twitch does not return keeps its values.
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task RefreshChannelsAsync(TwitchCredentials credentials, CancellationToken cancellationToken)
    {
        var notifications = await _context.TwitchNotifications.AsNoTracking()
                                                              .ToDictionaryAsync(notification => notification.TwitchUserId, cancellationToken);

        if (notifications.Count == 0)
        {
            return;
        }

        foreach (var user in await _apiClient.GetUsersAsync(credentials, notifications.Keys, cancellationToken))
        {
            if (notifications.TryGetValue(user.Id, out var notification)
                && (notification.Login != user.Login
                    || notification.DisplayName != user.DisplayName
                    || notification.ProfileImageAddress != user.ProfileImageUrl))
            {
                // The web interface can change or delete the notification at the same time, so only these values are written.
                await _context.TwitchNotifications.Where(entry => entry.Id == notification.Id)
                                                  .ExecuteUpdateAsync(setters => setters.SetProperty(entry => entry.Login, user.Login)
                                                                                        .SetProperty(entry => entry.DisplayName, user.DisplayName)
                                                                                        .SetProperty(entry => entry.ProfileImageAddress, user.ProfileImageUrl),
                                                                      cancellationToken);
            }
        }
    }

    /// <summary>
    /// Requires a repetition when an answer of Twitch could still show the state before a time
    /// </summary>
    /// <param name="time">Time</param>
    private void RequireFollowUpAfter(DateTimeOffset time)
    {
        if (IsRecent(time))
        {
            _result |= TwitchReconciliationResult.FollowUpRequired;
        }
    }

    /// <summary>
    /// Checks whether an answer of Twitch could still show the state before a time
    /// </summary>
    /// <param name="time">Time</param>
    /// <returns><see langword="true"/> when the time is less than the answer delay ago</returns>
    private bool IsRecent(DateTimeOffset time)
    {
        return time > _timeProvider.GetUtcNow() - _options.AnswerDelay;
    }

    #endregion // Methods
}