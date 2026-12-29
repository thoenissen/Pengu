using System.Net;
using System.Net.WebSockets;
using System.Text;

using Pengu.Infrastructure.Access;
using Pengu.Tests.Hosting;
using Pengu.Tests.Infrastructure.Bot;

namespace Pengu.Tests.Infrastructure.Access;

/// <summary>
/// Tests <see cref="AccessMonitoringMiddleware"/> with the connection that every interactive page uses. The application
/// runs on Kestrel, because the test server does not pass an aborted request on to a WebSocket.
/// </summary>
public sealed class AccessMonitoringTests : IAsyncDisposable
{
    #region Fields

    /// <summary>
    /// Time within which a connection has to end. It is shorter than the 15 seconds after which SignalR closes a
    /// connection on its own when the client does not complete the handshake.
    /// </summary>
    private static readonly TimeSpan _limit = TimeSpan.FromSeconds(8);

    /// <summary>
    /// Cookies of the user
    /// </summary>
    private readonly CookieContainer _cookies = new();

    /// <summary>
    /// Factory of the application under test
    /// </summary>
    private readonly PenguApplicationFactory _factory;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="AccessMonitoringTests"/> class
    /// </summary>
    public AccessMonitoringTests()
    {
        _factory = PenguApplicationFactory.CreateWithoutDatabase();
        _factory.ConfigureAccess = options =>
                                   {
                                       options.CacheDuration = TimeSpan.FromMilliseconds(100);
                                       options.CheckInterval = TimeSpan.FromMilliseconds(100);
                                       options.MaximumAge = TimeSpan.FromSeconds(2);
                                       options.RequestTimeout = TimeSpan.FromMilliseconds(300);
                                   };
        _factory.StartOnKestrel();
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// An open connection stays open while the user has the permission and ends after it is lost
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task LostPermissionEndsConnection()
    {
        using (await _factory.SignInAsync(DiscordRestClientStub.AdministratorId, _cookies))
        {
            using (var webSocket = await ConnectAsync())
            {
                var closed = WaitForEndAsync(webSocket);

                await Task.Delay(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);

                Assert.False(closed.IsCompleted);

                _factory.Discord.RemoveRole(DiscordRestClientStub.AdministratorId);

                await closed.WaitAsync(_limit, TestContext.Current.CancellationToken);
            }
        }
    }

    /// <summary>
    /// An open connection ends when Discord does not answer anymore, but not before the last result is too old
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task UnansweredRequestsEndConnection()
    {
        using (await _factory.SignInAsync(DiscordRestClientStub.AdministratorId, _cookies))
        {
            using (var webSocket = await ConnectAsync())
            {
                var closed = WaitForEndAsync(webSocket);

                _factory.Discord.IsUnresponsive = true;

                await Task.Delay(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);

                Assert.False(closed.IsCompleted);

                await closed.WaitAsync(_limit, TestContext.Current.CancellationToken);
            }
        }
    }

    /// <summary>
    /// An anonymous visitor cannot open a connection
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task AnonymousConnectionIsRejected()
    {
        await AssertIsRejectedAsync(HttpStatusCode.Unauthorized);
    }

    /// <summary>
    /// A user without the permission cannot open a connection
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task ConnectionWithoutPermissionIsRejected()
    {
        using (await _factory.SignInAsync(DiscordRestClientStub.ManagerId, _cookies))
        {
            await AssertIsRejectedAsync(HttpStatusCode.Forbidden);
        }
    }

    /// <summary>
    /// Waits until the server ends a connection
    /// </summary>
    /// <param name="webSocket">Connection</param>
    /// <returns>A <see cref="Task"/> that completes when the connection has ended</returns>
    private static async Task WaitForEndAsync(ClientWebSocket webSocket)
    {
        var buffer = new byte[1024];

        try
        {
            while ((await webSocket.ReceiveAsync(buffer, TestContext.Current.CancellationToken)).MessageType != WebSocketMessageType.Close)
            {
                // The server sends keepalive messages.
            }
        }
        catch (WebSocketException)
        {
            // An aborted request ends the connection without a close message.
        }
    }

    /// <summary>
    /// Opens a connection to an interactive page and completes the handshake of SignalR, so that the server has no reason
    /// of its own to close it
    /// </summary>
    /// <returns>Connection</returns>
    private async Task<ClientWebSocket> ConnectAsync()
    {
        var webSocket = CreateWebSocket();

        await webSocket.ConnectAsync(GetAddress(), TestContext.Current.CancellationToken);
        await webSocket.SendAsync(Encoding.UTF8.GetBytes("{\"protocol\":\"blazorpack\",\"version\":1}\u001e"),
                                  WebSocketMessageType.Binary,
                                  true,
                                  TestContext.Current.CancellationToken);

        var buffer = new byte[1024];
        var result = await webSocket.ReceiveAsync(buffer, TestContext.Current.CancellationToken);

        Assert.Equal("{}\u001e", Encoding.UTF8.GetString(buffer, 0, result.Count));

        return webSocket;
    }

    /// <summary>
    /// Asserts that a connection is rejected
    /// </summary>
    /// <param name="status">Expected status</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task AssertIsRejectedAsync(HttpStatusCode status)
    {
        using (var webSocket = CreateWebSocket())
        {
            await Assert.ThrowsAsync<WebSocketException>(() => webSocket.ConnectAsync(GetAddress(), TestContext.Current.CancellationToken));

            Assert.Equal(status, webSocket.HttpStatusCode);
        }
    }

    /// <summary>
    /// Creates a WebSocket with the cookies of the user
    /// </summary>
    /// <returns>WebSocket</returns>
    private ClientWebSocket CreateWebSocket()
    {
        var webSocket = new ClientWebSocket();

        webSocket.Options.Cookies = _cookies;
        webSocket.Options.CollectHttpResponseDetails = true;

        return webSocket;
    }

    /// <summary>
    /// Determines the address of the connection
    /// </summary>
    /// <returns>Address</returns>
    private Uri GetAddress()
    {
        return new UriBuilder(_factory.ClientOptions.BaseAddress)
               {
                   Scheme = Uri.UriSchemeWs,
                   Path = "/_blazor"
               }.Uri;
    }

    #endregion // Methods

    #region IAsyncDisposable

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await _factory.DisposeAsync();
    }

    #endregion // IAsyncDisposable
}