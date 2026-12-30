using System.Globalization;
using System.Linq.Expressions;

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;

using Pengu.Infrastructure.Bot;

namespace Pengu.Features.Twitch;

/// <summary>
/// Page to add or edit a notification
/// </summary>
public partial class NotificationEditor
{
    #region Constants

    /// <summary>
    /// Placeholders that a text can contain
    /// </summary>
    private const string PlaceholderText = $"{TwitchAnnouncementText.StreamerPlaceholder}, {TwitchAnnouncementText.TitlePlaceholder}, {TwitchAnnouncementText.GamePlaceholder} and {TwitchAnnouncementText.UrlPlaceholder}";

    #endregion // Constants

    #region Fields

    /// <summary>
    /// State of the form, or <see langword="null"/> while the notification is loaded and when it does not exist
    /// </summary>
    private EditContext? _editContext;

    /// <summary>
    /// Stored notification, or <see langword="null"/> for a new one and for one that was deleted meanwhile
    /// </summary>
    private TwitchNotification? _notification;

    /// <summary>
    /// Discord channels and roles, or <see langword="null"/> when they are not available
    /// </summary>
    private ServerDirectory? _directory;

    #endregion // Fields

    #region Properties

    /// <summary>
    /// Reads and saves the notification
    /// </summary>
    [Inject]
    public required TwitchNotificationService NotificationService { get; set; }

    /// <summary>
    /// Provides the Discord channels and roles
    /// </summary>
    [Inject]
    public required ServerDirectoryProvider DirectoryProvider { get; set; }

    /// <summary>
    /// Leads to the list after saving
    /// </summary>
    [Inject]
    public required NavigationManager NavigationManager { get; set; }

    /// <summary>
    /// HTTP context of the request
    /// </summary>
    [CascadingParameter]
    public required HttpContext HttpContext { get; set; }

    /// <summary>
    /// ID of the notification, or <see langword="null"/> for a new one
    /// </summary>
    [Parameter]
    public int? Id { get; set; }

    /// <summary>
    /// Input of the form
    /// </summary>
    [SupplyParameterFromForm]
    public TwitchNotificationInput? Input { get; set; }

    /// <summary>
    /// Title of the page
    /// </summary>
    private string Title => Id == null
                                ? "Add Twitch channel"
                                : "Edit notification";

    /// <summary>
    /// Discord channels to select
    /// </summary>
    private IEnumerable<(string Value, string Label)> ChannelOptions => [
                                                                            (string.Empty, "Select a channel"),
                                                                            .. (_directory?.Channels ?? []).Select(channel => (FormatId(channel.Id), GetLabel(channel)))
                                                                        ];

    /// <summary>
    /// Mentions to select
    /// </summary>
    private IEnumerable<(string Value, string Label)> MentionOptions => [
                                                                            (string.Empty, "Select a mention"),
                                                                            (TwitchNotificationInput.MentionNobody, "Nobody"),
                                                                            (TwitchNotificationInput.MentionEveryone, "@everyone"),
                                                                            .. (_directory?.Roles ?? []).Select(role => (FormatId(role.Id), $"@{role.Name}"))
                                                                        ];

    #endregion // Properties

    #region Methods

