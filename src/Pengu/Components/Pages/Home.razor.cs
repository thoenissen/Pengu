using Microsoft.AspNetCore.Components;

using Pengu.Infrastructure.Bot;

namespace Pengu.Components.Pages;

/// <summary>
/// Start page with the state of the bot
/// </summary>
public partial class Home
{
    #region Properties

    /// <summary>
    /// Provides the state of the bot
    /// </summary>
    [Inject]
    public required BotStatusProvider BotStatusProvider { get; set; }

    #endregion // Properties
}