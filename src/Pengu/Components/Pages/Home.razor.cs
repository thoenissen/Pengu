using Microsoft.AspNetCore.Components;

using Pengu.Features.Twitch;
using Pengu.Infrastructure.Bot;

namespace Pengu.Components.Pages;

/// <summary>
/// Overview page with the state of the bot and of the connection to Twitch, and the channels that are live
/// </summary>
public partial class Home
{
    #region Properties

    /// <summary>
    /// Provides the state of the bot
    /// </summary>
    [Inject]
    public required BotStatusProvider BotStatusProvider { get; set; }

    /// <summary>
    /// Provides the state of the connection to Twitch
    /// </summary>
    [Inject]
    public required TwitchConnection TwitchConnection { get; set; }

    /// <summary>
    /// Text that describes the state of the bot
    /// </summary>
    private string BotStatusText => BotStatusProvider.GetStatus() switch
                                    {
                                        BotStatus.Connecting => "Connecting",
                                        BotStatus.Connected => "Connected",
                                        _ => "Disconnected"
                                    };

    /// <summary>
    /// Text that describes the state of the connection to Twitch
    /// </summary>
    private string TwitchStatusText => TwitchConnection.Status switch
                                       {
                                           TwitchConnectionStatus.NotConfigured => "Not configured",
                                           TwitchConnectionStatus.CredentialsRejected => "Credentials rejected",
                                           TwitchConnectionStatus.Connecting => "Connecting",
                                           TwitchConnectionStatus.Connected => "Connected",
                                           _ => "Disconnected"
                                       };

    #endregion // Properties
}