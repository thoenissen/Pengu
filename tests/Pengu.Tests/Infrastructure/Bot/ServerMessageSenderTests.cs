using System.Diagnostics;
using System.Net;
using System.Text.Json;

using Discord;
using Discord.WebSocket;

using Microsoft.Extensions.DependencyInjection;

using Pengu.Infrastructure.Bot;
using Pengu.Tests.Features.Twitch;
using Pengu.Tests.Hosting;

namespace Pengu.Tests.Infrastructure.Bot;

/// <summary>
/// Tests <see cref="ServerMessageSender"/> with the real Discord client against a replaced gateway and REST API
/// </summary>
public sealed class ServerMessageSenderTests : IAsyncDisposable
{
    #region Constants

    /// <summary>
    /// Error for a bot without a connection
    /// </summary>
    private const string NotConnectedError = "The bot is not connected to Discord.";

    /// <summary>
    /// Error for a Discord that does not accept requests at the moment
    /// </summary>
    private const string NotReachableError = "Discord is not reachable.";

    /// <summary>
    /// Error for a missing channel
    /// </summary>
    private const string MissingChannelError = "The Discord channel does not exist anymore.";

    /// <summary>
    /// ID of an existing message
    /// </summary>
    private const ulong MessageId = 700000000000000900;

    #endregion // Constants

    #region Fields

    /// <summary>
    /// Longest duration of a request
    /// </summary>
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Factory of the application under test
    /// </summary>
    private readonly PenguApplicationFactory _factory;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="ServerMessageSenderTests"/> class
    /// </summary>
    public ServerMessageSenderTests()
    {
        _factory = PenguApplicationFactory.CreateWithoutDatabase();
        _factory.RunsBot = true;
        _factory.Gateway.Server = new DiscordStubServer();
    }

    #endregion // Constructor

    #region Properties

    /// <summary>
    /// Sender under test
    /// </summary>
    private ServerMessageSender Sender => _factory.Services.GetRequiredService<ServerMessageSender>();

    #endregion // Properties

    #region Methods

    /// <summary>
    /// A message is sent with one request that marks it as Components V2 and restricts the mentions
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task MessageIsSent()
    {
        await _factory.WaitForSenderAsync();

        var result = await SendAsync();

        Assert.Equal((ServerMessageStatus.Sent, DiscordStubServer.GeneralId, _factory.Discord.LastMessageId, null), (result.Status, result.ChannelId, result.MessageId, result.Error));

        var request = Assert.Single(_factory.Discord.Messages);

        Assert.StartsWith($"channels/{DiscordStubServer.GeneralId}/messages", request.Endpoint, StringComparison.Ordinal);

        using (var content = JsonDocument.Parse(request.Content!))
        {
            Assert.Equal((int)MessageFlags.ComponentsV2, content.RootElement.GetProperty("flags").GetInt32());
            Assert.Equal("Text", content.RootElement.GetProperty("components")[0].GetProperty("content").GetString());
            Assert.Equal("[]", content.RootElement.GetProperty("allowed_mentions").GetProperty("parse").GetRawText());
        }
    }

    /// <summary>
    /// An answer of Discord that is a failure decides whether the message can exist. The request is never repeated.
    /// </summary>
    /// <param name="httpStatus">Status of the answer</param>
    /// <param name="code">Error code of Discord</param>
    /// <param name="status">Expected status</param>
    /// <param name="error">Expected error</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(HttpStatusCode.Forbidden, 50001, ServerMessageStatus.Rejected, "The bot lacks the permission View Channel in the Discord channel.")]
    [InlineData(HttpStatusCode.Forbidden, 50013, ServerMessageStatus.Rejected, "The bot lacks the permission Send Messages in the Discord channel.")]
    [InlineData(HttpStatusCode.NotFound, 10003, ServerMessageStatus.Rejected, MissingChannelError)]
    [InlineData(HttpStatusCode.BadRequest, 50035, ServerMessageStatus.Rejected, "Discord rejected the message: Simulated reason")]
    [InlineData(HttpStatusCode.InternalServerError, 0, ServerMessageStatus.Unknown, ServerMessageSender.UnknownOutcomeError)]
    [InlineData(HttpStatusCode.BadGateway, 0, ServerMessageStatus.Unknown, ServerMessageSender.UnknownOutcomeError)]
    public async Task FailedAnswerIsClassified(HttpStatusCode httpStatus, int code, ServerMessageStatus status, string error)
    {
        await _factory.WaitForSenderAsync();

        _factory.Discord.FailMessages(DiscordStubServer.GeneralId, httpStatus, code, "Simulated reason");

        AssertFailure(status, error, await SendAsync());
        Assert.Equal(1, _factory.Discord.CountMessageRequests());
    }

