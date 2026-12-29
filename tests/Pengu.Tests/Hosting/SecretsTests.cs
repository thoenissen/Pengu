using System.Net;

using Microsoft.AspNetCore.Components.Endpoints;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

using Pengu.Infrastructure.Access;
using Pengu.Tests.Infrastructure.Bot;

namespace Pengu.Tests.Hosting;

/// <summary>
/// Tests that the application does not reveal its secrets
/// </summary>
public class SecretsTests
{
    #region Methods

    /// <summary>
    /// Neither the token nor the client secret appears in the logs or on a page
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task SecretsAreNotRevealed()
    {
        var logs = new LogCollector();
        var pages = new List<string>();

        await using (var factory = PenguApplicationFactory.CreateWithoutDatabase())
        {
            factory.RunsBot = true;
            factory.Logs = logs;
            factory.ConfigureAccess = options => options.CacheDuration = TimeSpan.Zero;

            using (var anonymous = await factory.CreateBrowserAsync())
            {
                // The registration of the commands follows after the bot is ready.
                await factory.Discord.WaitForRequestAsync(request => request.Endpoint == $"applications/{DiscordRestClientStub.ApplicationId}/commands");

                using (var administrator = await factory.SignInAsync(DiscordRestClientStub.AdministratorId))
                {
                    foreach (var path in GetPages(factory.Services))
                    {
                        pages.Add(await GetContentAsync(anonymous, path));
                        pages.Add(await GetContentAsync(administrator, path));
                    }

                    factory.OAuth.RejectsCodes = true;

                    Assert.Equal(AccessEndpoints.FailedSignInPath,
                                 await PenguApplicationFactory.SignInAsync(anonymous, DiscordRestClientStub.AdministratorId, AccessEndpoints.DiscordSignInPath));

                    pages.Add(await GetContentAsync(anonymous, AccessEndpoints.FailedSignInPath));

                    factory.Discord.FailureStatus = HttpStatusCode.Unauthorized;

                    pages.Add(await GetContentAsync(administrator, "/"));
                }
            }
        }

        var log = logs.GetText();

        // These entries prove that the logs of the bot, of the sign-in and of a failed request were collected.
        Assert.Contains("Ready", log, StringComparison.Ordinal);
        Assert.Contains("A sign-in with Discord failed", log, StringComparison.Ordinal);
        Assert.Contains("could not be checked", log, StringComparison.Ordinal);
        Assert.Contains(pages, page => page.Contains("bot-status", StringComparison.Ordinal));
        Assert.All([log, .. pages],
                   text =>
                   {
                       Assert.DoesNotContain(PenguApplicationFactory.Token, text, StringComparison.OrdinalIgnoreCase);
                       Assert.DoesNotContain(PenguApplicationFactory.ClientSecret, text, StringComparison.OrdinalIgnoreCase);
                   });
    }

    /// <summary>
    /// Determines the addresses of all pages
    /// </summary>
    /// <param name="services">Services of the application</param>
    /// <returns>Addresses</returns>
    private static IReadOnlyList<string> GetPages(IServiceProvider services)
    {
        return [
                   .. services.GetRequiredService<EndpointDataSource>()
                              .Endpoints
                              .OfType<RouteEndpoint>()
                              .Where(endpoint => endpoint.Metadata.GetMetadata<ComponentTypeMetadata>() != null)
                              .Select(endpoint => endpoint.RoutePattern.RawText!)
               ];
    }

    /// <summary>
    /// Reads a page regardless of its status
    /// </summary>
    /// <param name="client">Client of the application</param>
    /// <param name="path">Path of the page</param>
    /// <returns>Content</returns>
    private static async Task<string> GetContentAsync(HttpClient client, string path)
    {
        using (var response = await client.GetAsync(path, TestContext.Current.CancellationToken))
        {
            return await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        }
    }

    #endregion // Methods
}