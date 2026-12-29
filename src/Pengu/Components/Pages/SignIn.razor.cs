using Microsoft.AspNetCore.Components;

namespace Pengu.Components.Pages;

/// <summary>
/// Start screen for visitors who are not signed in; the navigation bar holds the button to sign in
/// </summary>
public partial class SignIn
{
    #region Properties

    /// <summary>
    /// Query parameter that is <c>true</c> after a failed sign-in
    /// </summary>
    /// <remarks>
    /// The type is not <see cref="bool"/>, because a request with any other text would then answer with an error.
    /// </remarks>
    [SupplyParameterFromQuery]
    public string? Failed { get; set; }

    /// <summary>
    /// Value indicating whether a sign-in failed before
    /// </summary>
    private bool HasFailed => Failed == "true";

    #endregion // Properties
}