    /// <summary>
    /// Without an answer, only a failure before the request was sent proves that there is no message
    /// </summary>
    /// <param name="requestError">Reason of the failure</param>
    /// <param name="status">Expected status</param>
    /// <param name="error">Expected error</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(HttpRequestError.NameResolutionError, ServerMessageStatus.NotAvailable, NotReachableError)]
    [InlineData(HttpRequestError.ConnectionError, ServerMessageStatus.NotAvailable, NotReachableError)]
    [InlineData(HttpRequestError.SecureConnectionError, ServerMessageStatus.NotAvailable, NotReachableError)]
    [InlineData(HttpRequestError.ProxyTunnelError, ServerMessageStatus.NotAvailable, NotReachableError)]
    [InlineData(HttpRequestError.ResponseEnded, ServerMessageStatus.Unknown, ServerMessageSender.UnknownOutcomeError)]
    [InlineData(HttpRequestError.Unknown, ServerMessageStatus.Unknown, ServerMessageSender.UnknownOutcomeError)]
    public async Task MissingAnswerIsClassified(HttpRequestError requestError, ServerMessageStatus status, string error)
    {
        await _factory.WaitForSenderAsync();

        _factory.Discord.FailMessages(DiscordStubServer.GeneralId, new HttpRequestException(requestError, "Simulated failure"));

        AssertFailure(status, error, await SendAsync());
        Assert.Equal(1, _factory.Discord.CountMessageRequests());
    }

    /// <summary>
    /// A request that is not answered in time can have created the message
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task TimeoutIsUnknown()
    {
        await _factory.WaitForSenderAsync();

        _factory.Discord.IsUnresponsive = true;

        AssertFailure(ServerMessageStatus.Unknown, ServerMessageSender.UnknownOutcomeError, await SendAsync(timeout: TimeSpan.FromMilliseconds(100)));
        Assert.Equal(1, _factory.Discord.CountMessageRequests());
    }

    /// <summary>
    /// A rate limit fails at once instead of ending in the timeout, which would look like an unknown outcome
    /// </summary>
    /// <param name="isKnownBefore">Value indicating whether the previous message used the limit up; otherwise Discord rejects the request</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RateLimitIsNotAvailable(bool isKnownBefore)
    {
        await _factory.WaitForSenderAsync();

        if (isKnownBefore)
        {
            _factory.Discord.MessageHeaders = new Dictionary<string, string>
                                              {
                                                  ["X-RateLimit-Limit"] = "5",
                                                  ["X-RateLimit-Remaining"] = "0",
                                                  ["X-RateLimit-Reset"] = $"{DateTimeOffset.UtcNow.AddSeconds(30).ToUnixTimeSeconds()}",
                                                  ["X-RateLimit-Reset-After"] = "30",
                                                  ["X-RateLimit-Bucket"] = "bucket"
                                              };

            Assert.Equal(ServerMessageStatus.Sent, (await SendAsync()).Status);
        }
        else
        {
            _factory.Discord.LimitMessages(DiscordStubServer.GeneralId, 30);
        }

        var start = Stopwatch.GetTimestamp();

        AssertFailure(ServerMessageStatus.NotAvailable, NotReachableError, await SendAsync());
        Assert.True(Stopwatch.GetElapsedTime(start) < _timeout / 2);

        // Either the previous message or the rejected one; the limit that is known causes no request.
        Assert.Equal(1, _factory.Discord.CountMessageRequests());
    }

