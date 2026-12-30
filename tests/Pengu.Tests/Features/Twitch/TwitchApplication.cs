using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Pengu.Features.Twitch;
using Pengu.Infrastructure.Database;
using Pengu.Tests.Hosting;
using Pengu.Tests.Infrastructure.Bot;
using Pengu.Tests.Infrastructure.Database;

namespace Pengu.Tests.Features.Twitch;

/// <summary>
/// Application under test that is connected to a <see cref="TwitchServerStub"/>
/// </summary>
/// <remarks>
/// By default all waits are short, but the reconciliation only runs when something triggers it. The clock only moves when a
/// test moves it.
/// </remarks>
public sealed class TwitchApplication : IAsyncDisposable
{
    #region Constants

    /// <summary>
    /// User ID of the channel of most tests
    /// </summary>
    public const string Channel = "1000";

    #endregion // Constants

    #region Fields

    /// <summary>
    /// Time after which waiting for a condition fails
    /// </summary>
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(20);

    /// <summary>
    /// Connection string of the database
    /// </summary>
    private readonly string _connectionString;

    /// <summary>
    /// REST API of Discord of every start
    /// </summary>
    private readonly List<DiscordRestClientStub> _discords = [];

    /// <summary>
    /// Running application
    /// </summary>
    private PenguApplicationFactory? _factory;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchApplication"/> class
    /// </summary>
    /// <param name="connectionString">Connection string of the database</param>
    /// <param name="clock">Clock</param>
    /// <param name="twitch">Server that replaces Twitch</param>
    private TwitchApplication(string connectionString, ManualTimeProvider clock, TwitchServerStub twitch)
    {
        _connectionString = connectionString;
        Clock = clock;
        Twitch = twitch;
    }

    #endregion // Constructor

    #region Properties

    /// <summary>
    /// Clock of the application and of Twitch
    /// </summary>
    public ManualTimeProvider Clock { get; }

    /// <summary>
    /// Server that replaces Twitch
    /// </summary>
    public TwitchServerStub Twitch { get; }

    /// <summary>
    /// Log entries
    /// </summary>
    public LogCollector Logs { get; } = new();

    /// <summary>
    /// Fails commands of the database
    /// </summary>
    public DatabaseFailureInterceptor DatabaseFailures { get; } = new();

    /// <summary>
    /// Changes the times; applies to the next start
    /// </summary>
    public Action<TwitchOptions>? Configure { get; set; }

    /// <summary>
    /// Changes the REST API of Discord before the application uses it; applies to the next start
    /// </summary>
    public Action<DiscordRestClientStub>? ConfigureDiscord { get; set; }

    /// <summary>
    /// Server of the bot, or <see langword="null"/> when the bot does not run; applies to the next start
    /// </summary>
    public DiscordStubServer? Server { get; set; }

    /// <summary>
    /// Running application
    /// </summary>
    public PenguApplicationFactory Factory => _factory ?? throw new InvalidOperationException("The application is not running.");

    /// <summary>
    /// REST API of Discord of the running application
    /// </summary>
    public DiscordRestClientStub Discord => Factory.Discord;

    /// <summary>
    /// Requests that created a message, including the ones before a restart
    /// </summary>
    public IReadOnlyList<DiscordRequest> Messages => [.. _discords.SelectMany(discord => discord.Messages)];

    /// <summary>
    /// Requests that changed a message, including the ones before a restart
    /// </summary>
    public IReadOnlyList<DiscordRequest> Edits => [.. _discords.SelectMany(discord => discord.Edits)];

    /// <summary>
    /// State of the connection
    /// </summary>
    public TwitchConnection Connection => Factory.Services.GetRequiredService<TwitchConnection>();

    /// <summary>
    /// Current time
    /// </summary>
    public DateTimeOffset Now => Clock.GetUtcNow();

    #endregion // Properties

    #region Methods

