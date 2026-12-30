using Microsoft.AspNetCore.Components.Forms;

namespace Pengu.Features.Twitch;

/// <summary>
/// Text area of a static form that keeps a line break at the start of its value
/// </summary>
/// <remarks>
/// HTML ignores the first line break after the start tag of a text area, and the static renderer writes the value directly after this tag.
/// The value is therefore rendered with an additional line break, which must not happen in an interactive component.
/// </remarks>
public class AnnouncementTextArea : InputTextArea
{
    #region InputBase

    /// <inheritdoc/>
    protected override string? FormatValueAsString(string? value)
    {
        return $"\n{value}";
    }

    #endregion // InputBase
}