    /// <summary>
    /// The state of the server decides without a request whether waiting helps
    /// </summary>
    /// <param name="state">State of the server</param>
    /// <param name="status">Expected status</param>
    /// <param name="error">Expected error</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData("never joined", ServerMessageStatus.Rejected, "The bot is not a member of the server.")]
    [InlineData("removed", ServerMessageStatus.Rejected, "The bot is not a member of the server.")]
    [InlineData("without content", ServerMessageStatus.NotAvailable, NotConnectedError)]
    [InlineData("outage", ServerMessageStatus.NotAvailable, NotReachableError)]
    public async Task ServerStateDecides(string state, ServerMessageStatus status, string error)
    {
        switch (state)
        {
            case "never joined":
                {
                    _factory.Gateway.Server = null;

                    await TwitchApplication.WaitAsync(() => _factory.Services.GetRequiredService<DiscordSocketClient>().ConnectionState == ConnectionState.Connected, "connected bot");
                }
                break;

            case "without content":
                {
                    _factory.Gateway.HoldsServerBack = true;

                    await TwitchApplication.WaitAsync(() => _factory.Services.GetRequiredService<DiscordSocketClient>().ConnectionState == ConnectionState.Connected, "connected bot");
                }
                break;

            default:
                {
                    await _factory.WaitForSenderAsync();
                    await _factory.Gateway.RemoveServerAsync(state == "outage");
                    await TwitchApplication.WaitAsync(() => Sender.CheckChannel(DiscordStubServer.GeneralId) != null, "changed state");
                }
                break;
        }

        AssertFailure(status, error, Sender.CheckChannel(DiscordStubServer.GeneralId));
        AssertFailure(status, error, await SendAsync());
        Assert.Equal(0, _factory.Discord.CountMessageRequests());
    }

    /// <summary>
    /// A channel that does not belong to the server is not used, although the bot could send messages to it
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task ChannelOutsideServerIsRejected()
    {
        await _factory.WaitForSenderAsync();

        AssertFailure(ServerMessageStatus.Rejected, MissingChannelError, await SendAsync(700000000000000098));
        Assert.Equal(0, _factory.Discord.CountMessageRequests());
    }

    /// <summary>
    /// Without a connection nothing is requested, although the server is still known
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task LostConnectionIsNotAvailable()
    {
        await _factory.WaitForSenderAsync();

        var client = _factory.Services.GetRequiredService<DiscordSocketClient>();

        await client.StopAsync();

        Assert.NotNull(client.GetGuild(DiscordRestClientStub.ServerId));
        AssertFailure(ServerMessageStatus.NotAvailable, NotConnectedError, await SendAsync());
        Assert.Equal(0, _factory.Discord.CountMessageRequests());
    }

    /// <summary>
    /// A message is changed with one request that keeps it as Components V2 and restricts the mentions, without reading it before
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task MessageIsEdited()
    {
        await _factory.WaitForSenderAsync();

        var result = await EditAsync();

        Assert.Equal((ServerMessageStatus.Sent, DiscordStubServer.GeneralId, MessageId, null), (result.Status, result.ChannelId, result.MessageId, result.Error));

        var request = Assert.Single(_factory.Discord.Requests, request => request.Endpoint.Contains("/messages", StringComparison.Ordinal));

        Assert.Equal("PATCH", request.Method);
        Assert.StartsWith($"channels/{DiscordStubServer.GeneralId}/messages/{MessageId}", request.Endpoint, StringComparison.Ordinal);

        using (var content = JsonDocument.Parse(request.Content!))
        {
            Assert.Equal((int)MessageFlags.ComponentsV2, content.RootElement.GetProperty("flags").GetInt32());
            Assert.Equal("Text", content.RootElement.GetProperty("components")[0].GetProperty("content").GetString());
            Assert.Equal("[]", content.RootElement.GetProperty("allowed_mentions").GetProperty("parse").GetRawText());
        }
    }

