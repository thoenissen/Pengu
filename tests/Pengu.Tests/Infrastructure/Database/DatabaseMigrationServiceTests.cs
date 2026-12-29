using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Pengu.Infrastructure.Database;
using Pengu.Tests.Hosting;

namespace Pengu.Tests.Infrastructure.Database;

/// <summary>
/// Tests <see cref="DatabaseMigrationService"/> without a database
/// </summary>
public class DatabaseMigrationServiceTests
{
    #region Methods

    /// <summary>
    /// The start waits after a refused connection until the application is stopped
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task RefusedConnectionKeepsStartWaiting()
    {
        var services = new ServiceCollection();

        services.AddDbContext<PenguDbContext>(options => options.UseNpgsql(PenguApplicationFactory.UnreachableConnectionString));

        await using (var serviceProvider = services.BuildServiceProvider())
        {
            using (var stopping = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken))
            {
                var logger = new WarningLogger();
                var service = new DatabaseMigrationService(serviceProvider.GetRequiredService<IServiceScopeFactory>(), logger);
                var start = service.StartingAsync(stopping.Token);

                // The second warning proves that the service tries again.
                await logger.WaitForWarningAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
                await logger.WaitForWarningAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

                Assert.False(start.IsCompleted);

                await stopping.CancelAsync();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => start);
            }
        }
    }

    #endregion // Methods
}