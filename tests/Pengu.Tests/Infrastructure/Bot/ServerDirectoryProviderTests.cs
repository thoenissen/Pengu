using Microsoft.Extensions.DependencyInjection;

using Pengu.Infrastructure.Bot;
using Pengu.Tests.Features.Twitch;
using Pengu.Tests.Hosting;

namespace Pengu.Tests.Infrastructure.Bot;

/// <summary>
/// Tests <see cref="ServerDirectoryProvider"/> with the real Discord client against a replaced gateway
/// </summary>
public sealed class ServerDirectoryProviderTests : IAsyncDisposable
{
    #region Fields

    /// <summary>
    /// Factory of the application under test
    /// </summary>
    private readonly PenguApplicationFactory _factory;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="ServerDirectoryProviderTests"/> class
    /// </summary>
    public ServerDirectoryProviderTests()
    {
        _factory = PenguApplicationFactory.CreateWithoutDatabase();
        _factory.RunsBot = true;
        _factory.Gateway.Server = new DiscordStubServer();
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// Threads, categories, voice, stage and forum channels are not offered. The other ones have the order of Discord: first
    /// the ones without a category, then by the category and the position.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task OnlyTextAndAnnouncementChannelsAreOffered()
    {
        var directory = await GetDirectoryAsync();

        Assert.Equal([
                         (DiscordStubServer.WelcomeId, "welcome", null),
                         (DiscordStubServer.RulesId, "rules", "Information"),
                         (DiscordStubServer.NewsId, "news", "Information"),
                         (DiscordStubServer.GeneralId, "general", "Community"),
                         (DiscordStubServer.HiddenId, "hidden", "Community")
                     ],
                     directory.Channels.Select(channel => (channel.Id, channel.Name, channel.CategoryName)));
    }

    /// <summary>
    /// All roles except the one for everybody are offered, the highest one first
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task RolesAreOffered()
    {
        var directory = await GetDirectoryAsync();

        Assert.Equal([
                         (DiscordStubServer.BotRoleId, "Pengu", false),
                         (DiscordStubServer.StaffRoleId, "Staff", false),
                         (DiscordStubServer.StreamsRoleId, "Streams", true)
                     ],
                     directory.Roles.Select(role => (role.Id, role.Name, role.IsMentionable)));
    }

    /// <summary>
    /// The permissions of the bot consider what a channel allows and denies
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task PermissionsBelongToChannel()
    {
        var permissions = (await GetDirectoryAsync()).Channels.ToDictionary(channel => channel.Id, channel => channel.Permissions);

        Assert.True(permissions[DiscordStubServer.GeneralId].ViewChannel);
        Assert.True(permissions[DiscordStubServer.GeneralId].SendMessages);
        Assert.False(permissions[DiscordStubServer.GeneralId].MentionEveryone);
        Assert.True(permissions[DiscordStubServer.NewsId].MentionEveryone);
        Assert.True(permissions[DiscordStubServer.RulesId].ViewChannel);
        Assert.False(permissions[DiscordStubServer.RulesId].SendMessages);
        Assert.False(permissions[DiscordStubServer.HiddenId].ViewChannel);
    }

    /// <summary>
    /// A channel that is deleted while the bot is running is not offered anymore
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task DeletedChannelDisappears()
    {
        Assert.Contains((await GetDirectoryAsync()).Channels, channel => channel.Id == DiscordStubServer.GeneralId);

        await _factory.Gateway.DeleteChannelAsync(DiscordStubServer.GeneralId);
        await TwitchApplication.WaitAsync(async () => (await GetDirectoryAsync()).Channels.All(channel => channel.Id != DiscordStubServer.GeneralId), "deleted channel");

        Assert.Equal(4, (await GetDirectoryAsync()).Channels.Count);
    }

    /// <summary>
    /// Without a connection there are no lists
    /// </summary>
    [Fact]
    public void NothingIsAvailableBeforeConnection()
    {
        _factory.RunsBot = false;

        Assert.Null(_factory.Services.GetRequiredService<ServerDirectoryProvider>().GetDirectory());
    }

    /// <summary>
    /// Waits for the server and reads its channels and roles
    /// </summary>
    /// <returns>Channels and roles</returns>
    private async Task<ServerDirectory> GetDirectoryAsync()
    {
        await _factory.WaitForServerAsync();

        return _factory.Services.GetRequiredService<ServerDirectoryProvider>().GetDirectory()!;
    }

    #endregion // Methods

    #region IAsyncDisposable

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await _factory.DisposeAsync();
    }

    #endregion // IAsyncDisposable
}