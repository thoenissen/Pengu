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

        Assert.Contains("ConnectionStrings__Database", exception.Message, StringComparison.Ordinal);
    }

    #endregion // Methods
}