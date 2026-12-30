using System;

namespace WhereIsMyHead.Runtime;

// 15-second countdown confirmation state machine when turning Game 2D UI OFF.
internal sealed class Game2DConfirmationState
{
    public const double DefaultTimeoutSeconds = 15.0;

    public bool IsActive { get; private set; }
    public bool HasConfirmed { get; private set; }
    public bool WasReverted { get; private set; }
    public DateTime? StartedUtc { get; private set; }
    public DateTime? DeadlineUtc { get; private set; }
    public double RemainingSeconds { get; private set; }

    public void Start(DateTime utcNow, TimeSpan? timeout = null)
    {
        var duration = timeout is { } t && t > TimeSpan.Zero
            ? t
            : TimeSpan.FromSeconds(DefaultTimeoutSeconds);

        this.IsActive = true;
        this.HasConfirmed = false;
        this.WasReverted = false;
        this.StartedUtc = utcNow;
        this.DeadlineUtc = utcNow + duration;
        this.RemainingSeconds = duration.TotalSeconds;
    }

    // Returns true on the exact tick when the countdown expires and reverts.
    public bool Tick(DateTime utcNow)
    {
        if (!this.IsActive || this.DeadlineUtc is null)
            return false;

        var remaining = (this.DeadlineUtc.Value - utcNow).TotalSeconds;
        if (remaining <= 0)
        {
            this.IsActive = false;
            this.RemainingSeconds = 0;
            this.WasReverted = true;
            return true;
        }

        this.RemainingSeconds = remaining;
        return false;
    }

    public void Confirm()
    {
        if (!this.IsActive)
            return;

        this.IsActive = false;
        this.HasConfirmed = true;
        this.WasReverted = false;
        this.RemainingSeconds = 0;
    }

    public void Revert()
    {
        if (!this.IsActive)
            return;

        this.IsActive = false;
        this.HasConfirmed = false;
        this.WasReverted = true;
        this.RemainingSeconds = 0;
    }

    public void Reset()
    {
        this.IsActive = false;
        this.HasConfirmed = false;
        this.WasReverted = false;
        this.StartedUtc = null;
        this.DeadlineUtc = null;
        this.RemainingSeconds = 0;
    }
}
