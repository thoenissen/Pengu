using System.Collections;
using System.Globalization;
using System.Resources;

using Pengu.Infrastructure.Bot;
using Pengu.Localization;

namespace Pengu.Tests.Localization;

/// <summary>
/// Tests the localized texts
/// </summary>
public class SharedResourcesTests
{
    #region Fields

    /// <summary>
    /// Accesses the localized texts
    /// </summary>
    private readonly ResourceManager _resources = new(typeof(SharedResources));

    #endregion // Fields

    #region Methods

    /// <summary>
    /// Every text exists in English and German
    /// </summary>
    [Fact]
    public void LanguagesHaveSameKeys()
    {
        Assert.Equal(GetKeys(CultureInfo.InvariantCulture), GetKeys(CultureInfo.GetCultureInfo("de")));
    }

    /// <summary>
    /// Every state of the bot has a text
    /// </summary>
    [Fact]
    public void EveryBotStatusHasText()
    {
        var keys = GetKeys(CultureInfo.InvariantCulture);

        Assert.All(Enum.GetNames<BotStatus>(), status => Assert.Contains($"BotStatus_{status}", keys));
    }

    /// <summary>
    /// Loads the keys that are defined for a culture itself
    /// </summary>
    /// <param name="culture">Culture</param>
    /// <returns>Sorted keys</returns>
    private List<string> GetKeys(CultureInfo culture)
    {
        var resourceSet = _resources.GetResourceSet(culture, true, false);

        Assert.NotNull(resourceSet);

        return resourceSet.Cast<DictionaryEntry>()
                          .Select(entry => (string)entry.Key)
                          .Order(StringComparer.Ordinal)
                          .ToList();
    }

    #endregion // Methods
}