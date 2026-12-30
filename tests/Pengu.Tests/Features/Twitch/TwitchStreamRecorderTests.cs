using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Pengu.Features.Twitch;
using Pengu.Features.Twitch.Api;
using Pengu.Infrastructure.Database;
using Pengu.Tests.Infrastructure.Database;

namespace Pengu.Tests.Features.Twitch;

/// <summary>
/// Tests for <see cref="TwitchStreamRecorder"/>
/// </summary>
[Trait("Category", "Integration")]
[Collection<PostgresCollection>]
public class TwitchStreamRecorderTests
{
    #region Fields

    /// <summary>
    /// Fixture that provides the databases
    /// </summary>
    private readonly PostgresFixture _fixture;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchStreamRecorderTests"/> class
    /// </summary>
    /// <param name="fixture">Fixture that provides the databases</param>
    public TwitchStreamRecorderTests(PostgresFixture fixture)
    {
        _fixture = fixture;
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// A stream that starts at most ten minutes after the end, or after it was last known to be live, continues the record
    /// </summary>
    /// <param name="isEndKnown">Value indicating whether the end was received; otherwise it was missed</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RestartWithinTenMinutesContinuesRecord(bool isEndKnown)
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();

            var startedAt = application.Now;

            await AddEndedStreamAsync(application, isEndKnown);

            application.Clock.Advance(TimeSpan.FromMinutes(70));
            application.Twitch.SetChannel(TwitchApplication.Channel, "New title", "New game");

            await application.StartStreamAsync("2");

            var stream = Assert.Single(await application.GetStreamsAsync());

            Assert.Equal(("2", "New title", "New game", true), (stream.TwitchStreamId, stream.Title, stream.Game, stream.IsLive));
            Assert.Equal((startedAt, application.Now, application.Now, null), (stream.StartedAt, stream.LiveSince, stream.LastSeenLiveAt, stream.EndedAt));
        }
    }

    /// <summary>
    /// A stream that starts a moment later is a new one
    /// </summary>
    /// <param name="isEndKnown">Value indicating whether the end was received; otherwise it was missed</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LaterRestartCreatesRecord(bool isEndKnown)
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();
            await AddEndedStreamAsync(application, isEndKnown);

            application.Clock.Advance(TimeSpan.FromMinutes(70) + TimeSpan.FromSeconds(1));

            await application.StartStreamAsync("2");

            Assert.Equal([("1", false), ("2", true)], (await application.GetStreamsAsync()).Select(stream => (stream.TwitchStreamId, stream.IsLive)));
        }
    }

    /// <summary>
    /// An end that arrives after the reconciliation noticed it completes the record
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task EndFillsUnknownEnd()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();
            await AddEndedStreamAsync(application, false);
            await application.PublishAsync("stream.offline", TwitchMessages.CreateEnd(TwitchApplication.Channel, "1"));

            Assert.Equal(application.Now, Assert.Single(await application.GetStreamsAsync()).EndedAt);
        }
    }

    /// <summary>
    /// Another end does not change a known one
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task KnownEndIsKept()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();
            await AddEndedStreamAsync(application, true);

            var endedAt = Assert.Single(await application.GetStreamsAsync()).EndedAt;

            application.Clock.Advance(TimeSpan.FromHours(3));

            await application.PublishAsync("stream.offline", TwitchMessages.CreateEnd(TwitchApplication.Channel, "1"));

            Assert.Equal(endedAt, Assert.Single(await application.GetStreamsAsync()).EndedAt);
        }
    }

    /// <summary>
    /// A late end of the stream before a restart does not end the continued record
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task EndOfContinuedStreamIsIgnored()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();
            await AddEndedStreamAsync(application, true);

            application.Clock.Advance(TimeSpan.FromMinutes(65));

            await application.StartStreamAsync("2");
            await application.PublishAsync("stream.offline", TwitchMessages.CreateEnd(TwitchApplication.Channel, "1"));

            Assert.True(Assert.Single(await application.GetStreamsAsync()).IsLive);
        }
    }

    /// <summary>
    /// A change does not alter the record of an ended stream
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task ChangeWithoutLiveStreamHasNoEffect()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();
            await AddEndedStreamAsync(application, true);
            await application.PublishAsync("channel.update", TwitchMessages.CreateChange(TwitchApplication.Channel, "changed", "changed"));

            Assert.Equal("Title", Assert.Single(await application.GetStreamsAsync()).Title);
        }
    }

    /// <summary>
    /// Only streams of the type live count
    /// </summary>
    /// <param name="type">Type of the stream</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData("rerun")]
    [InlineData("premiere")]
    [InlineData("watch_party")]
    public async Task OtherTypesAreIgnored(string type)
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();
            await application.PublishAsync("stream.online", TwitchMessages.CreateStart(TwitchApplication.Channel, "1", application.Now, type));

            Assert.Empty(await application.GetStreamsAsync());
        }
    }

    /// <summary>
    /// A start that is older than the recorded stream changes nothing
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task OutdatedStartIsIgnored()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();
            await application.StartStreamAsync("2");
            await application.PublishAsync("stream.online", TwitchMessages.CreateStart(TwitchApplication.Channel, "1", application.Now.AddMinutes(-1)));

            var stream = Assert.Single(await application.GetStreamsAsync());

            Assert.Equal(("2", true), (stream.TwitchStreamId, stream.IsLive));
        }
    }

    /// <summary>
    /// When the end of the previous stream waits behind the start, it is applied first
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task StoredEndIsAppliedBeforeStart()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            // A start that waited for the end would not be repeated in time.
            application.Configure = options => options.MinimumRetryDelay = options.MaximumRetryDelay = TimeSpan.FromHours(1);

            await application.StartConnectedAsync();
            await application.StartStreamAsync("1");

            var endedAt = application.Now.AddMinutes(30);
            var answer = new TaskCompletionSource();
            var runs = application.Twitch.CountRequests(TwitchServerStub.StreamsRequest);

            application.Twitch.OnRequest = async request =>
                                           {
                                               if (request.Name == TwitchServerStub.StreamsRequest)
                                               {
                                                   await answer.Task;
                                               }

                                               return null;
                                           };

            // The loop is busy with the reconciliation until both events are stored.
            await application.SaveCredentialsAsync();
            await TwitchApplication.WaitAsync(() => application.Twitch.CountRequests(TwitchServerStub.StreamsRequest) > runs, "running reconciliation");

            application.Clock.Advance(TimeSpan.FromHours(1));
            application.Twitch.StartStream(TwitchApplication.Channel, "2");

            await SendStartAsync(application, "2");
            await SendEndAsync(application, "1", endedAt);
            await application.WaitForWaitingEventsAsync(2);

            answer.SetResult();

            await application.WaitForWaitingEventsAsync(0);
            await AssertReplacedAsync(application, endedAt);
        }
    }

    /// <summary>
    /// When the end of the previous stream arrives shortly after the start, the start waits for it
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task LateEndIsAppliedBeforeStart()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();
            await application.StartStreamAsync("1");

            var endedAt = application.Now.AddMinutes(30);

            application.Clock.Advance(TimeSpan.FromHours(1));
            application.Twitch.StartStream(TwitchApplication.Channel, "2");

            await SendStartAsync(application, "2");
            await AssertWaitingAsync(application);

            application.Clock.Advance(TimeSpan.FromSeconds(29));

            await AssertWaitingAsync(application);
            await SendEndAsync(application, "1", endedAt);
            await TwitchApplication.WaitAsync(async () => (await application.GetStreamsAsync()).Count == 2, "new record");
            await AssertReplacedAsync(application, endedAt);
        }
    }

    /// <summary>
    /// When the end of the previous stream does not arrive, it is recorded as missed
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task MissingEndDelaysStartForLimitedTime()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            await application.StartConnectedAsync();
            await application.StartStreamAsync("1");

            application.Clock.Advance(TimeSpan.FromHours(1));
            application.Twitch.StartStream(TwitchApplication.Channel, "2");

            await SendStartAsync(application, "2");
            await AssertWaitingAsync(application);

            application.Clock.Advance(TimeSpan.FromSeconds(31));

            await TwitchApplication.WaitAsync(async () => (await application.GetStreamsAsync()).Count == 2, "new record");
            await AssertReplacedAsync(application, null);
        }
    }

    /// <summary>
    /// A new record is announced as long as the stream is live when its start came from an event, also from one that was given up.
    /// Otherwise it is only announced until 15 minutes after the start.
    /// </summary>
    /// <param name="origin">Origin of the start</param>
    /// <param name="hasDeadline">Value indicating whether the announcement has a deadline</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(StartOrigin.Event, false)]
    [InlineData(StartOrigin.GivenUpEvent, false)]
    [InlineData(StartOrigin.EventOfOtherStream, true)]
    [InlineData(StartOrigin.EventOfOtherNotification, true)]
    [InlineData(StartOrigin.ProcessedEvent, true)]
    [InlineData(StartOrigin.Discovery, true)]
    public async Task OriginDecidesAboutDeadline(StartOrigin origin, bool hasDeadline)
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            application.Start();

            await application.AddNotificationAsync(TwitchApplication.Channel);

            var startedAt = application.Now.AddHours(-1);

            await RecordStartAsync(application, "1", startedAt, origin);

            var stream = Assert.Single(await application.GetStreamsAsync());

            Assert.Equal((TwitchAnnouncementState.Pending, hasDeadline ? startedAt.AddMinutes(15) : null), (stream.Announcement, stream.AnnouncementDeadline));
        }
    }

    /// <summary>
    /// A restart that continues the record keeps the state of the announcement, and its origin replaces the previous deadline
    /// </summary>
    /// <param name="hadDeadline">Value indicating whether the announcement had a deadline before</param>
    /// <param name="origin">Origin of the restart</param>
    /// <param name="hasDeadline">Value indicating whether the announcement has a deadline afterwards</param>
    /// <param name="state">State of the announcement</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(false, StartOrigin.Event, false, TwitchAnnouncementState.Pending)]
    [InlineData(false, StartOrigin.GivenUpEvent, false, TwitchAnnouncementState.Pending)]
    [InlineData(false, StartOrigin.Discovery, true, TwitchAnnouncementState.Pending)]
    [InlineData(true, StartOrigin.Event, false, TwitchAnnouncementState.Pending)]
    [InlineData(true, StartOrigin.GivenUpEvent, false, TwitchAnnouncementState.Pending)]
    [InlineData(true, StartOrigin.Discovery, true, TwitchAnnouncementState.Pending)]
    [InlineData(false, StartOrigin.Event, false, TwitchAnnouncementState.Sent)]
    [InlineData(false, StartOrigin.Event, false, TwitchAnnouncementState.None)]
    public async Task RestartReplacesDeadline(bool hadDeadline, StartOrigin origin, bool hasDeadline, TwitchAnnouncementState state)
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            application.Start();

            await application.AddNotificationAsync(TwitchApplication.Channel);

            var firstStart = application.Now.AddHours(-2);
            var restart = firstStart.AddMinutes(9);

            await RecordStartAsync(application, "1", firstStart, hadDeadline ? StartOrigin.Discovery : StartOrigin.Event);

            Assert.Equal(hadDeadline, Assert.Single(await application.GetStreamsAsync()).AnnouncementDeadline != null);

            await application.UseDatabaseAsync(context => context.TwitchStreams.ExecuteUpdateAsync(setters => setters.SetProperty(stream => stream.Announcement, state)
                                                                                                                     .SetProperty(stream => stream.IsLive, false),
                                                                                                   TestContext.Current.CancellationToken));
            await RecordStartAsync(application, "2", restart, origin);

            var stream = Assert.Single(await application.GetStreamsAsync());

            Assert.Equal("2", stream.TwitchStreamId);
            Assert.Equal((state, hasDeadline ? restart.AddMinutes(15) : null), (stream.Announcement, stream.AnnouncementDeadline));
        }
    }

    /// <summary>
    /// The event of a stream that the reconciliation recorded before removes the deadline, but only when it is the latest stream
    /// </summary>
    /// <param name="streamId">ID of the stream of the event</param>
    /// <param name="hasDeadline">Value indicating whether the deadline is kept</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData("1", false)]
    [InlineData("0", true)]
    public async Task LateEventRemovesDeadline(string streamId, bool hasDeadline)
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            application.Start();

            await application.AddNotificationAsync(TwitchApplication.Channel);
            await RecordStartAsync(application, "1", application.Now, StartOrigin.Discovery);
            await RecordStartAsync(application, streamId, streamId == "1" ? application.Now : application.Now.AddMinutes(-1), StartOrigin.Event);

            var stream = Assert.Single(await application.GetStreamsAsync());

            Assert.Equal(("1", TwitchAnnouncementState.Pending, hasDeadline), (stream.TwitchStreamId, stream.Announcement, stream.AnnouncementDeadline != null));
        }
    }

    /// <summary>
    /// Records a start directly
    /// </summary>
    /// <param name="application">Application</param>
    /// <param name="streamId">ID of the stream</param>
    /// <param name="startedAt">Start</param>
    /// <param name="origin">Origin of the start</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private static async Task RecordStartAsync(TwitchApplication application, string streamId, DateTimeOffset startedAt, StartOrigin origin)
    {
        await using (var scope = application.Factory.Services.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<PenguDbContext>();
            var notification = await context.TwitchNotifications.AsNoTracking()
                                                                .SingleAsync(TestContext.Current.CancellationToken);
            TwitchEvent? startEvent = null;

            if (origin != StartOrigin.Discovery)
            {
                var eventStreamId = origin == StartOrigin.EventOfOtherStream ? $"other than {streamId}" : streamId;
                int? givenUpNotificationId = origin switch
                                             {
                                                 StartOrigin.GivenUpEvent or StartOrigin.EventOfOtherStream => notification.Id,
                                                 StartOrigin.EventOfOtherNotification => notification.Id + 1,
                                                 _ => null
                                             };

                // The running service must not process the event itself.
                startEvent = new TwitchEvent
                             {
                                 MessageId = $"{Guid.NewGuid()}",
                                 Type = "stream.online",
                                 Content = TwitchMessages.CreateNotification("stream.online", application.Now, TwitchMessages.CreateStart(TwitchApplication.Channel, eventStreamId, startedAt)),
                                 ReceivedAt = application.Now,
                                 ProcessedAt = application.Now,
                                 GivenUpNotificationId = givenUpNotificationId
                             };

                context.TwitchEvents.Add(startEvent);

                await context.SaveChangesAsync(TestContext.Current.CancellationToken);
            }

            Assert.True(await scope.ServiceProvider.GetRequiredService<TwitchStreamRecorder>()
                                                   .StartAsync(notification,
                                                               streamId,
                                                               startedAt,
                                                               false,
                                                               new TwitchChannel
                                                               {
                                                                   BroadcasterId = TwitchApplication.Channel,
                                                                   Title = "Title",
                                                                   GameName = "Game"
                                                               },
                                                               origin == StartOrigin.Event ? startEvent : null,
                                                               TestContext.Current.CancellationToken));
        }
    }

    /// <summary>
    /// Adds a record of a stream that started now and was live for one hour
    /// </summary>
    /// <param name="application">Application</param>
    /// <param name="isEndKnown">Value indicating whether the end was received</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private static Task AddEndedStreamAsync(TwitchApplication application, bool isEndKnown)
    {
        return application.UseDatabaseAsync(async context =>
                                            {
                                                var notification = await context.TwitchNotifications.SingleAsync(TestContext.Current.CancellationToken);

                                                context.TwitchStreams.Add(new TwitchStream
                                                                          {
                                                                              NotificationId = notification.Id,
                                                                              TwitchStreamId = "1",
                                                                              Title = "Title",
                                                                              Game = "Game",
                                                                              StartedAt = application.Now,
                                                                              LiveSince = application.Now,
                                                                              LastSeenLiveAt = isEndKnown ? application.Now : application.Now.AddHours(1),
                                                                              EndedAt = isEndKnown ? application.Now.AddHours(1) : null
                                                                          });

                                                return await context.SaveChangesAsync(TestContext.Current.CancellationToken);
                                            });
    }

    /// <summary>
    /// Sends a start without waiting for its processing
    /// </summary>
    /// <param name="application">Application</param>
    /// <param name="streamId">ID of the stream</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private static async Task SendStartAsync(TwitchApplication application, string streamId)
    {
        Assert.True(await application.Twitch.PublishAsync(TwitchApplication.Channel, "stream.online", TwitchMessages.CreateStart(TwitchApplication.Channel, streamId, application.Now)));
    }

    /// <summary>
    /// Sends an end without waiting for its processing
    /// </summary>
    /// <param name="application">Application</param>
    /// <param name="streamId">ID of the stream</param>
    /// <param name="endedAt">Time of the message</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private static Task SendEndAsync(TwitchApplication application, string streamId, DateTimeOffset endedAt)
    {
        return application.Twitch.Sessions[^1].SendAsync(TwitchMessages.CreateNotification("stream.offline", endedAt, TwitchMessages.CreateEnd(TwitchApplication.Channel, streamId)));
    }

    /// <summary>
    /// Asserts that the start is not processed although it is repeated
    /// </summary>
    /// <param name="application">Application</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private static async Task AssertWaitingAsync(TwitchApplication application)
    {
        await application.WaitForWaitingEventsAsync(1);

        // This is several times as long as the delay between two attempts.
        await Task.Delay(TimeSpan.FromMilliseconds(200), TestContext.Current.CancellationToken);

        Assert.Equal(1, await application.CountWaitingEventsAsync());
        Assert.True(Assert.Single(await application.GetStreamsAsync()).IsLive);
    }

    /// <summary>
    /// Asserts that the first stream has ended and the second one is live
    /// </summary>
    /// <param name="application">Application</param>
    /// <param name="endedAt">Expected end of the first stream</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private static async Task AssertReplacedAsync(TwitchApplication application, DateTimeOffset? endedAt)
    {
        Assert.Equal([("1", false, endedAt), ("2", true, null)],
                     (await application.GetStreamsAsync()).Select(stream => (stream.TwitchStreamId, stream.IsLive, stream.EndedAt)));
    }

    #endregion // Methods
}