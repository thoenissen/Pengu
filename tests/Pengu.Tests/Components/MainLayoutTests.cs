using Bunit;
using Bunit.TestDoubles;

using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;

using Pengu.Components.Layout;

namespace Pengu.Tests.Components;

/// <summary>
/// Tests for <see cref="MainLayout"/>
/// </summary>
public class MainLayoutTests : BunitContext
{
    #region Fields

    /// <summary>
    /// State of the sign-in
    /// </summary>
    private readonly BunitAuthorizationContext _authorization;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="MainLayoutTests"/> class
    /// </summary>
    public MainLayoutTests()
    {
        _authorization = AddAuthorization();

        Services.AddSingleton<AntiforgeryStateProvider, AntiforgeryStateProviderStub>();
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// An administrator can reach every section, and the current one is marked
    /// </summary>
    [Fact]
    public void AdministratorSeesNavigation()
    {
        _authorization.SetAuthorized("penguin");

        var links = Render<MainLayout>().FindAll(".sections a");

        Assert.Equal([("Overview", "/"), ("Twitch", "/twitch"), ("Settings", "/settings")],
                     links.Select(link => (link.TextContent, link.GetAttribute("href")!)));
        Assert.Equal("Overview", Assert.Single(links, link => link.ClassList.Contains("active")).TextContent);
    }

    /// <summary>
    /// Neither an anonymous visitor nor a user without the permission sees links to pages that they cannot open
    /// </summary>
    /// <param name="isSignedIn">Value indicating whether a user without the permission is signed in</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OthersSeeNoNavigation(bool isSignedIn)
    {
        if (isSignedIn)
        {
            _authorization.SetAuthorized("penguin", AuthorizationState.Unauthorized);
        }

        var component = Render<MainLayout>();

        Assert.Single(component.FindAll("nav"));
        Assert.Empty(component.FindAll(".sections"));
        Assert.Empty(component.FindAll("a[href='/settings']"));
    }

    #endregion // Methods
}