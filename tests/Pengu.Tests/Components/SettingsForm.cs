using AngleSharp.Html.Parser;

namespace Pengu.Tests.Components;

/// <summary>
/// Fills in the form of the settings page like a browser
/// </summary>
public static class SettingsForm
{
    #region Constants

    /// <summary>
    /// Address of the page
    /// </summary>
    public const string Address = "/settings";

    #endregion // Constants

    #region Methods

    /// <summary>
    /// Opens the page and sends its form
    /// </summary>
    /// <param name="client">Client of a signed-in administrator</param>
    /// <param name="clientId">Client ID</param>
    /// <param name="clientSecret">Client secret</param>
    /// <returns>Content of the answer</returns>
    public static async Task<string> SubmitAsync(HttpClient client, string clientId, string clientSecret)
    {
        var page = new HtmlParser().ParseDocument(await client.GetStringAsync(Address, TestContext.Current.CancellationToken));
        var values = page.QuerySelectorAll("main form input[type=hidden]")
                         .ToDictionary(input => input.GetAttribute("name")!, input => input.GetAttribute("value") ?? string.Empty);

        // The names are read from the page, so that a field that is not part of the form fails the test.
        values.Add(page.QuerySelector("main form #client-id")!.GetAttribute("name")!, clientId);
        values.Add(page.QuerySelector("main form #client-secret")!.GetAttribute("name")!, clientSecret);

        using (var form = new FormUrlEncodedContent(values))
        {
            using (var response = await client.PostAsync(Address, form, TestContext.Current.CancellationToken))
            {
                var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

                Assert.True(response.IsSuccessStatusCode, content);

                return content;
            }
        }
    }

    #endregion // Methods
}