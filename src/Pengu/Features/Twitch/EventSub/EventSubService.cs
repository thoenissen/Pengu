using System.Diagnostics;
using System.Net.WebSockets;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

using Pengu.Features.Twitch.Api;
using Pengu.Infrastructure.Database;

namespace Pengu.Features.Twitch.EventSub;

/// <summary>
/// Keeps a WebSocket session assigned to the conduit and stores the received events
/// </summary>
/// <remarks>
/// The events are processed by <see cref="TwitchEventService"/>, so receiving waits for nothing but the database.
/// </remarks>
public sealed class EventSubService : BackgroundService
{
    #region Constants

    /// <summary>
    /// Key of the setting that holds the ID of the conduit
    /// </summary>
    public const string ConduitIdKey = "Twitch.ConduitId";

    #endregion // Constants

    #region Fields

    /// <summary>
    /// Creates the scopes for the database
    /// </summary>
    private readonly IServiceScopeFactory _scopeFactory;

    /// <summary>
    /// Twitch API
    /// </summary>
    private readonly TwitchApiClient _apiClient;

    /// <summary>
    /// State of the connection
    /// </summary>
    private readonly TwitchConnection _connection;

    /// <summary>
    /// Wakes this service and the processing
    /// </summary>
    private readonly TwitchSignals _signals;

    /// <summary>
    /// Addresses and times
    /// </summary>
    private readonly TwitchOptions _options;

    /// <summary>
    /// Clock for the times that are stored
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger
    /// </summary>
    private readonly ILogger<EventSubService> _logger;

    /// <summary>
    /// Protects <see cref="_lastReceiptTicks"/>
    /// </summary>
    private readonly Lock _lock = new();

    /// <summary>
    /// Time of the last receipt in ticks
    /// </summary>
    private long _lastReceiptTicks;

    /// <summary>
    /// Conduit that this process created, or <see langword="null"/> when it created none
    /// </summary>
    private EventSubConduit? _createdConduit;

