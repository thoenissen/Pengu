using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Pengu.Infrastructure.Access;

/// <summary>
/// Endpoints of the sign-in and sign-out
/// </summary>
public static class AccessEndpoints
{
    #region Constants

    /// <summary>
    /// Path of the start screen, on which an anonymous visitor can sign in
    /// </summary>
    public const string SignInPath = "/sign-in";

    /// <summary>
    /// Path of the start screen after a failed sign-in
    /// </summary>
    public const string FailedSignInPath = "/sign-in?failed=true";

    /// <summary>
    /// Path that redirects to Discord
    /// </summary>
    public const string DiscordSignInPath = "/sign-in/discord";

    /// <summary>
    /// Path to which Discord redirects after the sign-in
    /// </summary>
    public const string CallbackPath = "/sign-in/callback";

    /// <summary>
    /// Path that signs the user out
    /// </summary>
    public const string SignOutPath = "/sign-out";

    /// <summary>
    /// Path of the page for users without the permission
    /// </summary>
    public const string AccessDeniedPath = "/access-denied";

    /// <summary>
    /// Name of the query parameter with the address to return to after the sign-in
    /// </summary>
    public const string ReturnUrlParameter = "returnUrl";

    #endregion // Constants

    #region Methods

    /// <summary>
    /// Maps the anonymous endpoints of the sign-in and sign-out
    /// </summary>
    /// <param name="endpoints">Endpoint route builder</param>
    /// <returns>The endpoint route builder</returns>
    public static IEndpointRouteBuilder MapPenguAccess(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(DiscordSignInPath, StartSignIn)
                 .AllowAnonymous();
        endpoints.MapPost(SignOutPath, SignOutAsync)
                 .AllowAnonymous();

        return endpoints;
    }

    /// <summary>
    /// Redirects to Discord
    /// </summary>
    /// <param name="returnUrl">Address to return to; only used when it belongs to the application</param>
    /// <returns>Result of the request</returns>
    private static ChallengeHttpResult StartSignIn(string? returnUrl)
    {
        return TypedResults.Challenge(new AuthenticationProperties
                                      {
                                          IsPersistent = true,
                                          RedirectUri = RedirectHttpResult.IsLocalUrl(returnUrl)
                                                            ? returnUrl
                                                            : "/"
                                      },
                                      [DiscordAuthenticationHandler.SchemeName]);
    }

    /// <summary>
    /// Signs the user out
    /// </summary>
    /// <param name="context">Context of the request</param>
    /// <param name="antiforgery">Checks whether the request was sent by a page of the application</param>
    /// <returns>Result of the request</returns>
    private static async Task<RedirectHttpResult> SignOutAsync(HttpContext context, IAntiforgery antiforgery)
    {
        if (context.User.Identity?.IsAuthenticated == true)
        {
            // The framework only checks endpoints that bind a form.
            if (await antiforgery.IsRequestValidAsync(context) == false)
            {
                return TypedResults.LocalRedirect("/");
            }

            await context.SignOutAsync();
        }

        return TypedResults.LocalRedirect(SignInPath);
    }

    #endregion // Methods
}