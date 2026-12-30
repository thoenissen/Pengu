using System.Net;

using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;

using Pengu.Features.Twitch;

namespace Pengu.Tests.Features.Twitch;

/// <summary>
/// Uses the pages for the notifications like a browser
/// </summary>
public static class NotificationForm
{
    #region Constants

    /// <summary>
    /// Address of the page that adds a notification
    /// </summary>
    public const string AddAddress = "/twitch/add";

    #endregion // Constants

    #region Methods

    /// <summary>
    /// Opens a page
    /// </summary>
    /// <param name="client">Client of a signed-in administrator</param>
    /// <param name="address">Address</param>
    /// <returns>Page</returns>
    public static async Task<IHtmlDocument> OpenAsync(HttpClient client, string address)
    {
        return new HtmlParser().ParseDocument(await client.GetStringAsync(address, TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// Opens the page that adds or edits a notification, changes the given fields and sends the form
    /// </summary>
    /// <param name="client">Client of a signed-in administrator</param>
    /// <param name="address">Address of the page</param>
    /// <param name="channel">Twitch channel</param>
    /// <param name="discordChannel">Value of the Discord channel, also one that is not offered</param>
    /// <param name="mention">Value of the mention, also one that is not offered</param>
    /// <param name="text">Text</param>
    /// <returns>Page that the browser shows afterwards</returns>
    public static async Task<IHtmlDocument> SubmitAsync(HttpClient client, string address, string? channel = null, string? discordChannel = null, string? mention = null, string? text = null)
    {
        return await SubmitAsync(client, address, await OpenAsync(client, address), channel, discordChannel, mention, text);
    }

    /// <summary>
    /// Changes the given fields of an open page and sends its form
    /// </summary>
    /// <param name="client">Client of a signed-in administrator</param>
    /// <param name="address">Address of the page</param>
    /// <param name="page">Page</param>
    /// <param name="channel">Twitch channel</param>
    /// <param name="discordChannel">Value of the Discord channel, also one that is not offered</param>
    /// <param name="mention">Value of the mention, also one that is not offered</param>
    /// <param name="text">Text</param>
    /// <returns>Page that the browser shows afterwards</returns>
    public static Task<IHtmlDocument> SubmitAsync(HttpClient client, string address, IHtmlDocument page, string? channel = null, string? discordChannel = null, string? mention = null, string? text = null)
    {
        var values = GetHiddenValues(page);

        // The names are read from the page, so that a field that is not part of the form fails the test.
        if (channel != null || address == AddAddress)
        {
            var input = page.QuerySelector("main form #channel")!;

            values.Add(input.GetAttribute("name")!, channel ?? input.GetAttribute("value") ?? string.Empty);
        }

        values.Add(page.QuerySelector("main form #discord-channel")!.GetAttribute("name")!, discordChannel ?? GetSelectedValue(page, "discord-channel"));
        values.Add(page.QuerySelector("main form #mention")!.GetAttribute("name")!, mention ?? GetSelectedValue(page, "mention"));
        values.Add(page.QuerySelector("main form #text")!.GetAttribute("name")!, (text ?? GetText(page)).ReplaceLineEndings("\r\n"));

        return SendAsync(client, address, values);
    }

    /// <summary>
    /// Presses a button of the list
    /// </summary>
    /// <param name="client">Client of a signed-in administrator</param>
    /// <param name="page">Page with the list</param>
    /// <param name="name">Name of the button</param>
    /// <param name="id">ID of the notification</param>
    /// <returns>Page that the browser shows afterwards</returns>
    public static Task<IHtmlDocument> PressAsync(HttpClient client, IHtmlDocument page, string name, int id)
    {
        var button = Assert.Single(page.QuerySelectorAll($"main form button[type=submit][name={name}]"), button => button.GetAttribute("value") == $"{id}");
        var values = GetHiddenValues(page);

        values.Add(name, button.GetAttribute("value")!);

        return SendAsync(client, Notifications.Address, values);
    }

    /// <summary>
    /// Determines the value that a browser selects: the marked option or, without one, the first
    /// </summary>
    /// <param name="page">Page</param>
    /// <param name="id">ID of the field</param>
    /// <returns>Value</returns>
    public static string GetSelectedValue(IHtmlDocument page, string id)
    {
        return (page.QuerySelector($"#{id} option[selected]") ?? page.QuerySelector($"#{id} option"))!.GetAttribute("value")!;
    }

    /// <summary>
    /// Reads the entered text
    /// </summary>
    /// <param name="page">Page</param>
    /// <returns>Text with the line breaks that a browser uses inside the page</returns>
    public static string GetText(IHtmlDocument page)
    {
        return page.QuerySelector("#text")!.TextContent.ReplaceLineEndings("\n");
    }

    /// <summary>
    /// Reads the messages at the fields
    /// </summary>
    /// <param name="page">Page</param>
    /// <returns>Messages</returns>
    public static IReadOnlyList<string> GetMessages(IHtmlDocument page)
    {
        // A field without a message has an empty element.
        return [
                   .. page.QuerySelectorAll("main form .validation-message")
                          .Select(message => message.TextContent)
                          .Where(message => message.Length > 0)
               ];
    }

    /// <summary>
    /// Reads the warnings in the list
    /// </summary>
    /// <param name="page">Page</param>
    /// <returns>Warnings</returns>
    public static IReadOnlyList<string> GetWarnings(IHtmlDocument page)
    {
        return [.. page.QuerySelectorAll(".notifications .warning").Select(warning => warning.TextContent)];
    }

    /// <summary>
    /// Checks whether a page is the list, to which every successful action leads
    /// </summary>
    /// <param name="page">Page</param>
    /// <returns><see langword="true"/> for the list</returns>
    public static bool IsList(IHtmlDocument page)
    {
        return page.QuerySelector("main h1")?.TextContent == "Twitch";
    }

    /// <summary>
    /// Reads the hidden fields of the form
    /// </summary>
    /// <param name="page">Page</param>
    /// <returns>Values by the names of the fields</returns>
    private static Dictionary<string, string> GetHiddenValues(IHtmlDocument page)
    {
        return page.QuerySelectorAll("main form input[type=hidden]")
                   .ToDictionary(input => input.GetAttribute("name")!, input => input.GetAttribute("value") ?? string.Empty);
    }

    /// <summary>
    /// Sends a form and follows the redirect to the list
    /// </summary>
    /// <param name="client">Client of a signed-in administrator</param>
    /// <param name="address">Address</param>
    /// <param name="values">Values by the names of the fields</param>
    /// <returns>Page that the browser shows afterwards</returns>
    private static async Task<IHtmlDocument> SendAsync(HttpClient client, string address, Dictionary<string, string> values)
    {
        using (var form = new FormUrlEncodedContent(values))
        {
            using (var response = await client.PostAsync(address, form, TestContext.Current.CancellationToken))
            {
                if (response.StatusCode == HttpStatusCode.Redirect)
                {
                    Assert.Equal(Notifications.Address, new Uri(client.BaseAddress!, response.Headers.Location!).AbsolutePath);

                    return await OpenAsync(client, Notifications.Address);
                }

                var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

                Assert.True(response.IsSuccessStatusCode, content);

                return new HtmlParser().ParseDocument(content);
            }
        }
    }

    #endregion // Methods
}