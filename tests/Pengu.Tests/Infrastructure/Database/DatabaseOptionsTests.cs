using Microsoft.Extensions.Options;

using Pengu.Infrastructure.Database;
using Pengu.Tests.Hosting;

namespace Pengu.Tests.Infrastructure.Database;

/// <summary>
/// Tests the validation of <see cref="DatabaseOptions"/>
/// </summary>
public class DatabaseOptionsTests
{
    #region Methods

    /// <summary>
    /// The application does not start without a connection string and names the missing variable
    /// </summary>
    /// <param name="connectionString">Configured connection string</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public async Task MissingConnectionStringStopsApplication(string connectionString)
    {
        var exception = await Assert.ThrowsAsync<OptionsValidationException>(() => PenguEntryPoint.RunAsync(connectionString));

        Assert.Equal("The environment variable ConnectionStrings__Database is not set.", exception.Message);
    }

    /// <summary>
    /// The application does not start with a malformed connection string and does not reveal any part of it, because a
    /// password with a semicolon continues as a separate setting and a host written as in a URL contains the password
    /// </summary>
    /// <param name="connectionString">Configured connection string</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData("Host=127.0.0.1;Port=1;Username=pengu;Password=ab;secretrest=1")]
    [InlineData("Host=127.0.0.1;Port=1;Username=pengu;Password=ab;secretrest")]
    [InlineData("Host=127.0.0.1;Username=pengu;Password=ab;Port=secretrest")]
    [InlineData("Host=pengu:secretrest@database;Database=pengu")]
    [InlineData("Host=127.0.0.1:1,pengu:secretrest@database;Database=pengu")]
    [InlineData("Username=pengu;Password=secretrest")]
    public async Task MalformedConnectionStringIsNotRevealed(string connectionString)
    {
        var exception = await Assert.ThrowsAnyAsync<Exception>(() => PenguEntryPoint.RunAsync(connectionString));

        // The host logs the whole exception including the inner ones.
        Assert.DoesNotContain("secretrest", exception.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.IsType<OptionsValidationException>(exception);
        Assert.Contains("ConnectionStrings__Database", exception.Message, StringComparison.Ordinal);
    }

    #endregion // Methods
}