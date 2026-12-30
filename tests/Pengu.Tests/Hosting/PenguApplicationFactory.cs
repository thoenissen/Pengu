using System.Net;

using Discord;
using Discord.WebSocket;

using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Mvc.Testing.Handlers;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

using Npgsql;

using Pengu.Features.Twitch;
using Pengu.Features.Twitch.EventSub;
using Pengu.Infrastructure.Access;
using Pengu.Infrastructure.Bot;
using Pengu.Infrastructure.Database;
using Pengu.Tests.Features.Twitch;
using Pengu.Tests.Infrastructure.Access;
using Pengu.Tests.Infrastructure.Bot;
using Pengu.Tests.Infrastructure.Database;

namespace Pengu.Tests.Hosting;

/// <summary>
/// Starts the application under test with a given connection string. Discord is always replaced by stubs below the real
/// clients, so that no test connects to it. Twitch is either replaced by a stub or not reachable.
/// </summary>
public sealed class PenguApplicationFactory : WebApplicationFactory<Program>
{
    #region Constants

    /// <summary>
    /// Connection string of a database that refuses every connection
    /// </summary>
    public const string UnreachableConnectionString = "Host=127.0.0.1;Port=1;Database=pengu;Username=pengu;Password=pengu";

    /// <summary>
    /// Token of the bot
    /// </summary>
    public const string Token = "placeholder.bot-token.not_a_secret";

    /// <summary>
    /// OAuth2 client secret
    /// </summary>
    public const string ClientSecret = "placeholder-client-secret";

    /// <summary>
    /// Address that refuses every connection
    /// </summary>
    private const string UnreachableAddress = "127.0.0.1:1";

    #endregion // Constants

    #region Fields

    /// <summary>
    /// Connection string of the database
    /// </summary>
    private readonly string _connectionString;

    /// <summary>
    /// Logger that replaces the one of the migration service
    /// </summary>
    private readonly ILogger<DatabaseMigrationService>? _migrationLogger;

    /// <summary>
    /// Value indicating whether the application starts without a database
    /// </summary>
    private readonly bool _withoutDatabase;

    /// <summary>
    /// Value indicating whether the application runs on Kestrel instead of the test server
    /// </summary>
    private bool _usesKestrel;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="PenguApplicationFactory"/> class
    /// </summary>
    /// <param name="connectionString">Connection string of the database</param>
    /// <param name="migrationLogger">Logger that replaces the one of the migration service</param>
    public PenguApplicationFactory(string connectionString, ILogger<DatabaseMigrationService>? migrationLogger = null)
        : this(connectionString, migrationLogger, false)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="PenguApplicationFactory"/> class
    /// </summary>
    /// <param name="connectionString">Connection string of the database</param>
    /// <param name="migrationLogger">Logger that replaces the one of the migration service</param>
    /// <param name="withoutDatabase">Value indicating whether the application starts without a database</param>
    private PenguApplicationFactory(string connectionString, ILogger<DatabaseMigrationService>? migrationLogger, bool withoutDatabase)
    {
        _connectionString = connectionString;
        _migrationLogger = migrationLogger;
        _withoutDatabase = withoutDatabase;
    }

    #endregion // Constructor

    #region Properties

    /// <summary>
    /// REST API of Discord
    /// </summary>
    public DiscordRestClientStub Discord { get; } = new();

    /// <summary>
    /// Gateway of Discord
    /// </summary>
    public DiscordGatewayStub Gateway { get; } = new();

    /// <summary>
    /// OAuth2 endpoints of Discord
    /// </summary>
    public DiscordOAuthStub OAuth { get; } = new();

    /// <summary>
    /// Value indicating whether the bot is started; has to be set before the application starts
    /// </summary>
    public bool RunsBot { get; set; }

    /// <summary>
    /// Changes the times of the permission check; has to be set before the application starts
    /// </summary>
    public Action<AccessOptions>? ConfigureAccess { get; set; }

    /// <summary>
    /// Clock of the application; has to be set before the application starts
    /// </summary>
    public TimeProvider? Clock { get; set; }

    /// <summary>
    /// Receives all log entries instead of the console; has to be set before the application starts
    /// </summary>
    public LogCollector? Logs { get; set; }

