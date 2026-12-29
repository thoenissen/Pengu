namespace Pengu.Features.Twitch.EventSub;

/// <summary>
/// Period during which a WebSocket session was assigned to the conduit without an interruption
/// </summary>
/// <remarks>
/// It is written while messages are received and read by the reconciliation at the same time.
/// </remarks>
public sealed class EventSubSession
{
    #region Fields

    /// <summary>
    /// Protects the values that change
    /// </summary>
    private readonly Lock _lock = new();

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="EventSubSession"/> class
    /// </summary>
    /// <param name="sessionId">ID of the WebSocket session</param>
    /// <param name="conduitId">ID of the conduit</param>
    /// <param name="clientId">Client ID of the Twitch application</param>
    /// <param name="assignedAt">Time of the assignment</param>
    public EventSubSession(string sessionId, string conduitId, string clientId, DateTimeOffset assignedAt)
    {
        SessionId = sessionId;
        LastAssignedAt = assignedAt;
        LastMessageAt = assignedAt;
        ConduitId = conduitId;
        ClientId = clientId;
        AssignedAt = assignedAt;
    }

    #endregion // Constructor

    #region Properties

    /// <summary>
    /// ID of the conduit
    /// </summary>
    public string ConduitId { get; }

    /// <summary>
    /// Client ID of the Twitch application
    /// </summary>
    public string ClientId { get; }

    /// <summary>
    /// Time since which events are received
    /// </summary>
    public DateTimeOffset AssignedAt { get; }

    /// <summary>
    /// ID of the WebSocket session; changes when Twitch moves the session to another connection
    /// </summary>
    public string SessionId
    {
        get
        {
            lock (_lock)
            {
                return field;
            }
        }
        private set;
    }

    /// <summary>
    /// Time at which the current <see cref="SessionId"/> was assigned
    /// </summary>
    public DateTimeOffset LastAssignedAt
    {
        get
        {
            lock (_lock)
            {
                return field;
            }
        }
        private set;
    }

    /// <summary>
    /// Time of the last message that was handled completely; an event before it is stored
    /// </summary>
    public DateTimeOffset LastMessageAt
    {
        get
        {
            lock (_lock)
            {
                return field;
            }
        }
        private set;
    }

    /// <summary>
    /// Value indicating whether the session has ended
    /// </summary>
    public bool HasEnded
    {
        get
        {
            lock (_lock)
            {
                return field;
            }
        }
        private set;
    }

    #endregion // Properties

    #region Methods

    /// <summary>
    /// Continues on another connection without an interruption
    /// </summary>
    /// <param name="sessionId">ID of the new WebSocket session</param>
    /// <param name="assignedAt">Time of its assignment</param>
    public void Continue(string sessionId, DateTimeOffset assignedAt)
    {
        lock (_lock)
        {
            SessionId = sessionId;
            LastAssignedAt = assignedAt;
        }
    }

    /// <summary>
    /// Notes that a message was handled
    /// </summary>
    /// <param name="receivedAt">Time of its receipt</param>
    public void NoteMessage(DateTimeOffset receivedAt)
    {
        lock (_lock)
        {
            if (HasEnded == false && receivedAt > LastMessageAt)
            {
                LastMessageAt = receivedAt;
            }
        }
    }

    /// <summary>
    /// Ends the session
    /// </summary>
    public void End()
    {
        lock (_lock)
        {
            HasEnded = true;
        }
    }

    #endregion // Methods
}