    /// <summary>
    /// Creates an application that is not started yet
    /// </summary>
    /// <param name="fixture">Fixture that provides the database</param>
    /// <returns>Application</returns>
    public static async Task<TwitchApplication> CreateAsync(PostgresFixture fixture)
    {
        var clock = new ManualTimeProvider();

        // Twitch rounds the start of a stream to seconds.
        clock.Advance(TimeSpan.FromTicks(TimeSpan.TicksPerSecond - (clock.GetTimestamp() % TimeSpan.TicksPerSecond)));

        return new TwitchApplication(fixture.CreateConnectionString(), clock, await TwitchServerStub.StartAsync(clock));
    }

    /// <summary>
    /// Starts an application with a bot and a notification for <see cref="Channel"/> and waits until events can be received and
    /// messages can be sent
    /// </summary>
    /// <param name="fixture">Fixture that provides the database</param>
    /// <param name="mention">Who is mentioned</param>
    /// <param name="roleId">Mentioned role</param>
    /// <param name="text">Text</param>
    /// <param name="configure">Changes the times, or <see langword="null"/> for the default ones</param>
    /// <returns>Application</returns>
    public static async Task<TwitchApplication> StartWithBotAsync(PostgresFixture fixture,
                                                                  TwitchMention mention = TwitchMention.None,
                                                                  ulong? roleId = null,
                                                                  string text = "{streamer} is live",
                                                                  Action<TwitchOptions>? configure = null)
    {
        var application = await CreateAsync(fixture);

        application.Server = new DiscordStubServer();
        application.Configure = configure;
        application.Start();

        await application.AddNotificationAsync(Channel, mention: mention, roleId: roleId, text: text);
        await application.SaveCredentialsAsync();
        await application.WaitForSubscriptionsAsync(3);
        await application.Factory.WaitForSenderAsync();
        await application.SynchronizeAsync();

        return application;
    }

