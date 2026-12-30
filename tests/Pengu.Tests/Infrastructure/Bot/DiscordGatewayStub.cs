using System.Text.Json;

using Discord;
using Discord.Net.WebSockets;

namespace Pengu.Tests.Infrastructure.Bot;

/// <summary>
/// Replaces the gateway of Discord below the real client. By default the client becomes ready without any server.
/// </summary>
public sealed class DiscordGatewayStub : IWebSocketClient
{
    #region Properties

    /// <summary>
    /// Server that the client receives, or <see langword="null"/> for none; has to be set before the client connects
    /// </summary>
    public DiscordStubServer? Server { get; set; }

    /// <summary>
    /// Value indicating whether the server is only announced as unavailable, so that the client does not receive its content; has
    /// to be set before the client connects
    /// </summary>
    public bool HoldsServerBack { get; set; }

    #endregion // Properties

    #region Methods

    /// <summary>
    /// Sends the interaction of a user who executes <c>/ping</c>
    /// </summary>
    /// <param name="serverId">ID of the server, or <see langword="null"/> for a direct message</param>
    /// <param name="token">Token of the interaction</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    public async Task SendPingAsync(ulong? serverId, string token)
    {
        // Discord.Net refuses to answer an interaction whose ID is older than three seconds.
        var id = SnowflakeUtils.ToSnowflake(DateTimeOffset.UtcNow);
        var user = DiscordRestClientStub.CreateUser(DiscordRestClientStub.MemberId);
        var origin = serverId == null
                         ? $$""" "user":{{user}} """
                         : $$""" "guild_id":"{{serverId}}","member":{"user":{{user}},"roles":[],"joined_at":"2024-01-01T00:00:00+00:00","deaf":false,"mute":false,"flags":0} """;

        await SendEventAsync("INTERACTION_CREATE",
                             $$"""{"id":"{{id}}","application_id":"{{DiscordRestClientStub.ApplicationId}}","type":2,"token":"{{token}}","version":1,"channel_id":"700000000000000031",{{origin}},"data":{"id":"700000000000000032","name":"ping","type":1},"app_permissions":"0","entitlements":[],"authorizing_integration_owners":{},"attachment_size_limit":0}""");
    }

    /// <summary>
    /// Deletes a text channel of the server
    /// </summary>
    /// <param name="channelId">ID of the channel</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    public Task DeleteChannelAsync(ulong channelId)
    {
        return SendEventAsync("CHANNEL_DELETE",
                              $$"""{"id":"{{channelId}}","guild_id":"{{DiscordRestClientStub.ServerId}}","type":0,"name":"deleted","position":0,"permission_overwrites":[]}""");
    }

    /// <summary>
    /// Removes the bot from the server, or makes the server unavailable
    /// </summary>
    /// <param name="isOutage">Value indicating whether the server is only unavailable</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    public Task RemoveServerAsync(bool isOutage)
    {
        return SendEventAsync("GUILD_DELETE",
                              isOutage
                                  ? $$"""{"id":"{{DiscordRestClientStub.ServerId}}","unavailable":true}"""
                                  : $$"""{"id":"{{DiscordRestClientStub.ServerId}}"}""");
    }

    /// <summary>
    /// Adds the bot to the server again
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    public Task AddServerAsync()
    {
        // With this value the client only updates a server that it knows already.
        return SendEventAsync("GUILD_CREATE", Server!.CreateContent().Replace("\"unavailable\":false,", string.Empty, StringComparison.Ordinal));
    }

    /// <summary>
    /// Sends an event
    /// </summary>
    /// <param name="type">Type of the event</param>
    /// <param name="data">JSON of the event</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private Task SendEventAsync(string type, string data)
    {
        return SendTextAsync($$"""{"op":0,"s":1,"t":"{{type}}","d":{{data}}}""");
    }

    /// <summary>
    /// Sends a message to the client
    /// </summary>
    /// <param name="text">JSON of the message</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private Task SendTextAsync(string text)
    {
        return TextMessage?.Invoke(text) ?? Task.CompletedTask;
    }

    /// <summary>
    /// Makes the client ready and sends the server, which is announced as unavailable before
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task SendReadyAsync()
    {
        var servers = Server == null
                          ? string.Empty
                          : $$"""{"id":"{{DiscordRestClientStub.ServerId}}","unavailable":true}""";

        await SendEventAsync("READY",
                             $$"""{"v":10,"user":{{DiscordRestClientStub.CreateUser(DiscordRestClientStub.ApplicationId)}},"session_id":"session","resume_gateway_url":"wss://gateway.example.com","guilds":[{{servers}}],"private_channels":[],"relationships":[],"application":{"id":"{{DiscordRestClientStub.ApplicationId}}","flags":0} }""");

        if (Server != null && HoldsServerBack == false)
        {
            await SendEventAsync("GUILD_CREATE", Server.CreateContent());
        }
    }

    /// <summary>
    /// Answers a message of the client
    /// </summary>
    /// <param name="operation">Operation of the message</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private Task AnswerAsync(int operation)
    {
        return operation switch
               {
                   1 => SendTextAsync("""{"op":11}"""),
                   2 => SendReadyAsync(),
                   _ => Task.CompletedTask
               };
    }

    #endregion // Methods

    #region IWebSocketClient

    /// <inheritdoc/>
    public event Func<byte[], int, int, Task>? BinaryMessage
    {
        add
        {
            // The stub only sends text.
        }
        remove
        {
            // The stub only sends text.
        }
    }

    /// <inheritdoc/>
    public event Func<string, Task>? TextMessage;

    /// <inheritdoc/>
    public event Func<Exception, Task>? Closed
    {
        add
        {
            // The stub never closes the connection.
        }
        remove
        {
            // The stub never closes the connection.
        }
    }

    /// <inheritdoc/>
    public void SetHeader(string key, string value)
    {
    }

    /// <inheritdoc/>
    public void SetCancelToken(CancellationToken cancelToken)
    {
    }

    /// <inheritdoc/>
    public Task ConnectAsync(string host)
    {
        // The client only processes messages after this method has returned.
        _ = Task.Run(() => SendTextAsync("""{"op":10,"d":{"heartbeat_interval":41250}}"""));

        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task DisconnectAsync(int closeCode = 1000)
    {
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task SendAsync(byte[] data, int index, int count, bool isText)
    {
        using (var message = JsonDocument.Parse(data.AsMemory(index, count)))
        {
            var operation = message.RootElement.GetProperty("op").GetInt32();

            _ = Task.Run(() => AnswerAsync(operation));
        }

        return Task.CompletedTask;
    }

    #endregion // IWebSocketClient

    #region IDisposable

    /// <inheritdoc/>
    public void Dispose()
    {
    }

    #endregion // IDisposable
}