    /// <summary>
    /// Failed attempts in a row since the last stable session
    /// </summary>
    private int _failures;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="EventSubService"/> class
    /// </summary>
    /// <param name="scopeFactory">Creates the scopes for the database</param>
    /// <param name="apiClient">Twitch API</param>
    /// <param name="connection">State of the connection</param>
    /// <param name="signals">Wakes this service and the processing</param>
    /// <param name="options">Addresses and times</param>
    /// <param name="timeProvider">Clock for the times that are stored</param>
    /// <param name="logger">Logger</param>
    public EventSubService(IServiceScopeFactory scopeFactory,
                           TwitchApiClient apiClient,
                           TwitchConnection connection,
                           TwitchSignals signals,
                           IOptions<TwitchOptions> options,
                           TimeProvider timeProvider,
                           ILogger<EventSubService> logger)
    {
        _scopeFactory = scopeFactory;
        _apiClient = apiClient;
        _connection = connection;
        _signals = signals;
        _options = options.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// Checks whether the message of an exception describes a failure of the connection completely
    /// </summary>
    /// <param name="exception">Exception</param>
    /// <returns><see langword="true"/> when the stack trace adds nothing</returns>
    private static bool IsExpected(Exception exception)
    {
        return exception is TwitchApiException or WebSocketException or IOException or TimeoutException;
    }

    /// <summary>
    /// Finds the reason why events of a replaced connection could be lost
    /// </summary>
    /// <param name="replaced">Reader of the connection, which is disposed already</param>
    /// <returns>Exception, or <see langword="null"/> when everything that arrived was handled</returns>
    private static async Task<Exception?> FindLossAsync(EventSubReader replaced)
    {
        try
        {
            await replaced.Completion;

            return null;
        }
        catch (WebSocketException)
        {
            // Twitch may drop a replaced connection without closing it.
            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    /// <summary>
    /// Makes one attempt to connect and keeps the connection until it ends, then waits until the next attempt
    /// </summary>
    /// <param name="stoppingToken">Cancelled when the application stops</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task RunAttemptAsync(CancellationToken stoppingToken)
    {
        TimeSpan delay;

        try
        {
            // Earlier signals are covered by reading the credentials now.
            while (_signals.TryReadConnectionSignal(out _))
            {
            }

            if (await ReadCredentialsAsync(stoppingToken) is not { } credentials)
            {
                _connection.Status = TwitchConnectionStatus.NotConfigured;
                _failures = 0;

                await _signals.WaitForSettingsAsync(Timeout.InfiniteTimeSpan, stoppingToken);

                return;
            }

            _connection.Status = TwitchConnectionStatus.Connecting;

            if (await RunConnectionAsync(credentials, stoppingToken))
            {
                _failures = 0;

                return;
            }

            _connection.Status = TwitchConnectionStatus.Disconnected;
            delay = GetNextDelay();

            _logger.LogWarning("The connection to Twitch has ended; the next attempt follows in {Delay} seconds.", delay.TotalSeconds);
        }
        catch (TwitchCredentialsRejectedException)
        {
            // Twitch could reject valid credentials temporarily, so the attempts continue.
            _connection.Status = TwitchConnectionStatus.CredentialsRejected;
            delay = _options.MaximumReconnectDelay;

            _logger.LogWarning("Twitch rejected the credentials; the next attempt follows in {Delay} seconds or when the settings are saved.", delay.TotalSeconds);
        }
        catch (Exception exception) when (stoppingToken.IsCancellationRequested == false)
        {
            _connection.Status = TwitchConnectionStatus.Disconnected;
            delay = GetNextDelay();

            _logger.LogWarning(IsExpected(exception) ? null : exception,
                               "The connection to Twitch failed; the next attempt follows in {Delay} seconds: {Reason}",
                               delay.TotalSeconds,
                               exception.Message);
        }

        if (await _signals.WaitForSettingsAsync(delay, stoppingToken))
        {
            _failures = 0;
        }
    }

    /// <summary>
    /// Calculates the delay after a failed attempt
    /// </summary>
    /// <returns>Delay</returns>
    private TimeSpan GetNextDelay()
    {
        _failures++;

        return TwitchFailures.GetDelay(_options.MinimumReconnectDelay, _options.MaximumReconnectDelay, _failures);
    }

    /// <summary>
    /// Connects and receives events until the connection ends
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <param name="stoppingToken">Cancelled when the application stops</param>
    /// <returns><see langword="true"/> when other credentials were saved, <see langword="false"/> when the connection was lost or is not usable</returns>
    private async Task<bool> RunConnectionAsync(TwitchCredentials credentials, CancellationToken stoppingToken)
    {
        var reader = await EstablishAsync(credentials, null, null, stoppingToken);
        var startedAt = Stopwatch.GetTimestamp();

        try
        {
            Publish(credentials, reader);

            while (true)
            {
                await WaitForChangeAsync(reader, stoppingToken);

                if (reader.Completion.IsCompleted == false && reader.ReconnectAddress.IsCompleted)
                {
                    if (await ReplaceAsync(credentials, reader, stoppingToken) is { } replacement)
                    {
                        var replaced = reader;

                        reader = replacement;

                        await TakeOverAsync(credentials, replaced, replacement);
                    }
                }

                if (reader.Completion.IsCompleted)
                {
                    _logger.LogInformation("The Twitch session was closed: {CloseReason}", reader.CloseReason);

                    // Throws when the connection was lost or an event could not be stored.
                    await reader.Completion;

                    return false;
                }

                if (await ReadSignalsAsync(credentials, reader.SessionId, stoppingToken) is { } hasNewCredentials)
                {
                    return hasNewCredentials;
                }
            }
        }
        finally
        {
            _connection.Session?.End();

            if (Stopwatch.GetElapsedTime(startedAt) >= _options.StableSessionDuration)
            {
                _failures = 0;
            }

            await reader.DisposeAsync();
        }
    }

    /// <summary>
    /// Waits until the connection ends, Twitch asks for another one or there is a signal
    /// </summary>
    /// <param name="reader">Reader of the connection</param>
    /// <param name="stoppingToken">Cancelled when the application stops</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task WaitForChangeAsync(EventSubReader reader, CancellationToken stoppingToken)
    {
        using (var cancellation = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken))
        {
            var signal = _signals.WaitForConnectionSignalAsync(cancellation.Token);

            await Task.WhenAny(reader.Completion, reader.ReconnectAddress, signal);
            await cancellation.CancelAsync();
            await signal.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        stoppingToken.ThrowIfCancellationRequested();
    }

    /// <summary>
    /// Reads the signals from outside
    /// </summary>
    /// <param name="credentials">Credentials in use</param>
    /// <param name="sessionId">ID of the session that is assigned at the moment</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns><see langword="true"/> when other credentials were saved, <see langword="false"/> when the session is not usable, <see langword="null"/> to keep the connection</returns>
    private async Task<bool?> ReadSignalsAsync(TwitchCredentials credentials, string sessionId, CancellationToken cancellationToken)
    {
        while (_signals.TryReadConnectionSignal(out var unusableSessionId))
        {
            if (unusableSessionId == sessionId)
            {
                return false;
            }

            if (unusableSessionId == null && credentials.HasSameValues(await ReadCredentialsAsync(cancellationToken)) == false)
            {
                return true;
            }
        }

        return null;
    }

    /// <summary>
    /// Connects and assigns the new session to the conduit
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <param name="address">Address of a reconnect message, or <see langword="null"/> for a new session</param>
    /// <param name="conduitId">ID of the conduit in use, or <see langword="null"/> to look it up or create one</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Reader of the connection</returns>
    private async Task<EventSubReader> EstablishAsync(TwitchCredentials credentials, Uri? address, string? conduitId, CancellationToken cancellationToken)
    {
        // Twitch closes a session that is not used within ten seconds, so everything else is prepared before.
        conduitId ??= await PrepareConduitAsync(credentials, cancellationToken);

        var connection = new EventSubConnection(_options);

        try
        {
            await connection.ConnectAsync(address ?? _options.EventSubAddress, cancellationToken);
        }
        catch
        {
            connection.Dispose();

            throw;
        }

        var reader = new EventSubReader(connection, conduitId, _options.CloseTimeout, HandleAsync);

        try
        {
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                timeout.CancelAfter(_options.AssignmentTimeout);

                try
                {
                    await _apiClient.AssignSessionAsync(credentials, conduitId, reader.SessionId, timeout.Token);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested == false)
                {
                    throw new TimeoutException("The Twitch session was not assigned to the conduit in time.");
                }
            }

            if (reader.Completion.IsCompleted)
            {
                throw new IOException($"Twitch closed the session during its assignment: {reader.CloseReason}");
            }

            return reader;
        }
        catch
        {
            await reader.DisposeAsync();

            throw;
        }
    }

    /// <summary>
    /// Announces a new session
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <param name="reader">Reader of its connection</param>
    private void Publish(TwitchCredentials credentials, EventSubReader reader)
    {
        var session = new EventSubSession(reader.SessionId, reader.ConduitId, credentials.ClientId, _timeProvider.GetUtcNow());

        reader.Session = session;
        _connection.Session = session;
        _connection.Status = TwitchConnectionStatus.Connected;

        _logger.LogInformation("The Twitch session is assigned to the conduit.");

        _signals.RequestReconciliation();
    }

    /// <summary>
    /// Replaces a connection after a reconnect message while it still receives events
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <param name="reader">Reader of the connection</param>
    /// <param name="stoppingToken">Cancelled when the application stops</param>
    /// <returns>Reader of the new connection, or <see langword="null"/> when the connection ended before there was a new one</returns>
    private async Task<EventSubReader?> ReplaceAsync(TwitchCredentials credentials, EventSubReader reader, CancellationToken stoppingToken)
    {
        var address = await reader.ReconnectAddress;
        var conduitId = reader.ConduitId;
        var failures = 0;

        while (true)
        {
            try
            {
                return await EstablishAsync(credentials, address, conduitId, stoppingToken);
            }
            catch (Exception exception) when (stoppingToken.IsCancellationRequested == false)
            {
                _logger.LogWarning(IsExpected(exception) ? null : exception, "The Twitch session could not be moved to another connection: {Reason}", exception.Message);
            }

            // The address is only valid once, so a new session follows.
            address = null;
            conduitId = null;
            failures++;

            await Task.WhenAny(reader.Completion,
                               Task.Delay(TwitchFailures.GetDelay(_options.MinimumReconnectDelay, _options.MaximumReconnectDelay, failures), stoppingToken));

            stoppingToken.ThrowIfCancellationRequested();

            if (reader.Completion.IsCompleted)
            {
                return null;
            }
        }
    }

    /// <summary>
    /// Continues the session on another connection, or starts a new one when events could have been lost, and closes the previous connection
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <param name="replaced">Reader of the previous connection; it is disposed</param>
    /// <param name="replacement">Reader of the new connection</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task TakeOverAsync(TwitchCredentials credentials, EventSubReader replaced, EventSubReader replacement)
    {
        if (replaced.Session is not { } session || replaced.Completion.IsCompleted || replaced.ConduitId != replacement.ConduitId)
        {
            replaced.Session?.End();

            Publish(credentials, replacement);

            await replaced.DisposeAsync();

            return;
        }

        session.Continue(replacement.SessionId, _timeProvider.GetUtcNow());

        await replaced.DisposeAsync();

        if (await FindLossAsync(replaced) is { } loss)
        {
            _logger.LogWarning(IsExpected(loss) ? null : loss, "Not all events of the previous connection to Twitch were stored: {Reason}", loss.Message);

            session.End();

            Publish(credentials, replacement);

            return;
        }

        // Until now, a message of the new connection would have confirmed that the events before it are stored.
        replacement.Session = session;

        _logger.LogInformation("The Twitch session continues on another connection.");

        _signals.RequestReconciliation();
    }

    /// <summary>
    /// Handles a message
    /// </summary>
    /// <param name="reader">Reader of the connection</param>
    /// <param name="text">Text of the message</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task HandleAsync(EventSubReader reader, string text, CancellationToken cancellationToken)
    {
        var receivedAt = CreateReceiptTime();
        EventSubMessage message;

        try
        {
            message = EventSubMessage.Parse(text);
        }
        catch (JsonException exception)
        {
            _logger.LogWarning("A message of Twitch is not readable and is ignored: {Reason}", exception.Message);

            return;
        }

        switch (message.Metadata.MessageType)
        {
            case EventSubMessage.Notification:
                {
                    await StoreAsync(message.Metadata, text, receivedAt, cancellationToken);

                    _signals.NotifyEventStored();
                }
                break;

            case EventSubMessage.Revocation:
                {
                    _logger.LogWarning("Twitch revoked the subscription {Type}: {Reason}", message.Metadata.SubscriptionType, message.Payload?.Subscription?.Status);

                    // Twitch may still list the subscription as enabled.
                    _signals.RequestReconciliation(true);
                }
                break;

            case EventSubMessage.Reconnect when Uri.TryCreate(message.Payload?.Session?.ReconnectUrl, UriKind.Absolute, out var address):
                {
                    reader.RequestReconnect(address);
                }
                break;
        }

        // An event that could not be stored does not reach this line, so its session was not reliable at this time.
        reader.Session?.NoteMessage(receivedAt);
    }

    /// <summary>
    /// Creates a time that is later than the one of every earlier message, so that the order of the events is unambiguous
    /// </summary>
    /// <returns>Time with the precision of the database</returns>
    private DateTimeOffset CreateReceiptTime()
    {
        lock (_lock)
        {
            var ticks = _timeProvider.GetUtcNow().UtcTicks;

            _lastReceiptTicks = Math.Max(ticks - (ticks % TimeSpan.TicksPerMicrosecond), _lastReceiptTicks + TimeSpan.TicksPerMicrosecond);

            return new DateTimeOffset(_lastReceiptTicks, TimeSpan.Zero);
        }
    }

    /// <summary>
    /// Stores an event unless it was stored before
    /// </summary>
    /// <param name="metadata">Metadata of the message</param>
    /// <param name="text">Text of the message</param>
    /// <param name="receivedAt">Time of the receipt</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task StoreAsync(EventSubMetadata metadata, string text, DateTimeOffset receivedAt, CancellationToken cancellationToken)
    {
        await using (var scope = _scopeFactory.CreateAsyncScope())
        {
            // Two connections can deliver the same message at the same time.
            await scope.ServiceProvider.GetRequiredService<PenguDbContext>()
                                       .Database
                                       .ExecuteSqlAsync($"""
                                                         INSERT INTO "TwitchEvents" ("MessageId", "Type", "Content", "ReceivedAt")
                                                         VALUES ({metadata.MessageId}, {metadata.SubscriptionType ?? string.Empty}, {text}, {receivedAt})
                                                         ON CONFLICT DO NOTHING
                                                         """,
                                                        cancellationToken);
        }
    }

    /// <summary>
    /// Finds the stored conduit or creates one, and stores its ID
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>ID of the conduit</returns>
    private async Task<string> PrepareConduitAsync(TwitchCredentials credentials, CancellationToken cancellationToken)
    {
        var conduits = await _apiClient.GetConduitsAsync(credentials, cancellationToken);
        var storedId = await ReadConduitIdAsync(cancellationToken);
        EventSubConduit conduit;

        // Twitch may not list a conduit yet that was created just before.
        if (_createdConduit is { } created
            && created.ClientId == credentials.ClientId
            && (_timeProvider.GetUtcNow() - created.CreatedAt < _options.AnswerDelay || conduits.Any(entry => entry.Id == created.Id)))
        {
            conduit = created;
        }
        else if (conduits.Any(entry => entry.Id == storedId))
        {
            conduit = new EventSubConduit
                      {
                          Id = storedId!,
                          ClientId = credentials.ClientId
                      };
        }
        else
        {
            conduit = new EventSubConduit
                      {
                          Id = (await _apiClient.CreateConduitAsync(credentials, cancellationToken)).Id,
                          ClientId = credentials.ClientId,
                          CreatedAt = _timeProvider.GetUtcNow()
                      };

            // When storing the ID fails, the next attempt uses this conduit instead of creating another one.
            _createdConduit = conduit;

            _logger.LogInformation("A Twitch conduit was created.");
        }

        if (conduit.Id != storedId)
        {
            await SaveConduitIdAsync(conduit.Id, cancellationToken);
        }

        _connection.Conduit = conduit;

        return conduit.Id;
    }

    /// <summary>
    /// Reads the credentials
    /// </summary>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Credentials, or <see langword="null"/> when they are not complete</returns>
    private async Task<TwitchCredentials?> ReadCredentialsAsync(CancellationToken cancellationToken)
    {
        await using (var scope = _scopeFactory.CreateAsyncScope())
        {
            return await scope.ServiceProvider.GetRequiredService<TwitchSettingsService>()
                                              .GetCredentialsAsync(cancellationToken);
        }
    }

    /// <summary>
    /// Reads the stored ID of the conduit
    /// </summary>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>ID, or <see langword="null"/> when none is stored</returns>
    private async Task<string?> ReadConduitIdAsync(CancellationToken cancellationToken)
    {
        await using (var scope = _scopeFactory.CreateAsyncScope())
        {
            return await scope.ServiceProvider.GetRequiredService<PenguDbContext>()
                                              .Settings
                                              .Where(setting => setting.Key == ConduitIdKey)
                                              .Select(setting => setting.Value)
                                              .SingleOrDefaultAsync(cancellationToken);
        }
    }

    /// <summary>
    /// Stores the ID of the conduit
    /// </summary>
    /// <param name="conduitId">ID</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task SaveConduitIdAsync(string conduitId, CancellationToken cancellationToken)
    {
        await using (var scope = _scopeFactory.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<PenguDbContext>();

            if (await context.Settings.FindAsync([ConduitIdKey], cancellationToken) is { } setting)
            {
                setting.Value = conduitId;
            }
            else
            {
                context.Settings.Add(new Setting
                                     {
                                         Key = ConduitIdKey,
                                         Value = conduitId
                                     });
            }

            await context.SaveChangesAsync(cancellationToken);
        }
    }

    #endregion // Methods

    #region BackgroundService

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (stoppingToken.IsCancellationRequested == false)
        {
            await RunAttemptAsync(stoppingToken);
        }
    }

    #endregion // BackgroundService
}