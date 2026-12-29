using Microsoft.AspNetCore.Authorization;

namespace Pengu.Infrastructure.Access;

/// <summary>
/// Requires an administrator of the configured server
/// </summary>
public sealed class AdministratorRequirement : IAuthorizationRequirement;