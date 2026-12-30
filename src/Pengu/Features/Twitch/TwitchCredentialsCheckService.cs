using Pengu.Features.Twitch.Api;

namespace Pengu.Features.Twitch;

/// <summary>
/// Checks whether Twitch accepts the stored credentials
/// </summary>
public sealed class TwitchCredentialsCheckService
{
    #region Fields

    /// <summary>
    /// Provides the stored credentials
    /// </summary>
    private readonly TwitchSettingsService _settingsService;

    /// <summary>
    /// Requests a token
    /// </summary>
    private readonly TwitchTokenProvider _tokenProvider;

    /// <summary>
    /// Logger
    /// </summary>
    private readonly ILogger<TwitchCredentialsCheckService> _logger;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchCredentialsCheckService"/> class
    /// </summary>
    /// <param name="settingsService">Provides the stored credentials</param>
    /// <param name="tokenProvider">Requests a token</param>
    /// <param name="logger">Logger</param>
    public TwitchCredentialsCheckService(TwitchSettingsService settingsService, TwitchTokenProvider tokenProvider, ILogger<TwitchCredentialsCheckService> logger)
    {
        _settingsService = settingsService;
        _tokenProvider = tokenProvider;
        _logger = logger;
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// Requests a new token with the stored credentials
    /// </summary>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Result</returns>
    public async Task<TwitchCredentialsCheckResult> CheckAsync(CancellationToken cancellationToken)
    {
        try
        {
            var credentials = await _settingsService.GetCredentialsAsync(cancellationToken)
                                  ?? throw new InvalidOperationException("The credentials are not complete.");

            await _tokenProvider.RequestTokenAsync(credentials, cancellationToken);

            return TwitchCredentialsCheckResult.Accepted;
        }
        catch (TwitchCredentialsRejectedException)
        {
            return TwitchCredentialsCheckResult.Rejected;
        }
        catch (Exception exception) when (cancellationToken.IsCancellationRequested == false)
        {
            _logger.LogWarning(exception, "The Twitch credentials could not be checked.");

            return TwitchCredentialsCheckResult.NotAvailable;
        }
    }

    #endregion // Methods
}