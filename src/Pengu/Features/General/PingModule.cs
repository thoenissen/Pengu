using Discord.Interactions;

namespace Pengu.Features.General;

/// <summary>
/// Slash command to check whether the bot responds
/// </summary>
public sealed class PingModule : InteractionModuleBase<SocketInteractionContext>
{
    #region Methods

    /// <summary>
    /// Replies with the latency of the connection to Discord
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [SlashCommand("ping", "Checks whether the bot responds")]
    public async Task PingAsync()
    {
        await RespondAsync($"Pong! Latency: {Context.Client.Latency} ms", ephemeral: true);
    }

    #endregion // Methods
}