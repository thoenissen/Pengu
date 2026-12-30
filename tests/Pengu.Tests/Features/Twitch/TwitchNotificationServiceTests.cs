using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Pengu.Features.Twitch;
using Pengu.Infrastructure.Database;
using Pengu.Tests.Hosting;
using Pengu.Tests.Infrastructure.Bot;
using Pengu.Tests.Infrastructure.Database;

namespace Pengu.Tests.Features.Twitch;

/// <summary>
/// Tests for <see cref="TwitchNotificationService"/>. The services that process its signals do not run.
/// </summary>
[Trait("Category", "Integration")]
[Collection<PostgresCollection>]
public sealed class TwitchNotificationServiceTests : IAsyncLifetime
{
    #region Fields

    /// <summary>
    /// Fixture that provides the databases
    /// </summary>
    private readonly PostgresFixture _fixture;

    /// <summary>
    /// Observes the commands of the database
    /// </summary>
    private readonly DatabaseFailureInterceptor _commands = new();

    /// <summary>
    /// Server that replaces Twitch
    /// </summary>
    private TwitchServerStub _twitch = null!;

    /// <summary>
    /// Factory of the application under test
    /// </summary>
    private PenguApplicationFactory _factory = null!;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchNotificationServiceTests"/> class
    /// </summary>
    /// <param name="fixture">Fixture that provides the databases</param>
    public TwitchNotificationServiceTests(PostgresFixture fixture)
    {
        _fixture = fixture;
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// When a form is sent twice, one notification is stored and the other call reports the channel as configured
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task SimultaneousAddsStoreOneNotification()
    {
        using (var barrier = new Barrier(2))
        {
            var meetings = 0;

            // Both calls have compared the channel with the stored ones before the first one is saved.
            _commands.Selector = command =>
                                 {
                                     if (command.Contains("INSERT INTO \"TwitchNotifications\"", StringComparison.Ordinal)
                                         && barrier.SignalAndWait(TimeSpan.FromSeconds(20)))
                                     {
                                         Interlocked.Increment(ref meetings);
                                     }

                                     return false;
                                 };

            var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() => AddAsync("name"), TestContext.Current.CancellationToken)));

