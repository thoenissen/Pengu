using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

using Pengu.Features.Twitch;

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

    #region Properties

    /// <summary>
    /// Settings that are edited in the web interface or maintained by the application itself
    /// </summary>
    public DbSet<Setting> Settings => Set<Setting>();

    /// <summary>
    /// Observed Twitch channels
    /// </summary>
    public DbSet<TwitchNotification> TwitchNotifications => Set<TwitchNotification>();

    /// <summary>
    /// Recorded streams
    /// </summary>
    public DbSet<TwitchStream> TwitchStreams => Set<TwitchStream>();

    /// <summary>
    /// Received Twitch events
    /// </summary>
    public DbSet<TwitchEvent> TwitchEvents => Set<TwitchEvent>();

    #endregion // Properties

    #region DbContext

    /// <inheritdoc/>
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<TwitchNotification>(entity =>
                                                {
                                                    entity.HasIndex(notification => notification.TwitchUserId)
                                                          .IsUnique();

                                                    // Deleted notifications are only kept to close their messages, so nothing else may find them.
                                                    entity.HasQueryFilter(notification => notification.DeletedAt == null);
                                                });

        modelBuilder.Entity<TwitchStream>(entity =>
                                          {
                                              entity.HasOne<TwitchNotification>()
                                                    .WithMany()
                                                    .HasForeignKey(stream => stream.NotificationId)
                                                    .OnDelete(DeleteBehavior.Cascade);

                                              // A channel has at most one stream that is live.
                                              entity.HasIndex(stream => stream.NotificationId)
                                                    .IsUnique()
                                                    .HasFilter("\"IsLive\"");
                                          });

        modelBuilder.Entity<TwitchEvent>()
                    .HasIndex(twitchEvent => twitchEvent.ReceivedAt)
                    .HasFilter("\"ProcessedAt\" IS NULL");
    }

    #endregion // DbContext

    #region IDataProtectionKeyContext

    /// <inheritdoc/>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    #endregion // IDataProtectionKeyContext
}