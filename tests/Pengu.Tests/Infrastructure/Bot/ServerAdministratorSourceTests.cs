using System.Net;

using Discord;
using Discord.Net;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Pengu.Infrastructure.Bot;

namespace Pengu.Tests.Infrastructure.Bot;

/// <summary>
/// Tests for <see cref="ServerAdministratorSource"/>
/// </summary>
public class ServerAdministratorSourceTests
{
    #region Methods

    /// <summary>
    /// Only the owner and members with the <i>Administrator</i> permission are administrators
    /// </summary>
    /// <param name="userId">ID of the user</param>
    /// <param name="expected">Expected result</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(DiscordRestClientStub.OwnerId, true)]
    [InlineData(DiscordRestClientStub.AdministratorId, true)]
    [InlineData(DiscordRestClientStub.ManagerId, false)]
    [InlineData(DiscordRestClientStub.MemberId, false)]
    [InlineData(DiscordRestClientStub.StrangerId, false)]
    public async Task PermissionDecides(ulong userId, bool expected)
    {
        Assert.Equal(expected, await IsAdministratorAsync(new DiscordRestClientStub(), userId));
    }

    /// <summary>
    /// The permission can come from the role for everybody
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task PermissionOfEveryoneCounts()
    {
        var discord = new DiscordRestClientStub
                      {
                          EveryonePermissions = GuildPermission.Administrator
                      };

        Assert.True(await IsAdministratorAsync(discord, DiscordRestClientStub.MemberId));
    }

    /// <summary>
    /// Nobody is an administrator of a server that the bot is not a member of
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task UnknownServerHasNoAdministrators()
    {
        Assert.False(await IsAdministratorAsync(new DiscordRestClientStub(), DiscordRestClientStub.OwnerId, DiscordRestClientStub.ServerId + 1));
    }

    /// <summary>
    /// A failed request is not repeated, which Discord.Net would do without a delay by default
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task BadGatewayIsNotRepeated()
    {
        var discord = new DiscordRestClientStub
                      {
                          FailureStatus = HttpStatusCode.BadGateway
                      };

        await Assert.ThrowsAsync<HttpException>(() => IsAdministratorAsync(discord, DiscordRestClientStub.OwnerId));

        Assert.Single(discord.Requests, request => request.Endpoint.StartsWith("guilds/", StringComparison.Ordinal));
    }

    /// <summary>
    /// Asks a new source
    /// </summary>
    /// <param name="discord">REST API of Discord</param>
    /// <param name="userId">ID of the user</param>
    /// <param name="serverId">ID of the configured server</param>
    /// <returns><see langword="true"/> when the user is an administrator</returns>
    private static async Task<bool> IsAdministratorAsync(DiscordRestClientStub discord, ulong userId, ulong serverId = DiscordRestClientStub.ServerId)
    {
        await using (var client = await discord.CreateClientAsync())
        {
            var options = Options.Create(new DiscordOptions
                                         {
                                             ServerId = serverId
                                         });
            var source = new ServerAdministratorSource(client, options, NullLogger<ServerAdministratorSource>.Instance);

            return await source.IsAdministratorAsync(userId, TestContext.Current.CancellationToken);
        }
    }

    #endregion // Methods
}