    /// <summary>
    /// Server that replaces Twitch, or <see langword="null"/> to prevent the application from connecting; has to be set before
    /// the application starts
    /// </summary>
    public TwitchServerStub? Twitch { get; set; }

    /// <summary>
    /// Changes the times of the connection to Twitch; has to be set before the application starts
    /// </summary>
    public Action<TwitchOptions>? ConfigureTwitch { get; set; }

    /// <summary>
    /// Fails commands of the database; has to be set before the application starts
    /// </summary>
    public DatabaseFailureInterceptor? DatabaseFailures { get; set; }

    #endregion // Properties

    #region Methods

    /// <summary>
    /// Creates an application that starts although its database is not reachable. It neither migrates the database nor
    /// stores its Data Protection keys there.
    /// </summary>
    /// <returns>Factory of the application</returns>
    public static PenguApplicationFactory CreateWithoutDatabase()
    {
        return new PenguApplicationFactory(UnreachableConnectionString, null, true);
    }

    /// <summary>
    /// Extracts the state that the application passes to Discord and expects back
    /// </summary>
    /// <param name="response">Redirect to Discord</param>
    /// <returns>State</returns>
    public static string GetState(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.StartsWith("https://discord.com/oauth2/authorize?", response.Headers.Location?.OriginalString, StringComparison.Ordinal);

        return QueryHelpers.ParseQuery(response.Headers.Location!.Query)["state"].ToString();
    }

