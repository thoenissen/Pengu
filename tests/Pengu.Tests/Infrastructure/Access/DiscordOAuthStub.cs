using System.Net;
using System.Text;

using Microsoft.AspNetCore.WebUtilities;

using Pengu.Tests.Hosting;
using Pengu.Tests.Infrastructure.Bot;

namespace Pengu.Tests.Infrastructure.Access;

/// <summary>
/// Replaces the OAuth2 endpoints of Discord. The code of an authorization is the ID of the user who gave it.
/// </summary>
public sealed class DiscordOAuthStub : HttpMessageHandler
{
    #region Properties

    /// <summary>
    /// Value indicating whether codes are rejected
    /// </summary>
    public bool RejectsCodes { get; set; }

    /// <summary>
    /// Redirect address of the last exchange
    /// </summary>
    /// <remarks>
    /// Discord only accepts the address of the authorization.
    /// </remarks>
    public string? RedirectAddress { get; private set; }

    #endregion // Properties

    #region Methods

    /// <summary>
    /// Creates an answer
    /// </summary>
    /// <param name="status">Status</param>
    /// <param name="content">JSON</param>
    /// <returns>Answer</returns>
    private static HttpResponseMessage CreateAnswer(HttpStatusCode status, string content)
    {
        return new HttpResponseMessage(status)
               {
                   Content = new StringContent(content, Encoding.UTF8, "application/json")
               };
    }

    /// <summary>
    /// Exchanges a code for an access token
    /// </summary>
    /// <param name="request">Request</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Answer</returns>
    private async Task<HttpResponseMessage> CreateTokenAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var form = QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(cancellationToken));

        RedirectAddress = form["redirect_uri"];

        return RejectsCodes
               || form["client_id"] != $"{DiscordRestClientStub.ApplicationId}"
               || form["client_secret"] != PenguApplicationFactory.ClientSecret
                   ? CreateAnswer(HttpStatusCode.BadRequest, """{"error":"invalid_grant"}""")
                   : CreateAnswer(HttpStatusCode.OK, $$"""{"access_token":"{{form["code"]}}","token_type":"Bearer","expires_in":604800,"scope":"identify"}""");
    }

    #endregion // Methods

    #region HttpMessageHandler

    /// <inheritdoc/>
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        return request.RequestUri?.AbsoluteUri switch
               {
                   "https://discord.com/api/oauth2/token" => await CreateTokenAsync(request, cancellationToken),
                   "https://discord.com/api/users/@me" => CreateAnswer(HttpStatusCode.OK,
                                                                       DiscordRestClientStub.CreateUser(ulong.Parse(request.Headers.Authorization!.Parameter!))),
                   _ => CreateAnswer(HttpStatusCode.NotFound, "{}")
               };
    }

    #endregion // HttpMessageHandler
}