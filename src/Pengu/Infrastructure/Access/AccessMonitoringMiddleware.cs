using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace Pengu.Infrastructure.Access;

/// <summary>
/// Ends a running request when its user loses the permission
/// </summary>
/// <remarks>
/// An open interactive page uses one long WebSocket request, which is only authorized when it is opened. Ending it on the
/// server does not depend on the browser, and a new connection is authorized again.
/// </remarks>
public sealed class AccessMonitoringMiddleware
{
    #region Fields

    /// <summary>
    /// Next middleware
    /// </summary>
    private readonly RequestDelegate _next;

    /// <summary>
    /// Decides whether a user is an administrator
    /// </summary>
    private readonly AdministratorService _administratorService;

    /// <summary>
    /// Times of the check
    /// </summary>
    private readonly AccessOptions _options;

    /// <summary>
    /// Logger
    /// </summary>
    private readonly ILogger<AccessMonitoringMiddleware> _logger;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="AccessMonitoringMiddleware"/> class
    /// </summary>
    /// <param name="next">Next middleware</param>
    /// <param name="administratorService">Decides whether a user is an administrator</param>
    /// <param name="options">Times of the check</param>
    /// <param name="logger">Logger</param>
    public AccessMonitoringMiddleware(RequestDelegate next,
                                      AdministratorService administratorService,
                                      IOptions<AccessOptions> options,
                                      ILogger<AccessMonitoringMiddleware> logger)
    {
        _next = next;
        _administratorService = administratorService;
        _options = options.Value;
        _logger = logger;
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// Handles a request
    /// </summary>
    /// <param name="context">Context of the request</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    public async Task InvokeAsync(HttpContext context)
    {
        if (context.User.GetDiscordUserId() is not { } userId
            || context.GetEndpoint()?.Metadata.GetMetadata<IAllowAnonymous>() != null)
        {
            await _next(context);

            return;
        }

        using (var completed = new CancellationTokenSource())
        {
            var monitoring = MonitorAsync(context, userId, completed.Token);

            try
            {
                await _next(context);
            }
            finally
            {
                // The context must not be used anymore once the request has ended.
                await completed.CancelAsync();
                await monitoring;
            }
        }
    }

    /// <summary>
    /// Checks the permission regularly and ends the request when it is lost
    /// </summary>
    /// <param name="context">Context of the request</param>
    /// <param name="userId">ID of the user</param>
    /// <param name="cancellationToken">Is cancelled when the request has ended</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task MonitorAsync(HttpContext context, ulong userId, CancellationToken cancellationToken)
    {
        try
        {
            do
            {
                await Task.Delay(_options.CheckInterval, cancellationToken);
            }
            while (await _administratorService.IsAdministratorAsync(userId, cancellationToken));

            _logger.LogInformation("A connection of the user {UserId} is ended, because the user is no administrator anymore.", userId);

            context.Abort();
        }
        catch (OperationCanceledException)
        {
            // The request has ended.
        }
    }

    #endregion // Methods
}