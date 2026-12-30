using System.Globalization;

using Microsoft.EntityFrameworkCore;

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
    /// <param name="logger">Logger</param>
    public TwitchNotificationService(PenguDbContext context,
                                     TwitchSettingsService settingsService,
                                     TwitchApiClient client,
                                     ServerDirectoryProvider directoryProvider,
                                     TwitchSignals signals,
                                     ILogger<TwitchNotificationService> logger)
    {
        _context = context;
        _settingsService = settingsService;
        _client = client;
        _directoryProvider = directoryProvider;
        _signals = signals;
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
    /// Adds a notification. When a value is not valid, nothing is saved.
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

        _context.TwitchNotifications.Add(new TwitchNotification
                                         {
                                             TwitchUserId = user.Id,
                                             Login = user.Login,
                                             DisplayName = user.DisplayName,
                                             DiscordChannelId = values.DiscordChannelId,
                                             Mention = values.Mention,
                                             MentionRoleId = values.MentionRoleId,
                                             Text = values.Text
                                         });

        try
        {
            await _context.SaveChangesAsync(cancellationToken);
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
    /// Deletes a notification with its recorded streams. One that does not exist anymore is no failure.
    /// </summary>
    /// <param name="id">ID</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    public async Task DeleteAsync(int id, CancellationToken cancellationToken)
    {
        await _context.TwitchNotifications.Where(notification => notification.Id == id)
                                          .ExecuteDeleteAsync(cancellationToken);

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