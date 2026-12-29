namespace Pengu.Features.Twitch.EventSub;

/// <summary>
/// Reads the messages of a connection independently of its assignment to the conduit
/// </summary>
public sealed class EventSubReader : IAsyncDisposable
{
    #region Fields

    /// <summary>
    /// Connection
    /// </summary>
    private readonly EventSubConnection _connection;

    /// <summary>
    /// Longest time to wait for the server after closing the connection
    /// </summary>
    private readonly TimeSpan _closeTimeout;

    /// <summary>
    /// Ends the reading when the server does not close the connection
    /// </summary>
    private readonly CancellationTokenSource _cancellation = new();

    /// <summary>
    /// Completed by the reconnect message
    /// </summary>
    private readonly TaskCompletionSource<Uri> _reconnectAddress = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// Session that the connection serves
    /// </summary>
    private volatile EventSubSession? _session;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="EventSubReader"/> class and starts reading
    /// </summary>
    /// <param name="connection">Connection that has received its welcome message; the reader disposes it</param>
    /// <param name="conduitId">ID of the conduit to which the session is assigned</param>
    /// <param name="closeTimeout">Longest time to wait for the server after closing the connection</param>
    /// <param name="handler">Handles a message; an exception ends the reading</param>
    public EventSubReader(EventSubConnection connection, string conduitId, TimeSpan closeTimeout, Func<EventSubReader, string, CancellationToken, Task> handler)
    {
        _connection = connection;
        _closeTimeout = closeTimeout;
        ConduitId = conduitId;
        Completion = ReadAsync(handler);
    }

    #endregion // Constructor

    #region Properties

    /// <summary>
    /// ID of the conduit to which the session is assigned
    /// </summary>
    public string ConduitId { get; }

    /// <summary>
    /// ID of the WebSocket session
    /// </summary>
    public string SessionId => _connection.SessionId;

    /// <summary>
    /// Reason why the server closed the connection
    /// </summary>
    public string CloseReason => _connection.CloseReason;

    /// <summary>
    /// Completed when the connection has ended; fails when it was lost or when a message could not be handled
    /// </summary>
    public Task Completion { get; }

    /// <summary>
    /// Completed when Twitch asks for another connection; the result is its address, which must not be logged
    /// </summary>
    public Task<Uri> ReconnectAddress => _reconnectAddress.Task;

    /// <summary>
    /// Session that the connection serves, or <see langword="null"/> while it is not assigned to the conduit or a replaced
    /// connection can still deliver events
    /// </summary>
    public EventSubSession? Session
    {
        get => _session;
        set => _session = value;
    }

    #endregion // Properties

    #region Methods

    /// <summary>
    /// Notes that Twitch asks for another connection
    /// </summary>
    /// <param name="address">Address of the new connection</param>
    public void RequestReconnect(Uri address)
    {
        _reconnectAddress.TrySetResult(address);
    }

    /// <summary>
    /// Reads until the connection ends
    /// </summary>
    /// <param name="handler">Handles a message</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task ReadAsync(Func<EventSubReader, string, CancellationToken, Task> handler)
    {
        // The constructor has to finish first.
        await Task.Yield();

        while (await _connection.ReadAsync(_cancellation.Token) is { } text)
        {
            await handler(this, text, _cancellation.Token);
        }
    }

    #endregion // Methods

    #region IAsyncDisposable

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await _connection.CloseAsync();

        // Events that are on their way are still stored.
        _cancellation.CancelAfter(_closeTimeout);

        await Completion.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

        _connection.Dispose();
        _cancellation.Dispose();
    }

    #endregion // IAsyncDisposable
}