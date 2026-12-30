using Microsoft.AspNetCore.Components;

using Pengu.Infrastructure.Database;

namespace Pengu.Features.Twitch;

/// <summary>
/// List of the observed channels that are live
/// </summary>
public partial class LiveChannels
{
    #region Fields

    /// <summary>
    /// Channels, or <see langword="null"/> while they are loaded
    /// </summary>
    private IReadOnlyList<TwitchLiveChannel>? _channels;

    /// <summary>
    /// Value indicating whether the database is not available
    /// </summary>
    private bool _isNotAvailable;

    #endregion // Fields

    #region Properties

    /// <summary>
    /// Reads the channels
    /// </summary>
    [Inject]
    public required TwitchNotificationService NotificationService { get; set; }

    /// <summary>
    /// Logger
    /// </summary>
    [Inject]
    public required ILogger<LiveChannels> Logger { get; set; }

    /// <summary>
    /// HTTP context of the request
    /// </summary>
    [CascadingParameter]
    public required HttpContext HttpContext { get; set; }

    #endregion // Properties

    #region ComponentBase

    /// <inheritdoc/>
    protected override async Task OnInitializedAsync()
    {
        try
        {
            _channels = await NotificationService.GetLiveChannelsAsync(HttpContext.RequestAborted);
        }
        catch (Exception exception) when (DatabaseFailures.FindTransient(exception) is { } failure)
        {
            // The overview shows the other states exactly when something does not work.
            _isNotAvailable = true;

            Logger.LogWarning("The live channels cannot be read: {Reason}", failure.Message);
        }
    }

    #endregion // ComponentBase
}