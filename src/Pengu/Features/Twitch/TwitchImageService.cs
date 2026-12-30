using System.Net;

using Microsoft.Extensions.Options;

using Pengu.Features.Twitch.Api;

namespace Pengu.Features.Twitch;

/// <summary>
/// Finds the images for a message. A failure only means that there is no image.
/// </summary>
public sealed class TwitchImageService
{
    #region Constants

    /// <summary>
    /// Name of the HTTP client, which must not follow redirects
    /// </summary>
    public const string HttpClientName = "TwitchImages";

    #endregion // Constants

    #region Fields

    /// <summary>
    /// Provides the credentials
    /// </summary>
    private readonly TwitchSettingsService _settingsService;

    /// <summary>
    /// Twitch API
    /// </summary>
    private readonly TwitchApiClient _apiClient;

    /// <summary>
    /// Creates the HTTP clients
    /// </summary>
    private readonly IHttpClientFactory _httpClientFactory;

    /// <summary>
    /// Addresses and times
    /// </summary>
    private readonly TwitchOptions _options;

    /// <summary>
    /// Clock
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger
    /// </summary>
    private readonly ILogger<TwitchImageService> _logger;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchImageService"/> class
    /// </summary>
    /// <param name="settingsService">Provides the credentials</param>
    /// <param name="apiClient">Twitch API</param>
    /// <param name="httpClientFactory">Creates the HTTP clients</param>
    /// <param name="options">Addresses and times</param>
    /// <param name="timeProvider">Clock</param>
    /// <param name="logger">Logger</param>
    public TwitchImageService(TwitchSettingsService settingsService,
                              TwitchApiClient apiClient,
                              IHttpClientFactory httpClientFactory,
                              IOptions<TwitchOptions> options,
                              TimeProvider timeProvider,
                              ILogger<TwitchImageService> logger)
    {
        _settingsService = settingsService;
        _apiClient = apiClient;
        _httpClientFactory = httpClientFactory;
        _options = options.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// Finds the box art of a game
    /// </summary>
    /// <param name="game">Name of the game; can be empty</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Address, or <see langword="null"/> when there is none</returns>
    public async Task<string?> FindBoxArtAsync(string game, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(game))
        {
            return null;
        }

        if (await _settingsService.GetCredentialsAsync(cancellationToken) is not { } credentials)
        {
            _logger.LogWarning("The box art was not looked up, because the Twitch credentials are not complete.");

            return null;
        }

        try
        {
            var address = (await _apiClient.GetGameAsync(credentials, game, cancellationToken))?.BoxArtUrl
                                                                                               .Replace("{width}", "285", StringComparison.Ordinal)
                                                                                               .Replace("{height}", "380", StringComparison.Ordinal);

            return await CheckAsync(address, cancellationToken);
        }
        catch (Exception exception) when (exception is TwitchApiException or TwitchCredentialsRejectedException)
        {
            _logger.LogWarning("The box art could not be looked up: {Reason}", exception.Message);

            return null;
        }
    }

    /// <summary>
    /// Finds the current preview image of a channel
    /// </summary>
    /// <param name="login">Login name of the channel</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Address, which changes with the time because Discord caches images by address, or <see langword="null"/> when there is no image</returns>
    public Task<string?> FindPreviewAsync(string login, CancellationToken cancellationToken)
    {
        var address = new Uri(_options.PreviewAddress, $"live_user_{Uri.EscapeDataString(login)}-1280x720.jpg?t={_timeProvider.GetUtcNow().ToUnixTimeSeconds()}");

        return CheckAsync(address.AbsoluteUri, cancellationToken);
    }

    /// <summary>
    /// Checks whether an image exists
    /// </summary>
    /// <param name="address">Address, or <see langword="null"/> for none</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Address, or <see langword="null"/> when there is no image</returns>
    private async Task<string?> CheckAsync(string? address, CancellationToken cancellationToken)
    {
        if (Uri.TryCreate(address, UriKind.Absolute, out var uri) == false)
        {
            return null;
        }

        try
        {
            using (var client = _httpClientFactory.CreateClient(HttpClientName))
            {
                client.Timeout = _options.ImageTimeout;

                using (var request = new HttpRequestMessage(HttpMethod.Head, uri))
                {
                    using (var response = await client.SendAsync(request, cancellationToken))
                    {
                        // For a missing image, Twitch redirects to a grey placeholder.
                        if (response.StatusCode == HttpStatusCode.OK)
                        {
                            return address;
                        }

                        _logger.LogInformation("The Twitch image {Address} does not exist; status {Status}.", address, (int)response.StatusCode);
                    }
                }
            }
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or NotSupportedException
                                          || (exception is OperationCanceledException && cancellationToken.IsCancellationRequested == false))
        {
            _logger.LogWarning("The Twitch image {Address} could not be checked: {Reason}", address, exception.Message);
        }

        return null;
    }

    #endregion // Methods
}