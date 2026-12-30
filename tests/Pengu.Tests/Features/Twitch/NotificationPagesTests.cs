using System.Net;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Pengu.Features.Twitch;
using Pengu.Infrastructure.Database;
using Pengu.Tests.Components;
using Pengu.Tests.Hosting;
using Pengu.Tests.Infrastructure.Bot;
using Pengu.Tests.Infrastructure.Database;

namespace Pengu.Tests.Features.Twitch;

/// <summary>
/// Tests the pages for the notifications as a signed-in administrator
/// </summary>
[Trait("Category", "Integration")]
[Collection<PostgresCollection>]
public sealed class NotificationPagesTests : IAsyncLifetime
{
    #region Constants

    /// <summary>
    /// Message for a Discord channel that is missing or not offered
    /// </summary>
    private const string DiscordChannelMessage = "Select a Discord channel.";

    /// <summary>
    /// Message for a mention that is not offered
    /// </summary>
    private const string MentionMessage = "Select who is mentioned.";

    /// <summary>
    /// Message for a missing text
    /// </summary>
    private const string MissingTextMessage = "Enter the text of the announcement.";

    /// <summary>
    /// Text that shows that the lists are missing
    /// </summary>
    private const string ServerNotAvailableMessage = "The channels and roles are not available, because the bot is not connected to the server.";

    #endregion // Constants

    #region Fields

    /// <summary>
    /// Fixture that provides the databases
    /// </summary>
    private readonly PostgresFixture _fixture;

    /// <summary>
    /// Server that replaces Twitch
    /// </summary>
    private TwitchServerStub _twitch = null!;

