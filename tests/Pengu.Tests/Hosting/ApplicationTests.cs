using System.Net;
using System.Net.Http.Headers;

using Microsoft.AspNetCore.Mvc.Testing;

namespace Pengu.Tests.Hosting;

/// <summary>
/// Tests the web application without a configured Discord token
/// </summary>
public class ApplicationTests : IClassFixture<WebApplicationFactory<Program>>
{
    #region Fields

    /// <summary>
    /// Factory of the application under test
    /// </summary>
    private readonly WebApplicationFactory<Program> _factory;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="ApplicationTests"/> class
    /// </summary>
    /// <param name="factory">Factory of the application under test</param>
    public ApplicationTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory;
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// The health endpoint reports a healthy application
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task HealthEndpointIsHealthy()
    {
        using (var client = _factory.CreateClient())
        {
            Assert.Equal("Healthy", await client.GetStringAsync("/health", TestContext.Current.CancellationToken));
        }
    }

    /// <summary>
    /// The start page is served in the language of the browser
    /// </summary>
    /// <param name="language">Language requested by the browser</param>
    /// <param name="expected">Expected text</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData("en", "Not configured")]
    [InlineData("de", "Nicht konfiguriert")]
    public async Task StartPageIsLocalized(string language, string expected)
    {
        using (var client = _factory.CreateClient())
        {
            client.DefaultRequestHeaders.AcceptLanguage.Add(new StringWithQualityHeaderValue(language));

            var content = await client.GetStringAsync("/", TestContext.Current.CancellationToken);

            Assert.Contains($"<html lang=\"{language}\">", content, StringComparison.Ordinal);
            Assert.Contains(expected, content, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// An unknown path answers with the not found page
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task UnknownPathShowsNotFoundPage()
    {
        using (var client = _factory.CreateClient())
        {
            using (var response = await client.GetAsync("/unknown", TestContext.Current.CancellationToken))
            {
                var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

                Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
                Assert.Contains("The page does not exist.", content, StringComparison.Ordinal);
            }
        }
    }

    #endregion // Methods
}