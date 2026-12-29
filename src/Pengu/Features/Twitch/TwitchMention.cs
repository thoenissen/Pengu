namespace Pengu.Features.Twitch;

/// <summary>
/// Who is mentioned when a stream starts
/// </summary>
public enum TwitchMention
{
    /// <summary>
    /// Nobody
    /// </summary>
    None = 0,

    /// <summary>
    /// One role
    /// </summary>
    Role = 1,

    /// <summary>
    /// Everyone
    /// </summary>
    Everyone = 2
}