            Assert.Equal(2, meetings);
            Assert.Equal([TwitchNotificationErrors.None, TwitchNotificationErrors.AlreadyConfigured], results.Order());
            Assert.Single(await GetNotificationsAsync());
        }
    }

    /// <summary>
    /// A channel is recognized by its user ID, although its login name has changed
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task RenamedChannelCountsAsConfigured()
    {
        Assert.Equal(TwitchNotificationErrors.None, await AddAsync("name"));

        _twitch.AddUser("1000", "renamed", "Renamed");

        Assert.Equal(TwitchNotificationErrors.AlreadyConfigured, await AddAsync("renamed"));
        Assert.Equal("name", Assert.Single(await GetNotificationsAsync()).Login);
    }

    /// <summary>
    /// Every change of the observed channels requests a reconciliation that is repeated; other calls request none
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task ChangesRequestRepeatedReconciliation()
    {
        var signals = _factory.Services.GetRequiredService<TwitchSignals>();

        // Saving the credentials has requested one as well.
        Assert.True(signals.TryTakeReconciliationRequest(out _));

        Assert.Equal(TwitchNotificationErrors.UnknownChannel, await AddAsync("unknown"));
        Assert.False(signals.TryTakeReconciliationRequest(out _));

        Assert.Equal(TwitchNotificationErrors.None, await AddAsync("name"));
        AssertRepetitionIsRequested();

        var id = Assert.Single(await GetNotificationsAsync()).Id;

        Assert.Equal(TwitchNotificationErrors.None, await UseServiceAsync(service => service.UpdateAsync(id, CreateInput(), TestContext.Current.CancellationToken)));
        Assert.False(signals.TryTakeReconciliationRequest(out _));

        await SetPausedAsync(id, true);
        AssertRepetitionIsRequested();
        Assert.True(Assert.Single(await GetNotificationsAsync()).IsPaused);

        await SetPausedAsync(id, false);
        AssertRepetitionIsRequested();
        Assert.False(Assert.Single(await GetNotificationsAsync()).IsPaused);

        await DeleteAsync(id);
        AssertRepetitionIsRequested();
        Assert.Empty(await GetNotificationsAsync());

        void AssertRepetitionIsRequested()
        {
            Assert.True(signals.TryTakeReconciliationRequest(out var isRepeated));
            Assert.True(isRepeated);
        }
    }

    /// <summary>
    /// Editing changes neither the Twitch channel nor the state of the notification
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task UpdatingKeepsOtherValues()
    {
        await AddAsync("name");
        await UseDatabaseAsync(context => context.TwitchNotifications.ExecuteUpdateAsync(setters => setters.SetProperty(notification => notification.IsPaused, true)
                                                                                                           .SetProperty(notification => notification.LastError, "Failure"),
                                                                                         TestContext.Current.CancellationToken));

        var input = CreateInput("other");

        input.DiscordChannelId = $"{DiscordStubServer.NewsId}";
        input.Mention = TwitchNotificationInput.MentionEveryone;
        input.Text = "Changed";

        var id = Assert.Single(await GetNotificationsAsync()).Id;

        Assert.Equal(TwitchNotificationErrors.None, await UseServiceAsync(service => service.UpdateAsync(id, input, TestContext.Current.CancellationToken)));

        var notification = Assert.Single(await GetNotificationsAsync());

        Assert.Equal(DiscordStubServer.NewsId, notification.DiscordChannelId);
        Assert.Equal(TwitchMention.Everyone, notification.Mention);
        Assert.Equal("Changed", notification.Text);
        Assert.Equal("1000", notification.TwitchUserId);
        Assert.Equal("name", notification.Login);
        Assert.Equal("Name", notification.DisplayName);
        Assert.True(notification.IsPaused);
        Assert.Equal("Failure", notification.LastError);
    }

    /// <summary>
    /// The recorded streams are deleted together with their notification
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task DeletingRemovesRecordedStreams()
    {
        await AddAsync("name");
        await AddAsync("other");

        var ids = (await GetNotificationsAsync()).ConvertAll(notification => notification.Id);

        await UseDatabaseAsync(context =>
                               {
                                   context.TwitchStreams.AddRange(ids.Select(id => new TwitchStream
                                                                                   {
                                                                                       NotificationId = id,
                                                                                       TwitchStreamId = $"{id}",
                                                                                       Title = "Title",
                                                                                       Game = "Game"
                                                                                   }));

                                   return context.SaveChangesAsync(TestContext.Current.CancellationToken);
                               });
        await DeleteAsync(ids[0]);

        Assert.Equal([ids[1]], await UseDatabaseAsync(context => context.TwitchStreams.Select(stream => stream.NotificationId).ToListAsync(TestContext.Current.CancellationToken)));
    }

    /// <summary>
    /// Creates valid input
    /// </summary>
    /// <param name="channel">Name of the channel</param>
    /// <returns>Input</returns>
    private static TwitchNotificationInput CreateInput(string channel = "name")
    {
        return new TwitchNotificationInput
               {
                   Channel = channel,
                   DiscordChannelId = $"{DiscordStubServer.GeneralId}",
                   Mention = TwitchNotificationInput.MentionNobody,
                   Text = TwitchAnnouncementText.Default
               };
    }

    /// <summary>
    /// Adds a notification
    /// </summary>
    /// <param name="channel">Name of the channel</param>
    /// <returns>Errors</returns>
    private Task<TwitchNotificationErrors> AddAsync(string channel)
    {
        return UseServiceAsync(service => service.AddAsync(CreateInput(channel), TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// Pauses or resumes a notification
    /// </summary>
    /// <param name="id">ID</param>
    /// <param name="isPaused">Value indicating whether the notification is paused</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private Task SetPausedAsync(int id, bool isPaused)
    {
        return UseServiceAsync(async service =>
                               {
                                   await service.SetPausedAsync(id, isPaused, TestContext.Current.CancellationToken);

                                   return true;
                               });
    }

    /// <summary>
    /// Deletes a notification
    /// </summary>
    /// <param name="id">ID</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private Task DeleteAsync(int id)
    {
        return UseServiceAsync(async service =>
                               {
                                   await service.DeleteAsync(id, TestContext.Current.CancellationToken);

                                   return true;
                               });
    }

    /// <summary>
    /// Uses the service in a scope of its own, like a request
    /// </summary>
    /// <typeparam name="TResult">Type of the result</typeparam>
    /// <param name="action">Action</param>
    /// <returns>Result</returns>
    private async Task<TResult> UseServiceAsync<TResult>(Func<TwitchNotificationService, Task<TResult>> action)
    {
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            return await action(scope.ServiceProvider.GetRequiredService<TwitchNotificationService>());
        }
    }

    /// <summary>
    /// Uses the database
    /// </summary>
    /// <typeparam name="TResult">Type of the result</typeparam>
    /// <param name="action">Action</param>
    /// <returns>Result</returns>
    private async Task<TResult> UseDatabaseAsync<TResult>(Func<PenguDbContext, Task<TResult>> action)
    {
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            return await action(scope.ServiceProvider.GetRequiredService<PenguDbContext>());
        }
    }

    /// <summary>
    /// Reads the stored notifications
    /// </summary>
    /// <returns>Notifications</returns>
    private Task<List<TwitchNotification>> GetNotificationsAsync()
    {
        return UseDatabaseAsync(context => context.TwitchNotifications.AsNoTracking()
                                                                      .OrderBy(notification => notification.Id)
                                                                      .ToListAsync(TestContext.Current.CancellationToken));
    }

    #endregion // Methods

    #region IAsyncLifetime

    /// <inheritdoc/>
    public async ValueTask InitializeAsync()
    {
        _twitch = await TwitchServerStub.StartAsync(TimeProvider.System);
        _twitch.AddUser("1000", "name", "Name");
        _twitch.AddUser("2000", "other", "Other");
        _factory = new PenguApplicationFactory(_fixture.CreateConnectionString())
                   {
                       RunsBot = true,
                       ConfigureTwitch = _twitch.Configure,
                       DatabaseFailures = _commands
                   };
        _factory.Gateway.Server = new DiscordStubServer();

        await _factory.WaitForServerAsync();

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<TwitchSettingsService>()
                                       .SaveAsync(TwitchServerStub.ClientId, TwitchServerStub.ClientSecret, TestContext.Current.CancellationToken);
        }
    }

    #endregion // IAsyncLifetime

    #region IAsyncDisposable

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _twitch.DisposeAsync();
    }

    #endregion // IAsyncDisposable
}