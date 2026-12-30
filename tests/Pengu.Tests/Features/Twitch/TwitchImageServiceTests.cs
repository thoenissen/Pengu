using System.Net;

using Microsoft.Extensions.DependencyInjection;

using Pengu.Features.Twitch;
using Pengu.Tests.Infrastructure.Database;

namespace Pengu.Tests.Features.Twitch;

/// <summary>
/// Tests for <see cref="TwitchImageService"/>
/// </summary>
[Trait("Category", "Integration")]
[Collection<PostgresCollection>]
public sealed class TwitchImageServiceTests : IAsyncLifetime
{
    #region Fields

    /// <summary>
    /// Fixture that provides the databases
    /// </summary>
    private readonly PostgresFixture _fixture;

    /// <summary>
    /// Application under test
    /// </summary>
    private TwitchApplication _application = null!;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchImageServiceTests"/> class
    /// </summary>
    /// <param name="fixture">Fixture that provides the databases</param>
    public TwitchImageServiceTests(PostgresFixture fixture)
    {
        _fixture = fixture;
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// The address of a preview image contains the login name and changes with the time
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task PreviewAddressChanges()
    {
        var first = await FindPreviewAsync();

        Assert.EndsWith($"/live_user_some_name-1280x720.jpg?t={_application.Now.ToUnixTimeSeconds()}", first, StringComparison.Ordinal);

        _application.Clock.Advance(TimeSpan.FromSeconds(1));

        Assert.NotEqual(first, await FindPreviewAsync());
    }

    /// <summary>
    /// The box art has a fixed size
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task BoxArtIsFound()
    {
        Assert.EndsWith("/box-art/285x380.jpg", await FindBoxArtAsync("Game"), StringComparison.Ordinal);
    }

    /// <summary>
    /// For a missing image Twitch redirects to a placeholder, which is not used
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task PlaceholderIsNotUsed()
    {
        _application.Twitch.HasBoxArt = false;
        _application.Twitch.HasPreview = false;

        Assert.Null(await FindBoxArtAsync("Game"));
        Assert.Null(await FindPreviewAsync());
    }

    /// <summary>
    /// A game that is empty or unknown has no box art; an empty one is not looked up
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task UnknownGameHasNoBoxArt()
    {
        Assert.Null(await FindBoxArtAsync(string.Empty));
        Assert.Equal(0, _application.Twitch.CountRequests(TwitchServerStub.GamesRequest));

        _application.Twitch.KnowsGames = false;

        Assert.Null(await FindBoxArtAsync("Game"));
        Assert.Equal(1, _application.Twitch.CountRequests(TwitchServerStub.GamesRequest));
    }

    /// <summary>
    /// A failure only means that there is no image
    /// </summary>
    /// <param name="request">Beginning of the name of the failing request</param>
    /// <param name="status">Status of the answer, or <see langword="null"/> when there is none in time</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(TwitchServerStub.GamesRequest, HttpStatusCode.ServiceUnavailable)]
    [InlineData(TwitchServerStub.GamesRequest, null)]
    [InlineData(TwitchServerStub.TokenRequest, HttpStatusCode.Forbidden)]
    [InlineData("HEAD ", HttpStatusCode.InternalServerError)]
    [InlineData("HEAD ", null)]
    public async Task FailureMeansNoImage(string request, HttpStatusCode? status)
    {
        _application.Twitch.RevokeTokens();
        _application.Twitch.OnRequest = async received =>
                                        {
                                            if (received.Name.StartsWith(request, StringComparison.Ordinal) == false)
                                            {
                                                return null;
                                            }

                                            if (status == null)
                                            {
                                                await Task.Delay(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);
                                            }

                                            return status ?? HttpStatusCode.OK;
                                        };

        Assert.Null(await FindBoxArtAsync("Game"));

        // The preview image needs no request to the API.
        Assert.Equal(request == "HEAD ", await FindPreviewAsync() == null);
    }

    /// <summary>
    /// Without credentials there is no box art
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task MissingCredentialsMeanNoBoxArt()
    {
        await using (var application = await TwitchApplication.CreateAsync(_fixture))
        {
            application.Start();

            await using (var scope = application.Factory.Services.CreateAsyncScope())
            {
                Assert.Null(await scope.ServiceProvider.GetRequiredService<TwitchImageService>()
                                                       .FindBoxArtAsync("Game", TestContext.Current.CancellationToken));
            }

            Assert.Equal(0, application.Twitch.CountRequests(TwitchServerStub.GamesRequest));
        }
    }

    /// <summary>
    /// The end of the caller is not a missing image
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task CancellationIsPassedOn()
    {
        using (var source = new CancellationTokenSource())
        {
            _application.Twitch.OnRequest = async request =>
                                            {
                                                if (request.Name.StartsWith(TwitchServerStub.PreviewRequest, StringComparison.Ordinal))
                                                {
                                                    await source.CancelAsync();
                                                    await Task.Delay(TimeSpan.FromMilliseconds(200), TestContext.Current.CancellationToken);
                                                }

                                                return null;
                                            };

            await using (var scope = _application.Factory.Services.CreateAsyncScope())
            {
                var service = scope.ServiceProvider.GetRequiredService<TwitchImageService>();

                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.FindPreviewAsync("some_name", source.Token));
            }
        }
    }

    /// <summary>
    /// Finds the preview image
    /// </summary>
    /// <returns>Address</returns>
    private async Task<string?> FindPreviewAsync()
    {
        await using (var scope = _application.Factory.Services.CreateAsyncScope())
        {
            return await scope.ServiceProvider.GetRequiredService<TwitchImageService>()
                                              .FindPreviewAsync("some_name", TestContext.Current.CancellationToken);
        }
    }

    /// <summary>
    /// Finds the box art
    /// </summary>
    /// <param name="game">Name of the game</param>
    /// <returns>Address</returns>
    private async Task<string?> FindBoxArtAsync(string game)
    {
        await using (var scope = _application.Factory.Services.CreateAsyncScope())
        {
            return await scope.ServiceProvider.GetRequiredService<TwitchImageService>()
                                              .FindBoxArtAsync(game, TestContext.Current.CancellationToken);
        }
    }

    #endregion // Methods

    #region IAsyncLifetime

    /// <inheritdoc/>
    public async ValueTask InitializeAsync()
    {
        _application = await TwitchApplication.CreateAsync(_fixture);
        _application.Configure = options =>
                                 {
                                     options.RequestTimeout = TimeSpan.FromSeconds(1);
                                     options.ImageTimeout = TimeSpan.FromSeconds(1);
                                 };
        _application.Start();

        await _application.SaveCredentialsAsync();
        await _application.WaitForStatusAsync(TwitchConnectionStatus.Connected);
    }

    #endregion // IAsyncLifetime

    #region IAsyncDisposable

    /// <inheritdoc/>
    public ValueTask DisposeAsync()
    {
        return _application.DisposeAsync();
    }

    #endregion // IAsyncDisposable
}