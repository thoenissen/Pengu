using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Pengu.Infrastructure.Database;

/// <summary>
/// Database of the application
/// </summary>
public sealed class PenguDbContext : DbContext, IDataProtectionKeyContext
{
    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="PenguDbContext"/> class
    /// </summary>
    /// <param name="options">Options of the context</param>
    public PenguDbContext(DbContextOptions<PenguDbContext> options)
        : base(options)
    {
    }

    #endregion // Constructor

    #region IDataProtectionKeyContext

    /// <inheritdoc/>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    #endregion // IDataProtectionKeyContext
}