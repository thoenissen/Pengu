using System.Net;

using Pengu.Features.Twitch;
using Pengu.Tests.Components;
using Pengu.Tests.Infrastructure.Bot;
using Pengu.Tests.Infrastructure.Database;

namespace Pengu.Tests.Features.Twitch;

/// <summary>
/// Tests that the application does not reveal the client secret and the token of Twitch
/// </summary>
[Trait("Category", "Integration")]
[Collection<PostgresCollection>]
public class TwitchSecretsTests
{
    #region Constants

    /// <summary>
    /// Client secret that Twitch rejects
    /// </summary>
    private const string RejectedSecret = "placeholder-rejected-secret";

    #endregion // Constants

    #region Fields

    /// <summary>
    /// Fixture that provides the databases
    /// </summary>
    private readonly PostgresFixture _fixture;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchSecretsTests"/> class
    /// </summary>
    /// <param name="fixture">Fixture that provides the databases</param>
    public TwitchSecretsTests(PostgresFixture fixture)
    {
        _fixture = fixture;
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// Neither the secrets nor the address of a reconnect message appear in the logs or on a page
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task SecretsAreNotRevealed()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            var pages = new List<string>();

            application.Start();

            await application.AddNotificationAsync(TwitchApplication.Channel);

            using (var client = await application.Factory.SignInAsync(DiscordRestClientStub.AdministratorId))
            {
                pages.Add(await SettingsForm.SubmitAsync(client, TwitchServerStub.ClientId, RejectedSecret));

                await application.WaitForStatusAsync(TwitchConnectionStatus.CredentialsRejected);

                pages.Add(await GetOverviewAsync(client));
                pages.Add(await SettingsForm.SubmitAsync(client, TwitchServerStub.ClientId, TwitchServerStub.ClientSecret));

                await application.WaitForSubscriptionsAsync(3);

                pages.Add(await GetOverviewAsync(client));

                var previous = application.Twitch.Sessions[^1];

                await application.Twitch.RequestReconnectAsync(previous);
                await TwitchApplication.WaitAsync(() => previous.HasEnded, "closed previous connection");

                application.Twitch.OnRequest = _ => Task.FromResult<HttpStatusCode?>(HttpStatusCode.InternalServerError);

                await application.LoseConnectionAsync();
                await TwitchApplication.WaitAsync(() => application.Logs.GetText().Contains("with the status 500", StringComparison.Ordinal), "failing API");

                pages.Add(await SettingsForm.SubmitAsync(client, TwitchServerStub.ClientId, TwitchServerStub.ClientSecret));
                pages.Add(await GetOverviewAsync(client));
            }

            await application.StopAsync();

            var log = application.Logs.GetText();

            // These entries prove that the logs of the connection and of the requests were collected.
            Assert.Contains("The Twitch session is assigned to the conduit.", log, StringComparison.Ordinal);
            Assert.Contains("/oauth2/token", log, StringComparison.Ordinal);
            Assert.Contains(pages, page => page.Contains("twitch-status", StringComparison.Ordinal));
            Assert.All([log, .. pages],
                       text =>
                       {
                           Assert.DoesNotContain(TwitchServerStub.ClientSecret, text, StringComparison.OrdinalIgnoreCase);
                           Assert.DoesNotContain(RejectedSecret, text, StringComparison.OrdinalIgnoreCase);
                           Assert.DoesNotContain(TwitchServerStub.TokenPrefix, text, StringComparison.OrdinalIgnoreCase);
                           Assert.DoesNotContain("reconnect=", text, StringComparison.OrdinalIgnoreCase);
                       });
        }
    }

    /// <summary>
    /// Reads the overview
    /// </summary>
    /// <param name="client">Client of a signed-in administrator</param>
    /// <returns>Content</returns>
    private static Task<string> GetOverviewAsync(HttpClient client)
    {
        return client.GetStringAsync("/", TestContext.Current.CancellationToken);
    }

    #endregion // Methods
}