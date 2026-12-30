using System.Text.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

using Pengu.Features.Twitch.EventSub;
using Pengu.Infrastructure.Database;

namespace Pengu.Features.Twitch;

/// <summary>
/// Processes the stored events, runs the reconciliation, announces the streams and updates their messages
/// </summary>
/// <remarks>
/// All of it runs in one loop, so a stream is never changed at the same time. Announcing follows the reconciliation, because
/// the reconciliation closes the records of streams that ended during a downtime. Updating is the last step, so a start is
/// announced before other messages are maintained.
/// </remarks>
public sealed class TwitchEventService : BackgroundService
{
    #region Fields

    /// <summary>
    /// Creates the service scope of an attempt
    /// </summary>
    private readonly IServiceScopeFactory _scopeFactory;

    /// <summary>
    /// Wakes the loop
    /// </summary>
    private readonly TwitchSignals _signals;

    /// <summary>
    /// Knows which ends would be received
    /// </summary>
    private readonly TwitchCoverage _coverage;

    /// <summary>
    /// Times
    /// </summary>
    private readonly TwitchOptions _options;

    /// <summary>
    /// Clock for the times that are stored
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger
    /// </summary>
    private readonly ILogger<TwitchEventService> _logger;

    /// <summary>
    /// Times at which repeated reconciliations are due in milliseconds since the start of the system. An entry remains until a
    /// run has started at or after it, because only this run no longer depends on the outdated answers.
    /// </summary>
    private readonly SortedSet<long> _followUps = [];

    /// <summary>
    /// ID of the event that failed last
    /// </summary>
    private string? _failedMessageId;

    /// <summary>
    /// Failures of the event that failed last, without the ones of the database
    /// </summary>
    private int _attempts;

    /// <summary>
    /// Failures in a row since an event was processed
    /// </summary>
    private int _eventFailures;

    /// <summary>
    /// Failures in a row since a reconciliation was completed
    /// </summary>
    private int _reconciliationFailures;

    /// <summary>
    /// Passes in a row after which an announcement has to be repeated
    /// </summary>
    private int _announcementFailures;

    /// <summary>
    /// Passes in a row after which an edit of a message has to be repeated
    /// </summary>
    private int _updateFailures;

    /// <summary>
    /// Value indicating whether the reconciliation has to be repeated after it was completed
    /// </summary>
    private bool _isFollowUpRequired;

    /// <summary>
    /// Next attempt of a failed event in milliseconds since the start of the system, or <see langword="null"/> when none has failed
    /// </summary>
    private long? _nextEventAttempt;

    /// <summary>
    /// Next regular reconciliation or next attempt of a failed one in milliseconds since the start of the system
    /// </summary>
    private long _nextReconciliation;

    /// <summary>
    /// Time at which an announcement has to be repeated in milliseconds since the start of the system, or <see langword="null"/>
    /// when none waits. It only wakes the loop; every pass announces what is due.
    /// </summary>
    private long? _nextAnnouncementAttempt;

