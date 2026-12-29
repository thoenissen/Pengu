using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;

using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

using Npgsql;

using Pengu.Infrastructure.Database;

namespace Pengu.Features.Twitch;

/// <summary>
/// Reads and saves the credentials of the Twitch application
/// </summary>
/// <remarks>
/// Every call reads the database, so saved settings apply without a restart. A stored client secret that cannot be decrypted
/// counts as not set.
/// </remarks>
public sealed class TwitchSettingsService
{
    #region Constants

    /// <summary>
    /// Key of the client ID
    /// </summary>
    public const string ClientIdKey = "Twitch.ClientId";

    /// <summary>
    /// Key of the client secret
    /// </summary>
    public const string ClientSecretKey = "Twitch.ClientSecret";

    #endregion // Constants

    #region Fields

    /// <summary>
    /// Database
    /// </summary>
    private readonly PenguDbContext _context;

    /// <summary>
    /// Encrypts and decrypts the client secret
    /// </summary>
    private readonly IDataProtector _protector;

    /// <summary>
    /// Announces saved settings
    /// </summary>
    private readonly TwitchSignals _signals;

    /// <summary>
    /// Logger
    /// </summary>
    private readonly ILogger<TwitchSettingsService> _logger;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchSettingsService"/> class
    /// </summary>
    /// <param name="context">Database</param>
    /// <param name="dataProtectionProvider">Creates the protector of the client secret</param>
    /// <param name="signals">Announces saved settings</param>
    /// <param name="logger">Logger</param>
    public TwitchSettingsService(PenguDbContext context, IDataProtectionProvider dataProtectionProvider, TwitchSignals signals, ILogger<TwitchSettingsService> logger)
    {
        _context = context;
        _signals = signals;
        _logger = logger;

        // The key is a part of the purpose, so an encrypted value cannot be moved to another setting.
        _protector = dataProtectionProvider.CreateProtector("Pengu.Settings", ClientSecretKey);
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// Reads the settings without revealing the client secret
    /// </summary>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Settings that may be shown</returns>
    public async Task<TwitchSettingsStatus> GetStatusAsync(CancellationToken cancellationToken)
    {
        var values = await ReadValuesAsync(cancellationToken);

        return new TwitchSettingsStatus
               {
                   ClientId = values.GetValueOrDefault(ClientIdKey),
                   IsClientSecretSet = TryUnprotect(values.GetValueOrDefault(ClientSecretKey), out _)
               };
    }

    /// <summary>
    /// Reads the credentials
    /// </summary>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Credentials, or <see langword="null"/> when they are not complete</returns>
    public async Task<TwitchCredentials?> GetCredentialsAsync(CancellationToken cancellationToken)
    {
        var values = await ReadValuesAsync(cancellationToken);

        if (values.TryGetValue(ClientIdKey, out var clientId) == false
            || TryUnprotect(values.GetValueOrDefault(ClientSecretKey), out var clientSecret) == false)
        {
            return null;
        }

        return new TwitchCredentials
               {
                   ClientId = clientId,
                   ClientSecret = clientSecret
               };
    }

    /// <summary>
    /// Saves the settings. When a value is missing, nothing is saved.
    /// </summary>
    /// <param name="clientId">Client ID</param>
    /// <param name="clientSecret">Client secret; without one the stored client secret is kept</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns><see cref="TwitchSettingsErrors.None"/> when the settings were saved, otherwise what is missing</returns>
    public async Task<TwitchSettingsErrors> SaveAsync(string? clientId, string? clientSecret, CancellationToken cancellationToken)
    {
        var settings = await QuerySettings().ToDictionaryAsync(setting => setting.Key, cancellationToken);
        var errors = TwitchSettingsErrors.None;

        if (string.IsNullOrWhiteSpace(clientId))
        {
            errors |= TwitchSettingsErrors.MissingClientId;
        }

        if (string.IsNullOrWhiteSpace(clientSecret) && TryUnprotect(settings.GetValueOrDefault(ClientSecretKey)?.Value, out _) == false)
        {
            errors |= TwitchSettingsErrors.MissingClientSecret;
        }

        if (errors != TwitchSettingsErrors.None)
        {
            return errors;
        }

        SetValue(settings, ClientIdKey, clientId!.Trim());

        if (string.IsNullOrWhiteSpace(clientSecret) == false)
        {
            SetValue(settings, ClientSecretKey, _protector.Protect(clientSecret.Trim()));
        }

        await _context.SaveChangesAsync(cancellationToken);

        _signals.NotifySettingsSaved();

        return TwitchSettingsErrors.None;
    }

    /// <summary>
    /// Checks whether a failure of the database prevented reading the keys
    /// </summary>
    /// <param name="exception">Exception of the decryption</param>
    /// <returns><see langword="true"/> when the database caused the exception</returns>
    private static bool IsCausedByDatabase(Exception exception)
    {
        for (var current = exception.InnerException; current != null; current = current.InnerException)
        {
            if (current is NpgsqlException)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Decrypts the client secret
    /// </summary>
    /// <param name="protectedClientSecret">Stored value</param>
    /// <param name="clientSecret">Client secret in plain text</param>
    /// <returns><see langword="true"/> when a client secret is stored and can be decrypted</returns>
    private bool TryUnprotect(string? protectedClientSecret, [NotNullWhen(true)] out string? clientSecret)
    {
        clientSecret = null;

        if (protectedClientSecret == null)
        {
            return false;
        }

        try
        {
            clientSecret = _protector.Unprotect(protectedClientSecret);

            return true;
        }
        catch (CryptographicException exception) when (IsCausedByDatabase(exception) == false)
        {
            // The keys are in the same database. When reading them fails, the value itself can still be valid.
            _logger.LogWarning("The stored Twitch client secret cannot be decrypted and counts as not set: {Reason}", exception.Message);

            return false;
        }
    }

    /// <summary>
    /// Creates the query for the settings of this service
    /// </summary>
    /// <returns>Query</returns>
    private IQueryable<Setting> QuerySettings()
    {
        return _context.Settings.Where(setting => setting.Key == ClientIdKey || setting.Key == ClientSecretKey);
    }

    /// <summary>
    /// Reads the stored values
    /// </summary>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Values by their key; the client secret is encrypted</returns>
    private Task<Dictionary<string, string>> ReadValuesAsync(CancellationToken cancellationToken)
    {
        return QuerySettings().AsNoTracking()
                              .ToDictionaryAsync(setting => setting.Key, setting => setting.Value, cancellationToken);
    }

    /// <summary>
    /// Changes a setting or adds it when it is not stored yet
    /// </summary>
    /// <param name="settings">Stored settings by their key</param>
    /// <param name="key">Key</param>
    /// <param name="value">Value</param>
    private void SetValue(Dictionary<string, Setting> settings, string key, string value)
    {
        if (settings.TryGetValue(key, out var setting))
        {
            setting.Value = value;
        }
        else
        {
            _context.Settings.Add(new Setting
                                  {
                                      Key = key,
                                      Value = value
                                  });
        }
    }

    #endregion // Methods
}