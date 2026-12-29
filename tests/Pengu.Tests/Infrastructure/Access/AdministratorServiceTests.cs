using System.Net;

using Discord.WebSocket;

using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Pengu.Infrastructure.Access;
using Pengu.Infrastructure.Bot;
using Pengu.Tests.Hosting;
using Pengu.Tests.Infrastructure.Bot;

namespace Pengu.Tests.Infrastructure.Access;

/// <summary>
/// Tests for <see cref="AdministratorService"/>
/// </summary>
public sealed class AdministratorServiceTests : IAsyncLifetime
{
    #region Fields

    /// <summary>
    /// REST API of Discord
    /// </summary>
    private readonly DiscordRestClientStub _discord = new();

    /// <summary>
    /// Clock of the service and the cache
    /// </summary>
    private readonly ManualTimeProvider _clock = new();

    /// <summary>
    /// Times of the check
    /// </summary>
    private readonly AccessOptions _options = new();

    /// <summary>
    /// Cache of the service
    /// </summary>
    private readonly MemoryCache _cache;

    /// <summary>
    /// Client that uses the stub
    /// </summary>
    private DiscordSocketClient? _client;

    /// <summary>
    /// Service under test
    /// </summary>
    private AdministratorService? _service;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="AdministratorServiceTests"/> class
    /// </summary>
    public AdministratorServiceTests()
    {
        _cache = new MemoryCache(new MemoryCacheOptions
                                 {
                                     Clock = _clock
                                 });
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// A result is reused for a short time, after which a lost permission is noticed
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task ResultIsReusedForLimitedTime()
    {
        Assert.True(await IsAdministratorAsync());

        _discord.RemoveRole(DiscordRestClientStub.AdministratorId);
        _clock.Advance(_options.CacheDuration - TimeSpan.FromSeconds(1));

        Assert.True(await IsAdministratorAsync());
        Assert.Equal(1, _discord.CountMemberRequests());

        _clock.Advance(TimeSpan.FromSeconds(1));

        Assert.False(await IsAdministratorAsync());
        Assert.Equal(2, _discord.CountMemberRequests());
    }

    /// <summary>
    /// While Discord fails, a positive result stays valid until it reaches its maximum age
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task FailureKeepsPositiveResultForLimitedTime()
    {
        Assert.True(await IsAdministratorAsync());

        _discord.FailureStatus = HttpStatusCode.BadGateway;
        _clock.Advance(_options.MaximumAge - TimeSpan.FromSeconds(1));

        Assert.True(await IsAdministratorAsync());

        _clock.Advance(TimeSpan.FromSeconds(1));

        Assert.False(await IsAdministratorAsync());
    }

    /// <summary>
    /// Access is denied when Discord fails and there is no result
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task FailureWithoutResultDenies()
    {
        _discord.FailureStatus = HttpStatusCode.BadGateway;

        Assert.False(await IsAdministratorAsync());
    }

    /// <summary>
    /// After a failure Discord is not asked again for a few seconds, so that rejected requests cannot add up
    /// </summary>
    /// <param name="status">Status of the failure</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.BadGateway)]
    public async Task FailureIsReusedForLimitedTime(HttpStatusCode status)
    {
        _discord.FailureStatus = status;

        for (var attempt = 0; attempt < 20; attempt++)
        {
            Assert.False(await IsAdministratorAsync());
        }

        Assert.Equal(1, CountServerRequests());

        _discord.FailureStatus = null;
        _clock.Advance(_options.FailureDuration - TimeSpan.FromSeconds(1));

        Assert.False(await IsAdministratorAsync());
        Assert.Equal(1, CountServerRequests());

        _clock.Advance(TimeSpan.FromSeconds(1));

        Assert.True(await IsAdministratorAsync());
        Assert.Equal(2, CountServerRequests());
    }

    /// <summary>
    /// A positive result reaches its maximum age also while a failure is reused
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task ReusedFailureDoesNotExtendResult()
    {
        Assert.True(await IsAdministratorAsync());

        _discord.FailureStatus = HttpStatusCode.BadGateway;
        _clock.Advance(_options.MaximumAge - TimeSpan.FromSeconds(1));

        Assert.True(await IsAdministratorAsync());
        Assert.Equal(2, CountServerRequests());

        _clock.Advance(TimeSpan.FromSeconds(1));

        Assert.False(await IsAdministratorAsync());
        Assert.Equal(2, CountServerRequests());
    }

    /// <summary>
    /// Simultaneous checks of a user share one request, also when one caller stops waiting
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task SimultaneousChecksShareRequest()
    {
        var gate = new TaskCompletionSource();

        _discord.Gate = gate.Task;

        using (var cancellation = new CancellationTokenSource())
        {
            var cancelled = _service!.IsAdministratorAsync(DiscordRestClientStub.AdministratorId, cancellation.Token);
            var checks = Enumerable.Range(0, 20)
                                   .Select(_ => IsAdministratorAsync())
                                   .ToList();

            await cancellation.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);

            Assert.All(checks, check => Assert.False(check.IsCompleted));

            gate.SetResult();

            var results = await Task.WhenAll(checks).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

            Assert.All(results, Assert.True);
        }

        // Discord.Net sends requests of the same kind one after the other, so further ones would only follow now.
        await Task.Delay(TimeSpan.FromMilliseconds(200), TestContext.Current.CancellationToken);

        Assert.Equal(1, CountServerRequests());
    }

