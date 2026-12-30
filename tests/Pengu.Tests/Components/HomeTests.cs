using Bunit;

using Microsoft.Extensions.DependencyInjection;

using Pengu.Components.Pages;
using Pengu.Features.Twitch;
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
        ComponentFactories.AddStub<LiveChannels>();
        Services.AddSingleton<Discord.WebSocket.DiscordSocketClient>();
        Services.AddSingleton<BotStatusProvider>();
        Services.AddSingleton<TwitchConnection>();

        var component = Render<Home>();

        Assert.Equal("Overview", component.Find("h1").TextContent);
        Assert.Equal("Disconnected", component.Find("#bot-status").TextContent);
    }

    /// <summary>
    /// The page shows the state of the connection to Twitch
    /// </summary>
    /// <param name="status">State</param>
    /// <param name="expected">Expected text</param>
    [Theory]
    [InlineData(TwitchConnectionStatus.NotConfigured, "Not configured")]
    [InlineData(TwitchConnectionStatus.CredentialsRejected, "Credentials rejected")]
    [InlineData(TwitchConnectionStatus.Connecting, "Connecting")]
    [InlineData(TwitchConnectionStatus.Connected, "Connected")]
    [InlineData(TwitchConnectionStatus.Disconnected, "Disconnected")]
    public void ShowsTwitchStatus(TwitchConnectionStatus status, string expected)
    {
        ComponentFactories.AddStub<LiveChannels>();
        Services.AddSingleton<Discord.WebSocket.DiscordSocketClient>();
        Services.AddSingleton<BotStatusProvider>();
        Services.AddSingleton(new TwitchConnection
                              {
                                  Status = status
                              });

        Assert.Equal(expected, Render<Home>().Find("#twitch-status").TextContent);
    }

    #endregion // Methods
}