    /// <summary>
    /// Waits until a condition is met
    /// </summary>
    /// <param name="condition">Condition</param>
    /// <param name="description">Description for the failure</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    public static async Task WaitAsync(Func<Task<bool>> condition, string description)
    {
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken))
        {
            timeout.CancelAfter(_timeout);

            while (await condition() == false)
            {
                Assert.False(timeout.IsCancellationRequested, $"Not reached in time: {description}");

                await Task.Delay(10, TestContext.Current.CancellationToken);
            }
        }
    }

    /// <summary>
    /// Waits until a condition is met
    /// </summary>
    /// <param name="condition">Condition</param>
    /// <param name="description">Description for the failure</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    public static Task WaitAsync(Func<bool> condition, string description)
    {
        return WaitAsync(() => Task.FromResult(condition()), description);
    }

    /// <summary>
    /// Starts the application
    /// </summary>
    public void Start()
    {
        _factory = new PenguApplicationFactory(_connectionString)
                   {
                       Twitch = Twitch,
                       Clock = Clock,
                       Logs = Logs,
                       DatabaseFailures = DatabaseFailures,
                       RunsBot = Server != null,
                       ConfigureTwitch = options =>
                                         {
                                             options.MinimumReconnectDelay = TimeSpan.FromMilliseconds(20);
                                             options.MaximumReconnectDelay = TimeSpan.FromMilliseconds(100);
                                             options.MinimumRetryDelay = TimeSpan.FromMilliseconds(20);
                                             options.MaximumRetryDelay = TimeSpan.FromMilliseconds(100);
                                             options.CloseTimeout = TimeSpan.FromMilliseconds(500);
                                             options.FollowUpDelay = TimeSpan.FromHours(1);

                                             Configure?.Invoke(options);
                                         }
                   };
        _factory.Gateway.Server = Server;
        _discords.Add(_factory.Discord);

        ConfigureDiscord?.Invoke(_factory.Discord);

        Assert.NotNull(_factory.Services);
    }

    /// <summary>
    /// Starts the application with a notification for <see cref="Channel"/> and waits until everything is connected
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    public async Task StartConnectedAsync()
    {
        Start();

        await AddNotificationAsync(Channel);
        await SaveCredentialsAsync();
        await WaitForSubscriptionsAsync(3);
        await SynchronizeAsync();
    }

    /// <summary>
    /// Stops the application
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    public async Task StopAsync()
    {
        if (_factory != null)
        {
            await _factory.DisposeAsync();
        }

        _factory = null;
    }

    /// <summary>
    /// Executes an action with the database
    /// </summary>
    /// <typeparam name="TResult">Type of the result</typeparam>
    /// <param name="action">Action</param>
    /// <returns>Result</returns>
    public async Task<TResult> UseDatabaseAsync<TResult>(Func<PenguDbContext, Task<TResult>> action)
    {
        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            return await action(scope.ServiceProvider.GetRequiredService<PenguDbContext>());
        }
    }

    /// <summary>
    /// Adds a notification without announcing it to the application
    /// </summary>
    /// <param name="channel">User ID of the channel</param>
    /// <param name="isPaused">Value indicating whether the notification is paused</param>
    /// <param name="discordChannelId">ID of the Discord channel, or <see langword="null"/> for <see cref="DiscordStubServer.GeneralId"/>; without a bot there is none</param>
    /// <param name="mention">Who is mentioned</param>
    /// <param name="roleId">Mentioned role</param>
    /// <param name="text">Text</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    public async Task AddNotificationAsync(string channel,
                                           bool isPaused = false,
                                           ulong? discordChannelId = null,
                                           TwitchMention mention = TwitchMention.None,
                                           ulong? roleId = null,
                                           string text = "{streamer} is live")
    {
        Twitch.SetChannel(channel, "Title", "Game");

        await UseDatabaseAsync(context =>
                               {
                                   context.TwitchNotifications.Add(new TwitchNotification
                                                                   {
                                                                       TwitchUserId = channel,
                                                                       Login = $"login{channel}",
                                                                       DisplayName = $"Name{channel}",
                                                                       DiscordChannelId = discordChannelId ?? (Server == null ? 0 : DiscordStubServer.GeneralId),
                                                                       Mention = mention,
                                                                       MentionRoleId = roleId,
                                                                       Text = text,
                                                                       IsPaused = isPaused
                                                                   });

                                   return context.SaveChangesAsync(TestContext.Current.CancellationToken);
                               });
    }

    /// <summary>
    /// Adds a notification for <see cref="Channel"/> like the page
    /// </summary>
    /// <param name="discordChannelId">ID of the Discord channel</param>
    /// <param name="text">Text</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    public async Task SubmitNotificationAsync(ulong discordChannelId = DiscordStubServer.GeneralId, string text = "{streamer} is live")
    {
        Twitch.AddUser(Channel, "name", "Name");

        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            Assert.Equal(TwitchNotificationErrors.None,
                         await scope.ServiceProvider.GetRequiredService<TwitchNotificationService>()
                                                    .AddAsync(new TwitchNotificationInput
                                                              {
                                                                  Channel = "name",
                                                                  DiscordChannelId = $"{discordChannelId}",
                                                                  Mention = TwitchNotificationInput.MentionNobody,
                                                                  Text = text
                                                              },
                                                              TestContext.Current.CancellationToken));
        }
    }

    /// <summary>
    /// Deletes the only notification like the page
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    public async Task DeleteNotificationAsync()
    {
        var id = await UseDatabaseAsync(context => context.TwitchNotifications.Select(notification => notification.Id).SingleAsync(TestContext.Current.CancellationToken));

        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<TwitchNotificationService>()
                                       .DeleteAsync(id, TestContext.Current.CancellationToken);
        }
    }

    /// <summary>
    /// Pauses or resumes the notification of <see cref="Channel"/> without announcing it to the application
    /// </summary>
    /// <param name="isPaused">Value indicating whether the notification is paused</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    public Task SetPausedAsync(bool isPaused)
    {
        return UseDatabaseAsync(context => context.TwitchNotifications.Where(notification => notification.TwitchUserId == Channel)
                                                                      .ExecuteUpdateAsync(setters => setters.SetProperty(notification => notification.IsPaused, isPaused),
                                                                                          TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// Saves credentials like the settings page
    /// </summary>
    /// <param name="clientId">Client ID</param>
    /// <param name="clientSecret">Client secret</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    public async Task SaveCredentialsAsync(string clientId = TwitchServerStub.ClientId, string clientSecret = TwitchServerStub.ClientSecret)
    {
        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            Assert.Equal(TwitchSettingsErrors.None,
                         await scope.ServiceProvider.GetRequiredService<TwitchSettingsService>()
                                                    .SaveAsync(clientId, clientSecret, TestContext.Current.CancellationToken));
        }
    }

    /// <summary>
    /// Reads all records in the order of their start
    /// </summary>
    /// <returns>Records</returns>
    public Task<List<TwitchStream>> GetStreamsAsync()
    {
        return UseDatabaseAsync(context => context.TwitchStreams.AsNoTracking()
                                                                .OrderBy(stream => stream.StartedAt)
                                                                .ThenBy(stream => stream.Id)
                                                                .ToListAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// Waits until a number of messages was created and nothing is left to announce, and asserts that no other one follows
    /// </summary>
    /// <param name="count">Number of messages, including the ones before a restart</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    public async Task AssertMessagesAsync(int count)
    {
        await WaitAsync(() => Messages.Count >= count, $"{count} messages");
        await SynchronizeAsync();

        Assert.Equal(count, Messages.Count);
    }

    /// <summary>
    /// Waits until a number of changes was accepted and nothing is left to update, and asserts that no other one follows
    /// </summary>
    /// <param name="count">Number of changes, including the ones before a restart</param>
    /// <returns>Content of the last change</returns>
    public async Task<string> AssertEditsAsync(int count)
    {
        // Moving the clock does not wake the application.
        await SynchronizeAsync();
        await WaitAsync(() => Edits.Count >= count, $"{count} changes");
        await SynchronizeAsync();

        Assert.Equal(count, Edits.Count);

        return Edits[^1].Content!;
    }

    /// <summary>
    /// Reads the reason why the last message for <see cref="Channel"/> could not be sent
    /// </summary>
    /// <returns>Reason, or <see langword="null"/> when there is none</returns>
    public Task<string?> GetLastErrorAsync()
    {
        return UseDatabaseAsync(context => context.TwitchNotifications.Where(notification => notification.TwitchUserId == Channel)
                                                                      .Select(notification => notification.LastError)
                                                                      .SingleAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// Waits until the notification of <see cref="Channel"/> has an error
    /// </summary>
    /// <param name="error">Error, or <see langword="null"/> when there must be none</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    public Task WaitForLastErrorAsync(string? error)
    {
        return WaitAsync(async () => await GetLastErrorAsync() == error, $"error {error ?? "none"}");
    }

    /// <summary>
    /// Waits until the only record meets a condition
    /// </summary>
    /// <param name="condition">Condition</param>
    /// <param name="description">Description for the failure</param>
    /// <returns>Record</returns>
    public async Task<TwitchStream> WaitForStreamAsync(Predicate<TwitchStream> condition, string description)
    {
        TwitchStream? result = null;

        await WaitAsync(async () =>
                        {
                            result = await GetStreamsAsync() is [var stream] ? stream : null;

                            return result != null && condition(result);
                        },
                        description);

        return result!;
    }

    /// <summary>
    /// Waits until a number of subscriptions is enabled
    /// </summary>
    /// <param name="count">Number of subscriptions</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    public Task WaitForSubscriptionsAsync(int count)
    {
        return WaitAsync(() => Twitch.Subscriptions.Count(subscription => subscription.Status == "enabled") == count, $"{count} enabled subscriptions");
    }

    /// <summary>
    /// Waits until the connection has a state
    /// </summary>
    /// <param name="status">State</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    public Task WaitForStatusAsync(TwitchConnectionStatus status)
    {
        return WaitAsync(() => Connection.Status == status, $"state {status}");
    }

    /// <summary>
    /// Waits until there is another session than before
    /// </summary>
    /// <param name="previous">Previous session</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    public Task WaitForNewSessionAsync(TwitchStubSession previous)
    {
        return WaitAsync(() => Connection.Session is { HasEnded: false } session && session.SessionId != previous.Id, "new session");
    }

    /// <summary>
    /// Waits until everything that is stored or requested so far was processed. It stores an event that has no effect and is
    /// processed last.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    public async Task SynchronizeAsync()
    {
        // The first one can be processed just before a requested reconciliation, the second one only after it.
        for (var pass = 0; pass < 2; pass++)
        {
            var twitchEvent = new TwitchEvent
                              {
                                  MessageId = $"{Guid.NewGuid()}",
                                  Type = "channel.unknown",
                                  Content = TwitchMessages.CreateNotification("channel.unknown", Now, TwitchMessages.CreateEnd("0", "0")),
                                  ReceivedAt = Now.AddSeconds(1)
                              };

            await UseDatabaseAsync(context =>
                                   {
                                       context.TwitchEvents.Add(twitchEvent);

                                       return context.SaveChangesAsync(TestContext.Current.CancellationToken);
                                   });

            Factory.Services.GetRequiredService<TwitchSignals>().NotifyEventStored();

            await WaitAsync(() => UseDatabaseAsync(context => context.TwitchEvents.AnyAsync(storedEvent => storedEvent.MessageId == twitchEvent.MessageId && storedEvent.ProcessedAt != null,
                                                                                            TestContext.Current.CancellationToken)),
                            "processed events");
        }
    }

    /// <summary>
    /// Counts the events that are not processed yet
    /// </summary>
    /// <returns>Number of events</returns>
    public Task<int> CountWaitingEventsAsync()
    {
        return UseDatabaseAsync(context => context.TwitchEvents.CountAsync(twitchEvent => twitchEvent.ProcessedAt == null, TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// Waits until a number of events is stored and not processed yet
    /// </summary>
    /// <param name="count">Number of events</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    public Task WaitForWaitingEventsAsync(int count)
    {
        return WaitAsync(async () => await CountWaitingEventsAsync() == count, $"{count} waiting events");
    }

    /// <summary>
    /// Requests a reconciliation and waits until it has finished
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    public async Task ReconcileAsync()
    {
        await SynchronizeAsync();

        Factory.Services.GetRequiredService<TwitchSignals>().RequestReconciliation();

        await SynchronizeAsync();
    }

    /// <summary>
    /// Sends an event and waits until it was processed
    /// </summary>
    /// <param name="type">Type of the event</param>
    /// <param name="content">Event</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    public async Task PublishAsync(string type, object content)
    {
        var messageId = $"{Guid.NewGuid()}";

        Assert.True(await Twitch.PublishAsync(Channel, type, content, messageId), "Twitch dropped the event.");

        await WaitAsync(() => UseDatabaseAsync(context => context.TwitchEvents.AnyAsync(twitchEvent => twitchEvent.MessageId == messageId && twitchEvent.ProcessedAt != null,
                                                                                        TestContext.Current.CancellationToken)),
                        $"processed {type}");
    }

    /// <summary>
    /// Starts a stream of <see cref="Channel"/> with its event and waits until it is recorded
    /// </summary>
    /// <param name="streamId">ID of the stream</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    public Task StartStreamAsync(string streamId)
    {
        Twitch.StartStream(Channel, streamId);

        return PublishAsync("stream.online", TwitchMessages.CreateStart(Channel, streamId, Now));
    }

    /// <summary>
    /// Ends the stream of <see cref="Channel"/> with its event and waits until the end is recorded
    /// </summary>
    /// <param name="streamId">ID of the stream</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    public Task EndStreamAsync(string streamId)
    {
        Twitch.EndStream(Channel);

        return PublishAsync("stream.offline", TwitchMessages.CreateEnd(Channel, streamId));
    }

    /// <summary>
    /// Loses the connection at the current time, which the application knows as the time of its last message
    /// </summary>
    /// <param name="staysDisconnected">Value indicating whether new connections are refused</param>
    /// <returns>Lost session</returns>
    public async Task<TwitchStubSession> LoseConnectionAsync(bool staysDisconnected = false)
    {
        var session = Connection.Session!;
        var twitchSession = Twitch.Sessions.Single(entry => entry.Id == session.SessionId);

        await twitchSession.SendAsync(TwitchMessages.CreateKeepalive());
        await WaitAsync(() => session.LastMessageAt >= Now, "received keepalive");

        Twitch.RefusesConnections = staysDisconnected;
        twitchSession.Drop();

        await WaitAsync(() => session.HasEnded, "lost session");

        return twitchSession;
    }

    #endregion // Methods

    #region IAsyncDisposable

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        await Twitch.DisposeAsync();
    }

    #endregion // IAsyncDisposable
}