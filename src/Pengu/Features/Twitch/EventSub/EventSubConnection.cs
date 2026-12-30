using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace Pengu.Features.Twitch.EventSub;

/// <summary>
/// One connection to the EventSub WebSocket
/// </summary>
/// <remarks>
/// Twitch closes a connection that sends anything except answers to its pings, which the WebSocket client gives on its own.
/// </remarks>
public sealed class EventSubConnection : IDisposable
{
    #region Constants

    /// <summary>
    /// Size of the buffer for a part of a message
    /// </summary>
    private const int BufferSize = 8192;

    /// <summary>
    /// Keepalive timeout when the welcome message contains none
    /// </summary>
    private const int DefaultKeepaliveTimeoutSeconds = 10;

    #endregion // Constants

    #region Fields

    /// <summary>
    /// Addresses and times
    /// </summary>
    private readonly TwitchOptions _options;

    /// <summary>
    /// WebSocket
    /// </summary>
    private readonly ClientWebSocket _socket = new();

    /// <summary>
    /// Buffer for a part of a message
    /// </summary>
    private readonly byte[] _buffer = new byte[BufferSize];

    /// <summary>
    /// Longest time without a message
    /// </summary>
    private TimeSpan _keepaliveTimeout;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="EventSubConnection"/> class
    /// </summary>
    /// <param name="options">Addresses and times</param>
    public EventSubConnection(TwitchOptions options)
    {
        _options = options;

        // The client would send pings of its own.
        _socket.Options.KeepAliveInterval = TimeSpan.Zero;
    }

    #endregion // Constructor

    #region Properties

    /// <summary>
    /// ID of the session from the welcome message
    /// </summary>
    public string SessionId { get; private set; } = string.Empty;

    /// <summary>
    /// Reason why the server closed the connection
    /// </summary>
    public string CloseReason => $"{(int?)_socket.CloseStatus} {_socket.CloseStatusDescription}";

    #endregion // Properties

    #region Methods

    /// <summary>
    /// Connects and waits for the welcome message
    /// </summary>
    /// <param name="address">Address</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    /// <exception cref="TimeoutException">The welcome message did not arrive in time</exception>
    /// <exception cref="WebSocketException">The connection failed</exception>
    /// <exception cref="IOException">The connection did not start with a welcome message</exception>
    public async Task ConnectAsync(Uri address, CancellationToken cancellationToken)
    {
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            timeout.CancelAfter(_options.WelcomeTimeout);

            try
            {
                await _socket.ConnectAsync(address, timeout.Token);

                var session = ParseWelcome(await ReceiveAsync(timeout.Token));

                SessionId = session.Id;
                _keepaliveTimeout = TimeSpan.FromSeconds(session.KeepaliveTimeoutSeconds ?? DefaultKeepaliveTimeoutSeconds) + _options.KeepaliveTolerance;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested == false)
            {
                throw new TimeoutException("Twitch did not send a welcome message in time.");
            }
        }
    }

    /// <summary>
    /// Waits for the next message
    /// </summary>
    /// <param name="cancellationToken">Cancellation token; the connection cannot be used after a cancellation</param>
    /// <returns>Text of the message, or <see langword="null"/> when the connection was closed</returns>
    /// <exception cref="TimeoutException">Neither a keepalive nor another message arrived in time</exception>
    /// <exception cref="WebSocketException">The connection was lost</exception>
    public async Task<string?> ReadAsync(CancellationToken cancellationToken)
    {
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            timeout.CancelAfter(_keepaliveTimeout);

            try
            {
                return await ReceiveAsync(timeout.Token);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested == false)
            {
                throw new TimeoutException("Twitch did not send a keepalive message in time.");
            }
        }
    }

    /// <summary>
    /// Announces the end of the connection. Messages that are on their way can still be read until the server has closed it as well.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    public async Task CloseAsync()
    {
        try
        {
            using (var timeout = new CancellationTokenSource(_options.CloseTimeout))
            {
                await _socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, timeout.Token);
            }
        }
        catch (Exception exception) when (exception is WebSocketException or InvalidOperationException or OperationCanceledException or IOException)
        {
            // The connection is closed or lost already.
        }
    }

    /// <summary>
    /// Reads the session from the welcome message
    /// </summary>
    /// <param name="text">Text of the first message, or <see langword="null"/> when the connection was closed</param>
    /// <returns>Session</returns>
    private EventSubSessionDetails ParseWelcome(string? text)
    {
        if (text == null)
        {
            throw new IOException($"Twitch closed the connection before the welcome message: {CloseReason}");
        }

        try
        {
            if (EventSubMessage.Parse(text) is { Metadata.MessageType: EventSubMessage.Welcome, Payload.Session: { } session })
            {
                return session;
            }
        }
        catch (JsonException exception)
        {
            throw new IOException("The first message of Twitch is not readable.", exception);
        }

        throw new IOException("The first message of Twitch is no welcome message.");
    }

    /// <summary>
    /// Receives a complete message
    /// </summary>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Text of the message, or <see langword="null"/> when the connection was closed</returns>
    private async Task<string?> ReceiveAsync(CancellationToken cancellationToken)
    {
        using (var content = new MemoryStream())
        {
            while (true)
            {
                var part = await _socket.ReceiveAsync(_buffer, cancellationToken);

                if (part.MessageType == WebSocketMessageType.Close)
                {
                    return null;
                }

                content.Write(_buffer, 0, part.Count);

                if (part.EndOfMessage)
                {
                    return Encoding.UTF8.GetString(content.GetBuffer(), 0, (int)content.Length);
                }
            }
        }
    }

    #endregion // Methods

    #region IDisposable

    /// <inheritdoc/>
    public void Dispose()
    {
        _socket.Dispose();
    }

    #endregion // IDisposable
}