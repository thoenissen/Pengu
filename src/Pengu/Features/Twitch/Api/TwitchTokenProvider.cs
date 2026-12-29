using System.Net;
using System.Text.Json;

using Microsoft.Extensions.Options;

namespace Pengu.Features.Twitch.Api;

/// <summary>
/// Obtains the app access token and reuses it until shortly before it expires
/// </summary>
/// <remarks>
/// This requires a single instance of the class.
/// </remarks>
public sealed class TwitchTokenProvider : IDisposable
{
    #region Constants

    /// <summary>
    /// Name of the HTTP client for all requests to Twitch
    /// </summary>
    public const string HttpClientName = "Twitch";

    #endregion // Constants

    #region Fields

    /// <summary>
    /// Time before the expiry at which a token is renewed
    /// </summary>
    private static readonly TimeSpan _renewalMargin = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Lets simultaneous callers share one request
    /// </summary>
    private readonly SemaphoreSlim _semaphore = new(1, 1);

    /// <summary>
    /// Creates the HTTP clients
    /// </summary>
    private readonly IHttpClientFactory _httpClientFactory;

    /// <summary>
    /// Addresses of Twitch
    /// </summary>
    private readonly TwitchOptions _options;

    /// <summary>
    /// Clock
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Credentials of the cached token
    /// </summary>
    private TwitchCredentials? _credentials;

    /// <summary>
    /// Cached token, or <see langword="null"/> when a new one has to be requested
    /// </summary>
    private volatile string? _token;

    /// <summary>
    /// Time at which the cached token is renewed
    /// </summary>
    private DateTimeOffset _renewalTime;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchTokenProvider"/> class
    /// </summary>
    /// <param name="httpClientFactory">Creates the HTTP clients</param>
    /// <param name="options">Addresses of Twitch</param>
    /// <param name="timeProvider">Clock</param>
    public TwitchTokenProvider(IHttpClientFactory httpClientFactory, IOptions<TwitchOptions> options, TimeProvider timeProvider)
    {
        _httpClientFactory = httpClientFactory;
        _options = options.Value;
        _timeProvider = timeProvider;
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// Returns the cached token of the credentials or requests one
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Token</returns>
    /// <exception cref="TwitchCredentialsRejectedException">Twitch does not accept the credentials</exception>
    /// <exception cref="TwitchApiException">The request failed for another reason</exception>
    public async Task<string> GetTokenAsync(TwitchCredentials credentials, CancellationToken cancellationToken)
    {
        await _semaphore.WaitAsync(cancellationToken);

        try
        {
            if (_token is { } token
                && credentials.HasSameValues(_credentials)
                && _timeProvider.GetUtcNow() < _renewalTime)
            {
                return token;
            }

            _token = null;

            var response = await RequestTokenAsync(credentials, cancellationToken);

            _credentials = credentials;
            _renewalTime = _timeProvider.GetUtcNow() + TimeSpan.FromSeconds(response.ExpiresIn) - _renewalMargin;
            _token = response.AccessToken;

            return response.AccessToken;
        }
        finally
        {
            _semaphore.Release();
        }
    }

    /// <summary>
    /// Forgets a token that Twitch does not accept anymore
    /// </summary>
    /// <param name="token">Rejected token; a newer one is kept</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    public async Task DiscardAsync(string token, CancellationToken cancellationToken)
    {
        await _semaphore.WaitAsync(cancellationToken);

        try
        {
            if (_token == token)
            {
                _token = null;
            }
        }
        finally
        {
            _semaphore.Release();
        }
    }

    /// <summary>
    /// Requests a new token without using the cached one
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Answer of Twitch</returns>
    /// <exception cref="TwitchCredentialsRejectedException">Twitch does not accept the credentials</exception>
    /// <exception cref="TwitchApiException">The request failed for another reason</exception>
    public async Task<TwitchTokenResponse> RequestTokenAsync(TwitchCredentials credentials, CancellationToken cancellationToken)
    {
        try
        {
            using (var client = _httpClientFactory.CreateClient(HttpClientName))
            {
                client.Timeout = _options.RequestTimeout;

                using (var content = new FormUrlEncodedContent(new Dictionary<string, string>
                                                               {
                                                                   ["client_id"] = credentials.ClientId,
                                                                   ["client_secret"] = credentials.ClientSecret,
                                                                   ["grant_type"] = "client_credentials"
                                                               }))
                {
                    using (var response = await client.PostAsync(_options.TokenAddress, content, cancellationToken))
                    {
                        if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                        {
                            throw new TwitchCredentialsRejectedException();
                        }

                        if (response.IsSuccessStatusCode == false)
                        {
                            throw new TwitchApiException($"Twitch answered the request of a token with the status {(int)response.StatusCode}.", response.StatusCode);
                        }

                        try
                        {
                            return (await response.Content.ReadFromJsonAsync<TwitchTokenResponse>(TwitchApiClient.JsonOptions, cancellationToken))!;
                        }
                        catch (JsonException)
                        {
                            // The exception is dropped on purpose: it could quote a part of the token.
                            throw new TwitchApiException("Twitch answered the request of a token with unknown content.", response.StatusCode);
                        }
                    }
                }
            }
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException
                                          || (exception is OperationCanceledException && cancellationToken.IsCancellationRequested == false))
        {
            throw new TwitchApiException("Twitch did not answer the request of a token.", null, exception);
        }
    }

    #endregion // Methods

    #region IDisposable

    /// <inheritdoc/>
    public void Dispose()
    {
        _semaphore.Dispose();
    }

    #endregion // IDisposable
}