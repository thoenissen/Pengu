namespace Pengu.Tests.Infrastructure.Bot;

/// <summary>
/// Request that the application sent to the REST API of Discord
/// </summary>
/// <param name="Method">HTTP method</param>
/// <param name="Endpoint">Address below the base address of the API</param>
/// <param name="Content">Content of the request</param>
public sealed record DiscordRequest(string Method, string Endpoint, string? Content);