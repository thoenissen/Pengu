using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

using AngleSharp.Html.Parser;

using DotNet.Testcontainers.Builders;

using Microsoft.AspNetCore.Components.Endpoints;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

using Pengu.Features.Twitch;
using Pengu.Infrastructure.Access;
using Pengu.Infrastructure.Database;
using Pengu.Tests.Hosting;
using Pengu.Tests.Infrastructure.Bot;
using Pengu.Tests.Infrastructure.Database;

namespace Pengu.Tests.Components;

/// <summary>
/// Tests the width of the pages in a browser that runs as a container
/// </summary>
[Trait("Category", "Integration")]
[Collection<PostgresCollection>]
public class PageWidthTests
{
    #region Constants

    /// <summary>
    /// Image of the browser
    /// </summary>
    private const string Image = "chromedp/headless-shell:160.0.8195.45@sha256:4e0b5aa7371da0f37d5aec4287254ee074753ad220a25206332a11459ae2e0b0";

    /// <summary>
    /// Port of the DevTools interface inside the container
    /// </summary>
    private const int DevToolsPort = 9222;

    /// <summary>
    /// Path of the measured file inside the container
    /// </summary>
    private const string PagesPath = "/pages.html";

    /// <summary>
    /// Width of the narrowest supported screen in pixels
    /// </summary>
    private const int ScreenWidth = 360;

    /// <summary>
    /// Beginning of the title that holds the measured widths
    /// </summary>
    private const string ResultPrefix = "widths:";

    /// <summary>
    /// Name of the document that is too wide on purpose
    /// </summary>
    private const string WideDocument = "wide document";

    /// <summary>
    /// Route of the page that edits a notification
    /// </summary>
    private const string NotificationPath = "/twitch/{Id:int}";

    #endregion // Constants

    #region Fields

