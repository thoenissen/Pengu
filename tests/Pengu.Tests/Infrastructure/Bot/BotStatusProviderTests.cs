using Discord.WebSocket;

using Pengu.Infrastructure.Bot;

namespace Pengu.Tests.Infrastructure.Bot;

/// <summary>
/// Tests for <see cref="BotStatusProvider"/>
/// </summary>
public class BotStatusProviderTests
{
    #region Methods

    /// <summary>
    /// A client that was not started is disconnected
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task UnstartedClientIsDisconnected()
    {
        await using (var client = new DiscordSocketClient())
        {
            Assert.Equal(BotStatus.Disconnected, new BotStatusProvider(client).GetStatus());
        }
    }

    #endregion // Methods
}