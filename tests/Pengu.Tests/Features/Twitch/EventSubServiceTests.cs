using System.Net;
using System.Net.WebSockets;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Pengu.Features.Twitch;
using Pengu.Features.Twitch.EventSub;
using Pengu.Tests.Infrastructure.Database;

namespace Pengu.Tests.Features.Twitch;

/// <summary>
/// Tests for <see cref="EventSubService"/>
/// </summary>
[Trait("Category", "Integration")]
[Collection<PostgresCollection>]
public class EventSubServiceTests
{
    #region Fields

    /// <summary>
    /// Fixture that provides the databases
    /// </summary>
    private readonly PostgresFixture _fixture;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="EventSubServiceTests"/> class
    /// </summary>
    /// <param name="fixture">Fixture that provides the databases</param>
    public EventSubServiceTests(PostgresFixture fixture)
    {
        _fixture = fixture;
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// Token and conduit are ready before the connection is opened, so the assignment is the first request after the welcome message
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task SessionIsAssignedAfterWelcome()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();

            var requests = application.Twitch.Requests;
            var connect = requests.ToList().IndexOf(TwitchServerStub.ConnectRequest);

            Assert.Equal([TwitchServerStub.TokenRequest, "GET /helix/eventsub/conduits", "POST /helix/eventsub/conduits"],
                         requests.Take(connect).Where(request => request is not (TwitchServerStub.StreamsRequest or TwitchServerStub.ChannelsRequest or TwitchServerStub.UsersRequest)));
            Assert.Contains(TwitchServerStub.AssignRequest, requests.Skip(connect));
            Assert.True(Assert.Single(application.Twitch.Sessions).IsAssigned);
            Assert.Equal(TwitchConnectionStatus.Connected, application.Connection.Status);
            Assert.True(new TwitchOptions().AssignmentTimeout <= TimeSpan.FromSeconds(10));
        }
    }

    /// <summary>
    /// A session that cannot be assigned in time is replaced
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task LateAssignmentLeadsToNewSession()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            var isHeld = true;

            application.Configure = options => options.AssignmentTimeout = TimeSpan.FromMilliseconds(300);
            application.Twitch.OnRequest = async request =>
                                           {
                                               if (request.Name == TwitchServerStub.AssignRequest && isHeld)
                                               {
                                                   isHeld = false;

                                                   await Task.Delay(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);

                                                   return HttpStatusCode.InternalServerError;
                                               }

                                               return null;
                                           };

            await application.StartConnectedAsync();

            Assert.Equal(2, application.Twitch.Sessions.Count);
            Assert.Single(application.Twitch.Conduits);
            Assert.Contains("was not assigned to the conduit in time", application.Logs.GetText(), StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A lost connection is replaced, the subscriptions are kept, and a stream that started meanwhile is recorded
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task LostConnectionLeadsToNewSession()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();

            var subscriptions = application.Twitch.Subscriptions.Select(subscription => subscription.Id).ToList();
            var lost = await application.LoseConnectionAsync(true);

            application.Twitch.StartStream(TwitchApplication.Channel, "1");
            application.Twitch.RefusesConnections = false;

            await application.WaitForNewSessionAsync(lost);
            await application.WaitForStreamAsync(stream => stream is { TwitchStreamId: "1", IsLive: true }, "recorded start");

            Assert.Equal(TwitchConnectionStatus.Connected, application.Connection.Status);
            Assert.Equal(subscriptions, application.Twitch.Subscriptions.Select(subscription => subscription.Id));
            Assert.Single(application.Twitch.Conduits);
        }
    }

    /// <summary>
    /// A connection without keepalive messages is replaced and the subscriptions are kept
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task MissingKeepaliveLeadsToNewSession()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            application.Twitch.KeepaliveTimeoutSeconds = 1;
            application.Configure = options => options.KeepaliveTolerance = TimeSpan.FromMilliseconds(200);

            await application.StartConnectedAsync();

            var subscriptions = application.Twitch.Subscriptions.Select(subscription => subscription.Id).ToList();
            var silent = application.Twitch.Sessions[^1];

            await application.WaitForNewSessionAsync(silent);

            Assert.Equal(subscriptions, application.Twitch.Subscriptions.Select(subscription => subscription.Id));
            Assert.Contains("did not send a keepalive message in time", application.Logs.GetText(), StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// After a reconnect message both connections are read until the new session is assigned, and every event is stored once
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task ReconnectMessageKeepsEvents()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();

            var session = application.Connection.Session;
            var previous = Assert.Single(application.Twitch.Sessions);
            var runs = application.Twitch.CountRequests(TwitchServerStub.StreamsRequest);
            var assignment = new TaskCompletionSource();
            var wasOpen = false;

            application.Twitch.OnWelcome = () => wasOpen = previous is { HasEnded: false, CloseStatus: null };
            application.Twitch.OnRequest = async request =>
                                           {
                                               if (request.Name == TwitchServerStub.AssignRequest)
                                               {
                                                   await assignment.Task;
                                               }

                                               return null;
                                           };

            await application.Twitch.RequestReconnectAsync(previous);
            await TwitchApplication.WaitAsync(() => application.Twitch.Requests[^1] == TwitchServerStub.AssignRequest, "assignment of the new session");

            var next = application.Twitch.Sessions[^1];

            await previous.SendAsync(CreateChange("previous"));
            await previous.SendAsync(CreateChange("both"));
            await next.SendAsync(CreateChange("both"));
            await next.SendAsync(CreateChange("next"));
            await TwitchApplication.WaitAsync(async () => (await GetMessageIdsAsync(application)).Count == 3, "three events");

            Assert.True(wasOpen);
            Assert.False(previous.HasEnded);
            Assert.Equal(runs, application.Twitch.CountRequests(TwitchServerStub.StreamsRequest));

            assignment.SetResult();

            await TwitchApplication.WaitAsync(() => previous.HasEnded, "closed previous connection");
            await application.SynchronizeAsync();

            Assert.Equal(["both", "next", "previous"], await GetMessageIdsAsync(application));
            Assert.Equal(WebSocketCloseStatus.NormalClosure, previous.CloseStatus);
            Assert.Equal(2, application.Twitch.Sessions.Count);

            // Nothing was interrupted, so the session continues with another ID.
            Assert.Same(session, application.Connection.Session);
            Assert.Equal(next.Id, session!.SessionId);
            Assert.False(session.HasEnded);
            Assert.Equal(TwitchConnectionStatus.Connected, application.Connection.Status);

            // The live state is compared nevertheless.
            await TwitchApplication.WaitAsync(() => application.Twitch.CountRequests(TwitchServerStub.StreamsRequest) == runs + 1, "reconciliation");
        }
    }

    /// <summary>
    /// An event of the previous connection that cannot be stored after the move to the new one interrupts the session, whose last
    /// message does not vouch for the time after the lost event
    /// </summary>
    /// <param name="isCancelled">Value indicating whether storing takes too long instead of failing</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EventLostDuringReconnectInterruptsSession(bool isCancelled)
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            application.Configure = options => options.CloseTimeout = isCancelled ? TimeSpan.FromMilliseconds(500) : TimeSpan.FromSeconds(20);

            await application.StartConnectedAsync();

            using (var release = new ManualResetEventSlim())
            {
                var session = application.Connection.Session!;
                var previous = Assert.Single(application.Twitch.Sessions);
                var assignment = new TaskCompletionSource();
                var inserts = 0;

                application.Twitch.OnRequest = async request =>
                                               {
                                                   if (request.Name == TwitchServerStub.AssignRequest)
                                                   {
                                                       await assignment.Task;
                                                   }

                                                   return null;
                                               };
                application.DatabaseFailures.Selector = command =>
                                                        {
                                                            if (command.Contains("INSERT INTO \"TwitchEvents\"", StringComparison.Ordinal) == false || Interlocked.Increment(ref inserts) != 1)
                                                            {
                                                                return false;
                                                            }

                                                            release.Wait(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);

                                                            return isCancelled == false;
                                                        };

                await application.Twitch.RequestReconnectAsync(previous);
                await TwitchApplication.WaitAsync(() => application.Twitch.Requests[^1] == TwitchServerStub.AssignRequest, "assignment of the new session");

                var next = application.Twitch.Sessions[^1];

                await previous.SendAsync(CreateChange("lost"));
                await TwitchApplication.WaitAsync(() => Volatile.Read(ref inserts) == 1, "running insert");

                var lostAt = application.Now;

                assignment.SetResult();

                await TwitchApplication.WaitAsync(() => session.SessionId == next.Id, "moved session");

                application.Clock.Advance(TimeSpan.FromMinutes(1));

                await next.SendAsync(CreateChange("next"));
                await TwitchApplication.WaitAsync(async () => await GetMessageIdsAsync(application) is ["next"], "event of the new session");

                if (isCancelled)
                {
                    // This is longer than the time to close the connection.
                    await Task.Delay(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);
                }

                release.Set();

                await TwitchApplication.WaitAsync(() => session.HasEnded, "interrupted session");
                await TwitchApplication.WaitAsync(() => application.Connection.Session is { HasEnded: false }, "new session");

                Assert.Equal(["next"], await GetMessageIdsAsync(application));
                Assert.True(session.LastMessageAt <= lostAt);
                Assert.True(application.Connection.Session!.AssignedAt > lostAt);
                Assert.Equal(next.Id, application.Connection.Session.SessionId);
                Assert.Equal(2, application.Twitch.Sessions.Count);
                Assert.Equal(TwitchConnectionStatus.Connected, application.Connection.Status);
            }
        }
    }

    /// <summary>
    /// When the address of a reconnect message does not work, the previous connection is read until a new session is assigned
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task FailedReconnectKeepsPreviousConnection()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();

            var session = application.Connection.Session;
            var previous = Assert.Single(application.Twitch.Sessions);
            var refusals = 0;

            application.Twitch.OnRequest = request => Task.FromResult<HttpStatusCode?>(request.Name == TwitchServerStub.ConnectRequest && request.Query.ContainsKey("reconnect") && refusals++ == 0
                                                                                           ? HttpStatusCode.BadRequest
                                                                                           : null);

            await application.Twitch.RequestReconnectAsync(previous);
            await TwitchApplication.WaitAsync(() => previous.HasEnded, "closed previous connection");

            Assert.Equal(1, refusals);
            Assert.Equal(2, application.Twitch.Sessions.Count);
            Assert.Same(session, application.Connection.Session);
            Assert.False(session!.HasEnded);
        }
    }

    /// <summary>
    /// A conduit that Twitch deleted during an interruption is created again with all its subscriptions
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task DeletedConduitIsRecreatedWithSubscriptions()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();

            application.Clock.Advance(TimeSpan.FromDays(4));

            await application.LoseConnectionAsync(true);

            application.Twitch.DeleteConduits();
            application.Twitch.RefusesConnections = false;

            await AssertRecreatedAsync(application);
        }
    }

    /// <summary>
    /// The reconciliation notices that the conduit of a running session does not exist anymore
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task ConduitDeletedWhileConnectedIsRecreated()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();

            application.Clock.Advance(TimeSpan.FromMinutes(6));
            application.Twitch.DeleteConduits();

            await application.ReconcileAsync();
            await AssertRecreatedAsync(application);
        }
    }

    /// <summary>
    /// A restarted application uses the stored conduit and its subscriptions
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task ConduitIsReusedAfterRestart()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();

            var subscriptions = application.Twitch.Subscriptions.Select(subscription => subscription.Id).ToList();

            await application.StopAsync();

            Assert.Equal(WebSocketCloseStatus.NormalClosure, Assert.Single(application.Twitch.Sessions).CloseStatus);

            application.Start();

            await application.WaitForStatusAsync(TwitchConnectionStatus.Connected);
            await application.SynchronizeAsync();

            Assert.Single(application.Twitch.Conduits);
            Assert.Equal(subscriptions, application.Twitch.Subscriptions.Select(subscription => subscription.Id));
        }
    }

    /// <summary>
    /// The conduit of another Twitch application is not visible, so changed credentials lead to a new one
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task ChangedCredentialsUseNewConduit()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();
            await application.SaveCredentialsAsync(TwitchServerStub.OtherClientId);
            await application.WaitForSubscriptionsAsync(6);

            Assert.Equal([TwitchServerStub.ClientId, TwitchServerStub.OtherClientId], application.Twitch.Conduits.Select(conduit => conduit.ClientId));
            Assert.Equal(application.Twitch.Conduits[1].Id, await GetConduitIdAsync(application));
            Assert.True(application.Twitch.Sessions[0].HasEnded);
        }
    }

    /// <summary>
    /// Without credentials the application runs; saving valid ones connects without a restart and creates the subscriptions
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task SavingCredentialsConnects()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            application.Configure = options => options.MaximumReconnectDelay = TimeSpan.FromHours(1);
            application.Start();

            await application.AddNotificationAsync(TwitchApplication.Channel);
            await application.WaitForStatusAsync(TwitchConnectionStatus.NotConfigured);

            Assert.Empty(application.Twitch.Requests);

            await application.SaveCredentialsAsync(clientSecret: "wrong");
            await application.WaitForStatusAsync(TwitchConnectionStatus.CredentialsRejected);
            await AssertIsRunningAsync(application);
            await application.SaveCredentialsAsync();
            await application.WaitForStatusAsync(TwitchConnectionStatus.Connected);
            await application.WaitForSubscriptionsAsync(3);
        }
    }

    /// <summary>
    /// A failing Twitch does not stop the application, and the attempts continue
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task UnreachableTwitchIsTriedAgain()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            application.Twitch.OnRequest = _ => Task.FromResult<HttpStatusCode?>(HttpStatusCode.ServiceUnavailable);
            application.Start();

            await application.SaveCredentialsAsync();
            await application.WaitForStatusAsync(TwitchConnectionStatus.Disconnected);
            await TwitchApplication.WaitAsync(() => application.Twitch.Requests.Count > 5, "repeated attempts");
            await AssertIsRunningAsync(application);

            application.Twitch.OnRequest = null;

            await application.WaitForStatusAsync(TwitchConnectionStatus.Connected);
        }
    }

    /// <summary>
    /// A session that is closed right after its assignment does not reset the delay
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task ShortSessionsIncreaseDelay()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            application.Configure = options => options.MaximumReconnectDelay = TimeSpan.FromSeconds(1);

            await application.StartConnectedAsync();

            for (var pass = 0; pass < 4; pass++)
            {
                var session = application.Twitch.Sessions[^1];

                await session.CloseAsync(4000, "internal server error");
                await application.WaitForNewSessionAsync(session);
            }

            Assert.All(["0.02", "0.04", "0.08", "0.16"],
                       delay => Assert.Contains($"the next attempt follows in {delay} seconds", application.Logs.GetText(), StringComparison.Ordinal));
        }
    }

    /// <summary>
    /// After a session that lasted long enough the delay starts again at its minimum
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task StableSessionResetsDelay()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            application.Configure = options => options.StableSessionDuration = TimeSpan.Zero;

            await application.StartConnectedAsync();

            for (var pass = 0; pass < 3; pass++)
            {
                var session = application.Twitch.Sessions[^1];

                await session.CloseAsync(4000, "internal server error");
                await application.WaitForNewSessionAsync(session);
            }

            Assert.DoesNotContain("the next attempt follows in 0.04 seconds", application.Logs.GetText(), StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The session of the previous run is still known to Twitch, but does not lead to another connection
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task RestartWithExistingConduitUsesOneSession()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();
            await application.StopAsync();

            application.Configure = options => options.FollowUpDelay = TimeSpan.FromMilliseconds(50);

            var runs = application.Twitch.CountRequests(TwitchServerStub.StreamsRequest);

            application.Start();

            await application.WaitForStatusAsync(TwitchConnectionStatus.Connected);
            await TwitchApplication.WaitAsync(() => application.Twitch.CountRequests(TwitchServerStub.StreamsRequest) > runs + 3, "repeated reconciliation");

            application.Clock.Advance(TimeSpan.FromMinutes(6));

            await application.ReconcileAsync();

            Assert.Contains("GET /helix/eventsub/conduits/shards", application.Twitch.Requests);
            Assert.Equal(2, application.Twitch.Sessions.Count);
        }
    }

    /// <summary>
    /// An answer that shows the state before the assignment does not end the session
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task OutdatedShardAnswerKeepsSession()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();

            application.Twitch.OutdatedShard = new TwitchStubConduit
                                               {
                                                   Id = "outdated",
                                                   ClientId = TwitchServerStub.ClientId,
                                                   SessionId = "previous"
                                               };
            application.Clock.Advance(TimeSpan.FromMinutes(4));

            await application.ReconcileAsync();

            application.Twitch.OutdatedShard = null;
            application.Clock.Advance(TimeSpan.FromMinutes(2));

            await application.ReconcileAsync();

            Assert.False(Assert.Single(application.Twitch.Sessions).HasEnded);
            Assert.False(application.Connection.Session!.HasEnded);
        }
    }

    /// <summary>
    /// A session whose shard was disabled is replaced once, although its connection is still open
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task DisabledShardLeadsToNewSession()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();

            var disabled = application.Twitch.Sessions[0];

            application.Clock.Advance(TimeSpan.FromMinutes(6));
            application.Twitch.Conduits[0].ShardStatus = "websocket_internal_error";

            await application.ReconcileAsync();
            await application.WaitForNewSessionAsync(disabled);
            await application.ReconcileAsync();

            application.Clock.Advance(TimeSpan.FromMinutes(6));

            await application.ReconcileAsync();

            Assert.Equal(2, application.Twitch.Sessions.Count);
            Assert.True(disabled.HasEnded);
        }
    }

    /// <summary>
    /// A signal that names an earlier session does not end the current one
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task LateSignalKeepsNewerSession()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();

            application.Factory.Services.GetRequiredService<TwitchSignals>().NotifySessionUnusable("previous");

            // This is several times as long as the delay before a new session.
            await Task.Delay(TimeSpan.FromMilliseconds(300), TestContext.Current.CancellationToken);

            Assert.False(Assert.Single(application.Twitch.Sessions).HasEnded);
        }
    }

    /// <summary>
    /// Saving the credentials in use only runs the reconciliation
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task SavingSameCredentialsKeepsConnection()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();

            application.Twitch.DeleteSubscriptions("stream.offline");

            await application.SaveCredentialsAsync();
            await application.WaitForSubscriptionsAsync(3);
            await application.SynchronizeAsync();

            Assert.False(Assert.Single(application.Twitch.Sessions).HasEnded);
        }
    }

    /// <summary>
    /// A created conduit is used by the next attempt when its ID could not be stored
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task ConduitIsCreatedOnceWhenStoringFails()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            application.Twitch.OnRequest = _ => Task.FromResult<HttpStatusCode?>(HttpStatusCode.ServiceUnavailable);
            application.Start();

            await application.SaveCredentialsAsync();
            await application.StopAsync();

            application.Twitch.OnRequest = null;
            application.DatabaseFailures.Selector = command => command.Contains("INSERT INTO \"Settings\"", StringComparison.Ordinal);
            application.Start();

            await TwitchApplication.WaitAsync(() => application.DatabaseFailures.Failures >= 3, "failed attempts");

            application.DatabaseFailures.Selector = null;

            await application.WaitForStatusAsync(TwitchConnectionStatus.Connected);

            Assert.Equal(Assert.Single(application.Twitch.Conduits).Id, await GetConduitIdAsync(application));
        }
    }

    /// <summary>
    /// A conduit that Twitch does not list right after its creation is used nevertheless
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task UnlistedConduitIsNotCreatedAgain()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            application.Twitch.HidesConduits = true;
            application.Twitch.RefusesAssignments = true;
            application.Start();

            await application.SaveCredentialsAsync();
            await TwitchApplication.WaitAsync(() => application.Twitch.Sessions.Count >= 3, "failed assignments");

            application.Twitch.RefusesAssignments = false;

            await application.WaitForStatusAsync(TwitchConnectionStatus.Connected);

            Assert.Single(application.Twitch.Conduits);
            Assert.Contains("websocket transport session does not exist", application.Logs.GetText(), StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Creates an event whose message ID is also its title
    /// </summary>
    /// <param name="messageId">ID of the message</param>
    /// <returns>Text of the message</returns>
    private static string CreateChange(string messageId)
    {
        return TwitchMessages.CreateNotification("channel.update", DateTimeOffset.UtcNow, TwitchMessages.CreateChange(TwitchApplication.Channel, messageId, "Game"), messageId);
    }

    /// <summary>
    /// Reads the IDs of the stored changes
    /// </summary>
    /// <param name="application">Application</param>
    /// <returns>IDs in alphabetical order</returns>
    private static Task<List<string>> GetMessageIdsAsync(TwitchApplication application)
    {
        return application.UseDatabaseAsync(context => context.TwitchEvents.Where(twitchEvent => twitchEvent.Type == "channel.update")
                                                                           .Select(twitchEvent => twitchEvent.MessageId)
                                                                           .OrderBy(messageId => messageId)
                                                                           .ToListAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// Reads the stored ID of the conduit
    /// </summary>
    /// <param name="application">Application</param>
    /// <returns>ID</returns>
    private static Task<string> GetConduitIdAsync(TwitchApplication application)
    {
        return application.UseDatabaseAsync(context => context.Settings.Where(setting => setting.Key == EventSubService.ConduitIdKey)
                                                                       .Select(setting => setting.Value)
                                                                       .SingleAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// Asserts that there is a new conduit with all subscriptions and a session
    /// </summary>
    /// <param name="application">Application</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private static async Task AssertRecreatedAsync(TwitchApplication application)
    {
        await application.WaitForSubscriptionsAsync(3);

        var conduit = Assert.Single(application.Twitch.Conduits);

        Assert.Equal(conduit.Id, await GetConduitIdAsync(application));
        Assert.Equal(application.Twitch.Sessions[^1].Id, conduit.SessionId);
        Assert.Equal(2, application.Twitch.Sessions.Count);
        Assert.Equal(["channel.update 2", "stream.offline 1", "stream.online 1"],
                     application.Twitch.Subscriptions.Select(subscription => $"{subscription.Type} {subscription.Version}").Order());
    }

    /// <summary>
    /// Asserts that the application answers requests
    /// </summary>
    /// <param name="application">Application</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private static async Task AssertIsRunningAsync(TwitchApplication application)
    {
        using (var client = application.Factory.CreateClient())
        {
            Assert.Equal("Healthy", await client.GetStringAsync("/health", TestContext.Current.CancellationToken));
        }
    }

    #endregion // Methods
}