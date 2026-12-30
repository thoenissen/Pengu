using Microsoft.AspNetCore.Components;

using Pengu.Infrastructure.Bot;

namespace Pengu.Features.Twitch;

/// <summary>
/// Page that lists the notifications, pauses, resumes and deletes them and sends test messages
/// </summary>
public partial class Notifications
{
    #region Constants

    /// <summary>
    /// Address of the page
    /// </summary>
    public const string Address = "/twitch";

    /// <summary>
    /// Name of the form that contains the buttons of all notifications
    /// </summary>
    private const string FormName = "notifications";

    #endregion // Constants

    #region Fields

    /// <summary>
    /// Notifications, or <see langword="null"/> while they are loaded
    /// </summary>
    private IReadOnlyList<TwitchNotification>? _notifications;

    /// <summary>
    /// Discord channels and roles, or <see langword="null"/> when they are not available
    /// </summary>
    private ServerDirectory? _directory;

    /// <summary>
    /// Value indicating whether the Twitch credentials are set
    /// </summary>
    private bool _hasCredentials;

    #endregion // Fields

    #region Properties

    /// <summary>
    /// Reads and changes the notifications
    /// </summary>
    [Inject]
    public required TwitchNotificationService NotificationService { get; set; }

    /// <summary>
    /// Sends the test messages
    /// </summary>
    [Inject]
    public required TwitchAnnouncer Announcer { get; set; }

    /// <summary>
    /// Reads the Twitch credentials
    /// </summary>
    [Inject]
    public required TwitchSettingsService SettingsService { get; set; }

    /// <summary>
    /// Provides the Discord channels and roles
    /// </summary>
    [Inject]
    public required ServerDirectoryProvider DirectoryProvider { get; set; }

    /// <summary>
    /// Leads back to the page after an action
    /// </summary>
    [Inject]
    public required NavigationManager NavigationManager { get; set; }

    /// <summary>
    /// HTTP context of the request
    /// </summary>
    [CascadingParameter]
    public required HttpContext HttpContext { get; set; }

    /// <summary>
    /// ID of the notification to pause
    /// </summary>
    [SupplyParameterFromForm(FormName = FormName)]
    public int? PauseId { get; set; }

    /// <summary>
    /// ID of the notification to resume
    /// </summary>
    [SupplyParameterFromForm(FormName = FormName)]
    public int? ResumeId { get; set; }

    /// <summary>
    /// ID of the notification for which a test message is sent
    /// </summary>
    [SupplyParameterFromForm(FormName = FormName)]
    public int? TestId { get; set; }

    /// <summary>
    /// ID of the notification to delete
    /// </summary>
    [SupplyParameterFromForm(FormName = FormName)]
    public int? DeleteId { get; set; }

    #endregion // Properties

    #region Methods

    /// <summary>
    /// Executes the action of the button and opens the page again
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task ApplyAsync()
    {
        if (PauseId is { } pauseId)
        {
            await NotificationService.SetPausedAsync(pauseId, true, HttpContext.RequestAborted);
        }
        else if (ResumeId is { } resumeId)
        {
            await NotificationService.SetPausedAsync(resumeId, false, HttpContext.RequestAborted);
        }
        else if (TestId is { } testId)
        {
            // The result is stored before the page is opened again, so it shows a failure.
            await Announcer.SendTestAsync(testId, HttpContext.RequestAborted);
        }
        else if (DeleteId is { } deleteId)
        {
            await NotificationService.DeleteAsync(deleteId, HttpContext.RequestAborted);
        }

        NavigationManager.NavigateTo(Address);
    }

    /// <summary>
    /// Finds the Discord channel of a notification
    /// </summary>
    /// <param name="notification">Notification</param>
    /// <returns>Channel, or <see langword="null"/> when it is not available</returns>
    private ServerChannel? FindChannel(TwitchNotification notification)
    {
        return _directory?.Channels.FirstOrDefault(channel => channel.Id == notification.DiscordChannelId);
    }

    /// <summary>
    /// Finds the mentioned role of a notification
    /// </summary>
    /// <param name="notification">Notification</param>
    /// <returns>Role, or <see langword="null"/> when there is none or it is not available</returns>
    private ServerRole? FindRole(TwitchNotification notification)
    {
        return _directory?.Roles.FirstOrDefault(role => role.Id == notification.MentionRoleId);
    }

    /// <summary>
    /// Describes the Discord channel of a notification
    /// </summary>
    /// <param name="notification">Notification</param>
    /// <returns>Text</returns>
    private string GetChannelText(TwitchNotification notification)
    {
        return FindChannel(notification) is { } channel
                   ? $"#{channel.Name}"
                   : "Unknown";
    }

    /// <summary>
    /// Describes who is mentioned
    /// </summary>
    /// <param name="notification">Notification</param>
    /// <returns>Text</returns>
    private string GetMentionText(TwitchNotification notification)
    {
        return notification.Mention switch
               {
                   TwitchMention.None => "Nobody",
                   TwitchMention.Everyone => "@everyone",
                   _ => FindRole(notification) is { } role ? $"@{role.Name}" : "Unknown role"
               };
    }

    /// <summary>
    /// Describes what prevents the announcements of a notification. Without the lists nothing is known about it.
    /// </summary>
    /// <param name="notification">Notification</param>
    /// <returns>Warnings</returns>
    private IEnumerable<string> GetWarnings(TwitchNotification notification)
    {
        if (_directory == null)
        {
            yield break;
        }

        var role = FindRole(notification);

        if (FindChannel(notification) is not { } channel)
        {
            yield return "The Discord channel does not exist anymore. Select another one.";
        }
        else if (TwitchPermissionCheck.FindMissing(channel, notification.Mention, role) is { } permission)
        {
            yield return $"The bot lacks the permission {permission} in this Discord channel.";
        }

        if (notification.Mention == TwitchMention.Role && role == null)
        {
            yield return "The mentioned role does not exist anymore. Select another one.";
        }
    }

    #endregion // Methods

    #region ComponentBase

    /// <inheritdoc/>
    protected override async Task OnInitializedAsync()
    {
        _directory = DirectoryProvider.GetDirectory();
        _hasCredentials = await SettingsService.GetCredentialsAsync(HttpContext.RequestAborted) != null;
        _notifications = await NotificationService.GetAllAsync(HttpContext.RequestAborted);
    }

    #endregion // ComponentBase
}