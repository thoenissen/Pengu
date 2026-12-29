using System.Security.Claims;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

using Pengu.Infrastructure.Bot;

namespace Pengu.Infrastructure.Access;

/// <summary>
/// Extension methods of <see cref="IServiceCollection"/> to restrict the web interface to administrators
/// </summary>
public static class AccessServiceCollectionExtensions
{
    #region Fields

    /// <summary>
    /// Time without use after which a sign-in ends
    /// </summary>
    private static readonly TimeSpan _signInDuration = TimeSpan.FromDays(14);

    /// <summary>
    /// Age after which a sign-in is extended again
    /// </summary>
    private static readonly TimeSpan _renewalInterval = TimeSpan.FromHours(1);

    #endregion // Fields

    #region Methods

    /// <summary>
    /// Registers the sign-in with Discord and requires an administrator for everything that does not allow anonymous access
    /// </summary>
    /// <param name="services">Service collection</param>
    /// <returns>The service collection</returns>
    public static IServiceCollection AddPenguAccess(this IServiceCollection services)
    {
        services.AddOptions<AccessOptions>();
        services.AddMemoryCache();
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<AdministratorService>();
        services.AddSingleton<ClientIdService>();
        services.AddSingleton<IAuthorizationHandler, AdministratorAuthorizationHandler>();

        var policy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser()
                                                     .AddRequirements(new AdministratorRequirement())
                                                     .Build();

        services.AddAuthorizationBuilder()
                .SetDefaultPolicy(policy)
                .SetFallbackPolicy(policy);

        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
                .AddCookie(ConfigureCookie)
                .AddOAuth<OAuthOptions, DiscordAuthenticationHandler>(DiscordAuthenticationHandler.SchemeName, ConfigureDiscord);
        services.AddOptions<OAuthOptions>(DiscordAuthenticationHandler.SchemeName)
                .Configure<IOptions<DiscordOptions>>((options, discordOptions) => options.ClientSecret = discordOptions.Value.ClientSecret!);

        services.AddCascadingAuthenticationState();

        return services;
    }

    /// <summary>
    /// Configures the cookie that holds the sign-in
    /// </summary>
    /// <param name="options">Options of the cookie</param>
    private static void ConfigureCookie(CookieAuthenticationOptions options)
    {
        options.LoginPath = AccessEndpoints.SignInPath;
        options.AccessDeniedPath = AccessEndpoints.AccessDeniedPath;
        options.ReturnUrlParameter = AccessEndpoints.ReturnUrlParameter;
        options.ExpireTimeSpan = _signInDuration;
        options.SlidingExpiration = true;

        // By default the cookie is only renewed after half of its lifetime, so a sign-in could end seven days after its last use.
        options.Events.OnCheckSlidingExpiration = context =>
                                                  {
                                                      context.ShouldRenew = context.ElapsedTime > _renewalInterval;

                                                      return Task.CompletedTask;
                                                  };
    }

    /// <summary>
    /// Configures the sign-in with Discord
    /// </summary>
    /// <param name="options">Options of the sign-in</param>
    private static void ConfigureDiscord(OAuthOptions options)
    {
        // The options are only valid with a client ID. The handler replaces it by the one read from Discord.
        options.ClientId = "unknown";
        options.AuthorizationEndpoint = "https://discord.com/oauth2/authorize";
        options.TokenEndpoint = "https://discord.com/api/oauth2/token";
        options.UserInformationEndpoint = "https://discord.com/api/users/@me";
        options.CallbackPath = AccessEndpoints.CallbackPath;
        options.AccessDeniedPath = AccessEndpoints.SignInPath;
        options.ReturnUrlParameter = AccessEndpoints.ReturnUrlParameter;
        options.UsePkce = true;
        options.SaveTokens = false;
        options.Scope.Add("identify");

        // Without a prompt Discord signs the same account in again, so a user could not change it after signing out.
        options.AdditionalAuthorizationParameters.Add("prompt", "consent");
        options.ClaimActions.MapJsonKey(ClaimTypes.NameIdentifier, "id");
        options.ClaimActions.MapJsonKey(ClaimTypes.Name, "username");

        // Local development uses HTTP, for which browsers reject a cookie with the default settings.
        options.CorrelationCookie.SameSite = SameSiteMode.Lax;
        options.CorrelationCookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        options.Events.OnRemoteFailure = OnRemoteFailureAsync;
    }

    /// <summary>
    /// Leads a failed sign-in back to the start screen
    /// </summary>
    /// <param name="context">Context of the failure</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private static Task OnRemoteFailureAsync(RemoteFailureContext context)
    {
        context.HttpContext.RequestServices.GetRequiredService<ILogger<DiscordAuthenticationHandler>>()
                                           .LogWarning("A sign-in with Discord failed: {Reason}", context.Failure?.Message);

        context.Response.Redirect(AccessEndpoints.FailedSignInPath);
        context.HandleResponse();

        return Task.CompletedTask;
    }

    #endregion // Methods
}