    /// <summary>
    /// Time the browser has to measure the pages
    /// </summary>
    private static readonly TimeSpan _timeLimit = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Fixture that provides the databases
    /// </summary>
    private readonly PostgresFixture _fixture;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="PageWidthTests"/> class
    /// </summary>
    /// <param name="fixture">Fixture that provides the databases</param>
    public PageWidthTests(PostgresFixture fixture)
    {
        _fixture = fixture;
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// No page needs horizontal scrolling on a narrow screen, even with the longest names that Discord and Twitch allow and a long error
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task PagesFitNarrowScreen()
    {
        var pages = await ReadPagesAsync();

        // This document proves that the browser measures the content and not the frame.
        pages.Add((WideDocument, "<!DOCTYPE html><html><body><div style=\"width: 500px\">Wide</div></body></html>"));

        var widths = await MeasureAsync(CreateFile(pages.Select(page => page.Content)));

        Assert.Equal(pages.Count, widths.Count);

        foreach (var ((name, _), width) in pages.Zip(widths))
        {
            if (name == WideDocument)
            {
                Assert.True(width > ScreenWidth, $"The {name} was measured with {width} pixels.");
            }
            else
            {
                Assert.True(width <= ScreenWidth, $"The page {name} is {width} pixels wide.");
            }
        }
    }

    /// <summary>
    /// Stores a notification with a live stream, the longest names and an error
    /// </summary>
    /// <param name="services">Services of the application</param>
    /// <returns>ID of the notification</returns>
    private static async Task<int> AddNotificationAsync(IServiceProvider services)
    {
        var notification = new TwitchNotification
                           {
                               TwitchUserId = "1000",
                               Login = new string('w', 25),
                               DisplayName = new string('W', 25),
                               DiscordChannelId = DiscordStubServer.GeneralId,
                               Mention = TwitchMention.Role,
                               MentionRoleId = DiscordStubServer.StaffRoleId,
                               Text = new string('W', TwitchAnnouncementText.MaximumLength),
                               LastError = $"Discord rejected the message: {new string('W', 200)}"
                           };

        await using (var scope = services.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<PenguDbContext>();

            context.TwitchNotifications.Add(notification);

            await context.SaveChangesAsync(TestContext.Current.CancellationToken);

            context.TwitchStreams.Add(new TwitchStream
                                      {
                                          NotificationId = notification.Id,
                                          TwitchStreamId = "stream",
                                          Title = new string('W', 140),
                                          Game = new string('W', 100),
                                          IsLive = true
                                      });

            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        return notification.Id;
    }

    /// <summary>
    /// Reads a page and asserts that it is not replaced by an error page
    /// </summary>
    /// <param name="client">Client of the application</param>
    /// <param name="path">Path of the page</param>
    /// <returns>Content</returns>
    private static async Task<string> ReadPageAsync(HttpClient client, string path)
    {
        using (var response = await client.GetAsync(path, TestContext.Current.CancellationToken))
        {
            var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{path} was answered with {(int)response.StatusCode}.");
            Assert.Single(new HtmlParser().ParseDocument(content).QuerySelectorAll("main h1"));

            return content;
        }
    }

    /// <summary>
    /// Makes a page independent of the application and gives the user the longest possible name
    /// </summary>
    /// <param name="content">Content of the page</param>
    /// <param name="styles">Styles of the application</param>
    /// <returns>Prepared content</returns>
    private static string Prepare(string content, string styles)
    {
        Assert.Matches("<link rel=\"stylesheet\"[^>]*>", content);

        content = Regex.Replace(content, "<script.*?</script>", string.Empty, RegexOptions.Singleline);
        content = Regex.Replace(content, "<link rel=\"stylesheet\"[^>]*>", _ => $"<style>{styles}</style>");

        // Discord limits the name to 32 characters.
        return content.Replace($"user-{DiscordRestClientStub.AdministratorId}", new string('W', 32), StringComparison.Ordinal);
    }

    /// <summary>
    /// Creates a file that shows every page in a frame as wide as the screen and writes the measured widths into its title
    /// </summary>
    /// <param name="pages">Content of the pages</param>
    /// <returns>Content of the file</returns>
    private static string CreateFile(IEnumerable<string> pages)
    {
        var file = new StringBuilder("<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>Pages</title></head><body>");

        foreach (var page in pages)
        {
            // The height leaves no page with a vertical scrollbar, which would take a part of the width.
            file.Append($"<iframe style=\"width: {ScreenWidth}px; height: 5000px; border: 0\" srcdoc=\"{WebUtility.HtmlEncode(page)}\"></iframe>");
        }

        file.Append($$"""
                      <script>
                          addEventListener("load", () => {
                              const widths = [...document.querySelectorAll("iframe")].map(frame => frame.contentDocument.documentElement.scrollWidth);

                              document.title = "{{ResultPrefix}}" + widths.join(",");
                          });
                      </script></body></html>
                      """);

        return file.ToString();
    }

    /// <summary>
    /// Opens the file in the browser and reads the measured widths
    /// </summary>
    /// <param name="file">Content of the file</param>
    /// <returns>Width of every page in pixels</returns>
    private static async Task<IReadOnlyList<int>> MeasureAsync(string file)
    {
        var container = new ContainerBuilder(Image).WithResourceMapping(Encoding.UTF8.GetBytes(file), FilePath.Of(PagesPath))
                                                   .WithPortBinding(DevToolsPort, true)
                                                   .WithWaitStrategy(Wait.ForUnixContainer()
                                                                         .UntilHttpRequestIsSucceeded(request => request.ForPort(DevToolsPort)
                                                                                                                        .ForPath("/json/version")))
                                                   .Build();

        await using (container)
        {
            await container.StartAsync(TestContext.Current.CancellationToken);

            using (var client = new HttpClient())
            {
                client.BaseAddress = new UriBuilder(Uri.UriSchemeHttp, container.Hostname, container.GetMappedPublicPort(DevToolsPort)).Uri;

                using (var response = await client.PutAsync($"/json/new?file://{PagesPath}", null, TestContext.Current.CancellationToken))
                {
                    response.EnsureSuccessStatusCode();
                }

                return await ReadWidthsAsync(client);
            }
        }
    }

    /// <summary>
    /// Waits until the browser has measured the pages
    /// </summary>
    /// <param name="client">Client of the DevTools interface</param>
    /// <returns>Width of every page in pixels</returns>
    private static async Task<IReadOnlyList<int>> ReadWidthsAsync(HttpClient client)
    {
        var start = Stopwatch.GetTimestamp();

        while (true)
        {
            var tabs = await client.GetFromJsonAsync<JsonElement>("/json/list", TestContext.Current.CancellationToken);
            var title = tabs.EnumerateArray()
                            .Select(tab => tab.GetProperty("title").GetString()!)
                            .FirstOrDefault(title => title.StartsWith(ResultPrefix, StringComparison.Ordinal));

            if (title != null)
            {
                return [.. title[ResultPrefix.Length..].Split(',').Select(int.Parse)];
            }

            Assert.True(Stopwatch.GetElapsedTime(start) < _timeLimit, $"The browser did not measure the pages: {tabs}");

            await Task.Delay(TimeSpan.FromMilliseconds(100), TestContext.Current.CancellationToken);
        }
    }

    /// <summary>
    /// Reads all pages and prepares them for the browser
    /// </summary>
    /// <returns>Name and content of the pages</returns>
    private async Task<List<(string Name, string Content)>> ReadPagesAsync()
    {
        var pages = new List<(string Name, string Content)>();

        await using (var factory = new PenguApplicationFactory(_fixture.CreateConnectionString()))
        {
            factory.RunsBot = true;
            factory.Gateway.Server = new DiscordStubServer
                                     {
                                         GeneralName = new string('w', 100),
                                         StaffName = new string('W', 100)
                                     };

            await factory.WaitForServerAsync();

            var notificationId = await AddNotificationAsync(factory.Services);

            using (var administrator = await factory.SignInAsync(DiscordRestClientStub.AdministratorId))
            {
                var styles = await administrator.GetStringAsync("/app.css", TestContext.Current.CancellationToken);
                var paths = factory.Services.GetRequiredService<EndpointDataSource>()
                                            .Endpoints
                                            .OfType<RouteEndpoint>()
                                            .Where(endpoint => endpoint.Metadata.GetMetadata<ComponentTypeMetadata>() != null)
                                            .Select(endpoint => endpoint.RoutePattern.RawText!)
                                            .Distinct()
                                            .ToList();

                Assert.Contains("/", paths);
                Assert.Contains(SettingsForm.Address, paths);

                Assert.Contains(NotificationPath, paths);

                foreach (var path in paths.Select(path => path == NotificationPath ? $"{Notifications.Address}/{notificationId}" : path))
                {
                    pages.Add((path, Prepare(await ReadPageAsync(administrator, path), styles)));
                }

                var rejected = await SettingsForm.SubmitAsync(administrator, string.Empty, string.Empty);

                Assert.Contains("Enter the client secret.", rejected, StringComparison.Ordinal);

                pages.Add(($"{SettingsForm.Address} with messages", Prepare(rejected, styles)));

                using (var anonymous = await factory.CreateBrowserAsync())
                {
                    pages.Add(($"{AccessEndpoints.SignInPath} of a visitor", Prepare(await ReadPageAsync(anonymous, AccessEndpoints.SignInPath), styles)));
                }
            }
        }

        return pages;
    }

    #endregion // Methods
}