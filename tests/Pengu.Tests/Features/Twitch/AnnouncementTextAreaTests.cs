using System.Linq.Expressions;

using AngleSharp.Html.Parser;

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Pengu.Features.Twitch;

namespace Pengu.Tests.Features.Twitch;

/// <summary>
/// Tests for the <see cref="AnnouncementTextArea"/>
/// </summary>
public class AnnouncementTextAreaTests
{
    #region Methods

    /// <summary>
    /// A browser reads exactly the value from the statically rendered text area
    /// </summary>
    /// <param name="text">Value</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Hello")]
    [InlineData("\nHello")]
    [InlineData("\n\nHello\n\n")]
    [InlineData("\r\nHello")]
    [InlineData("</textarea>\n<b>")]
    public async Task RenderedValueIsKept(string? text)
    {
        Expression<Func<string?>> expression = () => text;

        await using (var services = new ServiceCollection().BuildServiceProvider())
        {
            await using (var renderer = new HtmlRenderer(services, NullLoggerFactory.Instance))
            {
                var html = await renderer.Dispatcher.InvokeAsync(async () =>
                                                                 {
                                                                     var component = await renderer.RenderComponentAsync<AnnouncementTextArea>(ParameterView.FromDictionary(new Dictionary<string, object?>
                                                                                                                                                                            {
                                                                                                                                                                                [nameof(AnnouncementTextArea.Value)] = text,
                                                                                                                                                                                [nameof(AnnouncementTextArea.ValueExpression)] = expression
                                                                                                                                                                            }));

                                                                     return component.ToHtmlString();
                                                                 });

                Assert.Equal((text ?? string.Empty).ReplaceLineEndings("\n"),
                             new HtmlParser().ParseDocument(html).QuerySelector("textarea")!.TextContent.ReplaceLineEndings("\n"));
            }
        }
    }

    #endregion // Methods
}