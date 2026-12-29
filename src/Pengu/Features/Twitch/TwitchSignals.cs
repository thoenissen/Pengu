using System.Threading.Channels;

namespace Pengu.Features.Twitch;

/// <summary>
/// Wakes the background services of the Twitch feature
/// </summary>
public sealed class TwitchSignals
{
    #region Fields

    /// <summary>
    /// Signals for the connection: the ID of an unusable session, or <see langword="null"/> when the settings were saved
    /// </summary>
    private readonly Channel<string?> _connection = Channel.CreateUnbounded<string?>();

    /// <summary>
    /// Wakes the processing; holds at most one entry
    /// </summary>
    private readonly Channel<bool> _processing = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
                                                                             {
                                                                                 FullMode = BoundedChannelFullMode.DropWrite
                                                                             });

    /// <summary>
    /// Requested reconciliation: 0 for none, 1 for one run, 2 for one that is repeated
    /// </summary>
    private int _reconciliationRequest;

    #endregion // Fields

    #region Methods

    /// <summary>
    /// Announces that the settings were saved
    /// </summary>
    public void NotifySettingsSaved()
    {
        _connection.Writer.TryWrite(null);
        RequestReconciliation();
    }

    /// <summary>
    /// Announces that a session does not receive events anymore
    /// </summary>
    /// <param name="sessionId">ID of the session</param>
    public void NotifySessionUnusable(string sessionId)
    {
        _connection.Writer.TryWrite(sessionId);
    }

    /// <summary>
    /// Announces that an event was stored
    /// </summary>
    public void NotifyEventStored()
    {
        _processing.Writer.TryWrite(true);
    }

    /// <summary>
    /// Requests a reconciliation; has to be called after a notification was changed as well
    /// </summary>
    /// <param name="isRepeated">Value indicating whether the run has to be repeated, because Twitch may still answer with the state before the change</param>
    public void RequestReconciliation(bool isRepeated = false)
    {
        if (isRepeated)
        {
            Interlocked.Exchange(ref _reconciliationRequest, 2);
        }
        else
        {
            Interlocked.CompareExchange(ref _reconciliationRequest, 1, 0);
        }

        _processing.Writer.TryWrite(true);
    }

    /// <summary>
    /// Waits until there is a signal for the connection, without reading it
    /// </summary>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    public async Task WaitForConnectionSignalAsync(CancellationToken cancellationToken)
    {
        await _connection.Reader.WaitToReadAsync(cancellationToken);
    }

    /// <summary>
    /// Reads the next signal for the connection
    /// </summary>
    /// <param name="unusableSessionId">ID of an unusable session, or <see langword="null"/> when the settings were saved</param>
    /// <returns><see langword="true"/> when there was a signal</returns>
    public bool TryReadConnectionSignal(out string? unusableSessionId)
    {
        return _connection.Reader.TryRead(out unusableSessionId);
    }

    /// <summary>
    /// Waits until the settings are saved. Signals of unusable sessions are dropped, because there is no session meanwhile.
    /// </summary>
    /// <param name="timeout">Longest time to wait</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns><see langword="true"/> when the settings were saved, <see langword="false"/> when the time has passed</returns>
    public async Task<bool> WaitForSettingsAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        using (var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            timeoutSource.CancelAfter(timeout);

            try
            {
                while (await _connection.Reader.ReadAsync(timeoutSource.Token) != null)
                {
                }

                return true;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested == false)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// Waits for a signal for the processing
    /// </summary>
    /// <param name="timeout">Longest time to wait</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    public async Task WaitForProcessingAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        using (var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            timeoutSource.CancelAfter(timeout);

            try
            {
                await _processing.Reader.ReadAsync(timeoutSource.Token);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested == false)
            {
            }
        }
    }

    /// <summary>
    /// Takes the requested reconciliation
    /// </summary>
    /// <param name="isRepeated">Value indicating whether the run has to be repeated</param>
    /// <returns><see langword="true"/> when a reconciliation was requested</returns>
    public bool TryTakeReconciliationRequest(out bool isRepeated)
    {
        var request = Interlocked.Exchange(ref _reconciliationRequest, 0);

        isRepeated = request == 2;

        return request != 0;
    }

    #endregion // Methods
}