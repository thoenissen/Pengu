using Microsoft.Extensions.Options;

using Pengu.Infrastructure.Bot;

namespace Pengu.Infrastructure.Access;

/// <summary>
/// Provides the OAuth2 client ID to the sign-in
/// </summary>
/// <remarks>
/// The addresses of the sign-in are public. Simultaneous callers share one request and a failure is reused for a short
/// time, so a visitor cannot make rejected requests to Discord add up. This requires a single instance of the class.
/// </remarks>
public sealed class ClientIdService
{
    #region Fields

    /// <summary>
    /// Protects <see cref="_request"/> and <see cref="_failedAt"/>
    /// </summary>
    private readonly Lock _lock = new();

    /// <summary>
    /// Reads the client ID from Discord
    /// </summary>
    private readonly DiscordApplicationProvider _applicationProvider;

    /// <summary>
    /// Times of the requests
    /// </summary>
    private readonly AccessOptions _options;

    /// <summary>
    /// Measures the time since a failure
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger
    /// </summary>
    private readonly ILogger<ClientIdService> _logger;

    /// <summary>
    /// Latest request, whose result is reused
    /// </summary>
    private Task<string?>? _request;

    /// <summary>
    /// Timestamp of the failure of the latest request, or <see langword="null"/> when it did not fail
    /// </summary>
    private long? _failedAt;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="ClientIdService"/> class
    /// </summary>
    /// <param name="applicationProvider">Reads the client ID from Discord</param>
    /// <param name="options">Times of the requests</param>
    /// <param name="timeProvider">Measures the time since a failure</param>
    /// <param name="logger">Logger</param>
    public ClientIdService(DiscordApplicationProvider applicationProvider,
                           IOptions<AccessOptions> options,
                           TimeProvider timeProvider,
                           ILogger<ClientIdService> logger)
    {
        _applicationProvider = applicationProvider;
        _options = options.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// Determines the client ID
    /// </summary>
    /// <param name="cancellationToken">Ends the waiting, but not the request, which other callers can share</param>
    /// <returns>Client ID, or <see langword="null"/> when it cannot be read from Discord</returns>
    public async Task<string?> GetClientIdAsync(CancellationToken cancellationToken)
    {
        Task<string?> request;

        lock (_lock)
        {
            if (_request == null || (_failedAt is { } failedAt && _timeProvider.GetElapsedTime(failedAt) >= _options.FailureDuration))
            {
                _failedAt = null;
                _request = ReadClientIdAsync();
            }

            request = _request;
        }

        return await request.WaitAsync(cancellationToken);
    }

    /// <summary>
    /// Reads the client ID from Discord
    /// </summary>
    /// <returns>Client ID, or <see langword="null"/> after a failure</returns>
    private async Task<string?> ReadClientIdAsync()
    {
        try
        {
            using (var timeout = new CancellationTokenSource(_options.RequestTimeout))
            {
                return await _applicationProvider.GetClientIdAsync(timeout.Token);
            }
        }
        catch (Exception exception)
        {
            _logger.LogWarning("Nobody can sign in, because the client ID could not be read from Discord: {Reason}", exception.Message);

            lock (_lock)
            {
                _failedAt = _timeProvider.GetTimestamp();
            }

            return null;
        }
    }

    #endregion // Methods
}