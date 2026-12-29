using Microsoft.AspNetCore.Authorization;

namespace Pengu.Infrastructure.Access;

/// <summary>
/// Evaluates <see cref="AdministratorRequirement"/>
/// </summary>
/// <remarks>
/// The cookie only proves who the user is. The permission is evaluated on every request.
/// </remarks>
public sealed class AdministratorAuthorizationHandler : AuthorizationHandler<AdministratorRequirement>
{
    #region Fields

    /// <summary>
    /// Decides whether a user is an administrator
    /// </summary>
    private readonly AdministratorService _administratorService;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="AdministratorAuthorizationHandler"/> class
    /// </summary>
    /// <param name="administratorService">Decides whether a user is an administrator</param>
    public AdministratorAuthorizationHandler(AdministratorService administratorService)
    {
        _administratorService = administratorService;
    }

    #endregion // Constructor

    #region AuthorizationHandler

    /// <inheritdoc/>
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, AdministratorRequirement requirement)
    {
        var cancellationToken = (context.Resource as HttpContext)?.RequestAborted ?? CancellationToken.None;

        if (context.User.GetDiscordUserId() is { } userId
            && await _administratorService.IsAdministratorAsync(userId, cancellationToken))
        {
            context.Succeed(requirement);
        }
    }

    #endregion // AuthorizationHandler
}