    /// <summary>
    /// A failed change tells whether the message still exists and whether it can have been changed. The request is never repeated.
    /// </summary>
    /// <param name="httpStatus">Status of the answer</param>
    /// <param name="code">Error code of Discord</param>
    /// <param name="status">Expected status</param>
    /// <param name="error">Expected error</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(HttpStatusCode.NotFound, 10008, ServerMessageStatus.Missing, "The message does not exist anymore.")]
    [InlineData(HttpStatusCode.NotFound, 10003, ServerMessageStatus.Missing, MissingChannelError)]
    [InlineData(HttpStatusCode.Forbidden, 50001, ServerMessageStatus.Rejected, "The bot lacks the permission View Channel in the Discord channel.")]
    [InlineData(HttpStatusCode.BadRequest, 50035, ServerMessageStatus.Rejected, "Discord rejected the message: Simulated reason")]
    [InlineData(HttpStatusCode.InternalServerError, 0, ServerMessageStatus.Unknown, "Discord did not confirm the change of the message.")]
    public async Task FailedEditIsClassified(HttpStatusCode httpStatus, int code, ServerMessageStatus status, string error)
    {
        await _factory.WaitForSenderAsync();

        _factory.Discord.FailEdits(DiscordStubServer.GeneralId, httpStatus, code, "Simulated reason");

        AssertFailure(status, error, await EditAsync());
        Assert.Equal(1, _factory.Discord.CountEditRequests());
    }

    /// <summary>
    /// A rate limit and a missing connection leave the message unchanged and pass by themselves
    /// </summary>
    /// <param name="isRateLimit">Value indicating whether a rate limit prevents the change; otherwise there is no connection</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PreventedEditIsNotAvailable(bool isRateLimit)
    {
        await _factory.WaitForSenderAsync();

        if (isRateLimit)
        {
            _factory.Discord.LimitEdits(DiscordStubServer.GeneralId, 30);
        }
        else
        {
            _factory.Discord.DisconnectEdits(DiscordStubServer.GeneralId);
        }

        AssertFailure(ServerMessageStatus.NotAvailable, NotReachableError, await EditAsync());
        Assert.Equal(1, _factory.Discord.CountEditRequests());
    }

    /// <summary>
    /// A channel that does not exist anymore took its messages with it, while a new message for it is rejected
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task EditInMissingChannelIsMissing()
    {
        const ulong missingChannelId = 700000000000000098;

        await _factory.WaitForSenderAsync();

        AssertFailure(ServerMessageStatus.Missing, MissingChannelError, await EditAsync(missingChannelId));
        AssertFailure(ServerMessageStatus.Rejected, MissingChannelError, await SendAsync(missingChannelId));
        Assert.Equal(0, _factory.Discord.CountEditRequests() + _factory.Discord.CountMessageRequests());
    }

    /// <summary>
    /// Asserts the failure of a message
    /// </summary>
    /// <param name="status">Expected status</param>
    /// <param name="error">Expected error</param>
    /// <param name="result">Result</param>
    private static void AssertFailure(ServerMessageStatus status, string error, ServerMessageResult? result)
    {
        Assert.NotNull(result);
        Assert.Equal((status, error, null, null), (result.Status, result.Error, result.ChannelId, result.MessageId));
    }

    /// <summary>
    /// Sends a message that may notify nobody
    /// </summary>
    /// <param name="channelId">ID of the channel</param>
    /// <param name="timeout">Longest duration of the request</param>
    /// <returns>Result</returns>
    private Task<ServerMessageResult> SendAsync(ulong channelId = DiscordStubServer.GeneralId, TimeSpan? timeout = null)
    {
        return Sender.SendAsync(channelId,
                                new ComponentBuilderV2([new TextDisplayBuilder("Text")]).Build(),
                                new AllowedMentions(AllowedMentionTypes.None),
                                timeout ?? _timeout);
    }

    /// <summary>
    /// Changes the message <see cref="MessageId"/> without notifying anybody
    /// </summary>
    /// <param name="channelId">ID of the channel</param>
    /// <returns>Result</returns>
    private Task<ServerMessageResult> EditAsync(ulong channelId = DiscordStubServer.GeneralId)
    {
        return Sender.EditAsync(channelId,
                                MessageId,
                                new ComponentBuilderV2([new TextDisplayBuilder("Text")]).Build(),
                                new AllowedMentions(AllowedMentionTypes.None),
                                _timeout);
    }

    #endregion // Methods

    #region IAsyncDisposable

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await _factory.DisposeAsync();
    }

    #endregion // IAsyncDisposable
}