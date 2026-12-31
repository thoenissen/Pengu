using System.Net;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using Pengu.Features.Twitch;
using Pengu.Tests.Infrastructure.Database;

namespace Pengu.Tests.Features.Twitch;

/// <summary>
/// Tests for <see cref="TwitchReconciler"/>
/// </summary>
[Trait("Category", "Integration")]
[Collection<PostgresCollection>]
public class TwitchReconcilerTests
{
    #region Constants

    /// <summary>
    /// Name of the request that lists the subscriptions
    /// </summary>
    private const string SubscriptionsRequest = "GET /helix/eventsub/subscriptions";

    #endregion // Constants

    #region Fields

    /// <summary>
    /// Fixture that provides the databases
    /// </summary>
    private readonly PostgresFixture _fixture;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchReconcilerTests"/> class
    /// </summary>
    /// <param name="fixture">Fixture that provides the databases</param>
    public TwitchReconcilerTests(PostgresFixture fixture)
    {
        _fixture = fixture;
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// Missing subscriptions and the ones that are not enabled are created again
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task MissingAndRevokedSubscriptionsAreRestored()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();

            application.Twitch.DeleteSubscriptions("stream.online");
            application.Twitch.Subscriptions[0].Status = "version_removed";

            await application.ReconcileAsync();

            Assert.Equal(["channel.update", "stream.offline", "stream.online"], GetEnabledTypes(application));
        }
    }

    /// <summary>
    /// Subscriptions without a notification are deleted, but only the ones of the conduit in use
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task OrphanedSubscriptionsAreDeleted()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();

            var orphan = application.Twitch.AddSubscription(application.Twitch.Conduits[0].Id, "stream.online", "1", "9999");
            var other = application.Twitch.AddSubscription(application.Twitch.AddConduit(TwitchServerStub.ClientId).Id, "stream.online", "1", "9999");

            await application.ReconcileAsync();

            Assert.DoesNotContain(application.Twitch.Subscriptions, subscription => subscription.Id == orphan.Id);
            Assert.Contains(application.Twitch.Subscriptions, subscription => subscription.Id == other.Id);
            Assert.Equal(4, application.Twitch.Subscriptions.Count);
        }
    }

    /// <summary>
    /// Pausing deletes the subscriptions and resuming creates them again
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task PausedNotificationHasNoSubscriptions()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();
            await application.SetPausedAsync(true);
            await application.ReconcileAsync();

            Assert.Empty(application.Twitch.Subscriptions);

            await application.SetPausedAsync(false);
            await application.ReconcileAsync();

            Assert.Equal(3, application.Twitch.Subscriptions.Count);
        }
    }

    /// <summary>
    /// A deleted notification is removed with its records after two days, also without credentials
    /// </summary>
    /// <param name="hasCredentials">Value indicating whether the credentials are complete</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeletedNotificationIsRemovedAfterTwoDays(bool hasCredentials)
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            if (hasCredentials)
            {
                await application.StartConnectedAsync();
            }
            else
            {
                application.Start();

                await application.AddNotificationAsync(TwitchApplication.Channel);
            }

            await application.UseDatabaseAsync(async context =>
                                               {
                                                   context.TwitchStreams.Add(new TwitchStream
                                                                             {
                                                                                 NotificationId = await context.TwitchNotifications.Select(notification => notification.Id).SingleAsync(TestContext.Current.CancellationToken),
                                                                                 TwitchStreamId = "1",
                                                                                 Title = "Title",
                                                                                 Game = "Game"
                                                                             });

                                                   return await context.SaveChangesAsync(TestContext.Current.CancellationToken);
                                               });
            await application.DeleteNotificationAsync();

            application.Clock.Advance(TimeSpan.FromHours(47));

            await application.ReconcileAsync();

            Assert.Equal((1, 1), await CountAsync());

            application.Clock.Advance(TimeSpan.FromHours(2));

            await application.ReconcileAsync();

            Assert.Equal((0, 0), await CountAsync());

            async Task<(int Notifications, int Streams)> CountAsync()
            {
                return (await application.UseDatabaseAsync(context => context.TwitchNotifications.IgnoreQueryFilters().CountAsync(TestContext.Current.CancellationToken)),
                        (await application.GetStreamsAsync()).Count);
            }
        }
    }

    /// <summary>
    /// A subscription that Twitch refuses does not prevent the others, and it is not requested again before the next regular run
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task RefusedSubscriptionDoesNotStopOthers()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();

            var isRefused = true;

            application.Twitch.DeleteSubscriptions("stream.online");
            application.Twitch.DeleteSubscriptions("stream.offline");
            application.Twitch.OnRequest = request =>
                                           {
                                               var isAffected = request.Name == TwitchServerStub.SubscribeRequest && isRefused;

                                               isRefused &= isAffected == false;

                                               return Task.FromResult<HttpStatusCode?>(isAffected ? HttpStatusCode.Forbidden : null);
                                           };

            await application.ReconcileAsync();

            await AssertIsIdleAsync(application);

            Assert.Equal(2, application.Twitch.Subscriptions.Count);
        }
    }

    /// <summary>
    /// A step that failed for a temporary reason is repeated without another trigger
    /// </summary>
    /// <param name="status">Status of the failed request</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task TemporaryFailureIsRepeated(HttpStatusCode status)
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();

            var failures = 0;

            application.Twitch.DeleteSubscriptions("stream.online");
            application.Twitch.OnRequest = request => Task.FromResult<HttpStatusCode?>(request.Name == TwitchServerStub.SubscribeRequest && failures++ < 3 ? status : null);

            await application.ReconcileAsync();
            await application.WaitForSubscriptionsAsync(3);
            await application.SynchronizeAsync();
            await AssertIsIdleAsync(application);

            Assert.Equal(4, failures);
        }
    }

    /// <summary>
    /// With rejected credentials the reconciliation waits for the next trigger
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task RejectedCredentialsAreNotRepeated()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();

            application.Twitch.RevokeTokens();
            application.Twitch.OnRequest = request => Task.FromResult<HttpStatusCode?>(request.Name == TwitchServerStub.TokenRequest ? HttpStatusCode.Forbidden : null);

            await application.ReconcileAsync();
            await AssertIsIdleAsync(application);
        }
    }

    /// <summary>
    /// A revocation message triggers the reconciliation
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task RevocationRestoresSubscription()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();

            application.Twitch.Subscriptions.Single(subscription => subscription.Type == "stream.offline").Status = "version_removed";

            await application.Twitch.Sessions[0].SendAsync(TwitchMessages.CreateRevocation("stream.offline"));
            await application.WaitForSubscriptionsAsync(3);

            Assert.Contains("revoked the subscription stream.offline: version_removed", application.Logs.GetText(), StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The run after a revocation is repeated, because Twitch can still list the subscription as enabled; a run in between does not prevent this
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task RevocationRequiresRepetition()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();

            application.Clock.Advance(TimeSpan.FromMinutes(6));
            SetFollowUpDelay(application, TimeSpan.FromMilliseconds(500));

            var runs = 0;

            // The first two runs see the state before the revocation.
            application.Twitch.OnRequest = request =>
                                           {
                                               if (request.Name == SubscriptionsRequest && ++runs == 3)
                                               {
                                                   application.Twitch.Subscriptions.Single(subscription => subscription.Type == "stream.offline").Status = "version_removed";
                                               }

                                               return Task.FromResult<HttpStatusCode?>(null);
                                           };

            await application.Twitch.Sessions[0].SendAsync(TwitchMessages.CreateRevocation("stream.offline"));
            await TwitchApplication.WaitAsync(() => Volatile.Read(ref runs) > 0, "first run");
            await application.ReconcileAsync();
            await TwitchApplication.WaitAsync(() => application.Twitch.Subscriptions.Count == 4, "restored subscription");

            Assert.Equal(["channel.update", "stream.offline", "stream.online"], GetEnabledTypes(application));
        }
    }

    /// <summary>
    /// The run that creates a subscription is repeated, because a stream that started just before may not be listed yet; a run in between does not prevent this
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task CreatedSubscriptionRequiresRepetition()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();

            application.Clock.Advance(TimeSpan.FromMinutes(6));
            SetFollowUpDelay(application, TimeSpan.FromMilliseconds(500));

            application.Twitch.DeleteSubscriptions("stream.online");
            application.Twitch.StartStream(TwitchApplication.Channel, "1");
            ShowStreamsFromRun(application, 3);

            await application.ReconcileAsync();
            await application.ReconcileAsync();
            await application.WaitForStreamAsync(stream => stream is { TwitchStreamId: "1", IsLive: true }, "recorded start");
        }
    }

    /// <summary>
    /// A repetition that was required later takes place although an earlier one was due in between
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task EveryRequiredRepetitionTakesPlace()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();

            application.Clock.Advance(TimeSpan.FromMinutes(6));
            application.Twitch.DeleteSubscriptions("stream.offline");
            SetFollowUpDelay(application, TimeSpan.FromMilliseconds(200));

            // Two requested runs and the repetition of the first one see the state before the start.
            application.Twitch.StartStream(TwitchApplication.Channel, "1");
            ShowStreamsFromRun(application, 4);

            await application.ReconcileAsync();

            application.Twitch.DeleteSubscriptions("stream.online");
            SetFollowUpDelay(application, TimeSpan.FromSeconds(3));

            await application.ReconcileAsync();
            await application.WaitForStreamAsync(stream => stream is { TwitchStreamId: "1", IsLive: true }, "recorded start");
        }
    }

    /// <summary>
    /// The start of the application records a stream that started during the downtime, even without a session
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task StartupRecordsMissedStart()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();
            await application.StopAsync();

            application.Twitch.StartStream(TwitchApplication.Channel, "1");
            application.Twitch.RefusesConnections = true;
            application.Start();

            await application.WaitForStreamAsync(stream => stream is { TwitchStreamId: "1", Title: "Title", Game: "Game", IsLive: true }, "recorded start");

            Assert.Single(application.Twitch.Sessions);
        }
    }

    /// <summary>
    /// The regular run restores a subscription that disappeared without a message
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task PeriodicRunRepairsSubscription()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            application.Configure = options => options.FollowUpDelay = options.ReconciliationInterval = TimeSpan.FromMilliseconds(50);

            await application.StartConnectedAsync();

            // Nothing is new anymore, so only the regular interval is left.
            application.Clock.Advance(TimeSpan.FromMinutes(6));

            await application.SynchronizeAsync();

            application.Twitch.DeleteSubscriptions("stream.offline");

            await application.WaitForSubscriptionsAsync(3);

            Assert.Single(application.Twitch.Sessions);
        }
    }

    /// <summary>
    /// The regular run records a stream whose events were lost
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task PeriodicRunRecordsLostStartAndEnd()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            application.Configure = options => options.FollowUpDelay = options.ReconciliationInterval = TimeSpan.FromMilliseconds(50);

            await application.StartConnectedAsync();

            // Nothing is new anymore, so only the regular interval is left.
            application.Clock.Advance(TimeSpan.FromMinutes(6));

            await application.SynchronizeAsync();

            var startedAt = application.Now;

            application.Twitch.StartStream(TwitchApplication.Channel, "1");

            await application.WaitForStreamAsync(stream => stream is { TwitchStreamId: "1", IsLive: true }, "recorded start");

            application.Clock.Advance(TimeSpan.FromMinutes(20));

            var evidence = startedAt.AddMinutes(15);

            await application.WaitForStreamAsync(stream => stream.LastSeenLiveAt == evidence, "evidence");

            application.Twitch.EndStream(TwitchApplication.Channel);

            var stream = await application.WaitForStreamAsync(stream => stream.IsLive == false, "recorded end");

            Assert.Null(stream.EndedAt);
            Assert.Equal(evidence, stream.LastSeenLiveAt);
            Assert.False(Assert.Single(application.Twitch.Sessions).HasEnded);
        }
    }

    /// <summary>
    /// New names are stored, also for a paused notification, and a channel that Twitch does not return keeps its names
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task MissingChannelKeepsNames()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();
            await application.AddNotificationAsync("2000");
            await application.AddNotificationAsync("3000", isPaused: true);

            application.Twitch.AddUser("2000", "second", "Second");
            application.Twitch.AddUser("3000", "third", "Third");

            await application.ReconcileAsync();

            Assert.Equal([(TwitchApplication.Channel, "login1000", "Name1000"), ("2000", "second", "Second"), ("3000", "third", "Third")],
                         await GetNamesAsync(application));
        }
    }

    /// <summary>
    /// A new profile image is stored, also when the names stay the same
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task NewProfileImageIsStored()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();

            foreach (var address in new[] { "https://example.com/first.png", "https://example.com/second.png" })
            {
                application.Twitch.AddUser(TwitchApplication.Channel, "login1000", "Name1000", address);

                await application.ReconcileAsync();

                Assert.Equal(address,
                             await application.UseDatabaseAsync(context => context.TwitchNotifications.Select(notification => notification.ProfileImageAddress)
                                                                                                      .SingleAsync(TestContext.Current.CancellationToken)));
            }
        }
    }

    /// <summary>
    /// A deleted notification keeps its names, while the ones of the other notifications are stored
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task DeletedNotificationKeepsNames()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();
            await application.DeleteNotificationAsync();
            await application.AddNotificationAsync("2000");

            application.Twitch.AddUser(TwitchApplication.Channel, "name", "Name");
            application.Twitch.AddUser("2000", "second", "Second");

            await application.ReconcileAsync();

            Assert.Equal([("2000", "second", "Second")], await GetNamesAsync(application));
            Assert.Equal("login1000",
                         await application.UseDatabaseAsync(context => context.TwitchNotifications.IgnoreQueryFilters()
                                                                                                  .Where(notification => notification.TwitchUserId == TwitchApplication.Channel)
                                                                                                  .Select(notification => notification.Login)
                                                                                                  .SingleAsync(TestContext.Current.CancellationToken)));
        }
    }

    /// <summary>
    /// When the names cannot be read, they stay and the rest of the reconciliation takes place. A later run stores them.
    /// </summary>
    /// <param name="status">Status of the failed request</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task FailedNameRefreshDoesNotStopOtherSteps(HttpStatusCode status)
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();

            var requests = application.Twitch.CountRequests(TwitchServerStub.UsersRequest);

            application.Twitch.AddUser(TwitchApplication.Channel, "renamed", "Renamed");
            application.Twitch.DeleteSubscriptions("stream.online");
            application.Twitch.StartStream(TwitchApplication.Channel, "1", application.Now.AddMinutes(-10));
            application.Twitch.OnRequest = request => Task.FromResult<HttpStatusCode?>(request.Name == TwitchServerStub.UsersRequest ? status : null);

            await application.ReconcileAsync();

            Assert.True(application.Twitch.CountRequests(TwitchServerStub.UsersRequest) > requests, "The names were not requested.");
            Assert.Equal(["channel.update", "stream.offline", "stream.online"], GetEnabledTypes(application));
            Assert.Equal("1", Assert.Single(await application.GetStreamsAsync()).TwitchStreamId);
            Assert.Equal([(TwitchApplication.Channel, "login1000", "Name1000")], await GetNamesAsync(application));

            // The failure must end with its step, otherwise the result of the whole run is lost.
            Assert.Contains("Refreshing the names and profile images of the channels failed during the reconciliation", application.Logs.GetText(), StringComparison.Ordinal);

            application.Twitch.OnRequest = null;

            await application.ReconcileAsync();

            Assert.Equal([(TwitchApplication.Channel, "renamed", "Renamed")], await GetNamesAsync(application));
        }
    }

    /// <summary>
    /// An end during a downtime or an interruption is recorded without a time
    /// </summary>
    /// <param name="isRestarted">Value indicating whether the application is restarted; otherwise only the connection is lost</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MissedEndIsRecordedAsUnknown(bool isRestarted)
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();

            var startedAt = application.Now;

            await application.StartStreamAsync("1");

            application.Clock.Advance(TimeSpan.FromMinutes(30));

            if (isRestarted)
            {
                await application.StopAsync();
            }
            else
            {
                await application.LoseConnectionAsync(true);
            }

            application.Twitch.EndStream(TwitchApplication.Channel);
            application.Twitch.RefusesConnections = false;

            if (isRestarted)
            {
                application.Start();
            }

            var stream = await application.WaitForStreamAsync(stream => stream.IsLive == false, "recorded end");

            Assert.Null(stream.EndedAt);

            // Only a session that is still known proves that the stream was live until its last message.
            AssertTime(isRestarted ? startedAt : startedAt.AddMinutes(30), stream.LastSeenLiveAt);
        }
    }

    /// <summary>
    /// A stream that is live after a missed end was recorded continues
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task StreamWithUnknownEndIsReopened()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();
            await application.StartStreamAsync("1");

            application.Clock.Advance(TimeSpan.FromMinutes(30));
            application.Twitch.OutdatedStreams = new Dictionary<string, TwitchStubStream>();

            await application.ReconcileAsync();

            Assert.False(Assert.Single(await application.GetStreamsAsync()).IsLive);

            application.Twitch.OutdatedStreams = null;

            await application.ReconcileAsync();

            var stream = Assert.Single(await application.GetStreamsAsync());

            Assert.True(stream.IsLive);
            Assert.Equal(application.Now.AddMinutes(-5), stream.LastSeenLiveAt);
        }
    }

    /// <summary>
    /// A stream that Twitch does not list yet stays live; the repeated run decides without another trigger
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task RecentStartIsNotEnded()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            application.Configure = options => options.FollowUpDelay = TimeSpan.FromMilliseconds(50);

            await application.StartConnectedAsync();

            application.Clock.Advance(TimeSpan.FromMinutes(10));

            await application.ReconcileAsync();

            application.Twitch.OutdatedStreams = new Dictionary<string, TwitchStubStream>();

            await application.StartStreamAsync("1");
            await application.ReconcileAsync();

            application.Clock.Advance(TimeSpan.FromMinutes(4));

            await application.ReconcileAsync();

            Assert.True(Assert.Single(await application.GetStreamsAsync()).IsLive);

            application.Clock.Advance(TimeSpan.FromMinutes(2));

            await application.WaitForStreamAsync(stream => stream is { IsLive: false, EndedAt: null }, "recorded end");
        }
    }

    /// <summary>
    /// A stream that Twitch still lists right after its end stays ended; the repeated run decides without another trigger
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task RecentEndIsNotReopened()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            application.Configure = options => options.FollowUpDelay = TimeSpan.FromMilliseconds(50);

            await application.StartConnectedAsync();

            application.Clock.Advance(TimeSpan.FromMinutes(10));

            await application.ReconcileAsync();

            await application.StartStreamAsync("1");

            application.Clock.Advance(TimeSpan.FromMinutes(20));

            await application.PublishAsync("stream.offline", TwitchMessages.CreateEnd(TwitchApplication.Channel, "1"));

            application.Clock.Advance(TimeSpan.FromMinutes(4));

            await application.ReconcileAsync();

            Assert.False(Assert.Single(await application.GetStreamsAsync()).IsLive);

            application.Clock.Advance(TimeSpan.FromMinutes(2));

            await application.WaitForStreamAsync(stream => stream is { IsLive: true, EndedAt: null }, "opened record");
        }
    }

    /// <summary>
    /// While the end of the previous stream can still arrive, the start is not recorded; the repeated run decides without another trigger
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task RecentRestartIsLeftToEvents()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            application.Configure = options => options.FollowUpDelay = TimeSpan.FromMilliseconds(50);

            await application.StartConnectedAsync();

            application.Clock.Advance(TimeSpan.FromMinutes(10));

            await application.ReconcileAsync();

            await application.StartStreamAsync("1");

            application.Clock.Advance(TimeSpan.FromMinutes(20));
            application.Twitch.StartStream(TwitchApplication.Channel, "2");

            await application.ReconcileAsync();

            application.Clock.Advance(TimeSpan.FromMinutes(4));

            await application.ReconcileAsync();

            Assert.Equal("1", Assert.Single(await application.GetStreamsAsync()).TwitchStreamId);

            application.Clock.Advance(TimeSpan.FromMinutes(2));

            await TwitchApplication.WaitAsync(async () => (await application.GetStreamsAsync()).Count == 2, "new record");
        }
    }

    /// <summary>
    /// An answer that still shows the previous stream does not change the new record
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task OutdatedStreamIsIgnored()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();

            application.Twitch.StartStream(TwitchApplication.Channel, "1");
            application.Twitch.OutdatedStreams = application.Twitch.Streams;
            application.Clock.Advance(TimeSpan.FromMinutes(2));

            await application.StartStreamAsync("2");
            await application.ReconcileAsync();

            var stream = Assert.Single(await application.GetStreamsAsync());

            Assert.Equal(("2", true), (stream.TwitchStreamId, stream.IsLive));
        }
    }

    /// <summary>
    /// An outdated answer does not replace a title that changed just before; the repeated run decides without another trigger
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task RecentChangeIsKept()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            application.Configure = options => options.FollowUpDelay = TimeSpan.FromMilliseconds(50);

            await application.StartConnectedAsync();

            application.Clock.Advance(TimeSpan.FromMinutes(10));

            await application.ReconcileAsync();

            await application.StartStreamAsync("1");

            application.Clock.Advance(TimeSpan.FromMinutes(20));

            await application.PublishAsync("channel.update", TwitchMessages.CreateChange(TwitchApplication.Channel, "changed", "changed"));
            await application.ReconcileAsync();

            Assert.Equal("changed", Assert.Single(await application.GetStreamsAsync()).Title);

            application.Twitch.SetChannel(TwitchApplication.Channel, "changed again", "changed again");
            application.Clock.Advance(TimeSpan.FromMinutes(6));

            await application.WaitForStreamAsync(stream => stream is { Title: "changed again", Game: "changed again" }, "current title");
        }
    }

    /// <summary>
    /// A title that changed during an interruption is read from Twitch
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task LostChangeIsRecovered()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();
            await application.StartStreamAsync("1");

            application.Twitch.SetChannel(TwitchApplication.Channel, "missed", "missed");

            await application.LoseConnectionAsync();
            await application.WaitForStreamAsync(stream => stream is { Title: "missed", Game: "missed" }, "current title");
        }
    }

    /// <summary>
    /// A stream that restarts shortly after the last message of the previous session continues the record
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task RestartAfterShortInterruptionContinuesRecord()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();
            await application.StartStreamAsync("1");

            var startedAt = application.Now;

            application.Clock.Advance(TimeSpan.FromMinutes(30));

            await application.LoseConnectionAsync(true);
            await RestartStreamAsync(application, 10);

            var stream = await application.WaitForStreamAsync(stream => stream.TwitchStreamId == "2", "continued record");

            Assert.Equal((startedAt, startedAt.AddMinutes(40), true), (stream.StartedAt, stream.LiveSince, stream.IsLive));
        }
    }

    /// <summary>
    /// A stream that starts long after the previous one was last known to be live is a new one
    /// </summary>
    /// <param name="isRestarted">Value indicating whether the application is restarted; otherwise only the connection is lost</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RestartAfterLongInterruptionCreatesRecord(bool isRestarted)
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();
            await application.StartStreamAsync("1");

            var startedAt = application.Now;

            application.Clock.Advance(TimeSpan.FromMinutes(30));

            if (isRestarted)
            {
                await application.StopAsync();

                application.Twitch.EndStream(TwitchApplication.Channel);
                application.Clock.Advance(TimeSpan.FromMinutes(5));
                application.Twitch.StartStream(TwitchApplication.Channel, "2");
                application.Start();
            }
            else
            {
                await application.LoseConnectionAsync(true);
                await RestartStreamAsync(application, 11);
            }

            // A restarted application only knows the last evidence in the database.
            await AssertNewRecordAsync(application, isRestarted ? startedAt : startedAt.AddMinutes(30));
        }
    }

    /// <summary>
    /// Sessions that were never assigned, or were lost before the interruption was settled, do not prove that a stream was live
    /// </summary>
    /// <param name="isAssigned">Value indicating whether the sessions are assigned</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FailedSessionsDoNotExtendLastSeen(bool isAssigned)
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();
            await application.StartStreamAsync("1");

            var startedAt = application.Now;

            application.Clock.Advance(TimeSpan.FromMinutes(30));

            if (isAssigned)
            {
                application.Twitch.OnRequest = request => Task.FromResult<HttpStatusCode?>(request.Name == "GET /helix/eventsub/subscriptions" ? HttpStatusCode.ServiceUnavailable : null);
            }
            else
            {
                application.Twitch.RefusesAssignments = true;
            }

            var lost = await application.LoseConnectionAsync();

            application.Clock.Advance(TimeSpan.FromMinutes(2));
            application.Twitch.EndStream(TwitchApplication.Channel);

            if (isAssigned)
            {
                await application.WaitForNewSessionAsync(lost);

                application.Clock.Advance(TimeSpan.FromMinutes(118));

                await application.LoseConnectionAsync(true);
            }
            else
            {
                var sessions = application.Twitch.Sessions.Count;

                await TwitchApplication.WaitAsync(() => application.Twitch.Sessions.Count > sessions + 2, "sessions without an assignment");

                application.Clock.Advance(TimeSpan.FromMinutes(118));
            }

            application.Twitch.StartStream(TwitchApplication.Channel, "2");
            application.Twitch.OnRequest = null;
            application.Twitch.RefusesAssignments = false;
            application.Twitch.RefusesConnections = false;

            await AssertNewRecordAsync(application, startedAt.AddMinutes(30));
        }
    }

    /// <summary>
    /// Without the subscription for the end, a connection does not prove that a stream was live
    /// </summary>
    /// <param name="isAnnounced">Value indicating whether Twitch sends a revocation message</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MissingSubscriptionDoesNotExtendLastSeen(bool isAnnounced)
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();
            await application.StartStreamAsync("1");

            var startedAt = application.Now;

            application.Clock.Advance(TimeSpan.FromMinutes(10));

            var subscription = application.Twitch.Subscriptions.Single(subscription => subscription.Type == "stream.offline");

            subscription.Status = "version_removed";
            application.Twitch.EndStream(TwitchApplication.Channel);

            if (isAnnounced)
            {
                await application.Twitch.Sessions[0].SendAsync(TwitchMessages.CreateRevocation("stream.offline"));
                await application.WaitForSubscriptionsAsync(3);
            }
            else
            {
                application.Twitch.DeleteSubscriptions("stream.offline");
            }

            application.Clock.Advance(TimeSpan.FromMinutes(60));

            await application.LoseConnectionAsync(true);
            await RestartStreamAsync(application, 5);
            await AssertNewRecordAsync(application, startedAt);
        }
    }

    /// <summary>
    /// An end during a pause is not known, so the connection afterwards does not prove that the stream was live
    /// </summary>
    /// <param name="isReconciled">Value indicating whether the subscriptions are deleted during the pause</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PausedNotificationDoesNotExtendLastSeen(bool isReconciled)
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();
            await application.StartStreamAsync("1");

            var startedAt = application.Now;

            application.Clock.Advance(TimeSpan.FromMinutes(10));

            await application.SetPausedAsync(true);

            if (isReconciled)
            {
                await application.ReconcileAsync();
            }
            else
            {
                await application.PublishAsync("stream.offline", TwitchMessages.CreateEnd(TwitchApplication.Channel, "1"));
            }

            application.Twitch.EndStream(TwitchApplication.Channel);

            await application.SetPausedAsync(false);

            application.Clock.Advance(TimeSpan.FromMinutes(60));

            await application.LoseConnectionAsync(true);
            await RestartStreamAsync(application, 5);
            await AssertNewRecordAsync(application, startedAt);
        }
    }

    /// <summary>
    /// An answer that still lists a stream after an interruption does not prove that the next session would have received its end
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task OutdatedLiveAnswerDoesNotCover()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();
            await application.StartStreamAsync("1");

            var startedAt = application.Now;

            application.Clock.Advance(TimeSpan.FromMinutes(30));

            var lost = await application.LoseConnectionAsync(true);

            application.Twitch.OutdatedStreams = application.Twitch.Streams;
            application.Twitch.EndStream(TwitchApplication.Channel);
            application.Clock.Advance(TimeSpan.FromMinutes(2));
            application.Twitch.RefusesConnections = false;

            await application.WaitForNewSessionAsync(lost);
            await application.ReconcileAsync();

            application.Clock.Advance(TimeSpan.FromMinutes(30));

            await application.LoseConnectionAsync(true);

            application.Twitch.OutdatedStreams = null;

            await RestartStreamAsync(application, 5);
            await AssertNewRecordAsync(application, startedAt.AddMinutes(30));
        }
    }

    /// <summary>
    /// When an end is lost without an interruption, the last messages of the session do not prove that the stream was live
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task LostEndInRunningSessionKeepsLastEvidence()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();
            await application.StartStreamAsync("1");

            var startedAt = application.Now;

            application.Clock.Advance(TimeSpan.FromMinutes(40));

            await application.ReconcileAsync();

            application.Twitch.EndStream(TwitchApplication.Channel);
            application.Clock.Advance(TimeSpan.FromMinutes(30));
            application.Twitch.StartStream(TwitchApplication.Channel, "2");

            await application.Twitch.PublishAsync(TwitchApplication.Channel, "stream.online", TwitchMessages.CreateStart(TwitchApplication.Channel, "2", application.Now));

            await application.WaitForWaitingEventsAsync(1);

            // The start waits for the end that never arrives.
            application.Clock.Advance(TimeSpan.FromSeconds(31));

            await AssertNewRecordAsync(application, startedAt.AddMinutes(35));
        }
    }

    /// <summary>
    /// When a session delivers the start of the next stream before it is lost, its last message does not prove that the previous stream was live
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task ReceivedStartRevealsLostEnd()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();
            await application.StartStreamAsync("1");

            var startedAt = application.Now;

            application.Clock.Advance(TimeSpan.FromMinutes(120));

            application.Twitch.StartStream(TwitchApplication.Channel, "2");
            application.Twitch.OnRequest = request => Task.FromResult<HttpStatusCode?>(request.Name == TwitchServerStub.ChannelsRequest ? HttpStatusCode.ServiceUnavailable : null);

            await application.Twitch.PublishAsync(TwitchApplication.Channel, "stream.online", TwitchMessages.CreateStart(TwitchApplication.Channel, "2", application.Now));
            await application.WaitForWaitingEventsAsync(1);

            application.Clock.Advance(TimeSpan.FromMinutes(1));

            var lost = await application.LoseConnectionAsync();

            await application.WaitForNewSessionAsync(lost);

            application.Twitch.OnRequest = null;

            await AssertNewRecordAsync(application, startedAt);
        }
    }

    /// <summary>
    /// Lists the types of the enabled subscriptions
    /// </summary>
    /// <param name="application">Application</param>
    /// <returns>Types in alphabetical order</returns>
    private static IEnumerable<string> GetEnabledTypes(TwitchApplication application)
    {
        return application.Twitch.Subscriptions.Where(subscription => subscription.Status == "enabled")
                                               .Select(subscription => subscription.Type)
                                               .Order();
    }

    /// <summary>
    /// Ends the first stream during an interruption, starts another one later and allows the connection again
    /// </summary>
    /// <param name="application">Application</param>
    /// <param name="minutes">Minutes until the start</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private static async Task RestartStreamAsync(TwitchApplication application, int minutes)
    {
        application.Twitch.EndStream(TwitchApplication.Channel);
        application.Clock.Advance(TimeSpan.FromMinutes(minutes));
        application.Twitch.StartStream(TwitchApplication.Channel, "2");
        application.Twitch.RefusesConnections = false;

        await application.WaitForStatusAsync(TwitchConnectionStatus.Connected);
    }

    /// <summary>
    /// Asserts that the second stream gets a record of its own and that the first one has a missed end
    /// </summary>
    /// <param name="application">Application</param>
    /// <param name="lastSeenLiveAt">Expected time at which the first stream was last known to be live</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private static async Task AssertNewRecordAsync(TwitchApplication application, DateTimeOffset lastSeenLiveAt)
    {
        await TwitchApplication.WaitAsync(async () => (await application.GetStreamsAsync()).Any(stream => stream.TwitchStreamId == "2"), "recorded start");

        var streams = await application.GetStreamsAsync();

        Assert.Equal([("1", false, null), ("2", true, (DateTimeOffset?)null)], streams.Select(stream => (stream.TwitchStreamId, stream.IsLive, stream.EndedAt)));
        AssertTime(lastSeenLiveAt, streams[0].LastSeenLiveAt);
    }

    /// <summary>
    /// Compares a time that can be a few microseconds later, because the application gives every message a time of its own
    /// </summary>
    /// <param name="expected">Expected time</param>
    /// <param name="actual">Actual time</param>
    private static void AssertTime(DateTimeOffset expected, DateTimeOffset actual)
    {
        Assert.Equal(expected, actual, TimeSpan.FromMilliseconds(1));
    }

    /// <summary>
    /// Changes the time before a repetition in the running application, so the ones that were required before stay without an effect
    /// </summary>
    /// <param name="application">Application</param>
    /// <param name="delay">Time</param>
    private static void SetFollowUpDelay(TwitchApplication application, TimeSpan delay)
    {
        application.Factory.Services.GetRequiredService<IOptions<TwitchOptions>>().Value.FollowUpDelay = delay;
    }

    /// <summary>
    /// Lets Twitch list the live streams only from a certain run on
    /// </summary>
    /// <param name="application">Application</param>
    /// <param name="number">Number of the run, starting with one for the next run</param>
    private static void ShowStreamsFromRun(TwitchApplication application, int number)
    {
        var runs = 0;

        application.Twitch.OutdatedStreams = new Dictionary<string, TwitchStubStream>();
        application.Twitch.OnRequest = request =>
                                       {
                                           if (request.Name == TwitchServerStub.StreamsRequest && ++runs == number)
                                           {
                                               application.Twitch.OutdatedStreams = null;
                                           }

                                           return Task.FromResult<HttpStatusCode?>(null);
                                       };
    }

    /// <summary>
    /// Reads the stored names of all channels
    /// </summary>
    /// <param name="application">Application</param>
    /// <returns>User ID, login and display name in the order of the user IDs</returns>
    private static async Task<IReadOnlyList<(string TwitchUserId, string Login, string DisplayName)>> GetNamesAsync(TwitchApplication application)
    {
        var notifications = await application.UseDatabaseAsync(context => context.TwitchNotifications.AsNoTracking()
                                                                                                     .OrderBy(notification => notification.TwitchUserId)
                                                                                                     .ToListAsync(TestContext.Current.CancellationToken));

        return [.. notifications.Select(notification => (notification.TwitchUserId, notification.Login, notification.DisplayName))];
    }

    /// <summary>
    /// Asserts that nothing is requested without a trigger
    /// </summary>
    /// <param name="application">Application</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private static async Task AssertIsIdleAsync(TwitchApplication application)
    {
        var requests = application.Twitch.Requests.Count;

        // This is several times as long as the delay after a temporary failure.
        await Task.Delay(TimeSpan.FromMilliseconds(400), TestContext.Current.CancellationToken);

        Assert.Equal(requests, application.Twitch.Requests.Count);
    }

    #endregion // Methods
}