    /// <summary>
    /// A request that Discord never answers counts as a failure after a limited time
    /// </summary>
    /// <param name="ageInSeconds">Age of the last positive result, or <see langword="null"/> when there is none</param>
    /// <param name="expected">Expected result</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(null, false)]
    [InlineData(120, true)]
    [InlineData(240, false)]
    public async Task UnansweredRequestEndsWithinLimit(int? ageInSeconds, bool expected)
    {
        if (ageInSeconds != null)
        {
            Assert.True(await IsAdministratorAsync());

            _clock.Advance(TimeSpan.FromSeconds(ageInSeconds.Value));
        }

        _options.RequestTimeout = TimeSpan.FromMilliseconds(300);
        _discord.IsUnresponsive = true;

        var requestCount = CountServerRequests();
        var results = await Task.WhenAll(IsAdministratorAsync(), IsAdministratorAsync())
                                .WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.Equal([expected, expected], results);
        Assert.Equal(requestCount + 1, CountServerRequests());

        _discord.IsUnresponsive = false;
        _clock.Advance(_options.FailureDuration);

        Assert.True(await IsAdministratorAsync());
        Assert.Equal(requestCount + 2, CountServerRequests());
    }

    /// <summary>
    /// The cache does not keep users who do not come back
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task UnusedEntriesAreRemoved()
    {
        await IsAdministratorAsync();

        _cache.Compact(0);

        Assert.Equal(1, _cache.Count);

        _clock.Advance(_options.MaximumAge + TimeSpan.FromSeconds(1));
        _cache.Compact(0);

        Assert.Equal(0, _cache.Count);
    }

    /// <summary>
    /// Asks the service for the member with the administrator role
    /// </summary>
    /// <returns><see langword="true"/> when the user is an administrator</returns>
    private Task<bool> IsAdministratorAsync()
    {
        return _service!.IsAdministratorAsync(DiscordRestClientStub.AdministratorId, TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// Counts the checks that were started at Discord; each begins with reading the server
    /// </summary>
    /// <returns>Number of requests</returns>
    private int CountServerRequests()
    {
        return _discord.Requests.Count(request => request.Endpoint.StartsWith("guilds/", StringComparison.Ordinal)
                                                  && request.Endpoint.Contains("/members/", StringComparison.Ordinal) == false);
    }

    #endregion // Methods

    #region IAsyncLifetime

    /// <inheritdoc/>
    public async ValueTask InitializeAsync()
    {
        _client = await _discord.CreateClientAsync();

        var discordOptions = Options.Create(new DiscordOptions
                                            {
                                                ServerId = DiscordRestClientStub.ServerId
                                            });

        _service = new AdministratorService(new ServerAdministratorSource(_client, discordOptions, NullLogger<ServerAdministratorSource>.Instance),
                                            _cache,
                                            Options.Create(_options),
                                            _clock,
                                            NullLogger<AdministratorService>.Instance);
    }

    #endregion // IAsyncLifetime

    #region IAsyncDisposable

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        _cache.Dispose();

        if (_client != null)
        {
            await _client.DisposeAsync();
        }
    }

    #endregion // IAsyncDisposable
}