    /// <summary>
    /// Signs a user in with an existing client
    /// </summary>
    /// <param name="client">Client created by <see cref="CreateBrowserAsync"/></param>
    /// <param name="userId">ID of the user</param>
    /// <param name="address">Address that starts the sign-in</param>
    /// <returns>Address to which the user is redirected after the sign-in</returns>
    public static async Task<string?> SignInAsync(HttpClient client, ulong userId, string address)
    {
        string state;

        using (var response = await client.GetAsync(address, TestContext.Current.CancellationToken))
        {
            state = GetState(response);
        }

        using (var response = await client.GetAsync($"{AccessEndpoints.CallbackPath}?code={userId}&state={Uri.EscapeDataString(state)}", TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

            return response.Headers.Location?.OriginalString;
        }
    }

    /// <summary>
    /// Starts the application on Kestrel with a free port instead of the test server
    /// </summary>
    public void StartOnKestrel()
    {
        _usesKestrel = true;

        UseKestrel(0);
        StartServer();
    }

    /// <summary>
    /// Creates a client that keeps cookies and does not follow redirects, and logs the Discord client in
    /// </summary>
    /// <param name="cookies">Holds the cookies</param>
    /// <returns>Client of the application</returns>
    public async Task<HttpClient> CreateBrowserAsync(CookieContainer? cookies = null)
    {
        cookies ??= new CookieContainer();

        // For Kestrel, the default client follows redirects, which would lead it to the real Discord.
        var client = _usesKestrel
                         ? new HttpClient(new SocketsHttpHandler
                                          {
                                              AllowAutoRedirect = false,
                                              CookieContainer = cookies,
                                              UseProxy = false
                                          })
                           {
                               BaseAddress = ClientOptions.BaseAddress
                           }
                         : CreateDefaultClient(new CookieContainerHandler(cookies));
        var discord = Services.GetRequiredService<DiscordSocketClient>();

        if (RunsBot == false && discord.LoginState == LoginState.LoggedOut)
        {
            await discord.LoginAsync(TokenType.Bot, Token);
        }

        return client;
    }

    /// <summary>
    /// Waits until the running bot has received the server, which it does in the background
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    public Task WaitForServerAsync()
    {
        return TwitchApplication.WaitAsync(() => Services.GetRequiredService<ServerDirectoryProvider>().GetDirectory() != null, "received server");
    }

    /// <summary>
    /// Waits until the running bot can send messages, which can be a moment after it has received the server
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    public Task WaitForSenderAsync()
    {
        return TwitchApplication.WaitAsync(() => Services.GetRequiredService<ServerMessageSender>().CheckChannel(DiscordStubServer.GeneralId) == null, "bot that can send messages");
    }

    /// <summary>
    /// Signs a user in
    /// </summary>
    /// <param name="userId">ID of the user</param>
    /// <param name="cookies">Holds the cookies</param>
    /// <returns>Client of the application that sends the cookie of the user</returns>
    public async Task<HttpClient> SignInAsync(ulong userId, CookieContainer? cookies = null)
    {
        var client = await CreateBrowserAsync(cookies);

        Assert.Equal("/", await SignInAsync(client, userId, AccessEndpoints.DiscordSignInPath));

        return client;
    }

    /// <summary>
    /// Leads the application to the stub of Twitch, or prevents it from connecting
    /// </summary>
    /// <param name="services">Services of the application</param>
    private void ReplaceTwitch(IServiceCollection services)
    {
        if (Twitch != null)
        {
            services.Configure<TwitchOptions>(Twitch.Configure);
        }
        else
        {
            services.Remove(services.Single(service => service.ImplementationType == typeof(EventSubService)));
            services.Remove(services.Single(service => service.ImplementationType == typeof(TwitchEventService)));
            services.Configure<TwitchOptions>(options =>
                                              {
                                                  options.TokenAddress = new Uri($"http://{UnreachableAddress}/token");
                                                  options.ApiAddress = new Uri($"http://{UnreachableAddress}/");
                                                  options.EventSubAddress = new Uri($"ws://{UnreachableAddress}/");
                                                  options.PreviewAddress = new Uri($"http://{UnreachableAddress}/");
                                              });
        }

        if (ConfigureTwitch != null)
        {
            services.Configure(ConfigureTwitch);
        }
    }

    #endregion // Methods

    #region WebApplicationFactory

    /// <inheritdoc/>
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting($"ConnectionStrings:{DatabaseOptions.ConnectionStringName}", _connectionString);
        builder.UseSetting(DiscordOptions.TokenKey, Token);
        builder.UseSetting(DiscordOptions.ServerIdKey, $"{DiscordRestClientStub.ServerId}");
        builder.UseSetting(DiscordOptions.ClientSecretKey, ClientSecret);

        builder.ConfigureTestServices(services =>
                                      {
                                          if (_migrationLogger != null)
                                          {
                                              services.AddSingleton(_migrationLogger);
                                          }

                                          if (_withoutDatabase)
                                          {
                                              services.Remove(services.Single(service => service.ImplementationType == typeof(DatabaseMigrationService)));
                                              services.AddDataProtection()
                                                      .UseEphemeralDataProtectionProvider();
                                          }

                                          services.AddSingleton(new DiscordSocketConfig
                                                                {
                                                                    GatewayIntents = GatewayIntents.Guilds,
                                                                    LogLevel = LogSeverity.Debug,
                                                                    RestClientProvider = _ => Discord,
                                                                    WebSocketProvider = () => Gateway
                                                                });
                                          services.Configure<OAuthOptions>(DiscordAuthenticationHandler.SchemeName, options => options.Backchannel = new HttpClient(OAuth));

                                          if (RunsBot == false)
                                          {
                                              services.Remove(services.Single(service => service.ImplementationType == typeof(BotService)));
                                          }

                                          ReplaceTwitch(services);

                                          if (DatabaseFailures != null)
                                          {
                                              services.ConfigureDbContext<PenguDbContext>(options => options.AddInterceptors(DatabaseFailures));
                                          }

                                          if (ConfigureAccess != null)
                                          {
                                              services.Configure(ConfigureAccess);
                                          }

                                          if (Clock != null)
                                          {
                                              services.AddSingleton(Clock);
                                          }

                                          if (Logs != null)
                                          {
                                              services.RemoveAll<ILoggerProvider>();
                                              services.AddSingleton<ILoggerProvider>(Logs);
                                              services.PostConfigure<LoggerFilterOptions>(options =>
                                                                                          {
                                                                                              options.MinLevel = LogLevel.Trace;
                                                                                              options.Rules.Clear();
                                                                                          });
                                          }
                                      });
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        // Every database has connection pools of its own, which would keep their connections for minutes after the test.
        // The server allows only 100 connections.
        NpgsqlConnection.ClearAllPools();
    }

    #endregion // WebApplicationFactory
}