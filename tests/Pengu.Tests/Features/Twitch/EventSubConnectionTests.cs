using System.Net.WebSockets;

using Pengu.Features.Twitch;
using Pengu.Features.Twitch.EventSub;

namespace Pengu.Tests.Features.Twitch;

/// <summary>
/// Tests for <see cref="EventSubConnection"/>
/// </summary>
public class EventSubConnectionTests
{
    #region Fields

    /// <summary>
    /// Addresses and times
    /// </summary>
    private readonly TwitchOptions _options = new()
                                              {
                                                  KeepaliveTolerance = TimeSpan.FromMilliseconds(500)
                                              };

    #endregion // Fields

    #region Methods

    /// <summary>
    /// The ID of the session comes from the welcome message, and the messages after it are read
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task WelcomeStartsSession()
    {
        await using (var twitch = await TwitchServerStub.StartAsync(TimeProvider.System))
        {
            using (var connection = await ConnectAsync(twitch))
            {
                var session = Assert.Single(twitch.Sessions);

                Assert.Equal(session.Id, connection.SessionId);

                await session.SendAsync("first");
                await session.SendAsync("second");

                Assert.Equal("first", await connection.ReadAsync(TestContext.Current.CancellationToken));
                Assert.Equal("second", await connection.ReadAsync(TestContext.Current.CancellationToken));
            }
        }
    }

    /// <summary>
    /// A message can consist of several frames, also within a character
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task FramesAreJoined()
    {
        var text = string.Concat(Enumerable.Repeat("Grüße 🐧 ", 2000));

        await using (var twitch = await TwitchServerStub.StartAsync(TimeProvider.System))
        {
            try
            {
                using (var connection = await ConnectAsync(twitch))
                {
                    await twitch.Sessions[0].SendAsync(text, 1001);

                    Assert.Equal(text, await connection.ReadAsync(TestContext.Current.CancellationToken));
                }
            }
            catch (Exception exception)
            {
                // An exception while the stub is disposed would replace this one.
                twitch.Report("The test", exception);

                throw;
            }
        }
    }

    /// <summary>
    /// A connection without a welcome message fails
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task MissingWelcomeFails()
    {
        await using (var twitch = await TwitchServerStub.StartAsync(TimeProvider.System))
        {
            twitch.SendsWelcome = false;
            _options.WelcomeTimeout = TimeSpan.FromMilliseconds(300);

            await Assert.ThrowsAsync<TimeoutException>(() => ConnectAsync(twitch));
        }
    }

    /// <summary>
    /// A connection without a message for longer than the announced time ends
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task MissingKeepaliveEndsConnection()
    {
        await using (var twitch = await TwitchServerStub.StartAsync(TimeProvider.System))
        {
            twitch.KeepaliveTimeoutSeconds = 1;

            using (var connection = await ConnectAsync(twitch))
            {
                await Assert.ThrowsAsync<TimeoutException>(() => connection.ReadAsync(TestContext.Current.CancellationToken));
            }
        }
    }

    /// <summary>
    /// A ping does not count as a message, so a connection that only receives pings ends as well
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task PingIsNoKeepalive()
    {
        await using (var twitch = await TwitchServerStub.StartAsync(TimeProvider.System))
        {
            twitch.KeepaliveTimeoutSeconds = 1;
            twitch.PingInterval = TimeSpan.FromMilliseconds(100);

            using (var connection = await ConnectAsync(twitch))
            {
                await Assert.ThrowsAsync<TimeoutException>(() => connection.ReadAsync(TestContext.Current.CancellationToken));
            }
        }
    }

    /// <summary>
    /// The end of the connection is reported with the reason of the server
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task ClosedConnectionEndsReading()
    {
        await using (var twitch = await TwitchServerStub.StartAsync(TimeProvider.System))
        {
            twitch.UnusedTimeout = TimeSpan.FromMilliseconds(100);

            using (var connection = await ConnectAsync(twitch))
            {
                Assert.Null(await connection.ReadAsync(TestContext.Current.CancellationToken));
                Assert.Equal("4003 connection unused", connection.CloseReason);
            }
        }
    }

    /// <summary>
    /// A lost connection fails
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task LostConnectionFails()
    {
        await using (var twitch = await TwitchServerStub.StartAsync(TimeProvider.System))
        {
            using (var connection = await ConnectAsync(twitch))
            {
                twitch.Sessions[0].Drop();

                await Assert.ThrowsAsync<WebSocketException>(() => connection.ReadAsync(TestContext.Current.CancellationToken));
            }
        }
    }

    /// <summary>
    /// The client answers pings, which keeps the connection open, and sends no messages
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task ClientSendsNoMessages()
    {
        await using (var twitch = await TwitchServerStub.StartAsync(TimeProvider.System))
        {
            twitch.PingInterval = TimeSpan.FromMilliseconds(50);
            twitch.PingTimeout = TimeSpan.FromMilliseconds(500);

            using (var connection = await ConnectAsync(twitch))
            {
                var session = twitch.Sessions[0];
                var reading = connection.ReadAsync(TestContext.Current.CancellationToken);

                // Without an answer to its pings, the server would end the connection meanwhile.
                await Task.Delay(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);
                await session.SendAsync("message");

                Assert.Equal("message", await reading);

                await connection.CloseAsync();

                Assert.Null(await connection.ReadAsync(TestContext.Current.CancellationToken));
                Assert.False(session.HasReceivedMessage);
                Assert.Equal(WebSocketCloseStatus.NormalClosure, session.CloseStatus);
            }
        }
    }

    /// <summary>
    /// Connects to the stub
    /// </summary>
    /// <param name="twitch">Stub</param>
    /// <returns>Connection that has received its welcome message</returns>
    private async Task<EventSubConnection> ConnectAsync(TwitchServerStub twitch)
    {
        twitch.Configure(_options);

        var connection = new EventSubConnection(_options);

        try
        {
            await connection.ConnectAsync(_options.EventSubAddress, TestContext.Current.CancellationToken);
        }
        catch
        {
            connection.Dispose();

            throw;
        }

        return connection;
    }

    #endregion // Methods
}