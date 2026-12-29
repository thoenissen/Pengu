using Microsoft.EntityFrameworkCore;

using Pengu.Infrastructure.Database;

namespace Pengu.Tests.Infrastructure.Database;

/// <summary>
/// Tests the migrations of <see cref="PenguDbContext"/>
/// </summary>
public class MigrationTests
{
    #region Methods

    /// <summary>
    /// The migrations contain every change of the model
    /// </summary>
    [Fact]
    public void ModelMatchesMigrations()
    {
        var options = new DbContextOptionsBuilder<PenguDbContext>().UseNpgsql().Options;

        using (var context = new PenguDbContext(options))
        {
            Assert.False(context.Database.HasPendingModelChanges(), "The model changed without a migration.");
        }
    }

    #endregion // Methods
}