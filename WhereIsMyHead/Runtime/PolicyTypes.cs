using System;

namespace WhereIsMyHead.Runtime;

internal enum DtrDisplayMode
{
    Hidden = 0,
    Compact = 1,
    VramOnly = 2,
    StatusOnly = 3,
    Detailed = 4,
}

internal enum PolicySource
{
    Saved = 0,
    AutoSave = 1,
    AutoRestore = 2,
    Manual = 3,
    Safety = 4,
}

internal enum PolicyReason
{
    SavedSetting = 0,
    AutoApplyDisabled,
    LoggedOut,
    HookQuarantined,
    DutyPop,
    ExternalRestoreLease,
    TemporaryRestore,
    ManualOverride,
    Combat,
    Duty,
    Cutscene,
    Gpose,
    Portrait,
    Background,
    Minimized,
    Afk,
    Idle,
    Crafting,
    Battery,
    BetweenAreasDeferred,
}

internal enum OverallStatus
{
    Full = 0,
    Starting = 1,
    Saving = 2,
    Paused = 3,
    Attention = 4,
}

internal readonly record struct AreaDecision(
    RenderArea Area,
    bool Enabled,
    PolicySource Source,
    PolicyReason Reason,
    string Detail = "");

internal readonly record struct PolicyDecision(
    AreaDecision Game2DUi,
    AreaDecision WorldSpaceUi,
    AreaDecision World3D,
    OverallStatus Status,
    string Summary)
{
    public static PolicyDecision AllEnabled(
        PolicySource source = PolicySource.Saved,
        PolicyReason reason = PolicyReason.SavedSetting,
        OverallStatus status = OverallStatus.Full,
        string summary = "All rendering ON") =>
        new(
            new(RenderArea.Game2DUi, true, source, reason),
            new(RenderArea.WorldSpaceUi, true, source, reason),
            new(RenderArea.World3D, true, source, reason),
            status,
            summary);

    public RenderPolicy EffectivePolicy => new(
        this.Game2DUi.Enabled,
        this.WorldSpaceUi.Enabled,
        this.World3D.Enabled);

    public bool IsAnySuppressed =>
        !this.Game2DUi.Enabled ||
        !this.WorldSpaceUi.Enabled ||
        !this.World3D.Enabled;

    public AreaDecision For(RenderArea area) => area switch
    {
        RenderArea.Game2DUi => this.Game2DUi,
        RenderArea.WorldSpaceUi => this.WorldSpaceUi,
        RenderArea.World3D => this.World3D,
        _ => this.World3D,
    };
}

internal readonly record struct ManualOverrideSnapshot(
    bool? Game2DUiOverride,
    bool? WorldSpaceUiOverride,
    bool? World3DOverride,
    bool IsTemporarilyRestored,
    DateTime? RestoreExpiresUtc)
{
    public bool HasAnyOverride =>
        this.IsTemporarilyRestored ||
        this.Game2DUiOverride.HasValue ||
        this.WorldSpaceUiOverride.HasValue ||
        this.World3DOverride.HasValue;

    public bool? Get(RenderArea area) => area switch
    {
        RenderArea.Game2DUi => this.Game2DUiOverride,
        RenderArea.WorldSpaceUi => this.WorldSpaceUiOverride,
        RenderArea.World3D => this.World3DOverride,
        _ => null,
    };

    public bool IsRestoreActive(DateTime utcNow) =>
        this.IsTemporarilyRestored &&
        (this.RestoreExpiresUtc is null || utcNow < this.RestoreExpiresUtc.Value);
}

// Session-only manual overrides and temporary restore/pause. Never persisted to Configuration.
internal sealed class ManualOverride
{
    public bool? Game2DUiOverride { get; set; }
    public bool? WorldSpaceUiOverride { get; set; }
    public bool? World3DOverride { get; set; }
    public bool IsTemporarilyRestored { get; set; }
    public DateTime? RestoreExpiresUtc { get; set; }

