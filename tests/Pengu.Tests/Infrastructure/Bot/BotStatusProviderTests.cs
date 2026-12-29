using Discord.WebSocket;

using Microsoft.Extensions.Options;

using Pengu.Infrastructure.Bot;

namespace Pengu.Tests.Infrastructure.Bot;

/// <summary>
/// Tests for <see cref="BotStatusProvider"/>
/// </summary>
public class BotStatusProviderTests
{
    #region Methods

    /// <summary>
    /// The state distinguishes a missing token from a missing connection
    /// </summary>
    /// <param name="token">Configured token</param>
    /// <param name="expected">Expected state</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(null, BotStatus.NotConfigured)]
    [InlineData(" ", BotStatus.NotConfigured)]
    [InlineData("token", BotStatus.Disconnected)]
    public async Task StatusReflectsConfiguration(string? token, BotStatus expected)
    {
        await using (var client = new DiscordSocketClient())
        {
            var provider = new BotStatusProvider(client,
                                                 Options.Create(new DiscordOptions
                                                                {
                                                                    Token = token
                                                                }));

            Assert.Equal(expected, provider.GetStatus());
        }
    }

    #endregion // Methods
}