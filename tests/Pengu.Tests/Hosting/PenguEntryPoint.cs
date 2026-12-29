using System.Reflection;

using Pengu.Infrastructure.Bot;
using Pengu.Infrastructure.Database;

namespace Pengu.Tests.Hosting;

/// <summary>
/// Runs the entry point of the application, for tests in which the start fails
/// </summary>
/// <remarks>
/// <see cref="PenguApplicationFactory"/> is not suitable for them: the application can already be disposed when the
/// factory accesses it, which hides the reason of the failure.
/// </remarks>
public static class PenguEntryPoint
{
    #region Methods

    /// <summary>
    /// Runs the application until it ends
    /// </summary>
    /// <param name="connectionString">Connection string of the database</param>
    /// <param name="token">Token of the bot</param>
    /// <param name="serverId">ID of the server</param>
    /// <param name="clientSecret">OAuth2 client secret</param>
    /// <returns>A <see cref="Task"/> that fails with the exception that ended the application</returns>
    public static async Task RunAsync(string connectionString,
                                      string token = PenguApplicationFactory.Token,
                                      string serverId = "1",
                                      string clientSecret = PenguApplicationFactory.ClientSecret)
    {
        var assembly = typeof(Program).Assembly;
        string[] arguments = [
                                 $"--applicationName={assembly.GetName().Name}",
                                 "--urls=http://127.0.0.1:0",
                                 $"--ConnectionStrings:{DatabaseOptions.ConnectionStringName}={connectionString}",
                                 $"--{DiscordOptions.TokenKey}={token}",
                                 $"--{DiscordOptions.ServerIdKey}={serverId}",
                                 $"--{DiscordOptions.ClientSecretKey}={clientSecret}"
                             ];

        // The entry point blocks its caller. The time limit fails the test when the application starts after all.
        await Task.Run(() => assembly.EntryPoint!.Invoke(null, BindingFlags.DoNotWrapExceptions, null, [arguments], null),
                       TestContext.Current.CancellationToken)
                  .WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
    }

    #endregion // Methods
}