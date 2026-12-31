using System.Globalization;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

using Npgsql;

using Pengu.Features.Twitch.Api;
using Pengu.Infrastructure.Bot;
using Pengu.Infrastructure.Database;

namespace Pengu.Features.Twitch;

/// <summary>
/// Reads and changes the notifications
/// </summary>
/// <remarks>
/// The subscriptions at Twitch are created and deleted by the reconciliation, which every change of the observed channels
/// requests after it was saved. It is repeated, because Twitch can still answer with the state before the change.
/// </remarks>
public sealed class TwitchNotificationService
{
    #region Fields

    /// <summary>
    /// Database
    /// </summary>
    private readonly PenguDbContext _context;

    /// <summary>
    /// Reads the credentials
    /// </summary>
    private readonly TwitchSettingsService _settingsService;

    /// <summary>
    /// Looks the channels up
    /// </summary>
    private readonly TwitchApiClient _client;

    /// <summary>
    /// Provides the Discord channels and roles that can be selected
    /// </summary>
    private readonly ServerDirectoryProvider _directoryProvider;

    /// <summary>
    /// Requests the reconciliation
    /// </summary>
    private readonly TwitchSignals _signals;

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
    private readonly ILogger<TwitchNotificationService> _logger;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchNotificationService"/> class
    /// </summary>
    /// <param name="context">Database</param>
    /// <param name="settingsService">Reads the credentials</param>
    /// <param name="client">Looks the channels up</param>
    /// <param name="directoryProvider">Provides the Discord channels and roles that can be selected</param>
    /// <param name="signals">Requests the reconciliation</param>
    /// <param name="options">Times</param>
    /// <param name="timeProvider">Clock</param>
    /// <param name="logger">Logger</param>
    public TwitchNotificationService(PenguDbContext context,
                                     TwitchSettingsService settingsService,
                                     TwitchApiClient client,
                                     ServerDirectoryProvider directoryProvider,
                                     TwitchSignals signals,
                                     IOptions<TwitchOptions> options,
                                     TimeProvider timeProvider,
                                     ILogger<TwitchNotificationService> logger)
    {
        _context = context;
        _settingsService = settingsService;
        _client = client;
        _directoryProvider = directoryProvider;
        _signals = signals;
        _options = options.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// Reads all notifications
    /// </summary>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Notifications in the order of the display names</returns>
    public async Task<IReadOnlyList<TwitchNotification>> GetAllAsync(CancellationToken cancellationToken)
    {
        return await _context.TwitchNotifications.AsNoTracking()
                                                 .OrderBy(notification => notification.DisplayName)
                                                 .ThenBy(notification => notification.Id)
                                                 .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Reads a notification
    /// </summary>
    /// <param name="id">ID</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Notification, or <see langword="null"/> when it does not exist</returns>
    public Task<TwitchNotification?> FindAsync(int id, CancellationToken cancellationToken)
    {
        return _context.TwitchNotifications.AsNoTracking()
                                           .FirstOrDefaultAsync(notification => notification.Id == id, cancellationToken);
    }

    /// <summary>
    /// Reads the channels that are live. Paused notifications are left out, because their recorded state is outdated.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Channels in the order of the display names</returns>
    public async Task<IReadOnlyList<TwitchLiveChannel>> GetLiveChannelsAsync(CancellationToken cancellationToken)
    {
        return await _context.TwitchStreams.Where(stream => stream.IsLive)
                                           .Join(_context.TwitchNotifications.Where(notification => notification.IsPaused == false),
                                                 stream => stream.NotificationId,
                                                 notification => notification.Id,
                                                 (stream, notification) => new
                                                                           {
                                                                               stream,
                                                                               notification
                                                                           })
                                           .OrderBy(entry => entry.notification.DisplayName)
                                           .ThenBy(entry => entry.notification.Id)
                                           .Select(entry => new TwitchLiveChannel
                                                            {
                                                                DisplayName = entry.notification.DisplayName,
                                                                Login = entry.notification.Login,
                                                                Title = entry.stream.Title,
                                                                Game = entry.stream.Game
                                                            })
                                           .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Adds a notification. A deleted one of the same channel is restored with the new values and keeps its recorded streams, so a
    /// stream that is still live is not announced again. When a value is not valid, nothing is saved.
    /// </summary>
    /// <param name="input">Input</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns><see cref="TwitchNotificationErrors.None"/> when the notification was saved, otherwise everything that is wrong</returns>
    public async Task<TwitchNotificationErrors> AddAsync(TwitchNotificationInput input, CancellationToken cancellationToken)
    {
        var errors = Validate(input, out var values);
        var (channelErrors, user) = await FindChannelAsync(input.Channel, cancellationToken);

        errors |= channelErrors;

        if (errors != TwitchNotificationErrors.None || user == null)
        {
            return errors;
        }

        var notification = new TwitchNotification
                           {
                               TwitchUserId = user.Id,
                               Login = user.Login,
                               DisplayName = user.DisplayName,
                               ProfileImageAddress = user.ProfileImageUrl,
                               DiscordChannelId = values.DiscordChannelId,
                               Mention = values.Mention,
                               MentionRoleId = values.MentionRoleId,
                               Text = values.Text
                           };

        try
        {
            await using (var transaction = await _context.Database.BeginTransactionAsync(cancellationToken))
            {
                if (await RestoreAsync(notification, cancellationToken) == false)
                {
                    _context.TwitchNotifications.Add(notification);

                    await _context.SaveChangesAsync(cancellationToken);
                }

                await transaction.CommitAsync(cancellationToken);
            }
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // A form that is sent twice passes the comparison twice.
            return TwitchNotificationErrors.AlreadyConfigured;
        }

        _signals.RequestReconciliation(isRepeated: true);

        return TwitchNotificationErrors.None;
    }

    /// <summary>
    /// Changes Discord channel, mention and text of a notification. When a value is not valid, nothing is saved. A notification
    /// that does not exist anymore is no failure.
    /// </summary>
    /// <param name="id">ID</param>
    /// <param name="input">Input; the Twitch channel is ignored</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns><see cref="TwitchNotificationErrors.None"/> when the input is valid, otherwise everything that is wrong</returns>
    public async Task<TwitchNotificationErrors> UpdateAsync(int id, TwitchNotificationInput input, CancellationToken cancellationToken)
    {
        var errors = Validate(input, out var values);

        if (errors == TwitchNotificationErrors.None)
        {
            await _context.TwitchNotifications.Where(notification => notification.Id == id)
                                              .ExecuteUpdateAsync(setters => setters.SetProperty(notification => notification.DiscordChannelId, values.DiscordChannelId)
                                                                                    .SetProperty(notification => notification.Mention, values.Mention)
                                                                                    .SetProperty(notification => notification.MentionRoleId, values.MentionRoleId)
                                                                                    .SetProperty(notification => notification.Text, values.Text),
                                                                  cancellationToken);
        }

        return errors;
    }

    /// <summary>
    /// Pauses or resumes a notification. One that does not exist anymore is no failure.
    /// </summary>
    /// <param name="id">ID</param>
    /// <param name="isPaused">Value indicating whether the notification is paused</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    public async Task SetPausedAsync(int id, bool isPaused, CancellationToken cancellationToken)
    {
        await _context.TwitchNotifications.Where(notification => notification.Id == id)
                                          .ExecuteUpdateAsync(setters => setters.SetProperty(notification => notification.IsPaused, isPaused), cancellationToken);

        _signals.RequestReconciliation(isRepeated: true);
    }

    /// <summary>
    /// Deletes a notification. One that does not exist anymore is no failure.
    /// </summary>
    /// <param name="id">ID</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    /// <remarks>
    /// The notification is only marked, and nothing finds it anymore. <see cref="TwitchMessageUpdater"/> closes its live messages
    /// afterwards, so a failure of Discord does not prevent the deletion. <see cref="TwitchReconciler"/> removes it later.
    /// </remarks>
    public async Task DeleteAsync(int id, CancellationToken cancellationToken)
    {
        await _context.TwitchNotifications.Where(notification => notification.Id == id)
                                          .ExecuteUpdateAsync(setters => setters.SetProperty(notification => notification.DeletedAt, _timeProvider.GetUtcNow()), cancellationToken);

        _signals.RequestReconciliation(isRepeated: true);
    }

    /// <summary>
    /// Checks the text
    /// </summary>
    /// <param name="text">Text with the line breaks that are stored</param>
    /// <returns>Errors</returns>
    private static TwitchNotificationErrors ValidateText(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return TwitchNotificationErrors.MissingText;
        }

        var errors = TwitchNotificationErrors.None;

        if (text.Length > TwitchAnnouncementText.MaximumLength)
        {
            errors |= TwitchNotificationErrors.TextTooLong;
        }

        if (TwitchAnnouncementText.FindUnknownPlaceholders(text).Count > 0)
        {
            errors |= TwitchNotificationErrors.UnknownPlaceholder;
        }

        return errors;
    }

    /// <summary>
    /// Reads an ID
    /// </summary>
    /// <param name="value">Value of the form</param>
    /// <returns>ID, or <see langword="null"/> when the value is none</returns>
    private static ulong? ParseId(string? value)
    {
        return ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                   ? id
                   : null;
    }

    /// <summary>
    /// Restores the deleted notification of a channel with new values. Has to run in a transaction. It locks the notification
    /// before its records, like every other transaction that changes both.
    /// </summary>
    /// <param name="values">New values</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns><see langword="false"/> when the channel has no deleted notification</returns>
    private async Task<bool> RestoreAsync(TwitchNotification values, CancellationToken cancellationToken)
    {
        // The number of changed rows decides, so only one of two simultaneous calls restores the notification.
        var count = await _context.TwitchNotifications.IgnoreQueryFilters()
                                                      .Where(notification => notification.TwitchUserId == values.TwitchUserId && notification.DeletedAt != null)
                                                      .ExecuteUpdateAsync(setters => setters.SetProperty(notification => notification.DeletedAt, (DateTimeOffset?)null)
                                                                                            .SetProperty(notification => notification.LastError, (string?)null)
                                                                                            .SetProperty(notification => notification.IsPaused, false)
                                                                                            .SetProperty(notification => notification.Login, values.Login)
                                                                                            .SetProperty(notification => notification.DisplayName, values.DisplayName)
                                                                                            .SetProperty(notification => notification.ProfileImageAddress, values.ProfileImageAddress)
                                                                                            .SetProperty(notification => notification.DiscordChannelId, values.DiscordChannelId)
                                                                                            .SetProperty(notification => notification.Mention, values.Mention)
                                                                                            .SetProperty(notification => notification.MentionRoleId, values.MentionRoleId)
                                                                                            .SetProperty(notification => notification.Text, values.Text),
                                                                          cancellationToken);

        if (count == 0)
        {
            return false;
        }

        var id = await _context.TwitchNotifications.Where(notification => notification.TwitchUserId == values.TwitchUserId)
                                                   .Select(notification => notification.Id)
                                                   .SingleAsync(cancellationToken);

        // An announcement that was not sent follows the rule for discovered streams from now on. The request of one that is being
        // sent can still fail and is then repeated.
        await _context.TwitchStreams.Where(stream => stream.NotificationId == id
                                                     && (stream.Announcement == TwitchAnnouncementState.Pending || stream.Announcement == TwitchAnnouncementState.Sending)
                                                     && stream.AnnouncementDeadline == null)
                                    .ExecuteUpdateAsync(setters => setters.SetProperty(stream => stream.AnnouncementDeadline, stream => stream.LiveSince + _options.AnnouncementLimit), cancellationToken);

        // For the same reason, an event that was given up before the deletion must not lift the limit.
        await _context.TwitchEvents.Where(twitchEvent => twitchEvent.GivenUpNotificationId == id)
                                   .ExecuteUpdateAsync(setters => setters.SetProperty(twitchEvent => twitchEvent.GivenUpNotificationId, (int?)null), cancellationToken);

        return true;
    }

    /// <summary>
    /// Reads and checks Discord channel, mention and text. Only channels and roles that the bot offers are accepted.
    /// </summary>
    /// <param name="input">Input</param>
    /// <param name="values">Values to store; only complete when there is no error</param>
    /// <returns>Errors</returns>
    private TwitchNotificationErrors Validate(TwitchNotificationInput input, out (ulong DiscordChannelId, TwitchMention Mention, ulong? MentionRoleId, string Text) values)
    {
        // A browser sends other line breaks than it counts.
        var text = (input.Text ?? string.Empty).ReplaceLineEndings("\n");

        var channelId = ParseId(input.DiscordChannelId);
        var (mention, roleId) = input.Mention switch
                                {
                                    TwitchNotificationInput.MentionNobody => (TwitchMention.None, null),
                                    TwitchNotificationInput.MentionEveryone => (TwitchMention.Everyone, null),
                                    _ => (TwitchMention.Role, ParseId(input.Mention))
                                };

        var errors = ValidateText(text);

        values = (channelId ?? 0, mention, roleId, text);

        if (_directoryProvider.GetDirectory() is not { } directory)
        {
            return errors | TwitchNotificationErrors.ServerNotAvailable;
        }

        if (directory.Channels.Any(channel => channel.Id == channelId) == false)
        {
            errors |= TwitchNotificationErrors.InvalidDiscordChannel;
        }

        if (mention == TwitchMention.Role && directory.Roles.Any(role => role.Id == roleId) == false)
        {
            errors |= TwitchNotificationErrors.InvalidMention;
        }

        return errors;
    }

    /// <summary>
    /// Looks up the Twitch channel of a new notification
    /// </summary>
    /// <param name="channel">Name or address of the channel</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Errors, and the channel when there is none</returns>
    private async Task<(TwitchNotificationErrors Errors, TwitchUser? User)> FindChannelAsync(string? channel, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(channel))
        {
            return (TwitchNotificationErrors.MissingChannel, null);
        }

        if (TwitchChannelName.TryParse(channel, out var login) == false)
        {
            return (TwitchNotificationErrors.InvalidChannel, null);
        }

        if (await _settingsService.GetCredentialsAsync(cancellationToken) is not { } credentials)
        {
            return (TwitchNotificationErrors.MissingCredentials, null);
        }

        TwitchUser? user;

        try
        {
            user = await _client.GetUserAsync(credentials, login, cancellationToken);
        }
        catch (TwitchCredentialsRejectedException)
        {
            return (TwitchNotificationErrors.RejectedCredentials, null);
        }
        catch (TwitchApiException exception)
        {
            _logger.LogWarning(exception, "A Twitch channel could not be looked up.");

            return (TwitchNotificationErrors.TwitchNotAvailable, null);
        }

        if (user == null)
        {
            return (TwitchNotificationErrors.UnknownChannel, null);
        }

        // The login name can change, the ID cannot.
        return await _context.TwitchNotifications.AnyAsync(notification => notification.TwitchUserId == user.Id, cancellationToken)
                   ? (TwitchNotificationErrors.AlreadyConfigured, null)
                   : (TwitchNotificationErrors.None, user);
    }

    #endregion // Methods
}