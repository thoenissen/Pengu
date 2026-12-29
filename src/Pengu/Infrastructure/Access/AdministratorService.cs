using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

using Pengu.Infrastructure.Bot;

namespace Pengu.Infrastructure.Access;

/// <summary>
/// Decides whether a user may use the web interface
/// </summary>
/// <remarks>
/// Every Discord user can sign in, and the permission is checked on every request. Results and failures are reused for a
/// short time and simultaneous checks of a user share one request, so a user cannot exhaust the rate limit of the bot or
/// make rejected requests to Discord add up. This requires a single instance of the class.
/// </remarks>
public sealed class AdministratorService
{
    #region Fields

    /// <summary>
    /// Protects the entries of <see cref="_cache"/>
    /// </summary>
    private readonly Lock _lock = new();

    /// <summary>
    /// Asks Discord for the permission
    /// </summary>
    private readonly ServerAdministratorSource _source;

    /// <summary>
    /// Holds an <see cref="AdministratorCheck"/> per user
    /// </summary>
    private readonly IMemoryCache _cache;

    /// <summary>
    /// Times of the check
    /// </summary>
    private readonly AccessOptions _options;

    /// <summary>
    /// Measures the age of the results
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger
    /// </summary>
    private readonly ILogger<AdministratorService> _logger;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="AdministratorService"/> class
    /// </summary>
    /// <param name="source">Asks Discord for the permission</param>
    /// <param name="cache">Holds the results</param>
    /// <param name="options">Times of the check</param>
    /// <param name="timeProvider">Measures the age of the results</param>
    /// <param name="logger">Logger</param>
    public AdministratorService(ServerAdministratorSource source,
                                IMemoryCache cache,
                                IOptions<AccessOptions> options,
                                TimeProvider timeProvider,
                                ILogger<AdministratorService> logger)
    {
        _source = source;
        _cache = cache;
        _options = options.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// Determines whether a user is an administrator of the configured server. When Discord cannot be asked, a positive
    /// result stays valid for <see cref="AccessOptions.MaximumAge"/>; afterwards access is denied.
    /// </summary>
    /// <param name="userId">ID of the user</param>
    /// <param name="cancellationToken">Ends the waiting, but not the check, which other callers can share</param>
    /// <returns><see langword="true"/> when the user is an administrator</returns>
    public async Task<bool> IsAdministratorAsync(ulong userId, CancellationToken cancellationToken)
    {
        Task<bool> running;

        lock (_lock)
        {
            // An entry that was not used for this time holds no usable result.
            var check = _cache.GetOrCreate((nameof(AdministratorService), userId),
                                           entry =>
                                           {
                                               entry.SlidingExpiration = _options.MaximumAge;

                                               return new AdministratorCheck();
                                           })!;

            if (IsYoungerThan(check.CheckedAt, _options.CacheDuration))
            {
                return check.IsAdministrator;
            }

            if (IsYoungerThan(check.FailedAt, _options.FailureDuration))
            {
                return IsLastResultUsable(check);
            }

            if (check.Running is null or { IsCompleted: true })
            {
                check.Running = CheckAsync(userId, check);
            }

            running = check.Running;
        }

        return await running.WaitAsync(cancellationToken);
    }

    /// <summary>
    /// Asks Discord and stores the result
    /// </summary>
    /// <param name="userId">ID of the user</param>
    /// <param name="check">Entry of the user</param>
    /// <returns><see langword="true"/> when the user is an administrator</returns>
    private async Task<bool> CheckAsync(ulong userId, AdministratorCheck check)
    {
        // The permission can change while the request is running, so its age counts from the beginning.
        var startedAt = _timeProvider.GetTimestamp();

        try
        {
            using (var timeout = new CancellationTokenSource(_options.RequestTimeout))
            {
                var isAdministrator = await _source.IsAdministratorAsync(userId, timeout.Token);

                lock (_lock)
                {
                    check.IsAdministrator = isAdministrator;
                    check.CheckedAt = startedAt;
                    check.FailedAt = null;
                }

                return isAdministrator;
            }
        }
        catch (Exception exception)
        {
            _logger.LogWarning("The permission of the user {UserId} could not be checked: {Reason}", userId, exception.Message);

            lock (_lock)
            {
                check.FailedAt = _timeProvider.GetTimestamp();

                return IsLastResultUsable(check);
            }
        }
    }

    /// <summary>
    /// Decides without Discord. A reused failure is decided anew every time, so it never extends the maximum age.
    /// </summary>
    /// <param name="check">Entry of the user</param>
    /// <returns><see langword="true"/> when the last result is positive and not too old</returns>
    private bool IsLastResultUsable(AdministratorCheck check)
    {
        return check.IsAdministrator && IsYoungerThan(check.CheckedAt, _options.MaximumAge);
    }

    /// <summary>
    /// Checks the age of a timestamp
    /// </summary>
    /// <param name="timestamp">Timestamp</param>
    /// <param name="age">Age</param>
    /// <returns><see langword="true"/> when there is a timestamp and it is younger</returns>
    private bool IsYoungerThan(long? timestamp, TimeSpan age)
    {
        return timestamp is { } value && _timeProvider.GetElapsedTime(value) < age;
    }

    #endregion // Methods
}