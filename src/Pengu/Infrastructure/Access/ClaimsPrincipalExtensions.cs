using System.Globalization;
using System.Security.Claims;

namespace Pengu.Infrastructure.Access;

/// <summary>
/// Extension methods of <see cref="ClaimsPrincipal"/>
/// </summary>
public static class ClaimsPrincipalExtensions
{
    #region Methods

    /// <summary>
    /// Reads the Discord ID of a signed-in user
    /// </summary>
    /// <param name="user">User</param>
    /// <returns>ID of the user, or <see langword="null"/> when nobody is signed in</returns>
    public static ulong? GetDiscordUserId(this ClaimsPrincipal user)
    {
        return ulong.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), NumberStyles.None, CultureInfo.InvariantCulture, out var userId)
                   ? userId
                   : null;
    }

    #endregion // Methods
}