using System.Security.Claims;

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;

using Pengu.Infrastructure.Access;

namespace Pengu.Components.Layout;

/// <summary>
/// Part of the navigation bar to sign in and out
/// </summary>
/// <remarks>
/// It does not depend on the permission, because a user without it has to be able to sign out.
/// </remarks>
public partial class AccountNavigation
{
    #region Fields

    /// <summary>
    /// User of the request
    /// </summary>
    private ClaimsPrincipal? _user;

    #endregion // Fields

    #region Properties

    /// <summary>
    /// State of the sign-in
    /// </summary>
    [CascadingParameter]
    public required Task<AuthenticationState> AuthenticationState { get; set; }

    /// <summary>
    /// Address to return to after the sign-in
    /// </summary>
    [SupplyParameterFromQuery]
    public string? ReturnUrl { get; set; }

    /// <summary>
    /// Address that starts the sign-in
    /// </summary>
    private string SignInAddress => string.IsNullOrEmpty(ReturnUrl)
                                        ? AccessEndpoints.DiscordSignInPath
                                        : $"{AccessEndpoints.DiscordSignInPath}?{AccessEndpoints.ReturnUrlParameter}={Uri.EscapeDataString(ReturnUrl)}";

    #endregion // Properties

    #region ComponentBase

    /// <inheritdoc/>
    protected override async Task OnParametersSetAsync()
    {
        _user = (await AuthenticationState).User;
    }

    #endregion // ComponentBase
}