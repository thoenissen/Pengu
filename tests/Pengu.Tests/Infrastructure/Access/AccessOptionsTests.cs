using Pengu.Infrastructure.Access;

namespace Pengu.Tests.Infrastructure.Access;

/// <summary>
/// Tests the default values of <see cref="AccessOptions"/>
/// </summary>
public class AccessOptionsTests
{
    #region Methods

    /// <summary>
    /// A lost permission takes effect within five minutes, also while Discord does not answer
    /// </summary>
    [Fact]
    public void DefaultsKeepTimeLimit()
    {
        var options = new AccessOptions();
        var limit = TimeSpan.FromMinutes(5);

        // A result can be reused, the next check of an open connection can just have passed, and both the running and the
        // following request can take as long as allowed.
        var delay = options.CheckInterval + (2 * options.RequestTimeout);

        Assert.InRange(options.CacheDuration + delay, TimeSpan.Zero, limit);
        Assert.InRange(options.MaximumAge + delay, TimeSpan.Zero, limit);
    }

    #endregion // Methods
}