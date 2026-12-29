using Discord.Interactions;

using Microsoft.Extensions.Localization;

using Pengu.Localization;

namespace Pengu.Features.General;

/// <summary>
/// Slash command to check whether the bot responds
/// </summary>
public sealed class PingModule : InteractionModuleBase<SocketInteractionContext>
{
    #region Fields

    /// <summary>
    /// Localized texts
    /// </summary>
    private readonly IStringLocalizer<SharedResources> _localizer;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="PingModule"/> class
    /// </summary>
    /// <param name="localizer">Localized texts</param>
    public PingModule(IStringLocalizer<SharedResources> localizer)
    {
        _localizer = localizer;
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// Replies with the latency of the connection to Discord
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [SlashCommand("ping", "Checks whether the bot responds")]
    public async Task PingAsync()
    {
        await RespondAsync(_localizer["PingReply", Context.Client.Latency], ephemeral: true);
    }

    #endregion // Methods
}