using Microsoft.Extensions.Options;

using Pengu.Infrastructure.Hosting;

namespace Pengu.Tests.Hosting;

/// <summary>
/// Tests <see cref="RequiredSettingsValidator"/>
/// </summary>
public class RequiredSettingsTests
{
    #region Methods

    /// <summary>
    /// The application does not start without the required settings and names all of them in one message
    /// </summary>
    /// <param name="value">Value of every setting</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public async Task MissingSettingsAreNamedInOneMessage(string value)
    {
        var exception = await Assert.ThrowsAsync<OptionsValidationException>(() => PenguEntryPoint.RunAsync(value, value, value, value));

        Assert.Equal("The following required environment variables are not set: ConnectionStrings__Database, Discord__Token, Discord__ServerId, Discord__ClientSecret.",
                     Assert.Single(exception.Failures));
    }

    /// <summary>
    /// Only the missing setting is named
    /// </summary>
    /// <param name="connectionString">Connection string of the database</param>
    /// <param name="token">Token of the bot</param>
    /// <param name="serverId">ID of the server</param>
    /// <param name="clientSecret">OAuth2 client secret</param>
    /// <param name="variable">Missing variable</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData("", "token", "1", "secret", "ConnectionStrings__Database")]
    [InlineData(PenguApplicationFactory.UnreachableConnectionString, "", "1", "secret", "Discord__Token")]
    [InlineData(PenguApplicationFactory.UnreachableConnectionString, "token", "", "secret", "Discord__ServerId")]
    [InlineData(PenguApplicationFactory.UnreachableConnectionString, "token", "1", "", "Discord__ClientSecret")]
    public async Task OnlyMissingSettingIsNamed(string connectionString, string token, string serverId, string clientSecret, string variable)
    {
        var exception = await Assert.ThrowsAsync<OptionsValidationException>(() => PenguEntryPoint.RunAsync(connectionString, token, serverId, clientSecret));

        Assert.Equal($"The following required environment variables are not set: {variable}.", exception.Message);
    }

    #endregion // Methods
}