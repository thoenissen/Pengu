using System.Net;

namespace Pengu.Features.Twitch.Api;

/// <summary>
/// Failed request to Twitch
/// </summary>
public sealed class TwitchApiException : Exception
{
    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchApiException"/> class
    /// </summary>
    /// <param name="message">Description of the failure; must not contain secrets</param>
    /// <param name="statusCode">Status of the answer, or <see langword="null"/> when there was none</param>
    /// <param name="innerException">Cause</param>
    public TwitchApiException(string message, HttpStatusCode? statusCode, Exception? innerException = null)
        : base(message, innerException)
    {
        StatusCode = statusCode;
    }

    #endregion // Constructor

    #region Properties

    /// <summary>
    /// Status of the answer, or <see langword="null"/> when Twitch did not answer
    /// </summary>
    public HttpStatusCode? StatusCode { get; }

    /// <summary>
    /// Value indicating whether the same request can succeed shortly afterwards
    /// </summary>
    public bool IsTemporary => StatusCode is null or HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests or >= HttpStatusCode.InternalServerError;

    #endregion // Properties
}