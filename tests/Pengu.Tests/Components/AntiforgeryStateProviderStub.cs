using Microsoft.AspNetCore.Components.Forms;

namespace Pengu.Tests.Components;

/// <summary>
/// Provides a fixed antiforgery token
/// </summary>
public sealed class AntiforgeryStateProviderStub : AntiforgeryStateProvider
{
    #region AntiforgeryStateProvider

    /// <inheritdoc/>
    public override AntiforgeryRequestToken? GetAntiforgeryToken()
    {
        return new AntiforgeryRequestToken("value", "token");
    }

    #endregion // AntiforgeryStateProvider
}