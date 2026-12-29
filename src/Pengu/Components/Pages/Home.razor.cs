using Microsoft.AspNetCore.Components;

using Pengu.Infrastructure.Bot;

namespace Pengu.Components.Pages;

/// <summary>
/// Overview page with the state of the bot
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
    /// Text that describes the state of the bot
    /// </summary>
    private string BotStatusText => BotStatusProvider.GetStatus() switch
                                    {
                                        BotStatus.Connecting => "Connecting",
                                        BotStatus.Connected => "Connected",
                                        _ => "Disconnected"
                                    };

    #endregion // Properties
}