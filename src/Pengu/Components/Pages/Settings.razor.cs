using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;

using Pengu.Features.Twitch;

namespace Pengu.Components.Pages;

/// <summary>
/// Page to edit the settings that are stored in the database
/// </summary>
public partial class Settings
{
    #region Fields

    /// <summary>
    /// State of the form
    /// </summary>
    private EditContext? _editContext;

    /// <summary>
    /// Stored settings, or <see langword="null"/> while they are loaded
    /// </summary>
    private TwitchSettingsStatus? _status;

    /// <summary>
    /// Value indicating whether the request saved the settings
    /// </summary>
    private bool _isSaved;

    /// <summary>
    /// Result of the check after saving
    /// </summary>
    private TwitchCredentialsCheckResult _checkResult;

    #endregion // Fields

    #region Properties

    /// <summary>
    /// Reads and saves the Twitch settings
    /// </summary>
    [Inject]
    public required TwitchSettingsService TwitchSettingsService { get; set; }

    /// <summary>
    /// Checks the saved credentials
    /// </summary>
    [Inject]
    public required TwitchCredentialsCheckService TwitchCredentialsCheckService { get; set; }

    /// <summary>
    /// HTTP context of the request
    /// </summary>
    [CascadingParameter]
    public required HttpContext HttpContext { get; set; }

    /// <summary>
    /// Input of the form
    /// </summary>
    [SupplyParameterFromForm]
    public SettingsInput? Input { get; set; }

    /// <summary>
    /// Text that describes whether a client secret is stored
    /// </summary>
    private string ClientSecretStatusText => _status?.IsClientSecretSet == true
                                                 ? "A client secret is set. Leave the field empty to keep it."
                                                 : "No client secret is set.";

    /// <summary>
    /// Text that describes the result of the check
    /// </summary>
    private string CheckResultText => _checkResult switch
                                      {
                                          TwitchCredentialsCheckResult.Accepted => "Twitch accepted the credentials.",
                                          TwitchCredentialsCheckResult.Rejected => "Twitch rejected the credentials. Check the client ID and the client secret.",
                                          _ => "The credentials could not be checked, because Twitch did not answer."
                                      };

    #endregion // Properties

    #region Methods

    /// <summary>
    /// Saves the input and checks it at Twitch, or shows what is missing
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task SaveAsync()
    {
        var input = Input!;
        var errors = await TwitchSettingsService.SaveAsync(input.ClientId, input.ClientSecret, HttpContext.RequestAborted);

        if (errors == TwitchSettingsErrors.None)
        {
            _isSaved = true;
            _status = await TwitchSettingsService.GetStatusAsync(HttpContext.RequestAborted);
            input.ClientId = _status.ClientId;
            _checkResult = await TwitchCredentialsCheckService.CheckAsync(HttpContext.RequestAborted);

            return;
        }

        var messages = new ValidationMessageStore(_editContext!);

        if (errors.HasFlag(TwitchSettingsErrors.MissingClientId))
        {
            messages.Add(() => input.ClientId!, "Enter the client ID.");
        }

        if (errors.HasFlag(TwitchSettingsErrors.MissingClientSecret))
        {
            messages.Add(() => input.ClientSecret!, "Enter the client secret.");
        }

        _editContext!.NotifyValidationStateChanged();
    }

    #endregion // Methods

    #region ComponentBase

    /// <inheritdoc/>
    protected override async Task OnInitializedAsync()
    {
        _status = await TwitchSettingsService.GetStatusAsync(HttpContext.RequestAborted);

        Input ??= new SettingsInput
                  {
                      ClientId = _status.ClientId
                  };
        _editContext = new EditContext(Input);
    }

    #endregion // ComponentBase
}