    public ManualOverrideSnapshot Snapshot() => new(
        this.Game2DUiOverride,
        this.WorldSpaceUiOverride,
        this.World3DOverride,
        this.IsTemporarilyRestored,
        this.RestoreExpiresUtc);

    public bool HasAnyOverride =>
        this.IsTemporarilyRestored ||
        this.Game2DUiOverride.HasValue ||
        this.WorldSpaceUiOverride.HasValue ||
        this.World3DOverride.HasValue;

    public bool? Get(RenderArea area) => area switch
    {
        RenderArea.Game2DUi => this.Game2DUiOverride,
        RenderArea.WorldSpaceUi => this.WorldSpaceUiOverride,
        RenderArea.World3D => this.World3DOverride,
        _ => null,
    };

    public void Set(RenderArea area, bool? enabled)
    {
        switch (area)
        {
            case RenderArea.Game2DUi:
                this.Game2DUiOverride = enabled;
                break;
            case RenderArea.WorldSpaceUi:
                this.WorldSpaceUiOverride = enabled;
                break;
            case RenderArea.World3D:
                this.World3DOverride = enabled;
                break;
        }
    }

    public void Clear(RenderArea area) => this.Set(area, null);

    public void ClearAllAreas()
    {
        this.Game2DUiOverride = null;
        this.WorldSpaceUiOverride = null;
        this.World3DOverride = null;
    }

    public void ClearAll()
    {
        this.ClearAllAreas();
        this.EndTemporaryRestore();
    }

    public void StartTemporaryRestore(DateTime utcNow, TimeSpan? duration = null)
    {
        this.IsTemporarilyRestored = true;
        this.RestoreExpiresUtc = duration is { } d && d > TimeSpan.Zero ? utcNow + d : null;
    }

    public void EndTemporaryRestore()
    {
        this.IsTemporarilyRestored = false;
        this.RestoreExpiresUtc = null;
    }

    public bool IsRestoreActive(DateTime utcNow) =>
        this.IsTemporarilyRestored &&
        (this.RestoreExpiresUtc is null || utcNow < this.RestoreExpiresUtc.Value);

    public bool ClearExpired(DateTime utcNow)
    {
        if (!this.IsTemporarilyRestored || this.RestoreExpiresUtc is null || utcNow < this.RestoreExpiresUtc.Value)
            return false;

        this.EndTemporaryRestore();
        return true;
    }

    public ManualOverride Clone() => new()
    {
        Game2DUiOverride = this.Game2DUiOverride,
        WorldSpaceUiOverride = this.WorldSpaceUiOverride,
        World3DOverride = this.World3DOverride,
        IsTemporarilyRestored = this.IsTemporarilyRestored,
        RestoreExpiresUtc = this.RestoreExpiresUtc,
    };
}

internal readonly record struct ContextSnapshot(
    bool IsLoggedIn = true,
    bool AutoApplyAfterLogin = true,
    bool SavedAppliedThisLogin = true,
    bool IsWindowActive = true,
    bool IsWindowMinimized = false,
    bool IsAfk = false,
    bool IsIdle = false,
    double IdleSeconds = 0,
    bool IsCrafting = false,
    bool IsInCombat = false,
    bool IsInDuty = false,
    bool IsInCutscene = false,
    bool IsInGpose = false,
    bool IsInPortrait = false,
    bool IsBetweenAreas = false,
    bool IsOnBattery = false,
    DateTime? DutyPopUtc = null,
    bool HasExternalRestoreLease = false,
    bool Game2DHookQuarantined = false,
    bool WorldSpaceHookQuarantined = false,
    bool World3DHookQuarantined = false,
    bool AnyHookStarting = false)
{
    public static ContextSnapshot LoggedOut => new(IsLoggedIn: false);

    public bool AnyHookQuarantined =>
        this.Game2DHookQuarantined ||
        this.WorldSpaceHookQuarantined ||
        this.World3DHookQuarantined;

    public bool IsHookQuarantined(RenderArea area) => area switch
    {
        RenderArea.Game2DUi => this.Game2DHookQuarantined,
        RenderArea.WorldSpaceUi => this.WorldSpaceHookQuarantined,
        RenderArea.World3D => this.World3DHookQuarantined,
        _ => false,
    };
}

