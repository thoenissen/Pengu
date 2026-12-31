using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

using Pengu.Infrastructure.Bot;
using Pengu.Infrastructure.Database;

namespace Pengu.Features.Twitch;

/// <summary>
/// Edits the messages of the streams that are not up to date
/// </summary>
/// <remarks>
/// The record stores what its message shows, so a message is out of date when this differs from the record. An edit contains the
/// whole message and notifies nobody, so it can be repeated without harm.
/// </remarks>
public sealed class TwitchMessageUpdater
{
    #region Fields

    /// <summary>
    /// Database
    /// </summary>
    private readonly PenguDbContext _context;

    /// <summary>
    /// Edits the messages
    /// </summary>
    private readonly ServerMessageSender _sender;

    /// <summary>
    /// Finds the images
    /// </summary>
    private readonly TwitchImageService _imageService;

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
    private readonly ILogger<TwitchMessageUpdater> _logger;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchMessageUpdater"/> class
    /// </summary>
    /// <param name="context">Database</param>
    /// <param name="sender">Edits the messages</param>
    /// <param name="imageService">Finds the images</param>
    /// <param name="options">Times</param>
    /// <param name="timeProvider">Clock</param>
    /// <param name="logger">Logger</param>
    public TwitchMessageUpdater(PenguDbContext context,
                                ServerMessageSender sender,
                                TwitchImageService imageService,
                                IOptions<TwitchOptions> options,
                                TimeProvider timeProvider,
                                ILogger<TwitchMessageUpdater> logger)
    {
        _context = context;
        _sender = sender;
        _imageService = imageService;
        _options = options.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// Edits all messages that are not up to date, which includes closing the live messages of deleted notifications. Must not run
    /// more than once at the same time.
    /// </summary>
    /// <param name="stoppingToken">Cancelled when the application stops</param>
    /// <returns>First reason why an edit has to be repeated soon, or <see langword="null"/> when none has to</returns>
    public async Task<string?> UpdateAsync(CancellationToken stoppingToken)
    {
        await EndDeletedStreamsAsync(stoppingToken);

        var streams = await GetDueStreams().AsNoTracking()
                                           .OrderBy(stream => stream.LiveSince)
                                           .ToListAsync(stoppingToken);
        string? retryReason = null;

        foreach (var stream in streams)
        {
            string? reason;

            try
            {
                reason = await UpdateAsync(stream, stoppingToken);
            }
            catch (Exception exception) when (stoppingToken.IsCancellationRequested == false)
            {
                _logger.LogWarning(exception, "The message of the stream {StreamId} could not be updated.", stream.TwitchStreamId);

                // The record stays due. Without a reason, the next attempt would follow without a pause.
                reason = exception.Message;
            }

            retryReason ??= reason;
        }

        return retryReason;
    }

    /// <summary>
    /// Determines when the next message has to be refreshed
    /// </summary>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Time until then, never negative, or <see langword="null"/> when there is no message to refresh</returns>
    public async Task<TimeSpan?> GetTimeUntilRefreshAsync(CancellationToken cancellationToken)
    {
        var updates = await GetRefreshableStreams().Select(stream => stream.MessageUpdatedAt)
                                                   .ToListAsync(cancellationToken);

        if (updates.Count == 0)
        {
            return null;
        }

        var remaining = updates.Min(updatedAt => updatedAt ?? DateTimeOffset.MinValue) + _options.PreviewInterval - _timeProvider.GetUtcNow();

        return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
    }

    /// <summary>
    /// Ends the live records of deleted notifications, so that their messages are closed. The end is not known, so it stays empty.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    /// <remarks>
    /// Only this step does it. The steps before it can have read the notification before the deletion and would make the record
    /// live again.
    /// </remarks>
    private async Task EndDeletedStreamsAsync(CancellationToken cancellationToken)
    {
        await _context.TwitchStreams.Where(stream => stream.IsLive && _context.TwitchNotifications.Any(notification => notification.Id == stream.NotificationId) == false)
                                    .ExecuteUpdateAsync(setters => setters.SetProperty(stream => stream.IsLive, false), cancellationToken);
    }

    /// <summary>
    /// Selects the records whose messages are refreshed regularly. A record that no refresh may edit must not count for the time
    /// until the next refresh, because it would stay due forever.
    /// </summary>
    /// <returns>Query</returns>
    private IQueryable<TwitchStream> GetRefreshableStreams()
    {
        return _context.TwitchStreams.Where(stream => stream.Announcement == TwitchAnnouncementState.Sent
                                                      && stream.IsLive
                                                      && _context.TwitchNotifications.Any(notification => notification.Id == stream.NotificationId && notification.IsPaused == false));
    }

    /// <summary>
    /// Selects the records whose messages are not up to date and may be edited. While a notification is paused, only the message of
    /// an ended stream may be.
    /// </summary>
    /// <returns>Query</returns>
    private IQueryable<TwitchStream> GetDueStreams()
    {
        var refreshLimit = _timeProvider.GetUtcNow() - _options.PreviewInterval;
        var refreshableStreams = GetRefreshableStreams();

        return _context.TwitchStreams.Where(stream => stream.Announcement == TwitchAnnouncementState.Sent
                                                      && (stream.IsLive == false || refreshableStreams.Any(entry => entry.Id == stream.Id))
                                                      && (stream.IsLive != stream.IsMessageLive
                                                          || stream.EndedAt != stream.MessageEndedAt
                                                          || stream.Title != stream.MessageTitle
                                                          || stream.Game != stream.MessageGame
                                                          || (stream.IsLive && (stream.MessageUpdatedAt == null || stream.MessageUpdatedAt <= refreshLimit))));
    }

    /// <summary>
    /// Reads the current content of a notification, also of a deleted one, because closing its message needs it
    /// </summary>
    /// <param name="id">ID of the notification</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Notification, or <see langword="null"/> when it was removed</returns>
    private Task<TwitchNotification?> FindNotificationAsync(int id, CancellationToken cancellationToken)
    {
        return _context.TwitchNotifications.IgnoreQueryFilters()
                                           .AsNoTracking()
                                           .SingleOrDefaultAsync(notification => notification.Id == id, cancellationToken);
    }

    /// <summary>
    /// Edits the message of a stream
    /// </summary>
    /// <param name="stream">Record, which is not tracked</param>
    /// <param name="stoppingToken">Cancelled when the application stops</param>
    /// <returns>Reason why the edit has to be repeated, or <see langword="null"/> when it does not have to</returns>
    private async Task<string?> UpdateAsync(TwitchStream stream, CancellationToken stoppingToken)
    {
        if (stream is not { DiscordChannelId: { } channelId, DiscordMessageId: { } messageId })
        {
            throw new InvalidOperationException("The record of a sent message has no ID of the message.");
        }

        // This comes before the requests to Twitch, so an attempt without a connection to Discord costs nothing. The edit itself
        // tells every other failure.
        if (_sender.CheckChannel(channelId) is { Status: ServerMessageStatus.NotAvailable } failure)
        {
            return failure.Error;
        }

        var notification = await FindNotificationAsync(stream.NotificationId, stoppingToken);

        if (notification == null)
        {
            return null;
        }

        await UpdateImagesAsync(stream, notification.Login, stoppingToken);

        // The requests to Twitch took time, so the notification can have changed. The deletion requests the next pass, which closes
        // the message.
        notification = await FindNotificationAsync(stream.NotificationId, stoppingToken);

        if (notification == null || (stream.IsLive && (notification.IsPaused || notification.DeletedAt != null)))
        {
            return null;
        }

        var message = TwitchMessageBuilder.Build(new TwitchMessageContent
                                                 {
                                                     Login = notification.Login,
                                                     DisplayName = notification.DisplayName,
                                                     ProfileImageAddress = notification.ProfileImageAddress,
                                                     Text = notification.Text,
                                                     Mention = notification.Mention,
                                                     MentionRoleId = notification.MentionRoleId,
                                                     Title = stream.Title,
                                                     Game = stream.Game,
                                                     StartedAt = stream.StartedAt,
                                                     UpdatedAt = _timeProvider.GetUtcNow(),
                                                     IsEnded = stream.IsLive == false,
                                                     Duration = stream.EndedAt - stream.StartedAt,
                                                     BoxArtAddress = stream.MessageBoxArtAddress,
                                                     PreviewAddress = stream.MessagePreviewAddress
                                                 });

        stoppingToken.ThrowIfCancellationRequested();

        // Discord rebuilds the mentions of the message from the allowed ones, and without them it would allow all.
        var result = await _sender.EditAsync(channelId,
                                             messageId,
                                             message,
                                             TwitchMessageBuilder.CreateAllowedMentions(notification.Mention, notification.MentionRoleId),
                                             _options.MessageTimeout);

        if (result.Status is ServerMessageStatus.NotAvailable or ServerMessageStatus.Unknown)
        {
            return result.Error;
        }

        await StoreResultAsync(stream, result);

        return null;
    }

    /// <summary>
    /// Replaces the addresses of the images with the ones that the message has to show
    /// </summary>
    /// <param name="stream">Record</param>
    /// <param name="login">Login name of the channel</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task UpdateImagesAsync(TwitchStream stream, string login, CancellationToken cancellationToken)
    {
        // A box art can also be missing because its lookup failed, so it is looked up again with every change. A refresh must not
        // need the Twitch API.
        var isBoxArtRequired = stream.Game != stream.MessageGame
                               || (stream.MessageBoxArtAddress == null && (stream.Title != stream.MessageTitle || stream.IsLive != stream.IsMessageLive));

        if (isBoxArtRequired)
        {
            stream.MessageBoxArtAddress = await _imageService.FindBoxArtAsync(stream.Game, cancellationToken);
        }

        // Without a new preview image, the message keeps the last one. The edit is sent in any case, because it can also contain what
        // Discord rejected before.
        stream.MessagePreviewAddress = stream.IsLive
                                           ? await _imageService.FindPreviewAsync(login, cancellationToken) ?? stream.MessagePreviewAddress
                                           : null;
    }

    /// <summary>
    /// Stores the final result of an edit. It is not cancelled anymore, so that a stop of the application does not cause a repetition.
    /// </summary>
    /// <param name="stream">Record from which the message was built</param>
    /// <param name="result">Result</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task StoreResultAsync(TwitchStream stream, ServerMessageResult result)
    {
        var streams = _context.TwitchStreams.Where(entry => entry.Id == stream.Id && entry.Announcement == TwitchAnnouncementState.Sent);

        if (result.Status == ServerMessageStatus.Missing)
        {
            await streams.ExecuteUpdateAsync(setters => setters.SetProperty(entry => entry.Announcement, TwitchAnnouncementState.Deleted), CancellationToken.None);

            _logger.LogInformation("The message of the stream {StreamId} was deleted in Discord and is not updated anymore.", stream.TwitchStreamId);

            return;
        }

        await using (var transaction = await _context.Database.BeginTransactionAsync(CancellationToken.None))
        {
            // A success does not clear the error, because the refresh of a message would otherwise hide the error of a later test message.
            if (result.Status == ServerMessageStatus.Rejected)
            {
                // Adding a deleted notification again and removing it lock its records after it, so the order prevents a deadlock.
                await TwitchLastError.StoreAsync(_context.TwitchNotifications.Where(notification => notification.Id == stream.NotificationId && streams.Any()), result.Error, CancellationToken.None);
            }

            // A rejected edit counts as shown, so only the next change or refresh sends the message again.
            await streams.ExecuteUpdateAsync(setters => setters.SetMessageContent(stream, _timeProvider.GetUtcNow()), CancellationToken.None);
            await transaction.CommitAsync(CancellationToken.None);
        }

        if (result.Status == ServerMessageStatus.Rejected)
        {
            _logger.LogWarning("Discord rejected the update of the message of the stream {StreamId}: {Reason}", stream.TwitchStreamId, result.Error);
        }
    }

    #endregion // Methods
}