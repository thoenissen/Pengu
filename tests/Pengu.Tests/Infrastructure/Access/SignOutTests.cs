using System.Net;
using System.Text.RegularExpressions;

using Pengu.Infrastructure.Access;
using Pengu.Tests.Hosting;
using Pengu.Tests.Infrastructure.Bot;

namespace Pengu.Tests.Infrastructure.Access;

/// <summary>
/// Tests the sign-out
/// </summary>
public sealed class SignOutTests : IAsyncDisposable
{
    #region Fields

    /// <summary>
    /// Factory of the application under test
    /// </summary>
    private readonly PenguApplicationFactory _factory = PenguApplicationFactory.CreateWithoutDatabase();

    #endregion // Fields

    #region Methods

    /// <summary>
    /// The button in the navigation bar signs the user out
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task ButtonSignsOut()
    {
        using (var client = await _factory.SignInAsync(DiscordRestClientStub.AdministratorId))
        {
            var content = await client.GetStringAsync("/", TestContext.Current.CancellationToken);
            var token = Regex.Match(content, "name=\"__RequestVerificationToken\" value=\"([^\"]+)\"").Groups[1].Value;

            Assert.Equal(AccessEndpoints.SignInPath, await SignOutAsync(client, token));

            using (var response = await client.GetAsync("/", TestContext.Current.CancellationToken))
            {
                Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
                Assert.Contains(AccessEndpoints.SignInPath, response.Headers.Location?.OriginalString, StringComparison.Ordinal);
            }
        }
    }

    /// <summary>
    /// A request without the token of the page, as another site could send it, does not sign the user out
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task RequestWithoutTokenKeepsSignIn()
    {
        using (var client = await _factory.SignInAsync(DiscordRestClientStub.AdministratorId))
        {
            Assert.Equal("/", await SignOutAsync(client, null));
            Assert.Contains("Sign out", await client.GetStringAsync("/", TestContext.Current.CancellationToken), StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// An anonymous request leads to the start screen
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task AnonymousRequestLeadsToStartScreen()
    {
        using (var client = await _factory.CreateBrowserAsync())
        {
            Assert.Equal(AccessEndpoints.SignInPath, await SignOutAsync(client, null));
        }
    }

    /// <summary>
    /// Sends the form of the button
    /// </summary>
    /// <param name="client">Client of the application</param>
    /// <param name="token">Antiforgery token, or <see langword="null"/> to send none</param>
    /// <returns>Target of the redirect</returns>
    private static async Task<string?> SignOutAsync(HttpClient client, string? token)
    {
        var values = new Dictionary<string, string>();

        if (token != null)
        {
            values["__RequestVerificationToken"] = token;
        }

        using (var form = new FormUrlEncodedContent(values))
        {
            using (var response = await client.PostAsync(AccessEndpoints.SignOutPath, form, TestContext.Current.CancellationToken))
            {
                Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

                return response.Headers.Location?.OriginalString;
            }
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