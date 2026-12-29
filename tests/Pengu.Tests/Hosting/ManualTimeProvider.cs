using Microsoft.Extensions.Internal;

namespace Pengu.Tests.Hosting;

/// <summary>
/// Clock that starts at the current time and only moves when a test moves it
/// </summary>
public sealed class ManualTimeProvider : TimeProvider, ISystemClock
{
    #region Fields

    /// <summary>
    /// Current time in ticks
    /// </summary>
    private long _ticks = DateTimeOffset.UtcNow.Ticks;

    #endregion // Fields

    #region Methods

    /// <summary>
    /// Moves the clock
    /// </summary>
    /// <param name="time">Time that passes</param>
    public void Advance(TimeSpan time)
    {
        Interlocked.Add(ref _ticks, time.Ticks);
    }

    #endregion // Methods

    #region TimeProvider

    /// <inheritdoc/>
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    /// <inheritdoc/>
    public override long GetTimestamp()
    {
        return Interlocked.Read(ref _ticks);
    }

    /// <inheritdoc/>
    public override DateTimeOffset GetUtcNow()
    {
        return new DateTimeOffset(Interlocked.Read(ref _ticks), TimeSpan.Zero);
    }

    #endregion // TimeProvider

    #region ISystemClock

    /// <inheritdoc/>
    public DateTimeOffset UtcNow => GetUtcNow();

    #endregion // ISystemClock
}