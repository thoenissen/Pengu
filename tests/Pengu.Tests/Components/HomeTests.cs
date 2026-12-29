using Bunit;

using Microsoft.Extensions.DependencyInjection;

using Pengu.Components.Pages;
using Pengu.Infrastructure.Bot;

namespace Pengu.Tests.Components;

/// <summary>
/// Tests for the <see cref="Home"/> page
/// </summary>
public class HomeTests : BunitContext
{
    #region Methods

    /// <summary>
    /// The page shows that the bot is not configured when there is no token
    /// </summary>
    [Fact]
    public void ShowsBotStatus()
    {
        Services.AddLocalization();
        Services.AddOptions<DiscordOptions>();
        Services.AddSingleton<Discord.WebSocket.DiscordSocketClient>();
        Services.AddSingleton<BotStatusProvider>();

        var component = Render<Home>();

        Assert.Equal("Not configured", component.Find("#bot-status").TextContent);
    }

    #endregion // Methods
}