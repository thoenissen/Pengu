using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Pengu.Features.Twitch;
using Pengu.Infrastructure.Bot;
using Pengu.Tests.Infrastructure.Bot;
using Pengu.Tests.Infrastructure.Database;

namespace Pengu.Tests.Features.Twitch;

/// <summary>
/// Tests for <see cref="TwitchMessageUpdater"/> as a part of the running application
/// </summary>
[Trait("Category", "Integration")]
[Collection<PostgresCollection>]
public partial class TwitchMessageUpdaterTests
{
    #region Constants

    /// <summary>
    /// Error for a missing permission
    /// </summary>
    private const string PermissionError = "The bot lacks the permission Send Messages in the Discord channel.";

    #endregion // Constants

    #region Fields

    /// <summary>
    /// Time after which a message is refreshed
    /// </summary>
    private static readonly TimeSpan _interval = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Fixture that provides the databases
    /// </summary>
    private readonly PostgresFixture _fixture;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchMessageUpdaterTests"/> class
    /// </summary>
    /// <param name="fixture">Fixture that provides the databases</param>
    public TwitchMessageUpdaterTests(PostgresFixture fixture)
    {
        _fixture = fixture;
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// A new title and a new game change the message once each, and no other message is sent
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task ChangeEditsMessage()
    {
        await using (var application = await StartAnnouncedAsync(TwitchMention.Role, DiscordStubServer.StreamsRoleId))
        {
            var messageId = application.Discord.LastMessageId;
            var lookups = application.Twitch.CountRequests(TwitchServerStub.GamesRequest);

            await ChangeAsync(application, "New title", "Game");

            var content = await application.AssertEditsAsync(1);

            Assert.Contains("### New title", content, StringComparison.Ordinal);
            Assert.Contains("Playing: Game", content, StringComparison.Ordinal);
            Assert.Contains("/box-art/", content, StringComparison.Ordinal);
            Assert.Equal(lookups, application.Twitch.CountRequests(TwitchServerStub.GamesRequest));

            await ChangeAsync(application, "New title", "New game");

            content = await application.AssertEditsAsync(2);

            Assert.Contains("### New title", content, StringComparison.Ordinal);
            Assert.Contains("Playing: New game", content, StringComparison.Ordinal);
            Assert.Equal(lookups + 1, application.Twitch.CountRequests(TwitchServerStub.GamesRequest));
            Assert.All(application.Edits, edit => Assert.StartsWith($"channels/{DiscordStubServer.GeneralId}/messages/{messageId}", edit.Endpoint, StringComparison.Ordinal));

            await application.ReconcileAsync();
            await application.AssertEditsAsync(2);
            await application.AssertMessagesAsync(1);

            using (var document = JsonDocument.Parse(content))
            {
                var allowedMentions = document.RootElement.GetProperty("allowed_mentions");

                Assert.Equal("[]", allowedMentions.GetProperty("parse").GetRawText());
                Assert.Equal([$"{DiscordStubServer.StreamsRoleId}"], allowedMentions.GetProperty("roles").EnumerateArray().Select(role => $"{role}"));
            }
        }
    }

    /// <summary>
    /// While the stream is live, the preview image is replaced every ten minutes, which needs no request to the Twitch API
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task PreviewIsRefreshedWithoutTwitchApi()
    {
        await using (var application = await StartAnnouncedAsync())
        {
            var requests = CountOtherRequests(application);

            Assert.Equal(_interval, await GetTimeUntilRefreshAsync(application));

            application.Clock.Advance(TimeSpan.FromMinutes(9));

            await application.SynchronizeAsync();

            Assert.Empty(application.Edits);
            Assert.Equal(TimeSpan.FromMinutes(1), await GetTimeUntilRefreshAsync(application));

            application.Clock.Advance(TimeSpan.FromMinutes(1));

            var content = await application.AssertEditsAsync(1);

            Assert.NotNull(FindPreview(content));
            Assert.NotEqual(FindPreview(application.Messages[0].Content!), FindPreview(content));
            Assert.Contains("/box-art/", content, StringComparison.Ordinal);
            Assert.Equal(requests, CountOtherRequests(application));

            await application.EndStreamAsync("1");
            await application.AssertEditsAsync(2);

            application.Clock.Advance(_interval);

            await application.AssertEditsAsync(2);

            Assert.Null(await GetTimeUntilRefreshAsync(application));
        }
    }

    /// <summary>
    /// The refresh happens on its own, without an event or a reconciliation
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task RefreshWakesTheLoop()
    {
        var interval = TimeSpan.FromMilliseconds(200);

        await using (var application = await StartAnnouncedAsync(configure: options => options.PreviewInterval = interval))
        {
            Assert.Empty(application.Edits);

            application.Clock.Advance(interval);

            await TwitchApplication.WaitAsync(() => application.Edits.Count == 1, "refresh");
        }
    }

    /// <summary>
    /// While Twitch has no preview image, the message keeps the last one
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task MissingPreviewKeepsImage()
    {
        await using (var application = await StartAnnouncedAsync())
        {
            var preview = FindPreview(application.Messages[0].Content!);

            Assert.NotNull(preview);

            application.Twitch.HasPreview = false;
            application.Clock.Advance(_interval);

            Assert.Equal(preview, FindPreview(await application.AssertEditsAsync(1)));

            await ChangeAsync(application, "New title", "Game");

            Assert.Equal(preview, FindPreview(await application.AssertEditsAsync(2)));

            application.Twitch.HasPreview = true;
            application.Clock.Advance(_interval);

            var newPreview = FindPreview(await application.AssertEditsAsync(3));

            Assert.NotNull(newPreview);
            Assert.NotEqual(preview, newPreview);
        }
    }

    /// <summary>
    /// A box art that could not be looked up at the start follows with the next change, but a refresh does not look it up
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task MissingBoxArtIsLookedUpAgain()
    {
        await using (var application = await StartAsync())
        {
            application.Twitch.OnRequest = request => Task.FromResult<HttpStatusCode?>(request.Name == TwitchServerStub.GamesRequest ? HttpStatusCode.ServiceUnavailable : null);

            await application.StartStreamAsync("1");
            await application.AssertMessagesAsync(1);

            Assert.DoesNotContain("/box-art/", application.Messages[0].Content, StringComparison.Ordinal);

            application.Twitch.OnRequest = null;

            var requests = CountOtherRequests(application);

            application.Clock.Advance(_interval);

            Assert.DoesNotContain("/box-art/", await application.AssertEditsAsync(1), StringComparison.Ordinal);
            Assert.Equal(requests, CountOtherRequests(application));

            await ChangeAsync(application, "New title", "Game");

            Assert.Contains("/box-art/", await application.AssertEditsAsync(2), StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The end closes the message with the duration and without the preview image
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task EndClosesMessage()
    {
        await using (var application = await StartAnnouncedAsync())
        {
            application.Clock.Advance(new TimeSpan(3, 25, 0));

            await application.AssertEditsAsync(1);
            await application.EndStreamAsync("1");

            var content = await application.AssertEditsAsync(2);

            Assert.Contains("\\nStream ended after 3 h 25 min\\n", content, StringComparison.Ordinal);
            Assert.DoesNotContain("Live since", content, StringComparison.Ordinal);
            Assert.Contains("### Title", content, StringComparison.Ordinal);
            Assert.Contains("/box-art/", content, StringComparison.Ordinal);
            Assert.Null(FindPreview(content));

            await application.AssertMessagesAsync(1);
        }
    }

    /// <summary>
    /// An end that was missed has no duration. When its event arrives after all, the duration follows.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task MissedEndShowsNoDuration()
    {
        await using (var application = await StartAnnouncedAsync())
        {
            application.Clock.Advance(TimeSpan.FromMinutes(6));
            application.Twitch.EndStream(TwitchApplication.Channel);

            await application.ReconcileAsync();

            Assert.Contains("\\nStream ended\\n", await application.AssertEditsAsync(1), StringComparison.Ordinal);

            await application.EndStreamAsync("1");

            Assert.Contains("\\nStream ended after 6 min\\n", await application.AssertEditsAsync(2), StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A restart within ten minutes makes the same message live again, and the duration counts from the first start
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task RestartContinuesMessage()
    {
        await using (var application = await StartAnnouncedAsync())
        {
            var start = application.Now.ToUnixTimeSeconds();

            application.Clock.Advance(TimeSpan.FromMinutes(3));

            await application.EndStreamAsync("1");

            Assert.Contains("\\nStream ended after 3 min\\n", await application.AssertEditsAsync(1), StringComparison.Ordinal);

            application.Clock.Advance(TimeSpan.FromMinutes(5));

            await application.StartStreamAsync("2");

            var content = await application.AssertEditsAsync(2);

            Assert.Contains($"Live since <t:{start}:", content, StringComparison.Ordinal);
            Assert.DoesNotContain("Stream ended", content, StringComparison.Ordinal);
            Assert.NotNull(FindPreview(content));

            application.Clock.Advance(TimeSpan.FromMinutes(2));

            await application.EndStreamAsync("2");

            Assert.Contains("\\nStream ended after 10 min\\n", await application.AssertEditsAsync(3), StringComparison.Ordinal);

            await application.AssertMessagesAsync(1);
        }
    }

    /// <summary>
    /// A message that somebody deleted in Discord is neither changed nor sent again. The next stream is announced.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task DeletedMessageIsNotSentAgain()
    {
        await using (var application = await StartAnnouncedAsync())
        {
            application.Discord.DeleteMessage(application.Discord.LastMessageId);

            await ChangeAsync(application, "New title", "Game");
            await application.WaitForStreamAsync(stream => stream.Announcement == TwitchAnnouncementState.Deleted, "deleted message");

            Assert.Null(await application.GetLastErrorAsync());

            application.Clock.Advance(_interval);

            await application.SynchronizeAsync();

            Assert.Null(await GetTimeUntilRefreshAsync(application));

            await ChangeAsync(application, "Newer title", "Game");
            await application.EndStreamAsync("1");

            application.Clock.Advance(TimeSpan.FromMinutes(5));

            await application.StartStreamAsync("2");
            await application.AssertMessagesAsync(1);

            Assert.Equal(1, application.Discord.CountEditRequests());

            await RestartAsync(application);
            await application.AssertMessagesAsync(1);

            Assert.Equal(0, application.Discord.CountEditRequests());

            await application.EndStreamAsync("2");

            application.Clock.Advance(TimeSpan.FromMinutes(11));

            await application.StartStreamAsync("3");
            await application.AssertMessagesAsync(2);

            Assert.Equal(0, application.Discord.CountEditRequests());
        }
    }

    /// <summary>
    /// A deleted Discord channel took the message with it, which is no error
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task DeletedDiscordChannelCountsAsDeletedMessage()
    {
        await using (var application = await StartAnnouncedAsync())
        {
            var sender = application.Factory.Services.GetRequiredService<ServerMessageSender>();

            await application.Factory.Gateway.DeleteChannelAsync(DiscordStubServer.GeneralId);
            await TwitchApplication.WaitAsync(() => sender.CheckChannel(DiscordStubServer.GeneralId) != null, "deleted channel");
            await ChangeAsync(application, "New title", "Game");
            await application.WaitForStreamAsync(stream => stream.Announcement == TwitchAnnouncementState.Deleted, "deleted message");

            Assert.Equal(0, application.Discord.CountEditRequests());
            Assert.Null(await application.GetLastErrorAsync());
        }
    }

    /// <summary>
    /// The message of a stream that ended while the application did not run is closed after the start
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task EndDuringDowntimeClosesMessage()
    {
        await using (var application = await StartAnnouncedAsync())
        {
            await application.StopAsync();

            application.Clock.Advance(TimeSpan.FromMinutes(6));
            application.Twitch.EndStream(TwitchApplication.Channel);
            application.Start();

            Assert.Contains("\\nStream ended\\n", await application.AssertEditsAsync(1), StringComparison.Ordinal);

            await application.AssertMessagesAsync(1);
        }
    }

    /// <summary>
    /// While Discord is not reachable, closing the message is repeated, also across a restart
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task EndDuringOutageOfDiscordClosesMessage()
    {
        await using (var application = await StartAnnouncedAsync())
        {
            application.ConfigureDiscord = discord => discord.DisconnectEdits(DiscordStubServer.GeneralId);
            application.ConfigureDiscord(application.Discord);
            application.Clock.Advance(TimeSpan.FromHours(1));

            await application.EndStreamAsync("1");
            await TwitchApplication.WaitAsync(() => application.Discord.CountEditRequests() >= 2, "repeated changes");
            await RestartAsync(application);
            await TwitchApplication.WaitAsync(() => application.Discord.CountEditRequests() >= 2, "repeated changes after the restart");

            Assert.Empty(application.Edits);
            Assert.Null(await application.GetLastErrorAsync());

            application.Discord.AcceptEdits(DiscordStubServer.GeneralId);

            Assert.Contains("\\nStream ended after 1 h\\n", await application.AssertEditsAsync(1), StringComparison.Ordinal);
            Assert.Null(await application.GetLastErrorAsync());
        }
    }

    /// <summary>
    /// A failure that passes by itself is repeated on its own, and its reason is logged once for all attempts
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task TemporaryFailureIsLoggedOnce()
    {
        await using (var application = await StartAnnouncedAsync())
        {
            const string entry = "The messages of the streams are not up to date yet: Discord is not reachable.";

            application.Discord.DisconnectEdits(DiscordStubServer.GeneralId);

            await ChangeAsync(application, "New title", "Game");
            await TwitchApplication.WaitAsync(() => application.Discord.CountEditRequests() >= 3, "repeated changes");

            Assert.Equal(2, application.Logs.GetText().Split(entry).Length);

            application.Discord.AcceptEdits(DiscordStubServer.GeneralId);

            await TwitchApplication.WaitAsync(() => application.Edits.Count == 1, "change");
            await application.AssertEditsAsync(1);

            application.Discord.DisconnectEdits(DiscordStubServer.GeneralId);

            await ChangeAsync(application, "Newer title", "Game");
            await TwitchApplication.WaitAsync(() => application.Logs.GetText().Split(entry).Length == 3, "entry of the second series");
        }
    }

    /// <summary>
    /// A change that Discord did not confirm is repeated, because it cannot create a second message
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task UnknownOutcomeIsRepeated()
    {
        await using (var application = await StartAnnouncedAsync())
        {
            application.Discord.FailEdits(DiscordStubServer.GeneralId, HttpStatusCode.InternalServerError);

            await ChangeAsync(application, "New title", "Game");
            await TwitchApplication.WaitAsync(() => application.Discord.CountEditRequests() >= 2, "repeated changes");

            Assert.Null(await application.GetLastErrorAsync());

            application.Discord.AcceptEdits(DiscordStubServer.GeneralId);

            Assert.Contains("### New title", await application.AssertEditsAsync(1), StringComparison.Ordinal);
            Assert.Null(await application.GetLastErrorAsync());
        }
    }

    /// <summary>
    /// A rejected change is shown at the notification and not repeated by itself. The next refresh brings the message up to date,
    /// but only a test message clears the error.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task RejectedEditIsShown()
    {
        await using (var application = await StartAnnouncedAsync())
        {
            application.Discord.FailEdits(DiscordStubServer.GeneralId, HttpStatusCode.Forbidden, 50013, "Missing Permissions");

            await ChangeAsync(application, "New title", "Game");
            await application.WaitForLastErrorAsync(PermissionError);

            application.Discord.AcceptEdits(DiscordStubServer.GeneralId);
            application.Clock.Advance(TimeSpan.FromMinutes(9));

            await application.SynchronizeAsync();

            Assert.Equal(1, application.Discord.CountEditRequests());

            application.Twitch.HasPreview = false;
            application.Clock.Advance(TimeSpan.FromMinutes(1));

            var content = await application.AssertEditsAsync(1);

            Assert.Contains("### New title", content, StringComparison.Ordinal);
            Assert.NotNull(FindPreview(content));
            Assert.Equal(PermissionError, await application.GetLastErrorAsync());

            await using (var scope = application.Factory.Services.CreateAsyncScope())
            {
                await scope.ServiceProvider.GetRequiredService<TwitchAnnouncer>()
                                           .SendTestAsync(Assert.Single(await application.GetStreamsAsync()).NotificationId, TestContext.Current.CancellationToken);
            }

            Assert.Null(await application.GetLastErrorAsync());
        }
    }

    /// <summary>
    /// The change after a rejected one contains both
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task RejectedEditIsRepairedByChange()
    {
        await using (var application = await StartAnnouncedAsync())
        {
            application.Discord.FailEdits(DiscordStubServer.GeneralId, HttpStatusCode.Forbidden, 50013, "Missing Permissions");

            await ChangeAsync(application, "New title", "Game");
            await application.WaitForLastErrorAsync(PermissionError);

            application.Discord.AcceptEdits(DiscordStubServer.GeneralId);

            await ChangeAsync(application, "New title", "New game");

            var content = await application.AssertEditsAsync(1);

            Assert.Contains("### New title", content, StringComparison.Ordinal);
            Assert.Contains("Playing: New game", content, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// When a rejection cannot be stored, neither the error nor the content is, so the change is repeated and the error is not lost
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task RejectionIsStoredCompletely()
    {
        await using (var application = await StartAnnouncedAsync())
        {
            application.DatabaseFailures.Selector = command => command.Contains("UPDATE \"TwitchStreams\"", StringComparison.Ordinal)
                                                               && command.Contains("MessageTitle", StringComparison.Ordinal);
            application.Discord.FailEdits(DiscordStubServer.GeneralId, HttpStatusCode.Forbidden, 50013, "Missing Permissions");

            await ChangeAsync(application, "New title", "Game");
            await TwitchApplication.WaitAsync(() => application.DatabaseFailures.Failures >= 2, "repeated changes");

            Assert.Null(await application.GetLastErrorAsync());
            Assert.Equal("Title", Assert.Single(await application.GetStreamsAsync()).MessageTitle);

            application.DatabaseFailures.Selector = null;

            await application.WaitForLastErrorAsync(PermissionError);

            Assert.Equal("New title", Assert.Single(await application.GetStreamsAsync()).MessageTitle);
        }
    }

    /// <summary>
    /// When Discord rejects closing the message, this is shown at the notification and never repeated
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task RejectedClosingIsFinal()
    {
        await using (var application = await StartAnnouncedAsync())
        {
            application.Discord.FailEdits(DiscordStubServer.GeneralId, HttpStatusCode.Forbidden, 50013, "Missing Permissions");

            await application.EndStreamAsync("1");
            await application.WaitForLastErrorAsync(PermissionError);

            application.Discord.AcceptEdits(DiscordStubServer.GeneralId);
            application.Clock.Advance(_interval);

            await application.SynchronizeAsync();

            Assert.Equal(1, application.Discord.CountEditRequests());

            await RestartAsync(application);

            Assert.Equal(0, application.Discord.CountEditRequests());
            Assert.Equal(PermissionError, await application.GetLastErrorAsync());
        }
    }

    /// <summary>
    /// A message that cannot be changed at the moment does not prevent the change of another one
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task FailureDoesNotAffectOtherMessages()
    {
        await using (var application = await StartAnnouncedAsync())
        {
            const string otherChannel = "2000";

            await application.AddNotificationAsync(otherChannel, discordChannelId: DiscordStubServer.NewsId);
            await application.ReconcileAsync();
            await application.WaitForSubscriptionsAsync(6);

            // The failing message has the earlier start, so it comes first.
            application.Clock.Advance(TimeSpan.FromSeconds(1));
            application.Twitch.StartStream(otherChannel, "2");

            Assert.True(await application.Twitch.PublishAsync(otherChannel, "stream.online", TwitchMessages.CreateStart(otherChannel, "2", application.Now)));

            await application.AssertMessagesAsync(2);

            application.Discord.DisconnectEdits(DiscordStubServer.GeneralId);
            application.Clock.Advance(_interval);

            await application.AssertEditsAsync(1);

            Assert.StartsWith($"channels/{DiscordStubServer.NewsId}/", application.Edits[0].Endpoint, StringComparison.Ordinal);

            application.Discord.AcceptEdits(DiscordStubServer.GeneralId);

            await application.AssertEditsAsync(2);

            Assert.StartsWith($"channels/{DiscordStubServer.GeneralId}/", application.Edits[1].Endpoint, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The message of a live stream stays as it is while the notification is paused. After resuming, it is closed when the stream
    /// has ended meanwhile.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task PausedNotificationKeepsMessage()
    {
        await using (var application = await StartAnnouncedAsync())
        {
            await application.SetPausedAsync(true);

            application.Clock.Advance(_interval);

            await application.SynchronizeAsync();

            Assert.Equal(0, application.Discord.CountEditRequests());
            Assert.Null(await GetTimeUntilRefreshAsync(application));

            application.Twitch.EndStream(TwitchApplication.Channel);

            await application.SetPausedAsync(false);
            await application.ReconcileAsync();

            // A refresh that is overdue after resuming can come first.
            Assert.Contains("\\nStream ended\\n", application.Edits[^1].Content, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// An end that was recorded before the notification was paused is still shown
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task EndBeforePauseIsShown()
    {
        await using (var application = await StartAnnouncedAsync())
        {
            application.Discord.DisconnectEdits(DiscordStubServer.GeneralId);
            application.Clock.Advance(TimeSpan.FromMinutes(5));

            await application.EndStreamAsync("1");
            await application.SetPausedAsync(true);

            application.Discord.AcceptEdits(DiscordStubServer.GeneralId);

            Assert.Contains("\\nStream ended after 5 min\\n", await application.AssertEditsAsync(1), StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Deleting a notification during a stream closes its message once, also while the notification is paused
    /// </summary>
    /// <param name="isPaused">Value indicating whether the notification is paused</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeletedNotificationClosesMessage(bool isPaused)
    {
        await using (var application = await StartAnnouncedAsync())
        {
            await application.SetPausedAsync(isPaused);

            application.Clock.Advance(TimeSpan.FromMinutes(5));

            await application.DeleteNotificationAsync();

            var content = await application.AssertEditsAsync(1);

            Assert.StartsWith($"channels/{DiscordStubServer.GeneralId}/messages/{application.Discord.LastMessageId}", application.Edits[0].Endpoint, StringComparison.Ordinal);
            Assert.Contains("\\nStream ended\\n", content, StringComparison.Ordinal);
            Assert.DoesNotContain("Live since", content, StringComparison.Ordinal);
            Assert.Contains("### Title", content, StringComparison.Ordinal);
            Assert.Null(FindPreview(content));

            application.Clock.Advance(_interval);

            await application.AssertEditsAsync(1);
        }
    }

    /// <summary>
    /// When the channel is added again during the stream, its message is live again with the new text and stays in its Discord channel
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task ReaddedChannelContinuesMessage()
    {
        await using (var application = await StartAnnouncedAsync())
        {
            await application.DeleteNotificationAsync();
            await application.AssertEditsAsync(1);
            await application.SubmitNotificationAsync(DiscordStubServer.NewsId, "New text");

            var content = await application.AssertEditsAsync(2);

            Assert.StartsWith($"channels/{DiscordStubServer.GeneralId}/messages/{application.Discord.LastMessageId}", application.Edits[1].Endpoint, StringComparison.Ordinal);
            Assert.Contains("Live since", content, StringComparison.Ordinal);
            Assert.Contains("New text", content, StringComparison.Ordinal);
            Assert.DoesNotContain("Stream ended", content, StringComparison.Ordinal);

            await application.AssertMessagesAsync(1);
        }
    }

    /// <summary>
    /// An end that was recorded before the notification was deleted is shown with the duration
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task EndBeforeDeletionIsShown()
    {
        await using (var application = await StartAnnouncedAsync())
        {
            application.Discord.DisconnectEdits(DiscordStubServer.GeneralId);
            application.Clock.Advance(TimeSpan.FromMinutes(5));

            await application.EndStreamAsync("1");
            await application.DeleteNotificationAsync();

            application.Discord.AcceptEdits(DiscordStubServer.GeneralId);

            Assert.Contains("\\nStream ended after 5 min\\n", await application.AssertEditsAsync(1), StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// While Discord is not reachable, a notification can be deleted. Closing its message is repeated, also after a restart and when
    /// the notification is old enough to be removed.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task DeletionDuringOutageClosesMessage()
    {
        await using (var application = await StartAnnouncedAsync())
        {
            application.ConfigureDiscord = discord => discord.DisconnectEdits(DiscordStubServer.GeneralId);
            application.ConfigureDiscord(application.Discord);

            await application.DeleteNotificationAsync();

            Assert.False(await application.UseDatabaseAsync(context => context.TwitchNotifications.AnyAsync(TestContext.Current.CancellationToken)));

            await TwitchApplication.WaitAsync(() => application.Discord.CountEditRequests() >= 2, "repeated changes");

            application.Clock.Advance(TimeSpan.FromDays(3));

            await RestartAsync(application);
            await TwitchApplication.WaitAsync(() => application.Discord.CountEditRequests() >= 2, "repeated changes after the restart");

            Assert.Empty(application.Edits);

            application.Discord.AcceptEdits(DiscordStubServer.GeneralId);

            Assert.Contains("\\nStream ended\\n", await application.AssertEditsAsync(1), StringComparison.Ordinal);

            await application.ReconcileAsync();

            Assert.Empty(await application.GetStreamsAsync());
        }
    }

    /// <summary>
    /// When Discord rejects closing the message of a deleted notification, this is only logged and never repeated
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task RejectedClosingAfterDeletionIsFinal()
    {
        await using (var application = await StartAnnouncedAsync())
        {
            application.Discord.FailEdits(DiscordStubServer.GeneralId, HttpStatusCode.Forbidden, 50013, "Missing Permissions");

            await application.DeleteNotificationAsync();

            Assert.False(await application.UseDatabaseAsync(context => context.TwitchNotifications.AnyAsync(TestContext.Current.CancellationToken)));

            await TwitchApplication.WaitAsync(() => application.Logs.GetText().Contains($"Discord rejected the update of the message of the stream 1: {PermissionError}", StringComparison.Ordinal), "logged rejection");

            application.Discord.AcceptEdits(DiscordStubServer.GeneralId);
            application.Clock.Advance(_interval);

            await application.SynchronizeAsync();

            Assert.Equal(1, application.Discord.CountEditRequests());
        }
    }

    /// <summary>
    /// A changed text and mention appear with the next refresh, and the message stays in its Discord channel
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task ChangedNotificationAppliesToMessage()
    {
        await using (var application = await StartAnnouncedAsync())
        {
            var messageId = application.Discord.LastMessageId;

            await application.UseDatabaseAsync(context => context.TwitchNotifications.ExecuteUpdateAsync(setters => setters.SetProperty(notification => notification.Text, "New text")
                                                                                                                           .SetProperty(notification => notification.Mention, TwitchMention.Role)
                                                                                                                           .SetProperty(notification => notification.MentionRoleId, DiscordStubServer.StreamsRoleId)
                                                                                                                           .SetProperty(notification => notification.DiscordChannelId, DiscordStubServer.NewsId),
                                                                                                         TestContext.Current.CancellationToken));
            await application.ReconcileAsync();

            Assert.Empty(application.Edits);

            application.Twitch.HasPreview = false;
            application.Clock.Advance(_interval);

            var content = await application.AssertEditsAsync(1);

            Assert.StartsWith($"channels/{DiscordStubServer.GeneralId}/messages/{messageId}", application.Edits[0].Endpoint, StringComparison.Ordinal);

            using (var document = JsonDocument.Parse(content))
            {
                Assert.Equal($"<@&{DiscordStubServer.StreamsRoleId}> New text", document.RootElement.GetProperty("components")[0].GetProperty("content").GetString());
                Assert.Equal([$"{DiscordStubServer.StreamsRoleId}"],
                             document.RootElement.GetProperty("allowed_mentions").GetProperty("roles").EnumerateArray().Select(role => $"{role}"));
            }

            await application.AssertMessagesAsync(1);
        }
    }

    /// <summary>
    /// A new name and profile image of the channel do not cause an edit of their own and appear with the next refresh
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task NewNameAppliesToMessage()
    {
        await using (var application = await StartAnnouncedAsync())
        {
            application.Twitch.AddUser(TwitchApplication.Channel, "renamed", "Renamed", "https://example.com/renamed.png");

            await application.ReconcileAsync();

            Assert.Empty(application.Edits);

            application.Clock.Advance(_interval);

            var content = await application.AssertEditsAsync(1);

            Assert.Contains("Renamed is live", content, StringComparison.Ordinal);
            Assert.Contains("https://example.com/renamed.png", content, StringComparison.Ordinal);
            Assert.Contains("https://www.twitch.tv/renamed", content, StringComparison.Ordinal);
            Assert.DoesNotContain("https://www.twitch.tv/login1000", content, StringComparison.Ordinal);

            await application.AssertMessagesAsync(1);
        }
    }

    /// <summary>
    /// A notification that is changed while its message is prepared applies with the new content, one that is paused meanwhile
    /// prevents the change, and one that is deleted meanwhile only closes the message
    /// </summary>
    /// <param name="change">Change during the request for the preview image</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData("text")]
    [InlineData("pause")]
    [InlineData("deletion")]
    public async Task ChangeDuringPreparationIsUsed(string change)
    {
        await using (var application = await StartAnnouncedAsync())
        {
            var hasChanged = false;

            application.Twitch.OnRequest = async request =>
                                           {
                                               if (request.Name.StartsWith(TwitchServerStub.PreviewRequest, StringComparison.Ordinal))
                                               {
                                                   switch (change)
                                                   {
                                                       case "text":
                                                           {
                                                               await application.UseDatabaseAsync(context => context.TwitchNotifications.ExecuteUpdateAsync(setters => setters.SetProperty(notification => notification.Text, "New text"),
                                                                                                                                                            TestContext.Current.CancellationToken));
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

                                                   Volatile.Write(ref hasChanged, true);
                                               }

                                               return null;
                                           };
            application.Clock.Advance(_interval);

            await application.SynchronizeAsync();

            Assert.True(Volatile.Read(ref hasChanged));

            if (change == "pause")
            {
                Assert.Equal(0, application.Discord.CountEditRequests());
            }
            else
            {
                Assert.Contains(change == "text" ? "New text" : "\\nStream ended\\n", await application.AssertEditsAsync(1), StringComparison.Ordinal);
            }
        }
    }

    /// <summary>
    /// A message that was sent before its content was stored is changed once: it is closed when the stream has ended, and refreshed
    /// when it is live
    /// </summary>
    /// <param name="isLive">Value indicating whether the stream is live</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MessageFromBeforeTheUpdateIsEditedOnce(bool isLive)
    {
        await using (var application = await StartAnnouncedAsync())
        {
            // The record looks like after the migration.
            await application.UseDatabaseAsync(context => context.TwitchStreams.ExecuteUpdateAsync(setters => setters.SetProperty(stream => stream.IsLive, isLive)
                                                                                                                     .SetProperty(stream => stream.MessageTitle, (string?)null)
                                                                                                                     .SetProperty(stream => stream.MessageGame, (string?)null)
                                                                                                                     .SetProperty(stream => stream.MessageBoxArtAddress, (string?)null)
                                                                                                                     .SetProperty(stream => stream.MessagePreviewAddress, (string?)null)
                                                                                                                     .SetProperty(stream => stream.IsMessageLive, false)
                                                                                                                     .SetProperty(stream => stream.MessageUpdatedAt, (DateTimeOffset?)null),
                                                                                                   TestContext.Current.CancellationToken));

            var content = await application.AssertEditsAsync(1);

            Assert.Contains(isLive ? "Live since" : "\\nStream ended\\n", content, StringComparison.Ordinal);
            Assert.Contains("/box-art/", content, StringComparison.Ordinal);

            await application.AssertEditsAsync(1);

            application.Clock.Advance(_interval);

            await application.AssertEditsAsync(isLive ? 2 : 1);
        }
    }

    /// <summary>
    /// Matches the address of a preview image
    /// </summary>
    /// <returns>Regular expression</returns>
    [GeneratedRegex(@"/previews/live_user_login1000-[^""]+")]
    private static partial Regex PreviewRegex();

    /// <summary>
    /// Finds the address of the preview image in a message
    /// </summary>
    /// <param name="content">Content of the message</param>
    /// <returns>Address, or <see langword="null"/> when the message has no preview image</returns>
    private static string? FindPreview(string content)
    {
        return PreviewRegex().Match(content) is { Success: true } match
                   ? match.Value
                   : null;
    }

    /// <summary>
    /// Counts the requests to Twitch except the ones for the preview image
    /// </summary>
    /// <param name="application">Application</param>
    /// <returns>Number of requests</returns>
    private static int CountOtherRequests(TwitchApplication application)
    {
        return application.Twitch.Requests.Count(request => request.StartsWith(TwitchServerStub.PreviewRequest, StringComparison.Ordinal) == false);
    }

    /// <summary>
    /// Reads the time until the next refresh
    /// </summary>
    /// <param name="application">Application</param>
    /// <returns>Time, or <see langword="null"/> when no message is refreshed</returns>
    private static async Task<TimeSpan?> GetTimeUntilRefreshAsync(TwitchApplication application)
    {
        await using (var scope = application.Factory.Services.CreateAsyncScope())
        {
            return await scope.ServiceProvider.GetRequiredService<TwitchMessageUpdater>()
                                              .GetTimeUntilRefreshAsync(TestContext.Current.CancellationToken);
        }
    }

    /// <summary>
    /// Changes title and game with an event
    /// </summary>
    /// <param name="application">Application</param>
    /// <param name="title">Title</param>
    /// <param name="game">Name of the game</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private static async Task ChangeAsync(TwitchApplication application, string title, string game)
    {
        application.Twitch.SetChannel(TwitchApplication.Channel, title, game);

        await application.PublishAsync("channel.update", TwitchMessages.CreateChange(TwitchApplication.Channel, title, game));
        await application.SynchronizeAsync();
    }

    /// <summary>
    /// Restarts the application and waits until events can be received, messages can be sent and the reconciliation has finished
    /// </summary>
    /// <param name="application">Application</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private static async Task RestartAsync(TwitchApplication application)
    {
        await application.StopAsync();

        application.Start();

        await application.WaitForStatusAsync(TwitchConnectionStatus.Connected);
        await application.Factory.WaitForSenderAsync();
        await application.ReconcileAsync();
    }

    /// <summary>
    /// Starts the application with a notification and waits until events can be received and messages can be sent
    /// </summary>
    /// <param name="mention">Who is mentioned</param>
    /// <param name="roleId">Mentioned role</param>
    /// <param name="configure">Changes the times, or <see langword="null"/> for the default ones</param>
    /// <returns>Application</returns>
    private Task<TwitchApplication> StartAsync(TwitchMention mention = TwitchMention.None, ulong? roleId = null, Action<TwitchOptions>? configure = null)
    {
        return TwitchApplication.StartWithBotAsync(_fixture, mention, roleId, configure: configure);
    }

    /// <summary>
    /// Starts the application and the stream 1, and waits until it is announced
    /// </summary>
    /// <param name="mention">Who is mentioned</param>
    /// <param name="roleId">Mentioned role</param>
    /// <param name="configure">Changes the times, or <see langword="null"/> for the default ones</param>
    /// <returns>Application</returns>
    private async Task<TwitchApplication> StartAnnouncedAsync(TwitchMention mention = TwitchMention.None, ulong? roleId = null, Action<TwitchOptions>? configure = null)
    {
        var application = await StartAsync(mention, roleId, configure);

        await application.StartStreamAsync("1");
        await application.AssertMessagesAsync(1);

        return application;
    }

    #endregion // Methods
}