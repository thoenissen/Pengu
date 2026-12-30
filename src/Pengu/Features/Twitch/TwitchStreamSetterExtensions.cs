using Microsoft.EntityFrameworkCore.Query;

namespace Pengu.Features.Twitch;

/// <summary>
/// Extension methods of <see cref="UpdateSettersBuilder{TSource}"/> to change recorded streams
/// </summary>
public static class TwitchStreamSetterExtensions
{
    #region Methods

    /// <summary>
    /// Stores what a message shows, so that a later difference from the record can be recognized
    /// </summary>
    /// <param name="setters">Changes of the record</param>
    /// <param name="stream">Record from which the message was built, with the addresses of the images that the message shows</param>
    /// <param name="updatedAt">Time at which the message was sent or changed</param>
    /// <returns>Changes of the record</returns>
    public static UpdateSettersBuilder<TwitchStream> SetMessageContent(this UpdateSettersBuilder<TwitchStream> setters, TwitchStream stream, DateTimeOffset updatedAt)
    {
        return setters.SetProperty(entry => entry.MessageTitle, stream.Title)
                      .SetProperty(entry => entry.MessageGame, stream.Game)
                      .SetProperty(entry => entry.MessageBoxArtAddress, stream.MessageBoxArtAddress)
                      .SetProperty(entry => entry.MessagePreviewAddress, stream.MessagePreviewAddress)
                      .SetProperty(entry => entry.IsMessageLive, stream.IsLive)
                      .SetProperty(entry => entry.MessageEndedAt, stream.EndedAt)
                      .SetProperty(entry => entry.MessageUpdatedAt, updatedAt);
    }

    #endregion // Methods
}