    /// <summary>
    /// Formats an ID as the value of an option
    /// </summary>
    /// <param name="id">ID</param>
    /// <returns>Value</returns>
    private static string FormatId(ulong id)
    {
        return id.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Describes a Discord channel with the permission that every announcement needs and the bot lacks
    /// </summary>
    /// <param name="channel">Channel</param>
    /// <returns>Label</returns>
    private static string GetLabel(ServerChannel channel)
    {
        var label = channel.CategoryName == null
                        ? $"#{channel.Name}"
                        : $"#{channel.Name} ({channel.CategoryName})";

        return TwitchPermissionCheck.FindMissing(channel, TwitchMention.None, null) is { } permission
                   ? $"{label} – missing permission: {permission}"
                   : label;
    }

    /// <summary>
    /// Saves the input and opens the list, or shows what is wrong
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task SaveAsync()
    {
        var errors = Id is { } id
                         ? await NotificationService.UpdateAsync(id, Input!, HttpContext.RequestAborted)
                         : await NotificationService.AddAsync(Input!, HttpContext.RequestAborted);

        if (errors == TwitchNotificationErrors.None)
        {
            NavigationManager.NavigateTo(Notifications.Address);
        }
        else
        {
            ShowErrors(errors);
        }
    }

    /// <summary>
    /// Shows a message for every error at its field
    /// </summary>
    /// <param name="errors">Errors</param>
    private void ShowErrors(TwitchNotificationErrors errors)
    {
        var input = Input!;
        var messages = new ValidationMessageStore(_editContext!);

        Show(() => input.Channel!, TwitchNotificationErrors.MissingChannel, "Enter the name or the address of a Twitch channel.");
        Show(() => input.Channel!, TwitchNotificationErrors.InvalidChannel, "Enter the name as it appears in the address of the channel, for example https://www.twitch.tv/name.");
        Show(() => input.Channel!, TwitchNotificationErrors.UnknownChannel, "Twitch does not know this channel.");
        Show(() => input.Channel!, TwitchNotificationErrors.AlreadyConfigured, "This channel is already configured.");
        Show(() => input.Channel!, TwitchNotificationErrors.MissingCredentials, "The Twitch credentials are missing.");
        Show(() => input.Channel!, TwitchNotificationErrors.RejectedCredentials, "Twitch rejected the credentials. Check them in the settings.");
        Show(() => input.Channel!, TwitchNotificationErrors.TwitchNotAvailable, "The channel could not be looked up, because Twitch did not answer. Try again later.");
        Show(() => input.DiscordChannelId!, TwitchNotificationErrors.ServerNotAvailable, "The channels and roles are not available, because the bot is not connected to the server.");
        Show(() => input.DiscordChannelId!, TwitchNotificationErrors.InvalidDiscordChannel, "Select a Discord channel.");
        Show(() => input.Mention!, TwitchNotificationErrors.InvalidMention, "Select who is mentioned.");
        Show(() => input.Text!, TwitchNotificationErrors.MissingText, "Enter the text of the announcement.");
        Show(() => input.Text!, TwitchNotificationErrors.TextTooLong, $"The text can have at most {TwitchAnnouncementText.MaximumLength} characters.");

        if (errors.HasFlag(TwitchNotificationErrors.UnknownPlaceholder))
        {
            foreach (var placeholder in TwitchAnnouncementText.FindUnknownPlaceholders(input.Text!))
            {
                messages.Add(() => input.Text!, $"Unknown placeholder: {placeholder}. Available are {PlaceholderText}.");
            }
        }

        _editContext!.NotifyValidationStateChanged();

        void Show(Expression<Func<object>> field, TwitchNotificationErrors error, string message)
        {
            if (errors.HasFlag(error))
            {
                messages.Add(field, message);
            }
        }
    }

    #endregion // Methods

    #region ComponentBase

    /// <inheritdoc/>
    protected override async Task OnInitializedAsync()
    {
        if (Id is { } id)
        {
            _notification = await NotificationService.FindAsync(id, HttpContext.RequestAborted);

            // The form has to exist for a submitted input, and saving a notification that was deleted meanwhile is no failure.
            if (_notification == null && HttpMethods.IsPost(HttpContext.Request.Method) == false)
            {
                NavigationManager.NotFound();

                return;
            }
        }

        _directory = DirectoryProvider.GetDirectory();
        Input ??= _notification == null
                      ? new TwitchNotificationInput
                        {
                            Mention = TwitchNotificationInput.MentionNobody,
                            Text = TwitchAnnouncementText.Default
                        }
                      : TwitchNotificationInput.Create(_notification);
        _editContext = new EditContext(Input);
    }

    #endregion // ComponentBase
}