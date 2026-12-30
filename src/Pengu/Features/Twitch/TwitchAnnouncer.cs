using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

using Pengu.Features.Twitch.Api;
using Pengu.Infrastructure.Bot;
using Pengu.Infrastructure.Database;

namespace Pengu.Features.Twitch;

/// <summary>
/// Sends the messages for the streams. A stream is announced at most once, also across restarts.
/// </summary>
/// <remarks>
/// Before the request, the record is claimed by changing its state from <see cref="TwitchAnnouncementState.Pending"/> to
/// <see cref="TwitchAnnouncementState.Sending"/>. From then on nothing is cancelled anymore, because the outcome would be lost.
/// </remarks>
public sealed class TwitchAnnouncer
{
    #region Constants

    /// <summary>
    /// Title of a test message when Twitch does not tell the current one
    /// </summary>
    private const string TestTitle = "Title of the stream";

    #endregion // Constants

    #region Fields

    /// <summary>
    /// Database
    /// </summary>
    private readonly PenguDbContext _context;

    /// <summary>
    /// Sends the messages
    /// </summary>
    private readonly ServerMessageSender _sender;

    /// <summary>
    /// Finds the images
    /// </summary>
    private readonly TwitchImageService _imageService;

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
    private readonly ILogger<TwitchAnnouncer> _logger;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchAnnouncer"/> class
    /// </summary>
    /// <param name="context">Database</param>
    /// <param name="sender">Sends the messages</param>
    /// <param name="imageService">Finds the images</param>
    /// <param name="apiClient">Twitch API</param>
    /// <param name="settingsService">Provides the credentials</param>
    /// <param name="options">Times</param>
    /// <param name="timeProvider">Clock</param>
    /// <param name="logger">Logger</param>
    public TwitchAnnouncer(PenguDbContext context,
                           ServerMessageSender sender,
                           TwitchImageService imageService,
                           TwitchApiClient apiClient,
                           TwitchSettingsService settingsService,
                           IOptions<TwitchOptions> options,
                           TimeProvider timeProvider,
                           ILogger<TwitchAnnouncer> logger)
    {
        _context = context;
        _sender = sender;
        _imageService = imageService;
        _apiClient = apiClient;
        _settingsService = settingsService;
        _options = options.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// Announces all streams that are due. Must not run more than once at the same time.
    /// </summary>
    /// <param name="stoppingToken">Cancelled when the application stops</param>
    /// <returns><see langword="true"/> when an announcement failed for a reason that passes by itself</returns>
    public async Task<bool> AnnounceAsync(CancellationToken stoppingToken)
    {
        await SettleInterruptedAsync(stoppingToken);

        var streams = await GetDueStreams().AsNoTracking()
                                           .OrderBy(stream => stream.LiveSince)
                                           .ToListAsync(stoppingToken);
        var isRetryRequired = false;

        foreach (var stream in streams)
        {
            try
            {
                isRetryRequired |= await AnnounceAsync(stream, stoppingToken);
            }
            catch (Exception exception) when (stoppingToken.IsCancellationRequested == false)
            {
                _logger.LogWarning(exception, "The stream {StreamId} could not be announced.", stream.TwitchStreamId);

                isRetryRequired |= TwitchFailures.IsTemporary(exception);
            }
        }

        return isRetryRequired;
    }

    /// <summary>
    /// Sends a message that is marked as a test and mentions nobody, also for a paused notification. A notification that does not
    /// exist anymore is no failure.
    /// </summary>
    /// <param name="notificationId">ID of the notification</param>
    /// <param name="cancellationToken">Cancellation token; it has no effect anymore when the request to Discord was started</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    public async Task SendTestAsync(int notificationId, CancellationToken cancellationToken)
    {
        var notification = await FindNotificationAsync(notificationId, cancellationToken);

        if (notification == null)
        {
            return;
        }

        var result = _sender.CheckChannel(notification.DiscordChannelId);

        if (result == null)
        {
            var channel = await FindChannelAsync(notification.TwitchUserId, cancellationToken);
            var title = channel?.Title ?? TestTitle;
            var game = channel?.GameName ?? string.Empty;
            var message = TwitchMessageBuilder.Build(new TwitchMessageContent
                                                     {
                                                         Login = notification.Login,
                                                         DisplayName = notification.DisplayName,
                                                         Text = notification.Text,
                                                         Title = title,
                                                         Game = game,
                                                         StartedAt = _timeProvider.GetUtcNow(),
                                                         BoxArtAddress = await _imageService.FindBoxArtAsync(game, cancellationToken),
                                                         PreviewAddress = await _imageService.FindPreviewAsync(notification.Login, cancellationToken),
                                                         IsTest = true
                                                     });

            cancellationToken.ThrowIfCancellationRequested();

            result = await _sender.SendAsync(notification.DiscordChannelId,
                                             message,
                                             TwitchMessageBuilder.CreateAllowedMentions(TwitchMention.None, null),
                                             _options.MessageTimeout);
        }

        if (result.Error != null)
        {
            _logger.LogWarning("The test message for the channel {Channel} could not be sent: {Reason}", notification.Login, result.Error);
        }

        await StoreErrorAsync(_context.TwitchNotifications.Where(entry => entry.Id == notificationId), result.Error, CancellationToken.None);
    }

    /// <summary>
    /// Stores the reason why the last message could not be sent when it has changed
    /// </summary>
    /// <param name="notifications">Notification</param>
    /// <param name="error">Reason, or <see langword="null"/> when the message was sent</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns><see langword="true"/> when the reason has changed</returns>
    private static async Task<bool> StoreErrorAsync(IQueryable<TwitchNotification> notifications, string? error, CancellationToken cancellationToken)
    {
        return await notifications.Where(notification => notification.LastError != error)
                                  .ExecuteUpdateAsync(setters => setters.SetProperty(notification => notification.LastError, error), cancellationToken) > 0;
    }

    /// <summary>
    /// Reads the current content of a notification
    /// </summary>
    /// <param name="id">ID of the notification</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Notification, or <see langword="null"/> when it does not exist anymore</returns>
    private Task<TwitchNotification?> FindNotificationAsync(int id, CancellationToken cancellationToken)
    {
        return _context.TwitchNotifications.AsNoTracking()
                                           .SingleOrDefaultAsync(notification => notification.Id == id, cancellationToken);
    }

    /// <summary>
    /// Selects the records whose announcement may be sent now
    /// </summary>
    /// <returns>Query</returns>
    private IQueryable<TwitchStream> GetDueStreams()
    {
        var now = _timeProvider.GetUtcNow();

        return _context.TwitchStreams.Where(stream => stream.Announcement == TwitchAnnouncementState.Pending
                                                      && stream.IsLive
                                                      && (stream.AnnouncementDeadline == null || stream.AnnouncementDeadline > now)
                                                      && _context.TwitchNotifications.Any(notification => notification.Id == stream.NotificationId && notification.IsPaused == false));
    }

    /// <summary>
    /// Gives up the announcements whose outcome was not stored, because the application ended during the request
    /// </summary>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task SettleInterruptedAsync(CancellationToken cancellationToken)
    {
        var streams = await _context.TwitchStreams.AsNoTracking()
                                                  .Where(stream => stream.Announcement == TwitchAnnouncementState.Sending)
                                                  .ToListAsync(cancellationToken);

        foreach (var stream in streams)
        {
            await StoreResultAsync(GetClaimedStream(stream.Id),
                                   stream,
                                   new ServerMessageResult
                                   {
                                       Status = ServerMessageStatus.Unknown,
                                       Error = ServerMessageSender.UnknownOutcomeError
                                   },
                                   cancellationToken);
        }
    }

    /// <summary>
    /// Selects a record whose request was started
    /// </summary>
    /// <param name="id">ID of the record</param>
    /// <returns>Query</returns>
    private IQueryable<TwitchStream> GetClaimedStream(int id)
    {
        return _context.TwitchStreams.Where(stream => stream.Id == id && stream.Announcement == TwitchAnnouncementState.Sending);
    }

    /// <summary>
    /// Announces a stream
    /// </summary>
    /// <param name="stream">Record</param>
    /// <param name="stoppingToken">Cancelled when the application stops</param>
    /// <returns><see langword="true"/> when the announcement has to be repeated</returns>
    private async Task<bool> AnnounceAsync(TwitchStream stream, CancellationToken stoppingToken)
    {
        // The announcements before this one took time, so the notification can have changed since the records were selected.
        var notification = await FindNotificationAsync(stream.NotificationId, stoppingToken);

        if (notification == null)
        {
            return false;
        }

        // This comes before the requests to Twitch, so an attempt without a connection to Discord costs nothing.
        if (_sender.CheckChannel(notification.DiscordChannelId) is { } failure)
        {
            await StoreResultAsync(GetDueStreams().Where(entry => entry.Id == stream.Id), stream, failure, stoppingToken);

            return failure.Status == ServerMessageStatus.NotAvailable;
        }

        try
        {
            if (await IsStillLiveAsync(stream, notification, stoppingToken) == false)
            {
                return false;
            }
        }
        catch (Exception exception) when (exception is TwitchApiException or TwitchCredentialsRejectedException)
        {
            // Saving other credentials requests a reconciliation, which is followed by the next attempt.
            _logger.LogWarning("The stream {StreamId} is not announced yet, because Twitch did not confirm that it is still live: {Reason}", stream.TwitchStreamId, exception.Message);

            return TwitchFailures.IsTemporary(exception);
        }

        var boxArtAddress = await _imageService.FindBoxArtAsync(stream.Game, stoppingToken);
        var previewAddress = await _imageService.FindPreviewAsync(notification.Login, stoppingToken);

        // The requests to Twitch took time as well. Otherwise someone could be mentioned whom an administrator has just removed.
        notification = await FindNotificationAsync(stream.NotificationId, stoppingToken);

        if (notification == null)
        {
            return false;
        }

        var message = TwitchMessageBuilder.Build(new TwitchMessageContent
                                                 {
                                                     Login = notification.Login,
                                                     DisplayName = notification.DisplayName,
                                                     Text = notification.Text,
                                                     Mention = notification.Mention,
                                                     MentionRoleId = notification.MentionRoleId,
                                                     Title = stream.Title,
                                                     Game = stream.Game,
                                                     StartedAt = stream.StartedAt,
                                                     BoxArtAddress = boxArtAddress,
                                                     PreviewAddress = previewAddress
                                                 });

        stoppingToken.ThrowIfCancellationRequested();

        // For the same reason, every condition is checked again. A claim that is saved but reported as cancelled would lose the
        // announcement.
        var claims = await GetDueStreams().Where(entry => entry.Id == stream.Id)
                                          .ExecuteUpdateAsync(setters => setters.SetProperty(entry => entry.Announcement, TwitchAnnouncementState.Sending), CancellationToken.None);

        if (claims == 0)
        {
            return false;
        }

        var result = await _sender.SendAsync(notification.DiscordChannelId,
                                             message,
                                             TwitchMessageBuilder.CreateAllowedMentions(notification.Mention, notification.MentionRoleId),
                                             _options.MessageTimeout);

        await StoreClaimedResultAsync(stream, result, stoppingToken);

        return result.Status == ServerMessageStatus.NotAvailable;
    }

    /// <summary>
    /// Asks Twitch whether a stream is still live when it started so long ago that the record can be outdated, for example because
    /// the reconciliation failed after a downtime
    /// </summary>
    /// <param name="stream">Record</param>
    /// <param name="notification">Notification of the channel</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns><see langword="false"/> when the stream must not be announced; an event or the reconciliation then corrects the record</returns>
    private async Task<bool> IsStillLiveAsync(TwitchStream stream, TwitchNotification notification, CancellationToken cancellationToken)
    {
        if (_timeProvider.GetUtcNow() - stream.LiveSince < _options.AnnouncementLimit)
        {
            return true;
        }

        if (await _settingsService.GetCredentialsAsync(cancellationToken) is not { } credentials)
        {
            _logger.LogWarning("The stream {StreamId} is not announced yet, because the Twitch credentials are not complete.", stream.TwitchStreamId);

            return false;
        }

        var streams = await _apiClient.GetStreamsAsync(credentials, [notification.TwitchUserId], cancellationToken);

        return streams.Any(entry => entry.Id == stream.TwitchStreamId && entry.Type == TwitchStreamRecorder.LiveType);
    }

    /// <summary>
    /// Stores the result of a request. While the database is not available, this is repeated, because the ID of the message would be
    /// lost otherwise.
    /// </summary>
    /// <param name="stream">Record</param>
    /// <param name="result">Result</param>
    /// <param name="stoppingToken">Cancelled when the application stops, which leaves one more attempt</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task StoreClaimedResultAsync(TwitchStream stream, ServerMessageResult result, CancellationToken stoppingToken)
    {
        var failures = 0;

        while (true)
        {
            var isLastAttempt = stoppingToken.IsCancellationRequested;

            try
            {
                await StoreResultAsync(GetClaimedStream(stream.Id), stream, result, CancellationToken.None);

                return;
            }
            catch (Exception exception) when (DatabaseFailures.FindTransient(exception) != null)
            {
                failures++;

                _logger.LogWarning("The result {Status} of announcing the stream {StreamId} could not be stored: {Reason}", result.Status, stream.TwitchStreamId, exception.Message);
            }

            if (isLastAttempt)
            {
                return;
            }

            await Task.Delay(TwitchFailures.GetDelay(_options.MinimumRetryDelay, _options.MaximumRetryDelay, failures), stoppingToken)
                      .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>
    /// Stores the result of an announcement at the record and at the notification
    /// </summary>
    /// <param name="streams">Selects the record when the result still applies to it</param>
    /// <param name="stream">Record</param>
    /// <param name="result">Result</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task StoreResultAsync(IQueryable<TwitchStream> streams, TwitchStream stream, ServerMessageResult result, CancellationToken cancellationToken)
    {
        bool hasChanged;

        await using (var transaction = await _context.Database.BeginTransactionAsync(cancellationToken))
        {
            // Deleting a notification locks its records after it, so the order prevents a deadlock.
            hasChanged = await StoreErrorAsync(_context.TwitchNotifications.Where(notification => notification.Id == stream.NotificationId && streams.Any()), result.Error, cancellationToken);

            if (result.Status == ServerMessageStatus.Sent)
            {
                await streams.ExecuteUpdateAsync(setters => setters.SetProperty(entry => entry.Announcement, TwitchAnnouncementState.Sent)
                                                                   .SetProperty(entry => entry.DiscordChannelId, result.ChannelId)
                                                                   .SetProperty(entry => entry.DiscordMessageId, result.MessageId),
                                                 cancellationToken);
            }
            else
            {
                var state = result.Status == ServerMessageStatus.NotAvailable
                                ? TwitchAnnouncementState.Pending
                                : TwitchAnnouncementState.None;

                await streams.Where(entry => entry.Announcement != state)
                             .ExecuteUpdateAsync(setters => setters.SetProperty(entry => entry.Announcement, state), cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
        }

        if (result.Status is ServerMessageStatus.Rejected or ServerMessageStatus.Unknown)
        {
            _logger.LogError("The stream {StreamId} was not announced and will not be announced anymore: {Reason}", stream.TwitchStreamId, result.Error);
        }
        else if (result.Status == ServerMessageStatus.NotAvailable && hasChanged)
        {
            // A long outage fails with the same reason every minute.
            _logger.LogWarning("The stream {StreamId} could not be announced yet: {Reason}", stream.TwitchStreamId, result.Error);
        }
    }

    /// <summary>
    /// Reads the current title and game of a channel for a test message
    /// </summary>
    /// <param name="twitchUserId">User ID of the channel</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Title and game, or <see langword="null"/> when Twitch does not tell them</returns>
    private async Task<TwitchChannel?> FindChannelAsync(string twitchUserId, CancellationToken cancellationToken)
    {
        if (await _settingsService.GetCredentialsAsync(cancellationToken) is not { } credentials)
        {
            return null;
        }

        try
        {
            var channels = await _apiClient.GetChannelsAsync(credentials, [twitchUserId], cancellationToken);

            return channels.FirstOrDefault(channel => channel.BroadcasterId == twitchUserId);
        }
        catch (Exception exception) when (exception is TwitchApiException or TwitchCredentialsRejectedException)
        {
            _logger.LogWarning("Title and game for the test message could not be read: {Reason}", exception.Message);

            return null;
        }
    }

    #endregion // Methods
}