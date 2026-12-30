using Microsoft.Extensions.DependencyInjection;

using Pengu.Features.Twitch;
using Pengu.Infrastructure.Database;
using Pengu.Tests.Hosting;
using Pengu.Tests.Infrastructure.Bot;
using Pengu.Tests.Infrastructure.Database;

namespace Pengu.Tests.Features.Twitch;

/// <summary>
/// Tests the list of the live channels on the overview
/// </summary>
[Trait("Category", "Integration")]
[Collection<PostgresCollection>]
public sealed class LiveChannelsTests : IAsyncDisposable
{
    #region Fields

    /// <summary>
    /// Factory of the application under test
    /// </summary>
    private readonly PenguApplicationFactory _factory;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="LiveChannelsTests"/> class
    /// </summary>
    /// <param name="fixture">Fixture that provides the databases</param>
    public LiveChannelsTests(PostgresFixture fixture)
    {
        _factory = new PenguApplicationFactory(fixture.CreateConnectionString());
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// Live streams are listed with title and game, but neither ended ones nor the ones of paused or deleted notifications
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task LiveChannelsAreListed()
    {
        using (var client = await _factory.SignInAsync(DiscordRestClientStub.AdministratorId))
        {
            var page = await NotificationForm.OpenAsync(client, "/");

            Assert.Contains("No channel is live.", page.Body!.TextContent, StringComparison.Ordinal);

            await AddStreamAsync("second", true, false);
            await AddStreamAsync("first", true, false);
            await AddStreamAsync("ended", false, false);
            await AddStreamAsync("paused", true, true);
            await AddStreamAsync("deleted", true, false, true);

            page = await NotificationForm.OpenAsync(client, "/");

            var entries = page.QuerySelectorAll("#live-channels li");

            Assert.Equal(["Name first", "Name second"], entries.Select(entry => entry.QuerySelector("a")!.TextContent));
            Assert.Equal("https://www.twitch.tv/first", entries[0].QuerySelector("a")!.GetAttribute("href"));
            Assert.Contains("Title first", entries[0].TextContent, StringComparison.Ordinal);
            Assert.Contains("Game first", entries[0].TextContent, StringComparison.Ordinal);
            Assert.DoesNotContain("No channel is live.", page.Body!.TextContent, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Stores a notification with a stream
    /// </summary>
    /// <param name="login">Login name of the channel</param>
    /// <param name="isLive">Value indicating whether the stream is live</param>
    /// <param name="isPaused">Value indicating whether the notification is paused</param>
    /// <param name="isDeleted">Value indicating whether the notification is deleted</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task AddStreamAsync(string login, bool isLive, bool isPaused, bool isDeleted = false)
    {
        var notification = new TwitchNotification
                           {
                               TwitchUserId = login,
                               Login = login,
                               DisplayName = $"Name {login}",
                               Text = TwitchAnnouncementText.Default,
                               IsPaused = isPaused,
                               DeletedAt = isDeleted ? DateTimeOffset.UtcNow : null
                           };

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<PenguDbContext>();

            context.TwitchNotifications.Add(notification);

            await context.SaveChangesAsync(TestContext.Current.CancellationToken);

            context.TwitchStreams.Add(new TwitchStream
                                      {
                                          NotificationId = notification.Id,
                                          TwitchStreamId = login,
                                          Title = $"Title {login}",
                                          Game = $"Game {login}",
                                          IsLive = isLive
                                      });

            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
    }

    #endregion // Methods

    #region IAsyncDisposable

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await _factory.DisposeAsync();
    }

    #endregion // IAsyncDisposable
}