using Microsoft.Extensions.Options;

using Pengu.Infrastructure.Bot;
using Pengu.Tests.Hosting;

namespace Pengu.Tests.Infrastructure.Bot;

/// <summary>
/// Tests the validation of <see cref="DiscordOptions"/>
/// </summary>
public class DiscordOptionsTests
{
    #region Methods

    /// <summary>
    /// The application does not start with a malformed server ID and names the variable
    /// </summary>
    /// <param name="serverId">Configured server ID</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("server")]
    [InlineData("99999999999999999999999")]
    public async Task MalformedServerIdStopsApplication(string serverId)
    {
        var exception = await Assert.ThrowsAsync<OptionsValidationException>(() => PenguEntryPoint.RunAsync(PenguApplicationFactory.UnreachableConnectionString, serverId: serverId));

        Assert.Contains("Discord__ServerId", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The application does not start with a malformed token and does not reveal it
    /// </summary>
    /// <param name="token">Configured token</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData("\"secretrest")]
    [InlineData("\"secretrest\"")]
    [InlineData("secretrest\n")]
    [InlineData("Bot secretrest")]
    [InlineData("secretrest\u00e4")]
    public async Task MalformedTokenIsNotRevealed(string token)
    {
        var exception = await Assert.ThrowsAnyAsync<Exception>(() => PenguEntryPoint.RunAsync(PenguApplicationFactory.UnreachableConnectionString, token: token));

        // The host logs the whole exception including the inner ones.
        Assert.DoesNotContain("secretrest", exception.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.IsType<OptionsValidationException>(exception);
        Assert.Contains("Discord__Token", exception.Message, StringComparison.Ordinal);
    }

    #endregion // Methods
}