    /// <summary>
    /// Time at which a message has to be refreshed or an edit has to be repeated in milliseconds since the start of the system, or
    /// <see langword="null"/> when there is neither. It only wakes the loop; every pass updates what is due.
    /// </summary>
    private long? _nextUpdate;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchEventService"/> class
    /// </summary>
    /// <param name="scopeFactory">Creates the service scope of an attempt</param>
    /// <param name="signals">Wakes the loop</param>
    /// <param name="coverage">Knows which ends would be received</param>
    /// <param name="options">Times</param>
    /// <param name="timeProvider">Clock for the times that are stored</param>
    /// <param name="logger">Logger</param>
    public TwitchEventService(IServiceScopeFactory scopeFactory,
                              TwitchSignals signals,
                              TwitchCoverage coverage,
                              IOptions<TwitchOptions> options,
                              TimeProvider timeProvider,
                              ILogger<TwitchEventService> logger)
    {
        _scopeFactory = scopeFactory;
        _signals = signals;
        _coverage = coverage;
        _options = options.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// Calculates the time after a delay
    /// </summary>
    /// <param name="delay">Delay</param>
    /// <returns>Milliseconds since the start of the system</returns>
    private static long GetTimeAfter(TimeSpan delay)
    {
        return Environment.TickCount64 + (long)delay.TotalMilliseconds;
    }

    /// <summary>
    /// Returns a value that the event has to contain
    /// </summary>
    /// <param name="value">Value</param>
    /// <returns>Value</returns>
    private static string GetValue(string? value)
    {
        return value ?? throw new JsonException("The event is not complete.");
    }

    /// <summary>
    /// Processes the stored events in the order of their receipt until none is left or one cannot be processed
    /// </summary>
    /// <param name="stoppingToken">Cancelled when the application stops</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task ProcessEventsAsync(CancellationToken stoppingToken)
    {
        if (_nextEventAttempt > Environment.TickCount64)
        {
            return;
        }

        TwitchEvent? twitchEvent = null;

        try
        {
            while (true)
            {
                await using (var scope = _scopeFactory.CreateAsyncScope())
                {
                    twitchEvent = null;
                    twitchEvent = await scope.ServiceProvider.GetRequiredService<PenguDbContext>()
                                                             .TwitchEvents
                                                             .Where(storedEvent => storedEvent.ProcessedAt == null)
                                                             .OrderBy(storedEvent => storedEvent.ReceivedAt)
                                                             .FirstOrDefaultAsync(stoppingToken);

                    if (twitchEvent != null && await ProcessAsync(scope.ServiceProvider, twitchEvent, stoppingToken) == false)
                    {
                        _nextEventAttempt = GetTimeAfter(_options.MinimumRetryDelay);

                        return;
                    }

                    _eventFailures = 0;
                    _nextEventAttempt = null;

                    if (twitchEvent == null)
                    {
                        return;
                    }
                }
            }
        }
        catch (Exception exception) when (stoppingToken.IsCancellationRequested == false)
        {
            await HandleFailureAsync(twitchEvent, exception, stoppingToken);
        }
    }

    /// <summary>
    /// Applies an event and marks it as processed in one transaction
    /// </summary>
    /// <param name="services">Services of the attempt</param>
    /// <param name="twitchEvent">Stored event, tracked by the database context of the services</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns><see langword="false"/> when the event has to wait for the end of the previous stream</returns>
    private async Task<bool> ProcessAsync(IServiceProvider services, TwitchEvent twitchEvent, CancellationToken cancellationToken)
    {
        var context = services.GetRequiredService<PenguDbContext>();
        var recorder = services.GetRequiredService<TwitchStreamRecorder>();
        var message = EventSubMessage.Parse(twitchEvent.Content);
        var content = message.ParseEvent();
        var notification = await context.TwitchNotifications.AsNoTracking()
                                                            .SingleOrDefaultAsync(storedNotification => storedNotification.TwitchUserId == content.BroadcasterUserId
                                                                                                        && storedNotification.IsPaused == false,
                                                                                  cancellationToken);

        if (notification == null)
        {
            // It can be the end of a recorded stream.
            _coverage.Reset(content.BroadcasterUserId, _timeProvider.GetUtcNow());
        }
        else
        {
            switch (twitchEvent.Type)
            {
                case EventSubTypes.StreamOnline when content.Type == TwitchStreamRecorder.LiveType:
                    {
                        var isRecorded = await recorder.StartAsync(notification,
                                                                   GetValue(content.Id),
                                                                   content.StartedAt ?? throw new JsonException("The event contains no start."),
                                                                   _timeProvider.GetUtcNow() - twitchEvent.ReceivedAt < _options.EventOrderTolerance,
                                                                   null,
                                                                   twitchEvent,
                                                                   cancellationToken);

                        if (isRecorded)
                        {
                            // At the start of a stream, Twitch can still answer with the previous title and game.
                            _followUps.Add(GetTimeAfter(_options.FollowUpDelay));
                        }

                        return isRecorded;
                    }

                case EventSubTypes.StreamOffline:
                    {
                        await recorder.EndAsync(notification, GetValue(content.Id), message.Metadata.MessageTimestamp, cancellationToken);
                    }
                    break;

                case EventSubTypes.ChannelUpdate:
                    {
                        await recorder.ChangeAsync(notification, GetValue(content.Title), GetValue(content.CategoryName), cancellationToken);
                    }
                    break;
            }
        }

        twitchEvent.ProcessedAt = _timeProvider.GetUtcNow();

        await context.SaveChangesAsync(cancellationToken);

        return true;
    }

    /// <summary>
    /// Schedules the next attempt after a failure or gives the event up
    /// </summary>
    /// <param name="twitchEvent">Failed event, or <see langword="null"/> when the events could not be read</param>
    /// <param name="exception">Exception</param>
    /// <param name="stoppingToken">Cancelled when the application stops</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task HandleFailureAsync(TwitchEvent? twitchEvent, Exception exception, CancellationToken stoppingToken)
    {
        if (_failedMessageId != twitchEvent?.MessageId)
        {
            _failedMessageId = twitchEvent?.MessageId;
            _attempts = 0;
        }

        // Without the database nothing can be processed, so its failures do not count for the event.
        if (DatabaseFailures.FindTransient(exception) == null)
        {
            _attempts++;
        }

        _eventFailures++;

        var delay = TwitchFailures.GetDelay(_options.MinimumRetryDelay, _options.MaximumRetryDelay, _eventFailures);

        _nextEventAttempt = GetTimeAfter(delay);

        if (twitchEvent == null
            || (exception is not JsonException
                && (_attempts < _options.MinimumEventAttempts || _timeProvider.GetUtcNow() - twitchEvent.ReceivedAt <= _options.EventLifetime)))
        {
            _logger.LogWarning("The Twitch event {MessageId} was not processed; the next attempt follows in {Delay} seconds: {Reason}",
                               twitchEvent?.MessageId,
                               delay.TotalSeconds,
                               exception.Message);

            return;
        }

        _logger.LogError(exception, "The Twitch event {MessageId} of the type {Type} cannot be processed and is given up.", twitchEvent.MessageId, twitchEvent.Type);

        try
        {
            await GiveUpAsync(twitchEvent, stoppingToken);
        }
        catch (Exception failure) when (stoppingToken.IsCancellationRequested == false)
        {
            // The event is still stored, so the next attempt gives it up again.
            _logger.LogWarning("The Twitch event {MessageId} could not be marked as processed: {Reason}", twitchEvent.MessageId, failure.Message);
        }
    }

    /// <summary>
    /// Marks an event as processed without applying it and leaves its effect to the reconciliation, which has to know that the
    /// event was received for the notification
    /// </summary>
    /// <param name="twitchEvent">Event</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task GiveUpAsync(TwitchEvent twitchEvent, CancellationToken cancellationToken)
    {
        string? twitchUserId = null;

        try
        {
            twitchUserId = EventSubMessage.Parse(twitchEvent.Content).ParseEvent().BroadcasterUserId;
        }
        catch (JsonException)
        {
            // The channel is not known.
        }

        var now = _timeProvider.GetUtcNow();

        _coverage.Reset(twitchUserId, now);

        await using (var scope = _scopeFactory.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<PenguDbContext>();
            var notificationId = await context.TwitchNotifications.Where(notification => notification.TwitchUserId == twitchUserId)
                                                                  .Select(notification => (int?)notification.Id)
                                                                  .SingleOrDefaultAsync(cancellationToken);

            await context.TwitchEvents.Where(storedEvent => storedEvent.MessageId == twitchEvent.MessageId)
                                      .ExecuteUpdateAsync(setters => setters.SetProperty(storedEvent => storedEvent.ProcessedAt, now)
                                                                            .SetProperty(storedEvent => storedEvent.GivenUpNotificationId, notificationId),
                                                          cancellationToken);
        }

        _eventFailures = 0;
        _nextEventAttempt = Environment.TickCount64;

        _signals.RequestReconciliation();
    }

    /// <summary>
    /// Determines when the next reconciliation is due without a request
    /// </summary>
    /// <returns>Milliseconds since the start of the system</returns>
    private long GetNextReconciliation()
    {
        return _followUps.Count > 0 ? Math.Min(_nextReconciliation, _followUps.Min) : _nextReconciliation;
    }

    /// <summary>
    /// Runs the reconciliation when it is due or requested and schedules the next one
    /// </summary>
    /// <param name="stoppingToken">Cancelled when the application stops</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task ReconcileAsync(CancellationToken stoppingToken)
    {
        if (_signals.TryTakeReconciliationRequest(out var isRepeated) == false && GetNextReconciliation() > Environment.TickCount64)
        {
            return;
        }

        var startedAt = Environment.TickCount64;

        _followUps.RemoveWhere(followUp => followUp <= startedAt);

        var result = isRepeated ? TwitchReconciliationResult.FollowUpRequired : TwitchReconciliationResult.Completed;

        try
        {
            await using (var scope = _scopeFactory.CreateAsyncScope())
            {
                result |= await scope.ServiceProvider.GetRequiredService<TwitchReconciler>()
                                                     .RunAsync(stoppingToken);
            }
        }
        catch (Exception exception) when (stoppingToken.IsCancellationRequested == false)
        {
            _logger.LogWarning(exception, "The reconciliation with Twitch failed.");

            if (TwitchFailures.IsTemporary(exception))
            {
                result |= TwitchReconciliationResult.TemporaryFailure;
            }
        }

        // A run that is repeated because of a failure does not see again what the failed one changed.
        _isFollowUpRequired |= result.HasFlag(TwitchReconciliationResult.FollowUpRequired);

        if (result.HasFlag(TwitchReconciliationResult.TemporaryFailure))
        {
            _reconciliationFailures++;
            _nextReconciliation = GetTimeAfter(TwitchFailures.GetDelay(_options.MinimumRetryDelay, _options.MaximumRetryDelay, _reconciliationFailures));
        }
        else
        {
            _reconciliationFailures = 0;
            _nextReconciliation = GetTimeAfter(_options.ReconciliationInterval);

            if (_isFollowUpRequired)
            {
                _followUps.Add(GetTimeAfter(_options.FollowUpDelay));
                _isFollowUpRequired = false;
            }
        }
    }

    /// <summary>
    /// Announces the streams that are due and schedules the next attempt when one has to be repeated
    /// </summary>
    /// <param name="stoppingToken">Cancelled when the application stops</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task AnnounceAsync(CancellationToken stoppingToken)
    {
        var isRetryRequired = true;

        try
        {
            await using (var scope = _scopeFactory.CreateAsyncScope())
            {
                isRetryRequired = await scope.ServiceProvider.GetRequiredService<TwitchAnnouncer>()
                                                             .AnnounceAsync(stoppingToken);
            }
        }
        catch (Exception exception) when (stoppingToken.IsCancellationRequested == false)
        {
            _logger.LogWarning(exception, "The live streams could not be announced.");
        }

        if (isRetryRequired)
        {
            _announcementFailures++;
            _nextAnnouncementAttempt = GetTimeAfter(TwitchFailures.GetDelay(_options.MinimumRetryDelay, _options.MaximumRetryDelay, _announcementFailures));
        }
        else
        {
            _announcementFailures = 0;
            _nextAnnouncementAttempt = null;
        }
    }

    /// <summary>
    /// Updates the messages that are due and schedules the next refresh, or the next attempt when an edit has to be repeated
    /// </summary>
    /// <param name="stoppingToken">Cancelled when the application stops</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task UpdateMessagesAsync(CancellationToken stoppingToken)
    {
        string? retryReason;
        TimeSpan? timeUntilRefresh = null;

        try
        {
            await using (var scope = _scopeFactory.CreateAsyncScope())
            {
                var updater = scope.ServiceProvider.GetRequiredService<TwitchMessageUpdater>();

                retryReason = await updater.UpdateAsync(stoppingToken);

                // A message whose edit failed stays due, so the time until its refresh would wake the loop without a pause.
                if (retryReason == null)
                {
                    timeUntilRefresh = await updater.GetTimeUntilRefreshAsync(stoppingToken);
                }
            }
        }
        catch (Exception exception) when (stoppingToken.IsCancellationRequested == false)
        {
            retryReason = exception.Message;
        }

        if (retryReason == null)
        {
            _updateFailures = 0;
            _nextUpdate = timeUntilRefresh is { } time ? GetTimeAfter(time) : null;

            return;
        }

        // A long outage fails with every attempt, but the notification does not show it, because nothing would clear the error.
        if (_updateFailures == 0)
        {
            _logger.LogWarning("The messages of the streams are not up to date yet: {Reason}", retryReason);
        }

        _updateFailures++;
        _nextUpdate = GetTimeAfter(TwitchFailures.GetDelay(_options.MinimumRetryDelay, _options.MaximumRetryDelay, _updateFailures));
    }

    #endregion // Methods

    #region BackgroundService

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (stoppingToken.IsCancellationRequested == false)
        {
            await ProcessEventsAsync(stoppingToken);
            await ReconcileAsync(stoppingToken);
            await AnnounceAsync(stoppingToken);
            await UpdateMessagesAsync(stoppingToken);

            long[] times = [GetNextReconciliation(), _nextEventAttempt ?? long.MaxValue, _nextAnnouncementAttempt ?? long.MaxValue, _nextUpdate ?? long.MaxValue];
            var next = times.Min();

            await _signals.WaitForProcessingAsync(TimeSpan.FromMilliseconds(Math.Max(0, next - Environment.TickCount64)), stoppingToken);
        }
    }

    #endregion // BackgroundService
}