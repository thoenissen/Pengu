using System.Net;

using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;

using Microsoft.Extensions.DependencyInjection;

using Pengu.Features.Twitch;
using Pengu.Tests.Features.Twitch;
using Pengu.Tests.Hosting;
using Pengu.Tests.Infrastructure.Bot;
using Pengu.Tests.Infrastructure.Database;

namespace Pengu.Tests.Components;

/// <summary>
/// Tests the settings page as a signed-in administrator
/// </summary>
[Trait("Category", "Integration")]
[Collection<PostgresCollection>]
public sealed class SettingsPageTests : IAsyncDisposable
{
    #region Constants

    /// <summary>
    /// Client secret entered by the tests
    /// </summary>
    private const string ClientSecret = "placeholder-twitch-secret";

    /// <summary>
    /// Message after saving
    /// </summary>
    private const string SavedMessage = "The settings were saved.";

    #endregion // Constants

    #region Fields

    /// <summary>
    /// Collects the log entries of the application
    /// </summary>
    private readonly LogCollector _logs = new();

    /// <summary>
    /// Factory of the application under test
    /// </summary>
    private readonly PenguApplicationFactory _factory;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="SettingsPageTests"/> class
    /// </summary>
    /// <param name="fixture">Fixture that provides the databases</param>
    public SettingsPageTests(PostgresFixture fixture)
    {
        _factory = new PenguApplicationFactory(fixture.CreateConnectionString())
                   {
                       Logs = _logs
                   };
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// The running application uses the entered values, and the page shows the client ID
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task SavedSettingsAreUsed()
    {
        using (var client = await _factory.SignInAsync(DiscordRestClientStub.AdministratorId))
        {
            var page = Parse(await client.GetStringAsync(SettingsForm.Address, TestContext.Current.CancellationToken));

            Assert.Contains("No client secret is set.", page.Body!.TextContent, StringComparison.Ordinal);
            Assert.Null(page.QuerySelector("[role=status]"));

            page = Parse(await SettingsForm.SubmitAsync(client, " client ", ClientSecret));

            Assert.Equal(SavedMessage, page.QuerySelector("[role=status]")?.TextContent);
            Assert.Equal("client", GetClientId(page));

            await AssertCredentialsAsync("client", ClientSecret);

            page = Parse(await client.GetStringAsync(SettingsForm.Address, TestContext.Current.CancellationToken));

            Assert.Equal("client", GetClientId(page));
        }
    }

    /// <summary>
    /// Leaving the field of the client secret empty keeps the stored one
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task EmptySecretKeepsStoredOne()
    {
        using (var client = await _factory.SignInAsync(DiscordRestClientStub.AdministratorId))
        {
            await SettingsForm.SubmitAsync(client, "first", ClientSecret);

            Assert.Contains(SavedMessage, await SettingsForm.SubmitAsync(client, "second", string.Empty), StringComparison.Ordinal);
            await AssertCredentialsAsync("second", ClientSecret);
        }
    }

    /// <summary>
    /// The page only shows whether a client secret is set, and the logs do not contain it either
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task SecretIsNotRevealed()
    {
        using (var client = await _factory.SignInAsync(DiscordRestClientStub.AdministratorId))
        {
            var rejected = await SettingsForm.SubmitAsync(client, string.Empty, ClientSecret);
            var saved = await SettingsForm.SubmitAsync(client, "client", ClientSecret);
            var reopened = await client.GetStringAsync(SettingsForm.Address, TestContext.Current.CancellationToken);
            var log = _logs.GetText();

            Assert.Contains("Enter the client ID.", rejected, StringComparison.Ordinal);
            Assert.Contains("A client secret is set.", saved, StringComparison.Ordinal);
            Assert.Contains("A client secret is set.", reopened, StringComparison.Ordinal);

            // This entry proves that the logs of the requests were collected.
            Assert.Contains(SettingsForm.Address, log, StringComparison.Ordinal);
            Assert.All([rejected, saved, reopened, log],
                       text => Assert.DoesNotContain(ClientSecret, text, StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>
    /// The page shows whether Twitch accepts the credentials, and stores them in any case
    /// </summary>
    /// <param name="clientSecret">Client secret</param>
    /// <param name="failure">Status of a failing Twitch, or <see langword="null"/> when it works</param>
    /// <param name="expected">Expected text</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(TwitchServerStub.ClientSecret, null, "Twitch accepted the credentials.")]
    [InlineData("wrong", null, "Twitch rejected the credentials. Check the client ID and the client secret.")]
    [InlineData(TwitchServerStub.ClientSecret, HttpStatusCode.InternalServerError, "The credentials could not be checked, because Twitch did not answer.")]
    public async Task ShowsResultOfCheck(string clientSecret, HttpStatusCode? failure, string expected)
    {
        await using (var twitch = await TwitchServerStub.StartAsync(TimeProvider.System))
        {
            twitch.OnRequest = _ => Task.FromResult(failure);
            _factory.Twitch = twitch;

            using (var client = await _factory.SignInAsync(DiscordRestClientStub.AdministratorId))
            {
                var page = Parse(await SettingsForm.SubmitAsync(client, TwitchServerStub.ClientId, string.Empty));

                Assert.Null(page.QuerySelector("#twitch-credentials-check"));
                Assert.Empty(twitch.Requests);

                page = Parse(await SettingsForm.SubmitAsync(client, TwitchServerStub.ClientId, clientSecret));

                Assert.Equal(SavedMessage, page.QuerySelector("[role=status]")?.TextContent);
                Assert.Equal(expected, page.QuerySelector("#twitch-credentials-check")?.TextContent);
                await AssertCredentialsAsync(TwitchServerStub.ClientId, clientSecret);

                page = Parse(await client.GetStringAsync(SettingsForm.Address, TestContext.Current.CancellationToken));

                Assert.Null(page.QuerySelector("#twitch-credentials-check"));
            }

            await _factory.DisposeAsync();
        }
    }

    /// <summary>
    /// Every missing value is reported next to its field, and nothing is stored
    /// </summary>
    /// <param name="clientId">Client ID</param>
    /// <param name="clientSecret">Client secret</param>
    /// <param name="expected">Expected messages</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData("", ClientSecret, "Enter the client ID.")]
    [InlineData("client", "", "Enter the client secret.")]
    [InlineData("", "", "Enter the client ID.", "Enter the client secret.")]
    public async Task IncompleteInputIsRejected(string clientId, string clientSecret, params string[] expected)
    {
        using (var client = await _factory.SignInAsync(DiscordRestClientStub.AdministratorId))
        {
            var page = Parse(await SettingsForm.SubmitAsync(client, clientId, clientSecret));

            Assert.Equal(expected, page.QuerySelectorAll(".validation-message:not([hidden])").Select(message => message.TextContent));
            Assert.Null(page.QuerySelector("[role=status]"));
            Assert.Equal(clientId, GetClientId(page));

            page = Parse(await client.GetStringAsync(SettingsForm.Address, TestContext.Current.CancellationToken));

            Assert.Equal(string.Empty, GetClientId(page));
            Assert.Contains("No client secret is set.", page.Body!.TextContent, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Parses a page
    /// </summary>
    /// <param name="content">Content of the page</param>
    /// <returns>Document</returns>
    private static IHtmlDocument Parse(string content)
    {
        return new HtmlParser().ParseDocument(content);
    }

    /// <summary>
    /// Reads the client ID that a page shows
    /// </summary>
    /// <param name="page">Page</param>
    /// <returns>Client ID</returns>
    private static string GetClientId(IHtmlDocument page)
    {
        return Assert.IsType<IHtmlInputElement>(page.QuerySelector("#client-id"), exactMatch: false).Value;
    }

    /// <summary>
    /// Asserts the credentials that the running application uses
    /// </summary>
    /// <param name="clientId">Expected client ID</param>
    /// <param name="clientSecret">Expected client secret</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task AssertCredentialsAsync(string clientId, string clientSecret)
    {
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var credentials = await scope.ServiceProvider.GetRequiredService<TwitchSettingsService>()
                                                         .GetCredentialsAsync(TestContext.Current.CancellationToken);

            Assert.NotNull(credentials);
            Assert.Equal(clientId, credentials.ClientId);
            Assert.Equal(clientSecret, credentials.ClientSecret);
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