    /// <summary>
    /// Factory of the application under test. The services that receive and process the events do not run.
    /// </summary>
    private PenguApplicationFactory _factory = null!;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="NotificationPagesTests"/> class
    /// </summary>
    /// <param name="fixture">Fixture that provides the databases</param>
    public NotificationPagesTests(PostgresFixture fixture)
    {
        _fixture = fixture;
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// A channel is found by its name or address, and the list shows it with its display name
    /// </summary>
    /// <param name="channel">Entered channel</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData("Some_Name")]
    [InlineData("https://www.twitch.tv/some_name")]
    public async Task ChannelIsAddedByNameOrAddress(string channel)
    {
        _twitch.AddUser("1000", "some_name", "Some Display Name");

        using (var client = await SignInAsync())
        {
            var editor = await NotificationForm.OpenAsync(client, NotificationForm.AddAddress);

            Assert.Equal(string.Empty, NotificationForm.GetSelectedValue(editor, "discord-channel"));
            Assert.Equal(TwitchNotificationInput.MentionNobody, NotificationForm.GetSelectedValue(editor, "mention"));
            Assert.Equal(TwitchAnnouncementText.Default, NotificationForm.GetText(editor));

            var page = await NotificationForm.SubmitAsync(client, NotificationForm.AddAddress, channel, $"{DiscordStubServer.GeneralId}", $"{DiscordStubServer.StreamsRoleId}", "{streamer}\nplays");

            Assert.True(NotificationForm.IsList(page));

            var link = page.QuerySelector(".notifications h2 a")!;

            Assert.Equal("Some Display Name", link.TextContent);
            Assert.Equal("https://www.twitch.tv/some_name", link.GetAttribute("href"));
            Assert.Empty(NotificationForm.GetWarnings(page));

            var notification = Assert.Single(await GetNotificationsAsync());

            Assert.Equal("1000", notification.TwitchUserId);
            Assert.Equal("some_name", notification.Login);
            Assert.Equal("Some Display Name", notification.DisplayName);
            Assert.Equal(DiscordStubServer.GeneralId, notification.DiscordChannelId);
            Assert.Equal(TwitchMention.Role, notification.Mention);
            Assert.Equal(DiscordStubServer.StreamsRoleId, notification.MentionRoleId);
            Assert.Equal("{streamer}\nplays", notification.Text);
            Assert.False(notification.IsPaused);
        }
    }

    /// <summary>
    /// A channel that is unknown, already configured or cannot be looked up is rejected with a message
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task UnusableChannelIsRejected()
    {
        await AddNotificationAsync();

        _twitch.AddUser("1000", "name1000", "Name1000");
        _twitch.AddUser("2000", "name2000", "Name2000");

        using (var client = await SignInAsync())
        {
            await AssertIsRejectedAsync("unknown", "Twitch does not know this channel.");
            await AssertIsRejectedAsync("name1000", "This channel is already configured.");
            await AssertIsRejectedAsync("https://www.twitch.tv/Name1000", "This channel is already configured.");

            _twitch.OnRequest = request => Task.FromResult<HttpStatusCode?>(request.Name == TwitchServerStub.UsersRequest ? HttpStatusCode.InternalServerError : null);

            await AssertIsRejectedAsync("name2000", "The channel could not be looked up, because Twitch did not answer. Try again later.");

            _twitch.OnRequest = null;

            await SaveCredentialsAsync("wrong-secret");
            await AssertIsRejectedAsync("name2000", "Twitch rejected the credentials. Check them in the settings.");

            // The channel itself is usable.
            await SaveCredentialsAsync(TwitchServerStub.ClientSecret);

            Assert.True(NotificationForm.IsList(await NotificationForm.SubmitAsync(client, NotificationForm.AddAddress, "name2000", $"{DiscordStubServer.GeneralId}")));

            async Task AssertIsRejectedAsync(string channel, string message)
            {
                var page = await NotificationForm.SubmitAsync(client, NotificationForm.AddAddress, channel, $"{DiscordStubServer.GeneralId}");

                Assert.Equal([message], NotificationForm.GetMessages(page));
                Assert.Equal(channel, page.QuerySelector("#channel")!.GetAttribute("value"));
                Assert.Single(await GetNotificationsAsync());
            }
        }
    }

    /// <summary>
    /// Changed values are stored, shown in the list and selected when the page is opened again
    /// </summary>
    /// <param name="previousMention">Mention before the change</param>
    /// <param name="previousRoleId">Role before the change</param>
    /// <param name="input">Selected mention</param>
    /// <param name="mention">Mention after the change</param>
    /// <param name="roleId">Role after the change</param>
    /// <param name="shownMention">Mention in the list</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(TwitchMention.Role, DiscordStubServer.StreamsRoleId, "everyone", TwitchMention.Everyone, null, "@everyone")]
    [InlineData(TwitchMention.Everyone, null, "none", TwitchMention.None, null, "Nobody")]
    [InlineData(TwitchMention.Role, DiscordStubServer.StreamsRoleId, "none", TwitchMention.None, null, "Nobody")]
    [InlineData(TwitchMention.None, null, "700000000000000051", TwitchMention.Role, DiscordStubServer.StreamsRoleId, "@Streams")]
    [InlineData(TwitchMention.Role, DiscordStubServer.StreamsRoleId, "700000000000000052", TwitchMention.Role, DiscordStubServer.StaffRoleId, "@Staff")]
    public async Task EditedValuesAreStored(TwitchMention previousMention, ulong? previousRoleId, string input, TwitchMention mention, ulong? roleId, string shownMention)
    {
        var id = await AddNotificationAsync(mention: previousMention, roleId: previousRoleId);

        using (var client = await SignInAsync())
        {
            var page = await NotificationForm.SubmitAsync(client, GetAddress(id), discordChannel: $"{DiscordStubServer.NewsId}", mention: input, text: "Changed {title}");

            Assert.True(NotificationForm.IsList(page));
            Assert.Equal("#news", page.QuerySelector(".discord-channel")!.TextContent);
            Assert.Equal(shownMention, page.QuerySelector(".mention")!.TextContent);
            Assert.Equal("Changed {title}", page.QuerySelector(".announcement")!.TextContent);

            var notification = Assert.Single(await GetNotificationsAsync());

            Assert.Equal(DiscordStubServer.NewsId, notification.DiscordChannelId);
            Assert.Equal(mention, notification.Mention);
            Assert.Equal(roleId, notification.MentionRoleId);
            Assert.Equal("Changed {title}", notification.Text);

            var editor = await NotificationForm.OpenAsync(client, GetAddress(id));

            Assert.Equal($"{DiscordStubServer.NewsId}", NotificationForm.GetSelectedValue(editor, "discord-channel"));
            Assert.Equal(input, NotificationForm.GetSelectedValue(editor, "mention"));
            Assert.Equal("Changed {title}", NotificationForm.GetText(editor));
        }
    }

    /// <summary>
    /// Invalid input is rejected with a message for every wrong field and kept in the form. Nothing of it is stored.
    /// </summary>
    /// <param name="isNew">Value indicating whether the notification is added instead of edited</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InvalidInputIsRejected(bool isNew)
    {
        var channel = isNew ? "name2000" : null;
        var address = isNew ? NotificationForm.AddAddress : GetAddress(await AddNotificationAsync());
        var stored = Describe(await GetNotificationsAsync());

        _twitch.AddUser("2000", "name2000", "Name2000");

        using (var client = await SignInAsync())
        {
            await AssertIsRejectedAsync(channel, string.Empty, "Changed", DiscordChannelMessage);
            await AssertIsRejectedAsync(channel, $"{DiscordStubServer.NewsId}", string.Empty, MissingTextMessage);
            await AssertIsRejectedAsync(channel, $"{DiscordStubServer.NewsId}", " \n ", MissingTextMessage);
            await AssertIsRejectedAsync(channel, $"{DiscordStubServer.NewsId}", new string('a', 501), "The text can have at most 500 characters.");
            await AssertIsRejectedAsync(channel,
                                        $"{DiscordStubServer.NewsId}",
                                        "{streamer} {name}",
                                        "Unknown placeholder: {name}. Available are {streamer}, {title}, {game} and {url}.");
            await AssertIsRejectedAsync(channel, string.Empty, string.Empty, DiscordChannelMessage, MissingTextMessage);

            if (isNew)
            {
                await AssertIsRejectedAsync(string.Empty, $"{DiscordStubServer.NewsId}", "Changed", "Enter the name or the address of a Twitch channel.");
                await AssertIsRejectedAsync("two names",
                                            $"{DiscordStubServer.NewsId}",
                                            "Changed",
                                            "Enter the name as it appears in the address of the channel, for example https://www.twitch.tv/name.");
            }

            // A browser sends two characters for the line break, but it counts as one.
            var longestText = $"{new string('a', 250)}\n{new string('b', 249)}";

            Assert.True(NotificationForm.IsList(await NotificationForm.SubmitAsync(client, address, channel, $"{DiscordStubServer.NewsId}", text: longestText)));
            Assert.Equal(longestText, Assert.Single(await GetNotificationsAsync()).Text);

            async Task AssertIsRejectedAsync(string? enteredChannel, string discordChannel, string text, params string[] messages)
            {
                var page = await NotificationForm.SubmitAsync(client, address, enteredChannel, discordChannel, TwitchNotificationInput.MentionEveryone, text);

                Assert.Equal(messages, NotificationForm.GetMessages(page));
                Assert.Equal(discordChannel, NotificationForm.GetSelectedValue(page, "discord-channel"));
                Assert.Equal(TwitchNotificationInput.MentionEveryone, NotificationForm.GetSelectedValue(page, "mention"));
                Assert.Equal(text, NotificationForm.GetText(page));
                Assert.Equal(stored, Describe(await GetNotificationsAsync()));
            }
        }
    }

    /// <summary>
    /// The server only accepts channels and roles that the bot offers
    /// </summary>
    /// <param name="isNew">Value indicating whether the notification is added instead of edited</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnlyOfferedValuesAreAccepted(bool isNew)
    {
        var channel = isNew ? "name2000" : null;
        var address = isNew ? NotificationForm.AddAddress : GetAddress(await AddNotificationAsync());
        var stored = Describe(await GetNotificationsAsync());

        _twitch.AddUser("2000", "name2000", "Name2000");

        using (var client = await SignInAsync())
        {
            await AssertIsRejectedAsync($"{DiscordStubServer.VoiceId}", TwitchNotificationInput.MentionNobody, DiscordChannelMessage);
            await AssertIsRejectedAsync("700000000000000099", TwitchNotificationInput.MentionNobody, DiscordChannelMessage);
            await AssertIsRejectedAsync("text", TwitchNotificationInput.MentionNobody, DiscordChannelMessage);
            await AssertIsRejectedAsync($"{DiscordStubServer.NewsId}", "700000000000000099", MentionMessage);

            // The role for everybody has the ID of the server.
            await AssertIsRejectedAsync($"{DiscordStubServer.NewsId}", $"{DiscordRestClientStub.ServerId}", MentionMessage);
            await AssertIsRejectedAsync($"{DiscordStubServer.NewsId}", string.Empty, MentionMessage);

            async Task AssertIsRejectedAsync(string discordChannel, string mention, string message)
            {
                var page = await NotificationForm.SubmitAsync(client, address, channel, discordChannel, mention, "Changed");

                Assert.Equal([message], NotificationForm.GetMessages(page));
                Assert.Equal(stored, Describe(await GetNotificationsAsync()));
            }
        }
    }

    /// <summary>
    /// A permission that the bot lacks is shown in the selection and in the list, but does not prevent saving
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task MissingPermissionIsShown()
    {
        var address = GetAddress(await AddNotificationAsync());

        using (var client = await SignInAsync())
        {
            var editor = await NotificationForm.OpenAsync(client, address);

            Assert.Equal([
                             "Select a channel",
                             "#welcome",
                             "#rules (Information) – missing permission: Send Messages",
                             "#news (Information)",
                             "#general (Community)",
                             "#hidden (Community) – missing permission: View Channel"
                         ],
                         editor.QuerySelectorAll("#discord-channel option").Select(option => option.TextContent));

            await AssertWarningsAsync(DiscordStubServer.HiddenId, TwitchNotificationInput.MentionNobody, "The bot lacks the permission View Channel in this Discord channel.");
            await AssertWarningsAsync(DiscordStubServer.RulesId, TwitchNotificationInput.MentionEveryone, "The bot lacks the permission Send Messages in this Discord channel.");
            await AssertWarningsAsync(DiscordStubServer.GeneralId, TwitchNotificationInput.MentionEveryone, "The bot lacks the permission Mention Everyone in this Discord channel.");
            await AssertWarningsAsync(DiscordStubServer.GeneralId, $"{DiscordStubServer.StaffRoleId}", "The bot lacks the permission Mention Everyone in this Discord channel.");
            await AssertWarningsAsync(DiscordStubServer.GeneralId, $"{DiscordStubServer.StreamsRoleId}");
            await AssertWarningsAsync(DiscordStubServer.NewsId, TwitchNotificationInput.MentionEveryone);

            async Task AssertWarningsAsync(ulong discordChannelId, string mention, params string[] warnings)
            {
                var page = await NotificationForm.SubmitAsync(client, address, discordChannel: $"{discordChannelId}", mention: mention);

                Assert.True(NotificationForm.IsList(page));
                Assert.Equal(discordChannelId, Assert.Single(await GetNotificationsAsync()).DiscordChannelId);
                Assert.Equal(warnings, NotificationForm.GetWarnings(page));
            }
        }
    }

    /// <summary>
    /// Opening the editor and saving without a change keeps the stored values
    /// </summary>
    /// <param name="mention">Who is mentioned</param>
    /// <param name="roleId">Mentioned role</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(TwitchMention.None, null)]
    [InlineData(TwitchMention.Role, DiscordStubServer.StaffRoleId)]
    [InlineData(TwitchMention.Everyone, null)]
    public async Task EditorKeepsStoredValues(TwitchMention mention, ulong? roleId)
    {
        var id = await AddNotificationAsync(mention: mention, roleId: roleId);
        var stored = Describe(await GetNotificationsAsync());

        using (var client = await SignInAsync())
        {
            Assert.True(NotificationForm.IsList(await NotificationForm.SubmitAsync(client, GetAddress(id))));
            Assert.Equal(stored, Describe(await GetNotificationsAsync()));
        }
    }

    /// <summary>
    /// Line breaks around the text survive saving without a change and showing the form again after an error
    /// </summary>
    /// <param name="text">Text</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData("\nHello")]
    [InlineData("\n\nHello")]
    [InlineData("\n\nHello\n\n")]
    public async Task EditorKeepsSurroundingLineBreaks(string text)
    {
        var id = await AddNotificationAsync(text: text);
        var stored = Describe(await GetNotificationsAsync());

        using (var client = await SignInAsync())
        {
            Assert.True(NotificationForm.IsList(await NotificationForm.SubmitAsync(client, GetAddress(id))));
            Assert.Equal(stored, Describe(await GetNotificationsAsync()));

            var page = await NotificationForm.SubmitAsync(client, GetAddress(id), discordChannel: string.Empty);

            Assert.Equal([DiscordChannelMessage], NotificationForm.GetMessages(page));
            Assert.Equal(text, NotificationForm.GetText(page));
            Assert.True(NotificationForm.IsList(await NotificationForm.SubmitAsync(client, GetAddress(id), page, discordChannel: $"{DiscordStubServer.GeneralId}")));
            Assert.Equal(stored, Describe(await GetNotificationsAsync()));
        }
    }

    /// <summary>
    /// A channel and a role that do not exist anymore are reported, and the editor does not select other ones instead
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task RemovedChannelOrRoleIsNotReplaced()
    {
        var id = await AddNotificationAsync(discordChannelId: 700000000000000098, mention: TwitchMention.Role, roleId: 700000000000000099);

        using (var client = await SignInAsync())
        {
            var page = await NotificationForm.OpenAsync(client, Notifications.Address);

            Assert.Equal([
                             "The Discord channel does not exist anymore. Select another one.",
                             "The mentioned role does not exist anymore. Select another one."
                         ],
                         NotificationForm.GetWarnings(page));

            var editor = await NotificationForm.OpenAsync(client, GetAddress(id));

            Assert.Equal(string.Empty, NotificationForm.GetSelectedValue(editor, "discord-channel"));
            Assert.Equal(string.Empty, NotificationForm.GetSelectedValue(editor, "mention"));
            Assert.Equal([DiscordChannelMessage, MentionMessage], NotificationForm.GetMessages(await NotificationForm.SubmitAsync(client, GetAddress(id))));
        }
    }

    /// <summary>
    /// Without a connection to Discord, the pages say that the lists are missing, and nothing can be saved
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task UnavailableListsAreShown()
    {
        _factory.RunsBot = false;

        var id = await AddNotificationAsync();
        var stored = Describe(await GetNotificationsAsync());

        using (var client = await _factory.SignInAsync(DiscordRestClientStub.AdministratorId))
        {
            var page = await NotificationForm.OpenAsync(client, Notifications.Address);

            Assert.Equal(ServerNotAvailableMessage, page.QuerySelector("#missing-directory")?.TextContent);
            Assert.Empty(NotificationForm.GetWarnings(page));

            page = await NotificationForm.SubmitAsync(client, GetAddress(id), text: "Changed");

            Assert.Equal([ServerNotAvailableMessage], NotificationForm.GetMessages(page));
            Assert.Equal(stored, Describe(await GetNotificationsAsync()));
        }
    }

    /// <summary>
    /// Adding and resuming create the subscriptions at Twitch, pausing and deleting remove them
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task ChangesReachTwitch()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            application.Server = new DiscordStubServer();
            application.Twitch.AddUser(TwitchApplication.Channel, "name", "Name");
            application.Start();

            await application.SaveCredentialsAsync();
            await application.WaitForStatusAsync(TwitchConnectionStatus.Connected);
            await application.Factory.WaitForServerAsync();

            using (var client = await application.Factory.SignInAsync(DiscordRestClientStub.AdministratorId))
            {
                Assert.Empty(application.Twitch.Subscriptions);

                var page = await NotificationForm.SubmitAsync(client, NotificationForm.AddAddress, "name", $"{DiscordStubServer.GeneralId}");
                var id = await application.UseDatabaseAsync(context => context.TwitchNotifications.Select(notification => notification.Id).SingleAsync(TestContext.Current.CancellationToken));

                await application.WaitForSubscriptionsAsync(3);

                Assert.All(application.Twitch.Subscriptions, subscription => Assert.Equal(TwitchApplication.Channel, subscription.Channel));
                Assert.Null(page.QuerySelector(".state"));

                page = await NotificationForm.PressAsync(client, page, nameof(Notifications.PauseId), id);

                Assert.Equal("Paused", page.QuerySelector(".state")?.TextContent);

                await application.WaitForSubscriptionsAsync(0);

                page = await NotificationForm.PressAsync(client, page, nameof(Notifications.ResumeId), id);

                Assert.Null(page.QuerySelector(".state"));

                await application.WaitForSubscriptionsAsync(3);

                page = await NotificationForm.PressAsync(client, page, nameof(Notifications.DeleteId), id);

                Assert.Null(page.QuerySelector(".notifications li"));

                await application.WaitForSubscriptionsAsync(0);
            }
        }
    }

    /// <summary>
    /// After a rename at Twitch, the list and the overview show the new name and link to the new address by themselves
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task RenamedChannelIsShownWithNewName()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            application.Configure = options => options.ReconciliationInterval = TimeSpan.FromMilliseconds(50);

            await application.StartConnectedAsync();
            await application.StartStreamAsync("1");

            using (var client = await application.Factory.SignInAsync(DiscordRestClientStub.AdministratorId))
            {
                await AssertIsShownAsync("Name1000", "login1000");

                application.Twitch.AddUser(TwitchApplication.Channel, "renamed", "Renamed");

                await TwitchApplication.WaitAsync(() => application.UseDatabaseAsync(context => context.TwitchNotifications.AnyAsync(notification => notification.Login == "renamed",
                                                                                                                                     TestContext.Current.CancellationToken)),
                                                  "new name");

                await AssertIsShownAsync("Renamed", "renamed");

                async Task AssertIsShownAsync(string displayName, string login)
                {
                    foreach (var (address, selector) in new[] { (Notifications.Address, ".notifications h2 a"), ("/", "#live-channels a") })
                    {
                        var link = Assert.Single((await NotificationForm.OpenAsync(client, address)).QuerySelectorAll(selector));

                        Assert.Equal(displayName, link.TextContent);
                        Assert.Equal($"https://www.twitch.tv/{login}", link.GetAttribute("href"));
                    }
                }
            }
        }
    }

    /// <summary>
    /// The button sends one message that is marked as a test and mentions nobody, also for a paused notification. It records no
    /// stream, and its success removes the last error.
    /// </summary>
    /// <param name="mention">Who is mentioned</param>
    /// <param name="roleId">Mentioned role</param>
    /// <param name="text">Text, which contains the same mention</param>
    /// <param name="isPaused">Value indicating whether the notification is paused</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(TwitchMention.Everyone, null, "@everyone {title}", false)]
    [InlineData(TwitchMention.Role, DiscordStubServer.StreamsRoleId, "<@&700000000000000051> {title}", true)]
    public async Task TestMessageIsSent(TwitchMention mention, ulong? roleId, string text, bool isPaused)
    {
        var id = await AddNotificationAsync(mention: mention, roleId: roleId, text: text, isPaused: isPaused, lastError: "Previous error");

        _twitch.SetChannel("1000", "Title", "Game");

        using (var client = await SignInAsync())
        {
            await _factory.WaitForSenderAsync();

            var page = await NotificationForm.PressAsync(client, await NotificationForm.OpenAsync(client, Notifications.Address), nameof(Notifications.TestId), id);

            Assert.True(NotificationForm.IsList(page));
            Assert.Null(page.QuerySelector(".last-error"));

            var message = Assert.Single(_factory.Discord.Messages);

            Assert.StartsWith($"channels/{DiscordStubServer.GeneralId}/messages", message.Endpoint, StringComparison.Ordinal);

            using (var content = JsonDocument.Parse(message.Content!))
            {
                var allowedMentions = content.RootElement.GetProperty("allowed_mentions");

                Assert.Equal("[]", allowedMentions.GetProperty("parse").GetRawText());
                Assert.False(allowedMentions.TryGetProperty("roles", out var roles) && roles.ValueKind == JsonValueKind.Array && roles.GetArrayLength() > 0);
                Assert.False(allowedMentions.TryGetProperty("users", out var users) && users.ValueKind == JsonValueKind.Array && users.GetArrayLength() > 0);
                Assert.Equal($"**Test message** – nobody is mentioned\n{text.Replace("{title}", "Title", StringComparison.Ordinal)}",
                             content.RootElement.GetProperty("components")[0].GetProperty("content").GetString());
            }

            await using (var scope = _factory.Services.CreateAsyncScope())
            {
                Assert.False(await scope.ServiceProvider.GetRequiredService<PenguDbContext>()
                                                        .TwitchStreams
                                                        .AnyAsync(TestContext.Current.CancellationToken));
            }
        }
    }

    /// <summary>
    /// When Twitch does not answer, the test message is sent with a title that describes itself
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task TestMessageDoesNotNeedTwitch()
    {
        var id = await AddNotificationAsync();

        using (var client = await SignInAsync())
        {
            await _factory.WaitForSenderAsync();

            _twitch.OnRequest = _ => Task.FromResult<HttpStatusCode?>(HttpStatusCode.ServiceUnavailable);

            await NotificationForm.PressAsync(client, await NotificationForm.OpenAsync(client, Notifications.Address), nameof(Notifications.TestId), id);

            var content = Assert.Single(_factory.Discord.Messages).Content;

            Assert.Contains("### Title of the stream", content, StringComparison.Ordinal);
            Assert.DoesNotContain("Playing", content, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The reason why a message could not be sent is shown at its notification, and text of Discord cannot change the page
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task LastErrorIsShown()
    {
        var id = await AddNotificationAsync();

        await AddNotificationAsync("2000");

        using (var client = await SignInAsync())
        {
            await _factory.WaitForSenderAsync();

            _factory.Discord.FailMessages(DiscordStubServer.GeneralId, HttpStatusCode.BadRequest, 50035, "Invalid <b>form</b>");

            var page = await NotificationForm.PressAsync(client, await NotificationForm.OpenAsync(client, Notifications.Address), nameof(Notifications.TestId), id);
            var error = Assert.Single(page.QuerySelectorAll(".last-error"));

            Assert.Equal("Last error: Discord rejected the message: Invalid <b>form</b>", error.TextContent);
            Assert.Equal("Name1000", error.Closest("li")?.QuerySelector("h2 a")?.TextContent);
        }
    }

    /// <summary>
    /// The button that deletes a notification is hidden behind a question that names the channel
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task DeletingAsksForConfirmation()
    {
        var firstId = await AddNotificationAsync();
        var secondId = await AddNotificationAsync("2000");

        using (var client = await SignInAsync())
        {
            var page = await NotificationForm.OpenAsync(client, Notifications.Address);
            var buttons = page.QuerySelectorAll($"button[name={nameof(Notifications.DeleteId)}]");

            Assert.Equal([$"{firstId}", $"{secondId}"], buttons.Select(button => button.GetAttribute("value")));

            foreach (var (button, name) in buttons.Zip(["Name1000", "Name2000"]))
            {
                var details = button.Closest("details");

                Assert.NotNull(details);
                Assert.False(details.HasAttribute("open"));
                Assert.Equal($"Delete the notification for {name}? The message of a running stream then shows that the stream has ended.", details.QuerySelector("p")?.TextContent);
                Assert.Null(button.Closest("summary"));
            }

            page = await NotificationForm.PressAsync(client, page, nameof(Notifications.DeleteId), firstId);

            Assert.Equal("Name2000", page.QuerySelector(".notifications h2 a")?.TextContent);
            Assert.Equal(secondId, Assert.Single(await GetNotificationsAsync()).Id);
        }
    }

    /// <summary>
    /// Without the Twitch credentials the page leads to the settings, and no channel can be added
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task MissingCredentialsAreShown()
    {
        using (var client = await SignInAsync(false))
        {
            var page = await NotificationForm.OpenAsync(client, Notifications.Address);

            Assert.Equal(SettingsForm.Address, page.QuerySelector("#missing-credentials a")?.GetAttribute("href"));

            page = await NotificationForm.SubmitAsync(client, NotificationForm.AddAddress, "name", $"{DiscordStubServer.GeneralId}");

            Assert.Equal(["The Twitch credentials are missing."], NotificationForm.GetMessages(page));
            Assert.Empty(await GetNotificationsAsync());

            await SaveCredentialsAsync(TwitchServerStub.ClientSecret);

            page = await NotificationForm.OpenAsync(client, Notifications.Address);

            Assert.Null(page.QuerySelector("#missing-credentials"));
            Assert.NotNull(page.QuerySelector($"a[href='{NotificationForm.AddAddress}']"));
        }
    }

    /// <summary>
    /// There is no page for an unknown notification, but deleting, testing or saving one that was deleted meanwhile leads to the list
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task UnknownNotificationIsNotFound()
    {
        var id = await AddNotificationAsync();

        using (var client = await SignInAsync())
        {
            using (var response = await client.GetAsync("/twitch/999", TestContext.Current.CancellationToken))
            {
                Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
                Assert.Contains("The page does not exist.", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
            }

            var outdatedPage = await NotificationForm.OpenAsync(client, Notifications.Address);
            var outdatedEditor = await NotificationForm.OpenAsync(client, GetAddress(id));

            await NotificationForm.PressAsync(client, outdatedPage, nameof(Notifications.DeleteId), id);

            Assert.True(NotificationForm.IsList(await NotificationForm.PressAsync(client, outdatedPage, nameof(Notifications.DeleteId), id)));
            Assert.True(NotificationForm.IsList(await NotificationForm.PressAsync(client, outdatedPage, nameof(Notifications.TestId), id)));
            Assert.Empty(_factory.Discord.Messages);
            Assert.True(NotificationForm.IsList(await NotificationForm.SubmitAsync(client, GetAddress(id), outdatedEditor)));
            Assert.Empty(await GetNotificationsAsync());
        }
    }

    /// <summary>
    /// Creates the address of the page that edits a notification
    /// </summary>
    /// <param name="id">ID of the notification</param>
    /// <returns>Address</returns>
    private static string GetAddress(int id)
    {
        return $"{Notifications.Address}/{id}";
    }

    /// <summary>
    /// Describes every column of the notifications, so that they can be compared
    /// </summary>
    /// <param name="notifications">Notifications</param>
    /// <returns>Descriptions</returns>
    private static IReadOnlyList<string> Describe(IEnumerable<TwitchNotification> notifications)
    {
        return [.. notifications.Select(notification => System.Text.Json.JsonSerializer.Serialize(notification))];
    }

    /// <summary>
    /// Signs an administrator in when the bot has received the server
    /// </summary>
    /// <param name="hasCredentials">Value indicating whether the Twitch credentials are stored</param>
    /// <returns>Client of the application</returns>
    private async Task<HttpClient> SignInAsync(bool hasCredentials = true)
    {
        await _factory.WaitForServerAsync();

        if (hasCredentials)
        {
            await SaveCredentialsAsync(TwitchServerStub.ClientSecret);
        }

        return await _factory.SignInAsync(DiscordRestClientStub.AdministratorId);
    }

    /// <summary>
    /// Stores the Twitch credentials
    /// </summary>
    /// <param name="clientSecret">Client secret</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task SaveCredentialsAsync(string clientSecret)
    {
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            Assert.Equal(TwitchSettingsErrors.None,
                         await scope.ServiceProvider.GetRequiredService<TwitchSettingsService>()
                                                    .SaveAsync(TwitchServerStub.ClientId, clientSecret, TestContext.Current.CancellationToken));
        }
    }

    /// <summary>
    /// Stores a notification
    /// </summary>
    /// <param name="twitchUserId">User ID of the channel</param>
    /// <param name="discordChannelId">ID of the Discord channel</param>
    /// <param name="mention">Who is mentioned</param>
    /// <param name="roleId">Mentioned role</param>
    /// <param name="text">Text</param>
    /// <param name="isPaused">Value indicating whether the notification is paused</param>
    /// <param name="lastError">Last error</param>
    /// <returns>ID</returns>
    private async Task<int> AddNotificationAsync(string twitchUserId = "1000",
                                                 ulong discordChannelId = DiscordStubServer.GeneralId,
                                                 TwitchMention mention = TwitchMention.None,
                                                 ulong? roleId = null,
                                                 string text = "{streamer}\nis live",
                                                 bool isPaused = false,
                                                 string? lastError = null)
    {
        var notification = new TwitchNotification
                           {
                               TwitchUserId = twitchUserId,
                               Login = $"name{twitchUserId}",
                               DisplayName = $"Name{twitchUserId}",
                               DiscordChannelId = discordChannelId,
                               Mention = mention,
                               MentionRoleId = roleId,
                               Text = text,
                               IsPaused = isPaused,
                               LastError = lastError
                           };

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<PenguDbContext>();

            context.TwitchNotifications.Add(notification);

            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        return notification.Id;
    }

    /// <summary>
    /// Reads the stored notifications
    /// </summary>
    /// <returns>Notifications</returns>
    private async Task<List<TwitchNotification>> GetNotificationsAsync()
    {
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            return await scope.ServiceProvider.GetRequiredService<PenguDbContext>()
                                              .TwitchNotifications
                                              .AsNoTracking()
                                              .OrderBy(notification => notification.Id)
                                              .ToListAsync(TestContext.Current.CancellationToken);
        }
    }

    #endregion // Methods

    #region IAsyncLifetime

    /// <inheritdoc/>
    public async ValueTask InitializeAsync()
    {
        _twitch = await TwitchServerStub.StartAsync(TimeProvider.System);
        _factory = new PenguApplicationFactory(_fixture.CreateConnectionString())
                   {
                       RunsBot = true,
                       ConfigureTwitch = _twitch.Configure
                   };
        _factory.Gateway.Server = new DiscordStubServer();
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