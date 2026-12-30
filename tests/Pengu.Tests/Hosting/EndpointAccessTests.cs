using System.Net;
using System.Text.RegularExpressions;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.StaticAssets;
using Microsoft.Extensions.DependencyInjection;

using Pengu.Infrastructure.Access;
using Pengu.Tests.Infrastructure.Bot;

namespace Pengu.Tests.Hosting;

/// <summary>
/// Tests that everything requires an administrator unless it is listed here as public
/// </summary>
public class EndpointAccessTests
{
    #region Fields

    /// <summary>
    /// Public addresses besides the static files
    /// </summary>
    private static readonly string[] _publicPaths = [
                                                        "/access-denied",
                                                        "/error",
                                                        "/health",
                                                        "/not-found",
                                                        "/sign-in",
                                                        "/sign-in/discord",
                                                        "/sign-out"
                                                    ];

    #endregion // Fields

    #region Methods

    /// <summary>
    /// Only the listed endpoints and static files allow anonymous access
    /// </summary>
    /// <param name="environment">Environment, because some endpoints only exist during the development</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task OnlyListedEndpointsArePublic(string environment)
    {
        await using (var factory = PenguApplicationFactory.CreateWithoutDatabase())
        {
            await using (var application = factory.WithWebHostBuilder(builder => builder.UseEnvironment(environment)))
            {
                var paths = GetEndpoints(application.Services).Where(IsPublic)
                                                              .Where(endpoint => endpoint.Metadata.GetMetadata<StaticAssetDescriptor>() == null)
                                                              .Select(GetPath)
                                                              .Distinct()
                                                              .Order(StringComparer.Ordinal);

                Assert.Equal(_publicPaths, paths);
            }
        }
    }

    /// <summary>
    /// Every other endpoint and an unknown path reject an anonymous request or lead to the sign-in
    /// </summary>
    /// <param name="environment">Environment, because some endpoints only exist during the development</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task OtherEndpointsRejectAnonymousRequests(string environment)
    {
        await using (var factory = PenguApplicationFactory.CreateWithoutDatabase())
        {
            await using (var application = factory.WithWebHostBuilder(builder => builder.UseEnvironment(environment)))
            {
                var requests = GetEndpoints(application.Services).Where(endpoint => IsPublic(endpoint) == false)
                                                                 .SelectMany(GetMethods, (endpoint, method) => (Method: method, Path: GetPath(endpoint)))
                                                                 .Append((Method: "GET", Path: "/unknown"))
                                                                 .Distinct()
                                                                 .ToList();

                Assert.Contains(("GET", "/"), requests);
                Assert.Contains(("GET", "/_blazor"), requests);
                Assert.Contains(("GET", "/twitch/1"), requests);

                using (var client = application.CreateDefaultClient())
                {
                    foreach (var (method, path) in requests)
                    {
                        await AssertIsRejectedAsync(client, method, path);
                    }
                }
            }
        }
    }

    /// <summary>
    /// Nobody but an administrator can negotiate the connection of an interactive page. The rejected request is answered
    /// with 400, because the status code page is executed as a <c>POST</c> without an antiforgery token.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task NegotiationIsRejected()
    {
        const string address = "/_blazor/negotiate?negotiateVersion=1";

        await using (var factory = PenguApplicationFactory.CreateWithoutDatabase())
        {
            using (var client = await factory.CreateBrowserAsync())
            {
                using (var response = await client.PostAsync(address, null, TestContext.Current.CancellationToken))
                {
                    var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

                    Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
                    Assert.DoesNotContain("connectionToken", content, StringComparison.Ordinal);
                }
            }

            using (var client = await factory.SignInAsync(DiscordRestClientStub.AdministratorId))
            {
                using (var response = await client.PostAsync(address, null, TestContext.Current.CancellationToken))
                {
                    var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

                    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                    Assert.Contains("connectionToken", content, StringComparison.Ordinal);
                }
            }
        }
    }

    /// <summary>
    /// Asserts that a request is answered with 401 or a redirect to the sign-in
    /// </summary>
    /// <param name="client">Client of the application without cookies</param>
    /// <param name="method">HTTP method</param>
    /// <param name="path">Path</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private static async Task AssertIsRejectedAsync(HttpClient client, string method, string path)
    {
        using (var request = new HttpRequestMessage(new HttpMethod(method), path))
        {
            using (var response = await client.SendAsync(request, TestContext.Current.CancellationToken))
            {
                var isRejected = response.StatusCode == HttpStatusCode.Unauthorized
                                 || (response.StatusCode == HttpStatusCode.Redirect
                                     && response.Headers.Location?.AbsolutePath == AccessEndpoints.SignInPath);

                Assert.True(isRejected, $"{method} {path} was answered with {(int)response.StatusCode} {response.Headers.Location}.");
            }
        }
    }

    /// <summary>
    /// Reads all endpoints of the application
    /// </summary>
    /// <param name="services">Services of the application</param>
    /// <returns>Endpoints</returns>
    private static IReadOnlyList<RouteEndpoint> GetEndpoints(IServiceProvider services)
    {
        return [.. services.GetRequiredService<EndpointDataSource>().Endpoints.Cast<RouteEndpoint>()];
    }

    /// <summary>
    /// Checks whether an endpoint allows anonymous access
    /// </summary>
    /// <param name="endpoint">Endpoint</param>
    /// <returns><see langword="true"/> when the endpoint is public</returns>
    private static bool IsPublic(RouteEndpoint endpoint)
    {
        return endpoint.Metadata.GetMetadata<IAllowAnonymous>() != null;
    }

    /// <summary>
    /// Determines the methods of an endpoint
    /// </summary>
    /// <param name="endpoint">Endpoint</param>
    /// <returns>Methods; <c>GET</c> when the endpoint accepts every method</returns>
    private static IReadOnlyList<string> GetMethods(RouteEndpoint endpoint)
    {
        return endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods is { Count: > 0 } methods
                   ? methods
                   : ["GET"];
    }

    /// <summary>
    /// Creates a path that leads to an endpoint
    /// </summary>
    /// <param name="endpoint">Endpoint</param>
    /// <returns>Path with a value for every parameter</returns>
    private static string GetPath(RouteEndpoint endpoint)
    {
        // A value that does not fit the parameter would lead to no endpoint at all.
        return $"/{Regex.Replace(endpoint.RoutePattern.RawText ?? string.Empty, @"\{[^}]*\}", match => match.Value.EndsWith(":int}", StringComparison.Ordinal) ? "1" : "value.txt").TrimStart('/')}";
    }

    #endregion // Methods
}