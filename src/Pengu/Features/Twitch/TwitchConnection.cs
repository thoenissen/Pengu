using Pengu.Features.Twitch.EventSub;

namespace Pengu.Features.Twitch;

/// <summary>
/// State of the connection to Twitch, written by <see cref="EventSubService"/>
/// </summary>
public sealed class TwitchConnection
{
    #region Fields

    /// <summary>
    /// State
    /// </summary>
    private volatile TwitchConnectionStatus _status;

    /// <summary>
    /// Conduit in use
    /// </summary>
    private volatile EventSubConduit? _conduit;

    /// <summary>
    /// Latest session
    /// </summary>
    private volatile EventSubSession? _session;

    #endregion // Fields

    #region Properties

    /// <summary>
    /// State
    /// </summary>
    public TwitchConnectionStatus Status
    {
        get => _status;
        set => _status = value;
    }

    /// <summary>
    /// Conduit that was looked up or created since the application started
    /// </summary>
    public EventSubConduit? Conduit
    {
        get => _conduit;
        set => _conduit = value;
    }

    /// <summary>
    /// Latest session that was assigned to the conduit; it can have ended
    /// </summary>
    public EventSubSession? Session
    {
        get => _session;
        set => _session = value;
    }

    #endregion // Properties
}