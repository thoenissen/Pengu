using System.Net;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using Pengu.Features.Twitch;
using Pengu.Infrastructure.Bot;
using Pengu.Tests.Infrastructure.Bot;
using Pengu.Tests.Infrastructure.Database;

namespace Pengu.Tests.Features.Twitch;

/// <summary>
/// Tests for <see cref="TwitchAnnouncer"/> as a part of the running application
/// </summary>
[Trait("Category", "Integration")]
[Collection<PostgresCollection>]
public class TwitchAnnouncerTests
{
    #region Constants

    /// <summary>
    /// Error while Discord cannot be reached
    /// </summary>
    private const string NotReachableError = "Discord is not reachable.";

    /// <summary>
    /// Error that a test stores before
    /// </summary>
    private const string PreviousError = "Previous error";

    #endregion // Constants

    #region Fields

    /// <summary>
    /// Fixture that provides the databases
    /// </summary>
    private readonly PostgresFixture _fixture;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchAnnouncerTests"/> class
    /// </summary>
    /// <param name="fixture">Fixture that provides the databases</param>
    public TwitchAnnouncerTests(PostgresFixture fixture)
    {
        _fixture = fixture;
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// A start creates one message with the configured mention, and what Twitch delivers cannot mention anybody else
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task StartIsAnnouncedOnce()
    {
        await using (var application = await StartAsync(TwitchMention.Role, DiscordStubServer.StreamsRoleId, "{streamer}: {title}"))
        {
            application.Twitch.SetChannel(TwitchApplication.Channel, "@everyone <@&700000000000000052>", "Game");

            await application.StartStreamAsync("1");
            await application.AssertMessagesAsync(1);
            await application.ReconcileAsync();

            var message = Assert.Single(application.Messages);
            var stream = await application.WaitForStreamAsync(stream => stream.Announcement == TwitchAnnouncementState.Sent, "stored message");

            Assert.StartsWith($"channels/{DiscordStubServer.GeneralId}/messages", message.Endpoint, StringComparison.Ordinal);
            Assert.Equal((DiscordStubServer.GeneralId, application.Discord.LastMessageId), (stream.DiscordChannelId, stream.DiscordMessageId));
            Assert.Null(await application.GetLastErrorAsync());

            using (var content = JsonDocument.Parse(message.Content!))
            {
                var allowedMentions = content.RootElement.GetProperty("allowed_mentions");

                Assert.Equal("[]", allowedMentions.GetProperty("parse").GetRawText());
                Assert.Equal([$"{DiscordStubServer.StreamsRoleId}"], allowedMentions.GetProperty("roles").EnumerateArray().Select(role => $"{role}"));
                Assert.Equal($@"<@&{DiscordStubServer.StreamsRoleId}> Name1000: \@everyone \<\@&700000000000000052\>",
                             content.RootElement.GetProperty("components")[0].GetProperty("content").GetString());
            }
        }
    }

    /// <summary>
    /// An announcement that could not be sent before the application stopped is sent after the start
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task PendingAnnouncementIsSentAfterRestart()
    {
        await using (var application = await StartAsync())
        {
            application.Discord.DisconnectMessages(DiscordStubServer.GeneralId);

            await application.StartStreamAsync("1");
            await application.WaitForLastErrorAsync(NotReachableError);
            await application.StopAsync();

            application.Start();

            await application.AssertMessagesAsync(1);
            await application.WaitForLastErrorAsync(null);
        }
    }

    /// <summary>
    /// A restarted application knows that the stream was announced
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task SentAnnouncementIsNotRepeatedAfterRestart()
    {
        await using (var application = await StartAsync())
        {
            await application.StartStreamAsync("1");
            await application.AssertMessagesAsync(1);
            await application.StopAsync();

            application.Start();

            await application.Factory.WaitForSenderAsync();
            await application.ReconcileAsync();
            await application.AssertMessagesAsync(1);
        }
    }

    /// <summary>
    /// When the application ended during a request, the message can exist, so it is not sent again
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task InterruptedAnnouncementIsNotRepeated()
    {
        await using (var application = await StartAsync())
        {
            application.Discord.DisconnectMessages(DiscordStubServer.GeneralId);

            await application.StartStreamAsync("1");
            await application.WaitForLastErrorAsync(NotReachableError);

            // The record looks like after a crash. The request that runs at the moment can still store its own outcome.
            await TwitchApplication.WaitAsync(async () =>
                                              {
                                                  await application.UseDatabaseAsync(context => context.TwitchStreams.ExecuteUpdateAsync(setters => setters.SetProperty(stream => stream.Announcement, TwitchAnnouncementState.Sending),
                                                                                                                                         TestContext.Current.CancellationToken));
                                                  await application.SynchronizeAsync();

                                                  return Assert.Single(await application.GetStreamsAsync()).Announcement == TwitchAnnouncementState.None;
                                              },
                                              "given up announcement");

            Assert.Equal(ServerMessageSender.UnknownOutcomeError, await application.GetLastErrorAsync());

            await application.StopAsync();

            application.Start();

            await application.Factory.WaitForSenderAsync();
            await application.AssertMessagesAsync(0);
        }
    }

    /// <summary>
    /// A stop of the application waits for the request that is running and stores its outcome
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task StopDuringRequestStoresMessage()
    {
        await using (var application = await StartAsync())
        {
            var gate = new TaskCompletionSource();

            application.Discord.Gate = gate.Task;

            await application.StartStreamAsync("1");
            await TwitchApplication.WaitAsync(() => application.Discord.CountMessageRequests() == 1, "request");

            var stopping = application.Factory.Services.GetServices<IHostedService>()
                                                       .OfType<TwitchEventService>()
                                                       .Single()
                                                       .StopAsync(TestContext.Current.CancellationToken);

            Assert.False(stopping.IsCompleted);

            // The rest of the application stops as well, because it reports a service that ends on its own as a failure.
            var discord = application.Discord;
            var lifetime = application.Factory.Services.GetRequiredService<IHostApplicationLifetime>();
            var applicationStopping = application.StopAsync();

            await TwitchApplication.WaitAsync(() => lifetime.ApplicationStopping.IsCancellationRequested, "stopping application");

            Assert.False(stopping.IsCompleted);

            gate.SetResult();

            await stopping;
            await applicationStopping;

            application.Start();

            await application.Factory.WaitForSenderAsync();
            await application.AssertMessagesAsync(1);

            var stream = Assert.Single(await application.GetStreamsAsync());

            Assert.Equal((TwitchAnnouncementState.Sent, DiscordStubServer.GeneralId, discord.LastMessageId), (stream.Announcement, stream.DiscordChannelId, stream.DiscordMessageId));
            Assert.Null(await application.GetLastErrorAsync());
        }
    }

    /// <summary>
    /// While the database fails after the request, storing the ID of the message is repeated
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task OutcomeIsStoredAfterDatabaseFailure()
    {
        await using (var application = await StartAsync())
        {
            application.DatabaseFailures.Selector = command => command.Contains("UPDATE \"TwitchStreams\"", StringComparison.Ordinal)
                                                               && command.Contains("DiscordMessageId", StringComparison.Ordinal);

            await application.StartStreamAsync("1");
            await TwitchApplication.WaitAsync(() => application.DatabaseFailures.Failures >= 2, "repeated attempts");

            Assert.Single(application.Messages);

            application.DatabaseFailures.Selector = null;

            var stream = await application.WaitForStreamAsync(stream => stream.Announcement == TwitchAnnouncementState.Sent, "stored message");

            Assert.Equal(application.Discord.LastMessageId, stream.DiscordMessageId);

            await application.AssertMessagesAsync(1);

            Assert.Null(await application.GetLastErrorAsync());
        }
    }

    /// <summary>
    /// A stream that restarts within ten minutes keeps its message, and a later one gets a new message
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task RestartedStreamIsNotAnnouncedAgain()
    {
        await using (var application = await StartAsync())
        {
            await application.StartStreamAsync("1");
            await application.AssertMessagesAsync(1);
            await application.EndStreamAsync("1");

            application.Clock.Advance(TimeSpan.FromMinutes(5));

            await application.StartStreamAsync("2");
            await application.AssertMessagesAsync(1);
            await application.EndStreamAsync("2");

            application.Clock.Advance(TimeSpan.FromMinutes(11));

            await application.StartStreamAsync("3");
            await application.AssertMessagesAsync(2);
        }
    }

    /// <summary>
    /// A stream that no event told about is only announced when it started less than 15 minutes ago
    /// </summary>
    /// <param name="isAdded">Value indicating whether the stream is found by adding the channel; otherwise by the start of the application</param>
    /// <param name="minutes">Minutes since the start</param>
    /// <param name="messages">Expected number of messages</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(false, 14, 1)]
    [InlineData(false, 15, 0)]
    [InlineData(true, 14, 1)]
    [InlineData(true, 15, 0)]
    public async Task DiscoveredStreamIsOnlyAnnouncedWhenRecent(bool isAdded, int minutes, int messages)
    {
        await using (var application = await StartAsync())
        {
            if (isAdded)
            {
                await application.DeleteNotificationAsync();
                await application.ReconcileAsync();
            }
            else
            {
                await application.StopAsync();
            }

            application.Twitch.StartStream(TwitchApplication.Channel, "1", application.Now.AddMinutes(-minutes));

            if (isAdded)
            {
                await application.SubmitNotificationAsync();
            }
            else
            {
                application.Start();
            }

            await application.WaitForStreamAsync(stream => stream.TwitchStreamId == "1", "recorded start");
            await application.Factory.WaitForSenderAsync();
            await application.AssertMessagesAsync(messages);
        }
    }

    /// <summary>
    /// The limit of a discovered stream also applies when its announcement is repeated
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task DiscoveredStreamLapsesDuringOutage()
    {
        await using (var application = await StartAsync())
        {
            application.Discord.DisconnectMessages(DiscordStubServer.GeneralId);
            application.Twitch.StartStream(TwitchApplication.Channel, "1", application.Now.AddMinutes(-5));

            await application.ReconcileAsync();
            await application.WaitForLastErrorAsync(NotReachableError);

            application.Clock.Advance(TimeSpan.FromMinutes(15));

            await AcceptMessagesAsync(application);
            await application.AssertMessagesAsync(0);
        }
    }

    /// <summary>
    /// Between selecting a stream and sending its message, the conditions can change, so they are checked again
    /// </summary>
    /// <param name="change">Change during the request for the preview image</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData("deadline")]
    [InlineData("pause")]
    [InlineData("deletion")]
    public async Task ConditionsAreCheckedAgainBeforeSending(string change)
    {
        await using (var application = await StartAsync())
        {
            application.Twitch.StartStream(TwitchApplication.Channel, "1", application.Now.AddMinutes(-14));
            application.Twitch.OnRequest = async request =>
                                           {
                                               if (request.Name.StartsWith(TwitchServerStub.PreviewRequest, StringComparison.Ordinal))
                                               {
                                                   switch (change)
                                                   {
                                                       case "deadline":
                                                           {
                                                               application.Clock.Advance(TimeSpan.FromMinutes(1));
                                                           }
                                                           break;

                                                       case "pause":
                                                           {
                                                               await application.SetPausedAsync(true);
                                                           }
                                                           break;

                                                       default:
                                                           {
                                                               await application.DeleteNotificationAsync();
                                                           }
                                                           break;
                                                   }
                                               }

                                               return null;
                                           };

            await application.ReconcileAsync();
            await application.AssertMessagesAsync(0);

            Assert.Single(application.Twitch.Requests, request => request.StartsWith(TwitchServerStub.PreviewRequest, StringComparison.Ordinal));
            Assert.Equal(TwitchAnnouncementState.Pending, Assert.Single(await application.GetStreamsAsync()).Announcement);
        }
    }

    /// <summary>
    /// A notification that is changed while its announcement is prepared is announced with the new content
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task ChangeDuringPreparationIsUsed()
    {
        await using (var application = await StartAsync(TwitchMention.Everyone, text: "Old text"))
        {
            application.Twitch.OnRequest = async request =>
                                           {
                                               if (request.Name.StartsWith(TwitchServerStub.PreviewRequest, StringComparison.Ordinal))
                                               {
                                                   await application.UseDatabaseAsync(context => context.TwitchNotifications.ExecuteUpdateAsync(setters => setters.SetProperty(notification => notification.Mention, TwitchMention.None)
                                                                                                                                                                  .SetProperty(notification => notification.Text, "New text")
                                                                                                                                                                  .SetProperty(notification => notification.DiscordChannelId, DiscordStubServer.NewsId),
                                                                                                                                                TestContext.Current.CancellationToken));
                                               }

                                               return null;
                                           };

            await application.StartStreamAsync("1");
            await application.AssertMessagesAsync(1);

            var message = Assert.Single(application.Messages);

            Assert.StartsWith($"channels/{DiscordStubServer.NewsId}/", message.Endpoint, StringComparison.Ordinal);
            Assert.Contains("New text", message.Content, StringComparison.Ordinal);
            Assert.DoesNotContain("Old text", message.Content, StringComparison.Ordinal);
            Assert.DoesNotContain("everyone", message.Content, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A notification that gets another Discord channel while an earlier stream is announced is not rejected because of the previous one
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task ChangeDuringEarlierAnnouncementIsUsed()
    {
        await using (var application = await StartAsync())
        {
            application.Discord.DisconnectMessages(DiscordStubServer.GeneralId);
            application.Discord.DisconnectMessages(DiscordStubServer.NewsId);

            await StartTwoStreamsAsync(application);

            // From here on, every pass announces both streams.
            await application.SynchronizeAsync();

            application.Twitch.OnRequest = async request =>
                                           {
                                               if (request.Name.StartsWith($"{TwitchServerStub.PreviewRequest}live_user_login{TwitchApplication.Channel}-", StringComparison.Ordinal))
                                               {
                                                   await application.UseDatabaseAsync(context => context.TwitchNotifications.ExecuteUpdateAsync(setters => setters.SetProperty(notification => notification.DiscordChannelId, DiscordStubServer.GeneralId),
                                                                                                                                                TestContext.Current.CancellationToken));
                                                   await application.Factory.Gateway.DeleteChannelAsync(DiscordStubServer.NewsId);
                                               }

                                               return null;
                                           };

            await AcceptMessagesAsync(application);
            await application.AssertMessagesAsync(2);

            Assert.All(application.Messages, message => Assert.StartsWith($"channels/{DiscordStubServer.GeneralId}/", message.Endpoint, StringComparison.Ordinal));
        }
    }

    /// <summary>
    /// A restart that the reconciliation finds has the limit of a discovered stream, although an event told about the first start
    /// </summary>
    /// <param name="minutes">Minutes since the restart</param>
    /// <param name="messages">Expected number of messages</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(14, 1)]
    [InlineData(15, 0)]
    public async Task DiscoveredRestartIsOnlyAnnouncedWhenRecent(int minutes, int messages)
    {
        await using (var application = await StartAsync())
        {
            application.Discord.DisconnectMessages(DiscordStubServer.GeneralId);

            await application.StartStreamAsync("1");
            await application.WaitForLastErrorAsync(NotReachableError);

            var session = await application.LoseConnectionAsync(true);

            application.Clock.Advance(TimeSpan.FromMinutes(5));
            application.Twitch.StartStream(TwitchApplication.Channel, "2");
            application.Clock.Advance(TimeSpan.FromMinutes(minutes));
            application.Twitch.RefusesConnections = false;

            await application.WaitForNewSessionAsync(session);
            await application.ReconcileAsync();
            await application.WaitForStreamAsync(stream => stream.TwitchStreamId == "2", "continued record");
            await AcceptMessagesAsync(application);
            await application.AssertMessagesAsync(messages);
        }
    }

    /// <summary>
    /// The event of a start has no effect while the notification is paused, so the stream counts as discovered after resuming
    /// </summary>
    /// <param name="minutes">Minutes from the start to resuming</param>
    /// <param name="messages">Expected number of messages</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(14, 1)]
    [InlineData(15, 0)]
    public async Task StartDuringPauseCountsAsDiscovered(int minutes, int messages)
    {
        await using (var application = await StartAsync())
        {
            await application.SetPausedAsync(true);
            await application.StartStreamAsync("1");

            application.Clock.Advance(TimeSpan.FromMinutes(minutes));

            await application.SetPausedAsync(false);
            await application.ReconcileAsync();
            await application.WaitForStreamAsync(stream => stream.TwitchStreamId == "1", "recorded start");
            await application.AssertMessagesAsync(messages);
        }
    }

    /// <summary>
    /// A stream that was announced is not announced again when its channel is deleted and added again
    /// </summary>
    /// <param name="isGivenUp">Value indicating whether the event of the start was given up</param>
    /// <param name="minutes">Minutes since the announcement</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(false, 5)]
    [InlineData(false, 16)]
    [InlineData(true, 5)]
    [InlineData(true, 16)]
    public async Task ReaddedChannelIsNotAnnouncedAgain(bool isGivenUp, int minutes)
    {
        await using (var application = await StartAsync())
        {
            if (isGivenUp)
            {
                await GiveUpStartAsync(application);
            }
            else
            {
                await application.StartStreamAsync("1");
            }

            await application.AssertMessagesAsync(1);

            application.Clock.Advance(TimeSpan.FromMinutes(minutes));

            await application.DeleteNotificationAsync();
            await application.WaitForStreamAsync(stream => stream is { IsLive: false, IsMessageLive: false }, "closed message");
            await application.SubmitNotificationAsync();
            await application.WaitForStreamAsync(stream => stream is { IsLive: true, IsMessageLive: true }, "continued message");
            await application.AssertMessagesAsync(1);

            Assert.Single(await application.GetStreamsAsync());
        }
    }

    /// <summary>
    /// An announcement that waits while its channel is deleted and added again is only sent within 15 minutes of the start, like
    /// the one of a discovered stream
    /// </summary>
    /// <param name="minutes">Minutes since the start</param>
    /// <param name="messages">Expected number of messages</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(14, 1)]
    [InlineData(16, 0)]
    public async Task ReaddedChannelFollowsRuleForDiscoveredStreams(int minutes, int messages)
    {
        await using (var application = await StartAsync())
        {
            application.Discord.DisconnectMessages(DiscordStubServer.GeneralId);

            await application.StartStreamAsync("1");
            await application.WaitForLastErrorAsync(NotReachableError);
            await application.DeleteNotificationAsync();
            await application.WaitForStreamAsync(stream => stream.IsLive == false, "ended record");
            await application.SubmitNotificationAsync();
            await application.WaitForStreamAsync(stream => stream.IsLive, "continued record");

            application.Clock.Advance(TimeSpan.FromMinutes(minutes));

            await AcceptMessagesAsync(application);
            await application.AssertMessagesAsync(messages);
        }
    }

    /// <summary>
    /// The limit also applies when the channel is deleted and added again while a request is running that fails afterwards
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task ReaddingDuringAnnouncementSetsDeadline()
    {
        await using (var application = await StartAsync())
        {
            var gate = new TaskCompletionSource();

            application.Discord.Gate = gate.Task;
            application.Discord.DisconnectMessages(DiscordStubServer.GeneralId);

            await application.StartStreamAsync("1");
            await TwitchApplication.WaitAsync(() => application.Discord.CountMessageRequests() == 1, "request");
            await application.DeleteNotificationAsync();
            await application.SubmitNotificationAsync();

            gate.SetResult();

            await application.WaitForLastErrorAsync(NotReachableError);

            application.Clock.Advance(TimeSpan.FromMinutes(16));

            await AcceptMessagesAsync(application);
            await application.AssertMessagesAsync(0);
        }
    }

    /// <summary>
    /// A message whose request is running while its notification is deleted is closed after it was created
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task DeletionDuringAnnouncementClosesMessage()
    {
        await using (var application = await StartAsync())
        {
            var gate = new TaskCompletionSource();

            application.Discord.Gate = gate.Task;

            await application.StartStreamAsync("1");
            await TwitchApplication.WaitAsync(() => application.Discord.CountMessageRequests() == 1, "request");
            await application.DeleteNotificationAsync();

            gate.SetResult();

            await application.AssertMessagesAsync(1);

            Assert.Contains("\\nStream ended\\n", await application.AssertEditsAsync(1), StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A stream whose event arrived is announced as long as it is live
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task DelayedAnnouncementIsSentWhileLive()
    {
        await using (var application = await StartAsync())
        {
            application.Discord.DisconnectMessages(DiscordStubServer.GeneralId);

            await application.StartStreamAsync("1");
            await application.WaitForLastErrorAsync(NotReachableError);

            application.Clock.Advance(TimeSpan.FromHours(1));

            await AcceptMessagesAsync(application);
            await application.AssertMessagesAsync(1);
            await application.WaitForLastErrorAsync(null);
        }
    }

    /// <summary>
    /// A late announcement needs a stream that Twitch still lists, because its end can have been missed
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task DelayedAnnouncementNeedsLiveStream()
    {
        await using (var application = await StartAsync())
        {
            application.Discord.DisconnectMessages(DiscordStubServer.GeneralId);

            await application.StartStreamAsync("1");
            await application.WaitForLastErrorAsync(NotReachableError);

            application.Clock.Advance(TimeSpan.FromHours(1));
            application.Twitch.EndStream(TwitchApplication.Channel);

            var runs = application.Twitch.CountRequests(TwitchServerStub.StreamsRequest);

            await AcceptMessagesAsync(application);
            await application.AssertMessagesAsync(0);

            Assert.True(application.Twitch.CountRequests(TwitchServerStub.StreamsRequest) > runs);

            var stream = Assert.Single(await application.GetStreamsAsync());

            Assert.Equal((true, TwitchAnnouncementState.Pending), (stream.IsLive, stream.Announcement));
        }
    }

    /// <summary>
    /// When the event of a start is given up, the stream is still announced as long as it is live
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task GivenUpStartIsAnnouncedWhileLive()
    {
        await using (var application = await StartAsync())
        {
            await GiveUpStartAsync(application);
            await application.AssertMessagesAsync(1);

            var stream = await application.WaitForStreamAsync(stream => stream.Announcement == TwitchAnnouncementState.Sent, "stored message");

            Assert.Null(stream.AnnouncementDeadline);
        }
    }

    /// <summary>
    /// When the event of a discovered stream arrives later, the limit does not apply anymore
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task EventLiftsDeadline()
    {
        await using (var application = await StartAsync())
        {
            application.Discord.DisconnectMessages(DiscordStubServer.GeneralId);
            application.Twitch.StartStream(TwitchApplication.Channel, "1");

            await application.ReconcileAsync();
            await application.WaitForStreamAsync(stream => stream.AnnouncementDeadline != null, "discovered stream");
            await application.PublishAsync("stream.online", TwitchMessages.CreateStart(TwitchApplication.Channel, "1", application.Now));

            Assert.Null(Assert.Single(await application.GetStreamsAsync()).AnnouncementDeadline);

            application.Clock.Advance(TimeSpan.FromHours(1));

            await AcceptMessagesAsync(application);
            await application.AssertMessagesAsync(1);
        }
    }

    /// <summary>
    /// A paused notification sends nothing, whether it was paused before the start or while the announcement was waiting
    /// </summary>
    /// <param name="isPausedBefore">Value indicating whether it is paused before the start</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PausedNotificationSendsNothing(bool isPausedBefore)
    {
        await using (var application = await StartAsync())
        {
            if (isPausedBefore)
            {
                await application.SetPausedAsync(true);
                await application.StartStreamAsync("1");
            }
            else
            {
                application.Discord.DisconnectMessages(DiscordStubServer.GeneralId);

                await application.StartStreamAsync("1");
                await application.WaitForLastErrorAsync(NotReachableError);
                await application.SetPausedAsync(true);
                await AcceptMessagesAsync(application);
            }

            await application.ReconcileAsync();
            await application.AssertMessagesAsync(0);
        }
    }

    /// <summary>
    /// An announcement that waited when the notification was paused is only sent after resuming when the stream is still live
    /// </summary>
    /// <param name="isLive">Value indicating whether the stream is still live</param>
    /// <param name="messages">Expected number of messages</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public async Task ResumedNotificationAnnouncesOnlyLiveStream(bool isLive, int messages)
    {
        await using (var application = await StartAsync())
        {
            application.Discord.DisconnectMessages(DiscordStubServer.GeneralId);

            await application.StartStreamAsync("1");
            await application.WaitForLastErrorAsync(NotReachableError);
            await application.SetPausedAsync(true);

            application.Clock.Advance(TimeSpan.FromMinutes(20));

            if (isLive == false)
            {
                application.Twitch.EndStream(TwitchApplication.Channel);
            }

            await AcceptMessagesAsync(application);
            await application.SetPausedAsync(false);
            await application.ReconcileAsync();
            await application.AssertMessagesAsync(messages);
        }
    }

    /// <summary>
    /// A stream that has ended before its announcement could be sent is not announced
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task EndedStreamIsNotAnnounced()
    {
        await using (var application = await StartAsync())
        {
            application.Discord.DisconnectMessages(DiscordStubServer.GeneralId);

            await application.StartStreamAsync("1");
            await application.WaitForLastErrorAsync(NotReachableError);
            await application.EndStreamAsync("1");
            await AcceptMessagesAsync(application);
            await application.AssertMessagesAsync(0);
        }
    }

    /// <summary>
    /// Images that Twitch does not have are left out of the message
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task MissingImagesDoNotPreventMessage()
    {
        await using (var application = await StartAsync())
        {
            await application.StartStreamAsync("1");
            await application.AssertMessagesAsync(1);
            await application.EndStreamAsync("1");

            application.Clock.Advance(TimeSpan.FromMinutes(11));
            application.Twitch.HasBoxArt = false;
            application.Twitch.HasPreview = false;

            await application.StartStreamAsync("2");
            await application.AssertMessagesAsync(2);

            Assert.Contains("/previews/live_user_login1000-", application.Messages[0].Content, StringComparison.Ordinal);
            Assert.Contains("/box-art/", application.Messages[0].Content, StringComparison.Ordinal);
            Assert.DoesNotContain("/previews/", application.Messages[1].Content, StringComparison.Ordinal);
            Assert.DoesNotContain("/box-art/", application.Messages[1].Content, StringComparison.Ordinal);
            Assert.Contains("Playing: Game", application.Messages[1].Content, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A failure is stored at its notification and does not prevent the announcement of another one
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task FailureDoesNotAffectOtherNotifications()
    {
        await using (var application = await StartAsync())
        {
            const string otherChannel = "2000";

            await application.AddNotificationAsync(otherChannel, discordChannelId: DiscordStubServer.NewsId);
            await application.ReconcileAsync();
            await application.WaitForSubscriptionsAsync(6);

            application.Discord.FailMessages(DiscordStubServer.GeneralId, HttpStatusCode.Forbidden, 50013, "Missing Permissions");

            await application.StartStreamAsync("1");

            application.Twitch.StartStream(otherChannel, "2");

            Assert.True(await application.Twitch.PublishAsync(otherChannel, "stream.online", TwitchMessages.CreateStart(otherChannel, "2", application.Now)));

            await application.AssertMessagesAsync(1);

            Assert.StartsWith($"channels/{DiscordStubServer.NewsId}/", Assert.Single(application.Messages).Endpoint, StringComparison.Ordinal);
            Assert.Equal("The bot lacks the permission Send Messages in the Discord channel.", await application.GetLastErrorAsync());
            Assert.Null(await application.UseDatabaseAsync(context => context.TwitchNotifications.Where(notification => notification.TwitchUserId == otherChannel)
                                                                                                 .Select(notification => notification.LastError)
                                                                                                 .SingleAsync(TestContext.Current.CancellationToken)));
        }
    }

    /// <summary>
    /// An exception while a stream is announced does not prevent the announcement of a later one
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task ExceptionDoesNotAffectOtherNotifications()
    {
        await using (var application = await StartAsync())
        {
            var isFirstStream = false;

            // The preview image is requested right before the record is claimed, so it tells which stream the command belongs to.
            application.Twitch.OnRequest = request =>
                                           {
                                               if (request.Name.StartsWith(TwitchServerStub.PreviewRequest, StringComparison.Ordinal))
                                               {
                                                   Volatile.Write(ref isFirstStream, request.Name.Contains($"login{TwitchApplication.Channel}-", StringComparison.Ordinal));
                                               }

                                               return Task.FromResult<HttpStatusCode?>(null);
                                           };
            application.DatabaseFailures.Selector = command => Volatile.Read(ref isFirstStream)
                                                               && command.StartsWith("UPDATE \"TwitchStreams\"", StringComparison.Ordinal)
                                                               && command.Contains("SET \"Announcement\"", StringComparison.Ordinal);

            await StartTwoStreamsAsync(application);
            await application.AssertMessagesAsync(1);

            Assert.StartsWith($"channels/{DiscordStubServer.NewsId}/", Assert.Single(application.Messages).Endpoint, StringComparison.Ordinal);
            Assert.NotEqual(0, application.DatabaseFailures.Failures);

            application.DatabaseFailures.Selector = null;

            await application.AssertMessagesAsync(2);
        }
    }

    /// <summary>
    /// A failure that passes by itself is repeated until the message is sent
    /// </summary>
    /// <param name="isRateLimit">Value indicating whether a rate limit prevents the message; otherwise there is no connection</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TemporaryFailureIsRepeated(bool isRateLimit)
    {
        await using (var application = await StartAsync())
        {
            if (isRateLimit)
            {
                application.Discord.LimitMessages(DiscordStubServer.GeneralId, 1);
            }
            else
            {
                application.Discord.DisconnectMessages(DiscordStubServer.GeneralId);
            }

            await application.StartStreamAsync("1");
            await application.WaitForLastErrorAsync(NotReachableError);

            application.Discord.AcceptMessages(DiscordStubServer.GeneralId);

            // Nothing else wakes the loop.
            await application.WaitForLastErrorAsync(null);
            await application.AssertMessagesAsync(1);
        }
    }

    /// <summary>
    /// A message that can exist is not sent again
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task UnknownOutcomeIsNotRepeated()
    {
        await using (var application = await StartAsync())
        {
            application.Discord.FailMessages(DiscordStubServer.GeneralId, HttpStatusCode.BadGateway);

            await application.StartStreamAsync("1");
            await application.WaitForLastErrorAsync(ServerMessageSender.UnknownOutcomeError);

            application.Discord.AcceptMessages(DiscordStubServer.GeneralId);

            await application.SynchronizeAsync();

            Assert.Equal(TwitchAnnouncementState.None, Assert.Single(await application.GetStreamsAsync()).Announcement);
            Assert.Equal(1, application.Discord.CountMessageRequests());
        }
    }

    /// <summary>
    /// A rejected announcement is not sent after the cause was corrected. The next stream is announced again.
    /// </summary>
    /// <param name="cause">Cause of the rejection</param>
    /// <param name="error">Expected error</param>
    /// <param name="requests">Expected number of requests for the rejected announcement</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData("permission", "The bot lacks the permission Send Messages in the Discord channel.", 1)]
    [InlineData("channel", "The Discord channel does not exist anymore.", 0)]
    [InlineData("server", "The bot is not a member of the server.", 0)]
    public async Task RejectedAnnouncementIsFinal(string cause, string error, int requests)
    {
        await using (var application = await StartAsync())
        {
            var sender = application.Factory.Services.GetRequiredService<ServerMessageSender>();

            switch (cause)
            {
                case "permission":
                    {
                        application.Discord.FailMessages(DiscordStubServer.GeneralId, HttpStatusCode.Forbidden, 50013, "Missing Permissions");
                    }
                    break;

                case "channel":
                    {
                        await application.Factory.Gateway.DeleteChannelAsync(DiscordStubServer.GeneralId);
                        await TwitchApplication.WaitAsync(() => sender.CheckChannel(DiscordStubServer.GeneralId) != null, "deleted channel");
                    }
                    break;

                default:
                    {
                        await application.Factory.Gateway.RemoveServerAsync(false);
                        await TwitchApplication.WaitAsync(() => sender.CheckChannel(DiscordStubServer.GeneralId) != null, "removed bot");
                    }
                    break;
            }

            await application.StartStreamAsync("1");
            await application.WaitForLastErrorAsync(error);
            await application.WaitForStreamAsync(stream => stream.Announcement == TwitchAnnouncementState.None, "rejected announcement");

            switch (cause)
            {
                case "permission":
                    {
                        application.Discord.AcceptMessages(DiscordStubServer.GeneralId);
                    }
                    break;

                case "channel":
                    {
                        await application.UseDatabaseAsync(context => context.TwitchNotifications.ExecuteUpdateAsync(setters => setters.SetProperty(notification => notification.DiscordChannelId, DiscordStubServer.NewsId),
                                                                                                                     TestContext.Current.CancellationToken));
                    }
                    break;

                default:
                    {
                        await application.Factory.Gateway.AddServerAsync();
                        await application.Factory.WaitForSenderAsync();
                    }
                    break;
            }

            await application.ReconcileAsync();

            Assert.Equal(requests, application.Discord.CountMessageRequests());
            Assert.Equal(error, await application.GetLastErrorAsync());

            await application.EndStreamAsync("1");

            application.Clock.Advance(TimeSpan.FromMinutes(11));

            await application.StartStreamAsync("2");
            await application.AssertMessagesAsync(1);

            Assert.Null(await application.GetLastErrorAsync());
        }
    }

    /// <summary>
    /// While Twitch does not confirm that a late stream is still live, the announcement waits
    /// </summary>
    /// <param name="hasValidCredentials">Value indicating whether Twitch accepts the credentials and only fails to answer</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UnconfirmedAnnouncementStaysPending(bool hasValidCredentials)
    {
        await using (var application = await StartAsync())
        {
            application.Discord.DisconnectMessages(DiscordStubServer.GeneralId);

            await application.StartStreamAsync("1");
            await application.WaitForLastErrorAsync(NotReachableError);

            application.Clock.Advance(TimeSpan.FromMinutes(16));

            var failingRequest = hasValidCredentials ? TwitchServerStub.StreamsRequest : TwitchServerStub.TokenRequest;

            application.Twitch.OnRequest = request => Task.FromResult<HttpStatusCode?>(request.Name == failingRequest
                                                                                           ? hasValidCredentials
                                                                                               ? HttpStatusCode.ServiceUnavailable
                                                                                               : HttpStatusCode.Forbidden
                                                                                           : null);

            if (hasValidCredentials == false)
            {
                application.Twitch.RevokeTokens();
            }

            await AcceptMessagesAsync(application);
            await TwitchApplication.WaitAsync(() => application.Logs.GetText().Contains("because Twitch did not confirm that it is still live", StringComparison.Ordinal), "failed confirmation");

            Assert.Empty(application.Messages);
            Assert.Equal(TwitchAnnouncementState.Pending, Assert.Single(await application.GetStreamsAsync()).Announcement);
            Assert.Equal(NotReachableError, await application.GetLastErrorAsync());

            application.Twitch.OnRequest = null;

            if (hasValidCredentials == false)
            {
                await application.SaveCredentialsAsync();
            }

            await TwitchApplication.WaitAsync(() => application.Messages.Count == 1, "message");
            await application.WaitForLastErrorAsync(null);
        }
    }

    /// <summary>
    /// Closing the page cancels a test message only before its request; afterwards the outcome is stored
    /// </summary>
    /// <param name="isRequestStarted">Value indicating whether the request to Discord was started</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClosedPageDoesNotCancelTestMessage(bool isRequestStarted)
    {
        await using (var application = await StartAsync())
        {
            var gate = new TaskCompletionSource();
            var requests = application.Twitch.CountRequests(TwitchServerStub.ChannelsRequest);
            var id = await application.UseDatabaseAsync(context => context.TwitchNotifications.Select(notification => notification.Id).SingleAsync(TestContext.Current.CancellationToken));

            await application.UseDatabaseAsync(context => context.TwitchNotifications.ExecuteUpdateAsync(setters => setters.SetProperty(notification => notification.LastError, PreviousError),
                                                                                                         TestContext.Current.CancellationToken));

            if (isRequestStarted)
            {
                application.Discord.Gate = gate.Task;
            }
            else
            {
                application.Twitch.OnRequest = async request =>
                                               {
                                                   if (request.Name == TwitchServerStub.ChannelsRequest)
                                                   {
                                                       await gate.Task;
                                                   }

                                                   return null;
                                               };
            }

            using (var page = new CancellationTokenSource())
            {
                await using (var scope = application.Factory.Services.CreateAsyncScope())
                {
                    var sending = scope.ServiceProvider.GetRequiredService<TwitchAnnouncer>()
                                                       .SendTestAsync(id, page.Token);

                    await TwitchApplication.WaitAsync(() => isRequestStarted
                                                                ? application.Discord.CountMessageRequests() == 1
                                                                : application.Twitch.CountRequests(TwitchServerStub.ChannelsRequest) > requests,
                                                      "running request");
                    await page.CancelAsync();

                    if (isRequestStarted)
                    {
                        gate.SetResult();

                        await sending;
                    }
                    else
                    {
                        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sending);

                        gate.SetResult();
                    }
                }
            }

            Assert.Equal(isRequestStarted ? 1 : 0, application.Messages.Count);
            Assert.Equal(isRequestStarted ? null : PreviousError, await application.GetLastErrorAsync());
        }
    }

    /// <summary>
    /// Starts the stream 1 and one second later the stream 2 of another channel, which is announced in <see cref="DiscordStubServer.NewsId"/>.
    /// Announcements that are due at the same time are sent in this order.
    /// </summary>
    /// <param name="application">Application</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private static async Task StartTwoStreamsAsync(TwitchApplication application)
    {
        const string otherChannel = "2000";

        await application.AddNotificationAsync(otherChannel, discordChannelId: DiscordStubServer.NewsId);
        await application.ReconcileAsync();
        await application.WaitForSubscriptionsAsync(6);
        await application.StartStreamAsync("1");

        application.Clock.Advance(TimeSpan.FromSeconds(1));
        application.Twitch.StartStream(otherChannel, "2");

        Assert.True(await application.Twitch.PublishAsync(otherChannel, "stream.online", TwitchMessages.CreateStart(otherChannel, "2", application.Now)));

        await TwitchApplication.WaitAsync(async () => (await application.GetStreamsAsync()).Count == 2, "both streams");
    }

    /// <summary>
    /// Makes Discord reachable and waits until the waiting announcements were tried again
    /// </summary>
    /// <param name="application">Application</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private static async Task AcceptMessagesAsync(TwitchApplication application)
    {
        // An attempt that is running at the moment can still have seen the state before the last change of the test.
        await application.SynchronizeAsync();

        application.Discord.AcceptMessages(DiscordStubServer.GeneralId);

        await application.SynchronizeAsync();
    }

    /// <summary>
    /// Starts the stream 1 with an event that is given up after 16 minutes, and lets the reconciliation record it afterwards
    /// </summary>
    /// <param name="application">Application</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private static async Task GiveUpStartAsync(TwitchApplication application)
    {
        application.Twitch.OnRequest = request => Task.FromResult<HttpStatusCode?>(request.Name == TwitchServerStub.ChannelsRequest ? HttpStatusCode.ServiceUnavailable : null);
        application.Twitch.StartStream(TwitchApplication.Channel, "1");

        Assert.True(await application.Twitch.PublishAsync(TwitchApplication.Channel, "stream.online", TwitchMessages.CreateStart(TwitchApplication.Channel, "1", application.Now)));

        await application.WaitForWaitingEventsAsync(1);

        application.Clock.Advance(TimeSpan.FromMinutes(16));

        await application.WaitForWaitingEventsAsync(0);

        Assert.Contains("is given up", application.Logs.GetText(), StringComparison.Ordinal);
        Assert.Empty(await application.GetStreamsAsync());

        application.Twitch.OnRequest = null;

        await application.WaitForStreamAsync(stream => stream.TwitchStreamId == "1", "start recorded by the reconciliation");
    }

    /// <summary>
    /// Starts the application with a notification and waits until events can be received and messages can be sent
    /// </summary>
    /// <param name="mention">Who is mentioned</param>
    /// <param name="roleId">Mentioned role</param>
    /// <param name="text">Text</param>
    /// <returns>Application</returns>
    private Task<TwitchApplication> StartAsync(TwitchMention mention = TwitchMention.None, ulong? roleId = null, string text = "{streamer} is live")
    {
        return TwitchApplication.StartWithBotAsync(_fixture, mention, roleId, text);
    }

    #endregion // Methods
}