[Serializable]
internal sealed class AutomationSettings
{
    public bool Enabled { get; set; }
    public bool SuppressWorldSpaceUi { get; set; }
    public bool BackgroundEnabled { get; set; } = true;
    public int BackgroundDelaySeconds { get; set; } = 10;
    public bool MinimizedOnly { get; set; }
    public bool AfkEnabled { get; set; } = true;
    public bool IdleEnabled { get; set; }
    public int IdleDelaySeconds { get; set; } = 300;
    public bool CraftingEnabled { get; set; }
    public int CraftingDelaySeconds { get; set; } = 5;
    public bool RestoreOnCombat { get; set; } = true;
    public bool RestoreOnDuty { get; set; } = true;
    public bool RestoreOnCutscene { get; set; } = true;
    public bool RestoreOnGpose { get; set; } = true;
    public bool RestoreOnPortrait { get; set; } = true;
    public bool BatteryOnlyAuto { get; set; }
    public int BatteryDelaySeconds { get; set; } = 3;
}

internal readonly record struct AutomationUiState(
    bool Enabled,
    bool BatteryOnlyAcPaused,
    bool DeferredByZoneChange,
    PolicyReason? ActiveRestoreReason,
    PolicyReason? ActiveSaveReason,
    PolicyReason? WaitingTrigger,
    int WaitElapsedSeconds,
    int WaitTargetSeconds,
    bool BackgroundEnabled,
    int BackgroundDelaySeconds,
    bool MinimizedOnly,
    bool AfkEnabled,
    bool IdleEnabled,
    bool CraftingEnabled,
    bool SuppressWorldSpaceUi);

internal readonly record struct AutomationState(
    DateTime? BackgroundSinceUtc = null,
    DateTime? CraftingSinceUtc = null,
    bool BackgroundLatched = false,
    bool CraftingLatched = false,
    bool LastAutoSaveActive = false)
{
    public static AutomationState Empty => default;
}

internal readonly record struct PolicyTraceEntry(
    DateTime TimestampUtc,
    RenderArea Area,
    bool Enabled,
    PolicySource Source,
    PolicyReason Reason,
    string Detail);

internal sealed class PolicyTraceBuffer
{
    public const int DefaultCapacity = 50;

    private readonly object gate = new();
    private readonly PolicyTraceEntry[] entries;
    private int start;
    private int count;
    private long version;

    public PolicyTraceBuffer(int capacity = DefaultCapacity)
    {
        this.Capacity = Math.Max(1, capacity);
        this.entries = new PolicyTraceEntry[this.Capacity];
    }

    public int Capacity { get; }

    public long Version
    {
        get { lock (this.gate) return this.version; }
    }

    public int Count
    {
        get { lock (this.gate) return this.count; }
    }

    public void Push(PolicyTraceEntry entry)
    {
        lock (this.gate)
        {
            if (this.count == this.Capacity)
            {
                this.entries[this.start] = entry;
                this.start = (this.start + 1) % this.Capacity;
            }
            else
            {
                this.entries[(this.start + this.count) % this.Capacity] = entry;
                this.count++;
            }

            this.version++;
        }
    }

    public PolicyTraceEntry[] Snapshot(int maxEntries = DefaultCapacity)
    {
        lock (this.gate)
        {
            var take = Math.Clamp(maxEntries, 0, this.count);
            var result = new PolicyTraceEntry[take];
            var first = this.start + this.count - take;
            for (var i = 0; i < take; i++)
                result[i] = this.entries[(first + i) % this.Capacity];
            return result;
        }
    }

    public void Clear()
    {
        lock (this.gate)
        {
            Array.Clear(this.entries);
            this.start = 0;
            this.count = 0;
            this.version++;
        }
    }
}
