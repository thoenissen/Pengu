using System.Net;

using Microsoft.AspNetCore.WebUtilities;

using Pengu.Infrastructure.Access;
using Pengu.Tests.Hosting;
using Pengu.Tests.Infrastructure.Bot;

namespace Pengu.Tests.Infrastructure.Access;

/// <summary>
/// Tests the sign-in through the web application. Only the network below the Discord client and the OAuth handler is replaced.
/// </summary>
public sealed class SignInTests : IAsyncDisposable
{
    #region Constants

    /// <summary>
    /// Name of the cookie that holds the sign-in
    /// </summary>
    private const string CookieName = ".AspNetCore.Cookies";

    /// <summary>
    /// Endpoint of Discord that provides the client ID
    /// </summary>
    private const string ClientIdEndpoint = "oauth2/applications/@me";

    #endregion // Constants

    #region Fields

    /// <summary>
    /// Factory of the application under test
    /// </summary>
    private readonly PenguApplicationFactory _factory = PenguApplicationFactory.CreateWithoutDatabase();

    #endregion // Fields

    #region Methods

    /// <summary>
    /// An administrator and the owner of the server reach the start page and see the links to the other pages
    /// </summary>
    /// <param name="userId">ID of the user</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(DiscordRestClientStub.AdministratorId)]
    [InlineData(DiscordRestClientStub.OwnerId)]
    public async Task AdministratorsReachStartPage(ulong userId)
    {
        using (var client = await _factory.SignInAsync(userId))
        {
            var content = await client.GetStringAsync("/", TestContext.Current.CancellationToken);

            Assert.Contains("id=\"bot-status\"", content, StringComparison.Ordinal);
            Assert.Contains($"user-{userId}", content, StringComparison.Ordinal);
            Assert.Contains("href=\"/settings\"", content, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A member with only <i>Manage Server</i> and a user who is no member see the access denied page without links to the
    /// other pages
    /// </summary>
    /// <param name="userId">ID of the user</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(DiscordRestClientStub.ManagerId)]
    [InlineData(DiscordRestClientStub.StrangerId)]
    public async Task OtherUsersSeeAccessDeniedPage(ulong userId)
    {
        using (var client = await _factory.SignInAsync(userId))
        {
            var location = await GetRedirectAsync(client, "/");

            Assert.StartsWith(AccessEndpoints.AccessDeniedPath, location, StringComparison.Ordinal);

            var content = await client.GetStringAsync(location, TestContext.Current.CancellationToken);

            Assert.Contains("You need the Administrator permission on the Discord server.", content, StringComparison.Ordinal);
            Assert.Contains("Sign out", content, StringComparison.Ordinal);
            Assert.DoesNotContain("href=\"/settings\"", content, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The redirect to Discord contains the client ID read from Discord, the only scope and the redirect address
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task ChallengeDescribesApplication()
    {
        using (var client = await _factory.CreateBrowserAsync())
        {
            var parameters = QueryHelpers.ParseQuery(new Uri(await GetRedirectAsync(client, AccessEndpoints.DiscordSignInPath)).Query);

            Assert.Equal($"{DiscordRestClientStub.ApplicationId}", parameters["client_id"]);
            Assert.Equal("identify", parameters["scope"]);
            Assert.Equal("consent", parameters["prompt"]);
            Assert.Equal("code", parameters["response_type"]);
            Assert.Equal("S256", parameters["code_challenge_method"]);
            Assert.Equal("http://localhost/sign-in/callback", parameters["redirect_uri"]);
        }
    }

    /// <summary>
    /// Behind a reverse proxy, both the authorization and the exchange of the code use the public address
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task ReverseProxyAddressIsUsed()
    {
        const string expected = "https://pengu.example.com/sign-in/callback";

        using (var client = await _factory.CreateBrowserAsync())
        {
            // The client only returns the cookies of a secure connection over HTTPS.
            client.BaseAddress = new Uri("https://localhost");
            client.DefaultRequestHeaders.Add("X-Forwarded-Proto", "https");
            client.DefaultRequestHeaders.Add("X-Forwarded-Host", "pengu.example.com");

            var parameters = QueryHelpers.ParseQuery(new Uri(await GetRedirectAsync(client, AccessEndpoints.DiscordSignInPath)).Query);

            Assert.Equal(expected, parameters["redirect_uri"]);
            Assert.Equal("/", await PenguApplicationFactory.SignInAsync(client, DiscordRestClientStub.AdministratorId, AccessEndpoints.DiscordSignInPath));
            Assert.Equal(expected, _factory.OAuth.RedirectAddress);
        }
    }

    /// <summary>
    /// The user returns to the requested address, but never to another host
    /// </summary>
    /// <param name="returnUrl">Requested address</param>
    /// <param name="expected">Address after the sign-in</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData("/settings?tab=1", "/settings?tab=1")]
    [InlineData("//example.com", "/")]
    [InlineData("https://example.com", "/")]
    public async Task OnlyLocalReturnUrlIsFollowed(string returnUrl, string expected)
    {
        using (var client = await _factory.CreateBrowserAsync())
        {
            Assert.Equal(expected,
                         await PenguApplicationFactory.SignInAsync(client,
                                                                   DiscordRestClientStub.AdministratorId,
                                                                   $"{AccessEndpoints.DiscordSignInPath}?returnUrl={Uri.EscapeDataString(returnUrl)}"));
        }
    }

    /// <summary>
    /// Cancelling at Discord leads back to the start screen, which keeps the requested address
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task CancellingLeadsToStartScreen()
    {
        var cookies = new CookieContainer();

        using (var client = await _factory.CreateBrowserAsync(cookies))
        {
            var state = await StartSignInAsync(client, $"{AccessEndpoints.DiscordSignInPath}?returnUrl=%2Fsettings");
            var location = await GetRedirectAsync(client, $"{AccessEndpoints.CallbackPath}?error=access_denied&state={state}");

            Assert.EndsWith("/sign-in?returnUrl=%2Fsettings", location, StringComparison.Ordinal);
            Assert.DoesNotContain(cookies.GetAllCookies(), cookie => cookie.Name == CookieName);
        }
    }

    /// <summary>
    /// A failed exchange of the code leads to the start screen with a message and does not sign the user in
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task FailedExchangeLeadsToStartScreen()
    {
        var cookies = new CookieContainer();

        _factory.OAuth.RejectsCodes = true;

        using (var client = await _factory.CreateBrowserAsync(cookies))
        {
            var state = await StartSignInAsync(client, AccessEndpoints.DiscordSignInPath);
            var location = await GetRedirectAsync(client, $"{AccessEndpoints.CallbackPath}?code={DiscordRestClientStub.AdministratorId}&state={state}");

            Assert.Equal(AccessEndpoints.FailedSignInPath, location);
            Assert.DoesNotContain(cookies.GetAllCookies(), cookie => cookie.Name == CookieName);
            Assert.Contains("The sign-in failed. Please try again.",
                            await client.GetStringAsync(location, TestContext.Current.CancellationToken),
                            StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The start screen explains a failure when the client ID cannot be read
    /// </summary>
    /// <param name="isUnresponsive">Value indicating whether Discord does not answer at all instead of failing</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnavailableClientIdLeadsToStartScreen(bool isUnresponsive)
    {
        _factory.ConfigureAccess = options => options.RequestTimeout = TimeSpan.FromMilliseconds(300);

        using (var client = await _factory.CreateBrowserAsync())
        {
            _factory.Discord.IsUnresponsive = isUnresponsive;
            _factory.Discord.FailureStatus = HttpStatusCode.BadGateway;

            var location = await GetRedirectAsync(client, AccessEndpoints.DiscordSignInPath).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

            Assert.Equal(AccessEndpoints.FailedSignInPath, location);
        }
    }

    /// <summary>
    /// After a failure the public addresses of the sign-in do not ask Discord for the client ID again for a few seconds, so
    /// that a visitor cannot make rejected requests add up
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task FailedClientIdIsReusedForLimitedTime()
    {
        var clock = new ManualTimeProvider();

        _factory.Clock = clock;

        using (var client = await _factory.CreateBrowserAsync())
        {
            _factory.Discord.FailureStatus = HttpStatusCode.Unauthorized;

            // Both simultaneous and consecutive requests share the failure.
            for (var round = 0; round < 2; round++)
            {
                var gate = new TaskCompletionSource();

                _factory.Discord.Gate = gate.Task;

                var requests = Task.WhenAll(Enumerable.Range(0, 10)
                                                      .SelectMany(_ => new[] { AccessEndpoints.DiscordSignInPath, $"{AccessEndpoints.CallbackPath}?code=1&state=1" })
                                                      .Select(address => GetRedirectAsync(client, address)));

                await _factory.Discord.WaitForRequestAsync(request => request.Endpoint == ClientIdEndpoint);
                await Task.Delay(TimeSpan.FromMilliseconds(200), TestContext.Current.CancellationToken);

                gate.SetResult();

                Assert.All(await requests, location => Assert.Equal(AccessEndpoints.FailedSignInPath, location));
            }

            Assert.Equal(1, CountClientIdRequests());

            _factory.Discord.FailureStatus = null;
            clock.Advance(new AccessOptions().FailureDuration);

            Assert.Equal("/", await PenguApplicationFactory.SignInAsync(client, DiscordRestClientStub.AdministratorId, AccessEndpoints.DiscordSignInPath));
            Assert.Equal(2, CountClientIdRequests());
        }
    }

    /// <summary>
    /// A sign-in that was started before a restart can be completed although the client ID was not read yet
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task CallbackReadsClientId()
    {
        using (var client = await _factory.CreateBrowserAsync())
        {
            // The callback fails without a valid state, but only after the client ID was read.
            Assert.Equal(AccessEndpoints.FailedSignInPath, await GetRedirectAsync(client, $"{AccessEndpoints.CallbackPath}?code=1&state=1"));
            Assert.Equal(1, CountClientIdRequests());
        }
    }

    /// <summary>
    /// A user who loses the permission is denied on the next request
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task LostPermissionEndsAccess()
    {
        _factory.ConfigureAccess = options => options.CacheDuration = TimeSpan.Zero;

        using (var client = await _factory.SignInAsync(DiscordRestClientStub.AdministratorId))
        {
            await client.GetStringAsync("/", TestContext.Current.CancellationToken);

            _factory.Discord.RemoveRole(DiscordRestClientStub.AdministratorId);

            Assert.StartsWith(AccessEndpoints.AccessDeniedPath, await GetRedirectAsync(client, "/"), StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// An anonymous visitor sees the start screen with the logo and the button to sign in, but not the state of the bot
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task AnonymousVisitorSeesStartScreen()
    {
        using (var client = await _factory.CreateBrowserAsync())
        {
            var location = await GetRedirectAsync(client, "/");

            Assert.StartsWith(AccessEndpoints.SignInPath, location, StringComparison.Ordinal);

            var content = await client.GetStringAsync(location, TestContext.Current.CancellationToken);
            var navigation = content[content.IndexOf("<nav", StringComparison.Ordinal)..content.IndexOf("</nav>", StringComparison.Ordinal)];

            Assert.Contains("Sign in with Discord", navigation, StringComparison.Ordinal);
            Assert.Matches("<img class=\"logo\" src=\"favicon[^\"]*\\.svg\"", content);
            Assert.DoesNotContain("bot-status", content, StringComparison.Ordinal);

            content = await client.GetStringAsync(await GetRedirectAsync(client, "/settings?tab=1"), TestContext.Current.CancellationToken);

            Assert.Contains("href=\"/sign-in/discord?returnUrl=%2Fsettings%3Ftab%3D1\"", content, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A sign-in survives closing the browser and ends 14 days after its last use
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task SignInLastsFourteenDays()
    {
        var clock = new ManualTimeProvider();
        var cookies = new CookieContainer();

        _factory.Clock = clock;

        using (var client = await _factory.SignInAsync(DiscordRestClientStub.AdministratorId, cookies))
        {
            AssertCookieExpiresInFourteenDays();

            clock.Advance(TimeSpan.FromHours(2));

            await client.GetStringAsync("/", TestContext.Current.CancellationToken);

            AssertCookieExpiresInFourteenDays();

            clock.Advance(TimeSpan.FromDays(13));

            await client.GetStringAsync("/", TestContext.Current.CancellationToken);

            clock.Advance(TimeSpan.FromDays(14) + TimeSpan.FromMinutes(1));

            Assert.StartsWith(AccessEndpoints.SignInPath, await GetRedirectAsync(client, "/"), StringComparison.Ordinal);
        }

        void AssertCookieExpiresInFourteenDays()
        {
            var expected = clock.GetUtcNow().AddDays(14).UtcDateTime;

            Assert.Equal(expected,
                         Assert.Single(cookies.GetAllCookies(), cookie => cookie.Name == CookieName).Expires.ToUniversalTime(),
                         TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>
    /// Sends a request that is answered with a redirect
    /// </summary>
    /// <param name="client">Client of the application</param>
    /// <param name="address">Address</param>
    /// <returns>Target of the redirect; without scheme and host when it belongs to the application</returns>
    private static async Task<string> GetRedirectAsync(HttpClient client, string address)
    {
        using (var response = await client.GetAsync(address, TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.NotNull(response.Headers.Location);

            return response.Headers.Location.OriginalString.Replace("http://localhost/", "/", StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Starts a sign-in
    /// </summary>
    /// <param name="client">Client of the application</param>
    /// <param name="address">Address that starts the sign-in</param>
    /// <returns>Escaped state that belongs into the answer of Discord</returns>
    private static async Task<string> StartSignInAsync(HttpClient client, string address)
    {
        using (var response = await client.GetAsync(address, TestContext.Current.CancellationToken))
        {
            return Uri.EscapeDataString(PenguApplicationFactory.GetState(response));
        }
    }

    /// <summary>
    /// Counts the requests that read the client ID
    /// </summary>
    /// <returns>Number of requests</returns>
    private int CountClientIdRequests()
    {
        return _factory.Discord.Requests.Count(request => request.Endpoint == ClientIdEndpoint);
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