using Bunit;
using Bunit.TestDoubles;

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;

using Pengu.Components.Layout;

namespace Pengu.Tests.Components;

/// <summary>
/// Tests for <see cref="AccountNavigation"/>
/// </summary>
public class AccountNavigationTests : BunitContext
{
    #region Fields

    /// <summary>
    /// State of the sign-in
    /// </summary>
    private readonly BunitAuthorizationContext _authorization;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="AccountNavigationTests"/> class
    /// </summary>
    public AccountNavigationTests()
    {
        _authorization = AddAuthorization();

        Services.AddSingleton<AntiforgeryStateProvider, AntiforgeryStateProviderStub>();
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// An anonymous visitor only sees the button to sign in, which keeps the requested address
    /// </summary>
    /// <param name="address">Address of the page</param>
    /// <param name="expected">Address of the button</param>
    [Theory]
    [InlineData("/sign-in", "/sign-in/discord")]
    [InlineData("/sign-in?returnUrl=%2Fsettings%3Ftab%3D1", "/sign-in/discord?returnUrl=%2Fsettings%3Ftab%3D1")]
    public void AnonymousVisitorCanSignIn(string address, string expected)
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(address);

        var component = Render<AccountNavigation>();
        var button = component.Find("a");

        Assert.Equal("Sign in with Discord", button.TextContent);
        Assert.Equal(expected, button.GetAttribute("href"));
        Assert.Equal("false", button.GetAttribute("data-enhance-nav"));
        Assert.Empty(component.FindAll("form"));
    }

    /// <summary>
    /// A signed-in user sees the own name and can sign out, also without the permission
    /// </summary>
    /// <param name="state">Result of the permission check</param>
    [Theory]
    [InlineData(AuthorizationState.Authorized)]
    [InlineData(AuthorizationState.Unauthorized)]
    public void SignedInUserCanSignOut(AuthorizationState state)
    {
        _authorization.SetAuthorized("penguin", state);

        var component = Render<AccountNavigation>();
        var form = component.Find("form");

        Assert.Equal("post", form.GetAttribute("method"));
        Assert.Equal("/sign-out", form.GetAttribute("action"));
        Assert.Equal("value", component.Find("input[name=token]").GetAttribute("value"));
        Assert.Equal("penguin", component.Find(".user-name").TextContent);
        Assert.Equal("Sign out", component.Find("button").TextContent);
        Assert.Empty(component.FindAll("a"));
    }

    #endregion // Methods
}