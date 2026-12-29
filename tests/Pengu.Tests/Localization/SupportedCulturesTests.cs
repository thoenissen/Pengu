using Pengu.Localization;

namespace Pengu.Tests.Localization;

/// <summary>
/// Tests for <see cref="SupportedCultures"/>
/// </summary>
public class SupportedCulturesTests
{
    #region Methods

    /// <summary>
    /// A locale resolves to the supported culture of its language and otherwise to English
    /// </summary>
    /// <param name="locale">Locale reported by Discord</param>
    /// <param name="expected">Name of the expected culture</param>
    [Theory]
    [InlineData("de", "de")]
    [InlineData("en-US", "en")]
    [InlineData("fr", "en")]
    [InlineData(null, "en")]
    public void LocaleResolvesToSupportedCulture(string? locale, string expected)
    {
        Assert.Equal(expected, SupportedCultures.Resolve(locale).Name);
    }

    #endregion // Methods
}