using System.Net.WebSockets;
using System.Text;

namespace Pengu.Tests.Features.Twitch;

/// <summary>
/// WebSocket session of the <see cref="TwitchServerStub"/>
/// </summary>
public sealed class TwitchStubSession
{
    #region Fields

    /// <summary>
    /// Allows only one message at a time
    /// </summary>
    private readonly SemaphoreSlim _semaphore = new(1, 1);

    /// <summary>
    /// WebSocket
    /// </summary>
    private readonly WebSocket _socket;

    /// <summary>
    /// Ends the connection without closing it
    /// </summary>
    private readonly Action _abort;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchStubSession"/> class
    /// </summary>
    /// <param name="socket">WebSocket</param>
    /// <param name="abort">Ends the connection without closing it; can be called at any time, also while the connection ends on its own</param>
    public TwitchStubSession(WebSocket socket, Action abort)
    {
        _socket = socket;
        _abort = abort;
    }

    #endregion // Constructor

    #region Properties

    /// <summary>
    /// ID
    /// </summary>
    public string Id { get; } = $"{Guid.NewGuid()}";

    /// <summary>
    /// Value indicating whether the session was assigned to a conduit
    /// </summary>
    public bool IsAssigned { get; set; }

    /// <summary>
    /// Value indicating whether the connection has ended
    /// </summary>
    public bool HasEnded { get; set; }

    /// <summary>
    /// Value indicating whether the client sent a message, which Twitch does not allow
    /// </summary>
    public bool HasReceivedMessage { get; set; }

    /// <summary>
    /// Status with which the client closed the connection
    /// </summary>
    public WebSocketCloseStatus? CloseStatus { get; set; }

    /// <summary>
    /// Exception with which the connection was lost, or <see langword="null"/> when it is open or was closed
    /// </summary>
    public Exception? LossReason { get; private set; }

    #endregion // Properties

    #region Methods

    /// <summary>
    /// Sends a message
    /// </summary>
    /// <param name="text">Text</param>
    /// <param name="partSize">Size of the frames in bytes</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    public async Task SendAsync(string text, int partSize = int.MaxValue)
    {
        await _semaphore.WaitAsync();

        try
        {
            var content = Encoding.UTF8.GetBytes(text).AsMemory();

            while (content.Length > partSize)
            {
                await _socket.SendAsync(content[..partSize], WebSocketMessageType.Text, false, CancellationToken.None);

                content = content[partSize..];
            }

            await _socket.SendAsync(content, WebSocketMessageType.Text, true, CancellationToken.None);
        }
        finally
        {
            _semaphore.Release();
        }
    }

    /// <summary>
    /// Closes the connection
    /// </summary>
    /// <param name="status">Status</param>
    /// <param name="description">Description</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    public Task CloseAsync(int status, string description)
    {
        return _socket.CloseOutputAsync((WebSocketCloseStatus)status, description, CancellationToken.None);
    }

    /// <summary>
    /// Ends the connection without closing it
    /// </summary>
    public void Drop()
    {
        _abort();
    }

    /// <summary>
    /// Reads until the client closes the connection or it is lost
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    public async Task ReadAsync()
    {
        var buffer = new byte[1024];

        try
        {
            while (true)
            {
                var part = await _socket.ReceiveAsync(buffer, CancellationToken.None);

                if (part.MessageType == WebSocketMessageType.Close)
                {
                    CloseStatus = part.CloseStatus;

                    if (_socket.State == WebSocketState.CloseReceived)
                    {
                        await CloseAsync((int)WebSocketCloseStatus.NormalClosure, string.Empty);
                    }

                    return;
                }

                HasReceivedMessage = true;
            }
        }
        catch (Exception exception) when (exception is WebSocketException or OperationCanceledException or IOException)
        {
            // The connection was lost.
            LossReason = exception;
        }
    }

    /// <summary>
    /// Describes the current state for the output of a failed test
    /// </summary>
    /// <returns>Description</returns>
    public string Describe()
    {
        return $"Session {Id}: socket {_socket.State}, ended {HasEnded}, assigned {IsAssigned}, message received {HasReceivedMessage}, "
               + $"close status {CloseStatus?.ToString() ?? "none"}, loss {LossReason?.ToString() ?? "none"}";
    }

    #endregion // Methods
}