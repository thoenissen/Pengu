using System.Net;

using Microsoft.EntityFrameworkCore;

using Pengu.Features.Twitch;
using Pengu.Tests.Infrastructure.Database;

namespace Pengu.Tests.Features.Twitch;

/// <summary>
/// Tests the way of an event from the WebSocket to the recorded stream
/// </summary>
[Trait("Category", "Integration")]
[Collection<PostgresCollection>]
public class TwitchEventTests
{
    #region Fields

    /// <summary>
    /// Fixture that provides the databases
    /// </summary>
    private readonly PostgresFixture _fixture;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchEventTests"/> class
    /// </summary>
    /// <param name="fixture">Fixture that provides the databases</param>
    public TwitchEventTests(PostgresFixture fixture)
    {
        _fixture = fixture;
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// A stream is recorded with title and game of the API, a change updates them, and the end is recorded
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task StreamIsRecorded()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();

            application.Twitch.SetChannel(TwitchApplication.Channel, "First title", "First game");

            var startedAt = application.Now;

            await application.StartStreamAsync("1");

            var stream = Assert.Single(await application.GetStreamsAsync());

            Assert.Equal(("1", "First title", "First game", true), (stream.TwitchStreamId, stream.Title, stream.Game, stream.IsLive));
            Assert.Equal((startedAt, startedAt, startedAt, null), (stream.StartedAt, stream.LiveSince, stream.LastSeenLiveAt, stream.EndedAt));

            application.Clock.Advance(TimeSpan.FromHours(1));

            await application.PublishAsync("channel.update", TwitchMessages.CreateChange(TwitchApplication.Channel, "Second title", "Second game"));

            stream = Assert.Single(await application.GetStreamsAsync());

            Assert.Equal(("Second title", "Second game", true), (stream.Title, stream.Game, stream.IsLive));

            application.Clock.Advance(TimeSpan.FromHours(1));

            await application.PublishAsync("stream.offline", TwitchMessages.CreateEnd(TwitchApplication.Channel, "1"));

            stream = Assert.Single(await application.GetStreamsAsync());

            Assert.False(stream.IsLive);
            Assert.Equal(startedAt.AddHours(2), stream.EndedAt);
            Assert.Equal(startedAt, stream.StartedAt);
        }
    }

    /// <summary>
    /// A message that is delivered twice is processed once
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task DuplicateIsProcessedOnce()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();
            await application.StartStreamAsync("1");

            await PublishChangeAsync(application, "first");
            await PublishChangeAsync(application, "second");
            await PublishChangeAsync(application, "first");

            Assert.Equal("second", Assert.Single(await application.GetStreamsAsync()).Title);
            Assert.Equal(2, await CountChangesAsync(application));
        }
    }

    /// <summary>
    /// A restarted application knows the messages that it processed before
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task EventIsNotProcessedAgainAfterRestart()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();
            await application.StartStreamAsync("1");
            await PublishChangeAsync(application, "first");
            await PublishChangeAsync(application, "second");
            await application.StopAsync();

            application.Start();

            await application.WaitForStatusAsync(TwitchConnectionStatus.Connected);
            await PublishChangeAsync(application, "first");

            Assert.Equal("second", Assert.Single(await application.GetStreamsAsync()).Title);
            Assert.Equal(2, await CountChangesAsync(application));
        }
    }

    /// <summary>
    /// Events are stored while the processing waits for the Twitch API
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task ReceivingContinuesWhileTwitchApiBlocks()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();

            var answer = new TaskCompletionSource();
            var requests = application.Twitch.CountRequests(TwitchServerStub.ChannelsRequest);

            application.Twitch.OnRequest = async request =>
                                           {
                                               if (request.Name == TwitchServerStub.ChannelsRequest)
                                               {
                                                   await answer.Task;
                                               }

                                               return null;
                                           };
            application.Twitch.StartStream(TwitchApplication.Channel, "1");

            Assert.True(await application.Twitch.PublishAsync(TwitchApplication.Channel, "stream.online", TwitchMessages.CreateStart(TwitchApplication.Channel, "1", application.Now)));

            await TwitchApplication.WaitAsync(() => application.Twitch.CountRequests(TwitchServerStub.ChannelsRequest) > requests, "blocked request");

            Assert.True(await application.Twitch.PublishAsync(TwitchApplication.Channel, "channel.update", TwitchMessages.CreateChange(TwitchApplication.Channel, "first", "Game")));
            Assert.True(await application.Twitch.PublishAsync(TwitchApplication.Channel, "channel.update", TwitchMessages.CreateChange(TwitchApplication.Channel, "second", "Game")));

            await TwitchApplication.WaitAsync(async () => await CountChangesAsync(application) == 2, "stored changes");

            Assert.Empty(await application.GetStreamsAsync());

            answer.SetResult();

            await application.WaitForStreamAsync(stream => stream.Title == "second", "processed events");
        }
    }

    /// <summary>
    /// An event that fails is repeated before the ones behind it
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task TemporaryFailureKeepsOrder()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();

            application.Twitch.OnRequest = request => Task.FromResult<HttpStatusCode?>(request.Name == TwitchServerStub.ChannelsRequest ? HttpStatusCode.ServiceUnavailable : null);
            application.Twitch.StartStream(TwitchApplication.Channel, "1");

            var requests = application.Twitch.CountRequests(TwitchServerStub.ChannelsRequest);

            await application.Twitch.PublishAsync(TwitchApplication.Channel, "stream.online", TwitchMessages.CreateStart(TwitchApplication.Channel, "1", application.Now));
            await application.Twitch.PublishAsync(TwitchApplication.Channel, "channel.update", TwitchMessages.CreateChange(TwitchApplication.Channel, "changed", "Game"));
            await TwitchApplication.WaitAsync(() => application.Twitch.CountRequests(TwitchServerStub.ChannelsRequest) >= requests + 5, "repeated attempts");

            application.Twitch.OnRequest = null;

            await application.WaitForStreamAsync(stream => stream.Title == "changed", "processed events");
        }
    }

    /// <summary>
    /// An event that cannot be read is given up at once and requests a reconciliation
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task MalformedEventDoesNotBlock()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();

            var runs = application.Twitch.CountRequests(TwitchServerStub.StreamsRequest);

            await application.PublishAsync("stream.online",
                                           new
                                           {
                                               unknown = true
                                           });
            await application.StartStreamAsync("1");
            await application.SynchronizeAsync();

            Assert.Single(await application.GetStreamsAsync());
            Assert.Equal(runs + 1, application.Twitch.CountRequests(TwitchServerStub.StreamsRequest));
            Assert.Contains("cannot be processed and is given up", application.Logs.GetText(), StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Events of a paused or unknown channel are processed without an effect
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task EventsWithoutActiveNotificationHaveNoEffect()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();
            await application.SetPausedAsync(true);
            await application.StartStreamAsync("1");
            await application.UseDatabaseAsync(context => context.TwitchNotifications.ExecuteDeleteAsync(TestContext.Current.CancellationToken));
            await application.StartStreamAsync("2");

            Assert.Empty(await application.GetStreamsAsync());
        }
    }

    /// <summary>
    /// Processed events are deleted after one day
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task OldEventsAreDeleted()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();
            await PublishChangeAsync(application, "old");

            application.Clock.Advance(TimeSpan.FromHours(23));

            await application.ReconcileAsync();

            Assert.Equal(1, await CountChangesAsync(application));

            application.Clock.Advance(TimeSpan.FromHours(2));

            await PublishChangeAsync(application, "new");
            await application.ReconcileAsync();

            Assert.Equal(1, await CountChangesAsync(application));
        }
    }

    /// <summary>
    /// While the database fails, an event is repeated without a limit and applied once afterwards
    /// </summary>
    /// <param name="failingCommand">Beginning of the commands that fail</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData("FROM \"TwitchEvents\"")]
    [InlineData("INSERT INTO \"TwitchStreams\"")]
    [InlineData("UPDATE \"TwitchEvents\"")]
    public async Task DatabaseFailureKeepsEvent(string failingCommand)
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();

            application.Twitch.StartStream(TwitchApplication.Channel, "1");
            application.DatabaseFailures.Selector = command => command.Contains(failingCommand, StringComparison.Ordinal);

            await application.Twitch.PublishAsync(TwitchApplication.Channel, "stream.online", TwitchMessages.CreateStart(TwitchApplication.Channel, "1", application.Now));
            await TwitchApplication.WaitAsync(() => application.DatabaseFailures.Failures >= 4, "repeated attempts");

            application.Clock.Advance(TimeSpan.FromMinutes(11));

            await TwitchApplication.WaitAsync(() => application.DatabaseFailures.Failures >= 8, "repeated attempts after the lifetime of an event");

            application.DatabaseFailures.Selector = null;

            await application.WaitForStreamAsync(stream => stream is { TwitchStreamId: "1", IsLive: true }, "recorded start");
            await application.SynchronizeAsync();

            Assert.Single(await application.GetStreamsAsync());
            Assert.DoesNotContain("is given up", application.Logs.GetText(), StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// While the database fails, the reconciliation is repeated until every step has succeeded
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task DatabaseFailureRepeatsReconciliation()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();
            await PublishChangeAsync(application, "old");

            application.Clock.Advance(TimeSpan.FromDays(2));
            application.Twitch.StartStream(TwitchApplication.Channel, "1");
            application.DatabaseFailures.Selector = command => command.Contains("DELETE FROM \"TwitchEvents\"", StringComparison.Ordinal)
                                                               || command.Contains("INSERT INTO \"TwitchStreams\"", StringComparison.Ordinal);

            // Saving requests the only run that does not follow from a failure.
            await application.SaveCredentialsAsync();
            await TwitchApplication.WaitAsync(() => application.DatabaseFailures.Failures >= 6, "repeated attempts");

            application.DatabaseFailures.Selector = null;

            await application.WaitForStreamAsync(stream => stream.TwitchStreamId == "1", "recorded start");
            await TwitchApplication.WaitAsync(async () => await CountChangesAsync(application) == 0, "deleted event");
        }
    }

    /// <summary>
    /// An event that keeps failing delays the ones behind it only for a limited time, and the reconciliation takes over
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task PermanentlyFailingEventIsGivenUp()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            const string otherChannel = "2000";

            application.Start();

            await application.AddNotificationAsync(TwitchApplication.Channel);
            await application.AddNotificationAsync(otherChannel);
            await application.SaveCredentialsAsync();
            await application.WaitForSubscriptionsAsync(6);
            await application.SynchronizeAsync();

            application.Twitch.OnRequest = request => Task.FromResult<HttpStatusCode?>(request.Name == TwitchServerStub.ChannelsRequest && request.Query["broadcaster_id"].Contains(TwitchApplication.Channel)
                                                                                           ? HttpStatusCode.InternalServerError
                                                                                           : null);
            application.Twitch.StartStream(TwitchApplication.Channel, "1");

            var runs = application.Twitch.CountRequests(TwitchServerStub.StreamsRequest);

            await application.Twitch.PublishAsync(TwitchApplication.Channel, "stream.online", TwitchMessages.CreateStart(TwitchApplication.Channel, "1", application.Now));
            await application.Twitch.PublishAsync(otherChannel, "stream.online", TwitchMessages.CreateStart(otherChannel, "2", application.Now));
            await application.WaitForWaitingEventsAsync(2);
            await application.SaveCredentialsAsync();

            // The failing event does not delay the reconciliation.
            await TwitchApplication.WaitAsync(() => application.Twitch.CountRequests(TwitchServerStub.StreamsRequest) > runs, "reconciliation");

            Assert.Empty(await application.GetStreamsAsync());

            application.Clock.Advance(TimeSpan.FromMinutes(11));

            await application.WaitForStreamAsync(stream => stream.TwitchStreamId == "2", "event behind the failing one");

            application.Twitch.OnRequest = null;

            await TwitchApplication.WaitAsync(async () => (await application.GetStreamsAsync()).Any(stream => stream.TwitchStreamId == "1"), "start recorded by the reconciliation");

            // Only the event that was given up names its notification.
            var notificationId = (await application.GetStreamsAsync()).Single(stream => stream.TwitchStreamId == "1").NotificationId;
            var marks = await application.UseDatabaseAsync(context => context.TwitchEvents.Where(twitchEvent => twitchEvent.Type == "stream.online")
                                                                                          .OrderBy(twitchEvent => twitchEvent.ReceivedAt)
                                                                                          .Select(twitchEvent => twitchEvent.GivenUpNotificationId)
                                                                                          .ToListAsync(TestContext.Current.CancellationToken));

            Assert.Equal([null, notificationId], marks.Order());
        }
    }

    /// <summary>
    /// An event that cannot be stored is not lost: a new session follows, and the reconciliation records the missed end
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task EventThatCannotBeStoredEndsSession()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();

            var startedAt = application.Now;

            await application.StartStreamAsync("1");

            var session = application.Twitch.Sessions[0];

            application.Clock.Advance(TimeSpan.FromMinutes(20));
            application.Twitch.EndStream(TwitchApplication.Channel);
            application.DatabaseFailures.Selector = command => command.Contains("INSERT INTO \"TwitchEvents\"", StringComparison.Ordinal);

            Assert.True(await application.Twitch.PublishAsync(TwitchApplication.Channel, "stream.offline", TwitchMessages.CreateEnd(TwitchApplication.Channel, "1")));

            await TwitchApplication.WaitAsync(() => session.HasEnded, "ended session");

            application.DatabaseFailures.Selector = null;

            await application.WaitForNewSessionAsync(session);

            var stream = await application.WaitForStreamAsync(stream => stream.IsLive == false, "recorded end");

            // The message that was not stored does not prove that the stream was live until then.
            Assert.Null(stream.EndedAt);
            Assert.Equal(startedAt, stream.LastSeenLiveAt);
        }
    }

    /// <summary>
    /// Twitch can answer with the previous title and game at the start of a stream. The reconciliation that follows the start corrects them.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task OutdatedTitleAtStartIsCorrected()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            application.Configure = options => options.FollowUpDelay = TimeSpan.FromMilliseconds(500);

            await application.StartConnectedAsync();

            // Nothing is new anymore, so the repetitions left from the start of the application find nothing to repeat.
            application.Clock.Advance(TimeSpan.FromMinutes(10));

            await application.ReconcileAsync();

            var isIdle = false;

            while (isIdle == false)
            {
                var runs = application.Twitch.CountRequests(TwitchServerStub.StreamsRequest);

                await Task.Delay(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);

                isIdle = application.Twitch.CountRequests(TwitchServerStub.StreamsRequest) == runs;
            }

            await application.StartStreamAsync("1");

            var stream = Assert.Single(await application.GetStreamsAsync());

            Assert.Equal(("Title", "Game"), (stream.Title, stream.Game));

            application.Twitch.SetChannel(TwitchApplication.Channel, "Current title", "Current game");
            application.Clock.Advance(TimeSpan.FromMinutes(6));

            await application.WaitForStreamAsync(entry => entry is { Title: "Current title", Game: "Current game" }, "corrected title and game");
        }
    }

    /// <summary>
    /// Sends a change whose message ID is also its title and waits until it was processed
    /// </summary>
    /// <param name="application">Application</param>
    /// <param name="messageId">ID of the message</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private static async Task PublishChangeAsync(TwitchApplication application, string messageId)
    {
        Assert.True(await application.Twitch.PublishAsync(TwitchApplication.Channel, "channel.update", TwitchMessages.CreateChange(TwitchApplication.Channel, messageId, "Game"), messageId));

        // A duplicate changes nothing in the database, so a later message of the same connection shows that it was handled.
        await application.PublishAsync("stream.offline", TwitchMessages.CreateEnd(TwitchApplication.Channel, "unknown"));
        await application.SynchronizeAsync();
    }

    /// <summary>
    /// Counts the stored changes
    /// </summary>
    /// <param name="application">Application</param>
    /// <returns>Number of changes</returns>
    private static Task<int> CountChangesAsync(TwitchApplication application)
    {
        return application.UseDatabaseAsync(context => context.TwitchEvents.CountAsync(twitchEvent => twitchEvent.Type == "channel.update", TestContext.Current.CancellationToken));
    }

    #endregion // Methods
}