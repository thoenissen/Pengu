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
    /// The page shows the state of the bot
    /// </summary>
    [Fact]
    public void ShowsBotStatus()
    {
        Services.AddSingleton<Discord.WebSocket.DiscordSocketClient>();
        Services.AddSingleton<BotStatusProvider>();

        var component = Render<Home>();

        Assert.Equal("Overview", component.Find("h1").TextContent);
        Assert.Equal("Disconnected", component.Find("#bot-status").TextContent);
    }

    #endregion // Methods
}