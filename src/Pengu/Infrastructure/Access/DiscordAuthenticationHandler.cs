using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.Extensions.Options;

using Pengu.Infrastructure.Bot;

namespace Pengu.Infrastructure.Access;

/// <summary>
/// Signs users in with Discord (OAuth2)
/// </summary>
public sealed class DiscordAuthenticationHandler : OAuthHandler<OAuthOptions>
{
    #region Constants

    /// <summary>
    /// Name of the authentication scheme
    /// </summary>
    public const string SchemeName = "Discord";

    #endregion // Constants

    #region Fields

    /// <summary>
    /// Provides the client ID
    /// </summary>
    private readonly DiscordApplicationProvider _applicationProvider;

    /// <summary>
    /// Limits the duration of reading the client ID
    /// </summary>
    private readonly AccessOptions _accessOptions;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordAuthenticationHandler"/> class
    /// </summary>
    /// <param name="options">Options of the scheme</param>
    /// <param name="logger">Creates the logger</param>
    /// <param name="encoder">Encodes addresses</param>
    /// <param name="applicationProvider">Provides the client ID</param>
    /// <param name="accessOptions">Limits the duration of reading the client ID</param>
    public DiscordAuthenticationHandler(IOptionsMonitor<OAuthOptions> options,
                                        ILoggerFactory logger,
                                        UrlEncoder encoder,
                                        DiscordApplicationProvider applicationProvider,
                                        IOptions<AccessOptions> accessOptions)
        : base(options, logger, encoder)
    {
        _applicationProvider = applicationProvider;
        _accessOptions = accessOptions.Value;
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// Sets the client ID, which is read from Discord instead of being configured
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task SetClientIdAsync()
    {
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(Context.RequestAborted))
        {
            timeout.CancelAfter(_accessOptions.RequestTimeout);

            Options.ClientId = await _applicationProvider.GetClientIdAsync(timeout.Token);
        }
    }

    #endregion // Methods

    #region AuthenticationHandler

    /// <inheritdoc/>
    protected override async Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        try
        {
            await SetClientIdAsync();
        }
        catch (Exception exception)
        {
            Logger.LogWarning("The sign-in could not be started, because the client ID could not be read from Discord: {Reason}", exception.Message);

            Response.Redirect(AccessEndpoints.FailedSignInPath);

            return;
        }

        await base.HandleChallengeAsync(properties);
    }

    #endregion // AuthenticationHandler

    #region RemoteAuthenticationHandler

    /// <inheritdoc/>
    protected override async Task<HandleRequestResult> HandleRemoteAuthenticateAsync()
    {
        // The answer of Discord can arrive after a restart, so the client ID may not have been read yet.
        await SetClientIdAsync();

        return await base.HandleRemoteAuthenticateAsync();
    }

    #endregion // RemoteAuthenticationHandler

    #region OAuthHandler

    /// <inheritdoc/>
    protected override async Task<AuthenticationTicket> CreateTicketAsync(ClaimsIdentity identity, AuthenticationProperties properties, OAuthTokenResponse tokens)
    {
        using (var request = new HttpRequestMessage(HttpMethod.Get, Options.UserInformationEndpoint))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);

            using (var response = await Backchannel.SendAsync(request, Context.RequestAborted))
            {
                response.EnsureSuccessStatusCode();

                using (var user = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Context.RequestAborted)))
                {
                    var context = new OAuthCreatingTicketContext(new ClaimsPrincipal(identity),
                                                                 properties,
                                                                 Context,
                                                                 Scheme,
                                                                 Options,
                                                                 Backchannel,
                                                                 tokens,
                                                                 user.RootElement);

                    context.RunClaimActions();

                    return new AuthenticationTicket(context.Principal!, context.Properties, Scheme.Name);
                }
            }
        }
    }

    #endregion // OAuthHandler
}