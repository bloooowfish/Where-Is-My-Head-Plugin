using System;
using WhereIsMyHead.Hooking;

namespace WhereIsMyHead.Runtime;

// Single runtime coordinator owning session overrides, trace buffer, external leases, and policy evaluation.
// Never persists manual overrides or temporary restore state into Configuration.
internal sealed class RenderPolicyCoordinator : IDisposable
{
    private readonly object gate = new();
    private readonly object applyGate = new();
    private readonly Configuration configuration;
    private readonly RenderHookController renderHooks;
    private readonly PluginLogBuffer log;
    private readonly Action saveConfiguration;
    private readonly Func<DateTime> utcNow;
    private readonly Action<RenderArea, HookStatus> hookStatusHandler;

    private AutomationState automationState = AutomationState.Empty;
    private ContextSnapshot currentContext;
    private PolicyDecision currentDecision;
    private string automationSummary = "Automation off";
    private DateTime? savingStartedUtc;
    private DateTime? dutyPopUtc;
    private bool savedAppliedThisLogin;
    private RenderPolicy? lastAppliedPolicy;
    private long policyVersion;
    private long appliedPolicyVersion;
    private bool disposed;

    public RenderPolicyCoordinator(
        Configuration configuration,
        RenderHookController renderHooks,
        PluginLogBuffer log,
        Action? saveConfiguration = null,
        Func<DateTime>? utcNow = null)
    {
        this.configuration = configuration;
        this.renderHooks = renderHooks;
        this.log = log;
        this.saveConfiguration = saveConfiguration ?? configuration.Save;
        this.utcNow = utcNow ?? (() => DateTime.UtcNow);
        this.ManualOverride = new ManualOverride();
        this.Trace = new PolicyTraceBuffer();
        this.ExternalLeases = new ExternalRestoreLeases();

        // Fail safe on startup: assume logged out until LoginLifecycleController reports IsLoggedIn=true.
        this.savedAppliedThisLogin = false;
        this.currentContext = this.BuildContextFromHooks(new ContextSnapshot(
            IsLoggedIn: false,
            AutoApplyAfterLogin: configuration.AutoApplyAfterLogin,
            SavedAppliedThisLogin: false));

        this.currentDecision = PolicyDecision.AllEnabled(
            PolicySource.Safety,
            PolicyReason.LoggedOut,
            OverallStatus.Full,
            "Logged out (all ON)");
        this.hookStatusHandler = this.OnHookStatusChanged;
        this.renderHooks.StatusChanged += this.hookStatusHandler;
    }

    public event Action<PolicyDecision>? DecisionChanged;
    public event Action? StateChanged;

    public ManualOverride ManualOverride { get; }
    public PolicyTraceBuffer Trace { get; }
    public ExternalRestoreLeases ExternalLeases { get; }

    public RenderPolicy SavedPolicy => this.configuration.ToRenderPolicy();

    public PolicyDecision CurrentDecision
    {
        get { lock (this.gate) return this.currentDecision; }
    }

    public RenderPolicy EffectivePolicy => this.CurrentDecision.EffectivePolicy;

    public DateTime? SavingStartedUtc
    {
        get { lock (this.gate) return this.savingStartedUtc; }
    }

    public string AutomationSummary
    {
        get { lock (this.gate) return this.automationSummary; }
    }

    public ContextSnapshot CurrentContext
    {
        get { lock (this.gate) return this.currentContext; }
    }

    public bool SavedAppliedThisLogin
    {
        get { lock (this.gate) return this.savedAppliedThisLogin; }
    }

    public ManualOverrideSnapshot GetManualOverrideSnapshot()
    {
        lock (this.gate)
            return this.ManualOverride.Snapshot();
    }

    public bool TickExpiries(DateTime utcNow)
    {
        bool anyExpired;
        lock (this.gate)
        {
            if (this.disposed)
                return false;

            var restoreExpired = this.ManualOverride.IsTemporarilyRestored &&
                this.ManualOverride.RestoreExpiresUtc is { } restoreExp &&
                utcNow >= restoreExp;
            var dutyPopExpired = this.dutyPopUtc is { } pop &&
                utcNow - pop >= PolicyResolver.DutyPopSafetyWindow;
            var leaseExpired = this.ExternalLeases.PruneExpiredAny(utcNow);
            anyExpired = restoreExpired || dutyPopExpired || leaseExpired;
        }

        if (!anyExpired)
            return false;

        this.Reevaluate(utcNow, forceApply: false, logMessage: null);
        return true;
    }

    public PolicyDecision Evaluate(DateTime? nowUtc = null) =>
        this.Reevaluate(nowUtc ?? this.utcNow(), forceApply: false, logMessage: null);

    public void NotifyDutyPop(DateTime utcNow)
    {
        lock (this.gate)
            this.dutyPopUtc = utcNow;

        this.Reevaluate(utcNow, forceApply: false, "[Safety] Duty pop detected; rendering restored for 60s.");
    }

    public void UpdateContext(in ContextSnapshot snapshot, DateTime utcNow)
    {
        lock (this.gate)
        {
            var merged = snapshot with
            {
                AutoApplyAfterLogin = this.configuration.AutoApplyAfterLogin,
                SavedAppliedThisLogin = this.savedAppliedThisLogin,
                DutyPopUtc = snapshot.DutyPopUtc ?? this.dutyPopUtc,
                HasExternalRestoreLease = snapshot.HasExternalRestoreLease || this.ExternalLeases.HasActiveLease(utcNow),
            };
            this.currentContext = this.BuildContextFromHooks(merged);
        }

        this.Reevaluate(utcNow, forceApply: false, logMessage: null);
    }

    public void MarkLoggedIn(bool isLoggedIn, DateTime? nowUtc = null)
    {
        var now = nowUtc ?? this.utcNow();
        lock (this.gate)
        {
            if (isLoggedIn)
            {
                this.savedAppliedThisLogin = this.configuration.AutoApplyAfterLogin;
                this.currentContext = this.BuildContextFromHooks(this.currentContext with
                {
                    IsLoggedIn = true,
                    AutoApplyAfterLogin = this.configuration.AutoApplyAfterLogin,
                    SavedAppliedThisLogin = this.savedAppliedThisLogin,
                });
            }
            else
            {
                this.savedAppliedThisLogin = false;
                this.automationState = AutomationState.Empty;
                this.ManualOverride.ClearAll();
                this.dutyPopUtc = null;
                this.currentContext = this.BuildContextFromHooks(this.currentContext with
                {
                    IsLoggedIn = false,
                    AutoApplyAfterLogin = this.configuration.AutoApplyAfterLogin,
                    SavedAppliedThisLogin = false,
                    DutyPopUtc = null,
                });
            }
        }

        this.Reevaluate(now, forceApply: true, isLoggedIn ? "[Policy] Logged in." : "[Policy] Logged out; runtime rendering enabled.");
    }

    public void SetManualArea(RenderArea area, bool enabled, string source)
    {
        var now = this.utcNow();
        lock (this.gate)
        {
            this.ManualOverride.ClearExpired(now);
            if (!enabled)
                this.ManualOverride.EndTemporaryRestore();
            this.ManualOverride.Set(area, enabled);
        }

        this.Reevaluate(now, forceApply: true, $"{RenderPolicy.Label(area)} {(enabled ? "ON" : "OFF")} manual override ({source}).");
    }

    public bool ToggleManualArea(RenderArea area, string source)
    {
        bool next;
        lock (this.gate)
            next = !this.currentDecision.For(area).Enabled;

        this.SetManualArea(area, next, source);
        return next;
    }

    public void ClearManualOverride(RenderArea area, string source)
    {
        var now = this.utcNow();
        lock (this.gate)
            this.ManualOverride.Clear(area);

        this.Reevaluate(now, forceApply: false, $"{RenderPolicy.Label(area)} manual override cleared ({source}).");
    }

    public void SetPreset(RenderPreset preset, string source)
    {
        var policy = RenderPolicy.FromPreset(preset);
        var now = this.utcNow();
        var clearedManual = false;
        lock (this.gate)
        {
            var automationEnabled = this.configuration.Automation?.Enabled ?? false;
            var savedAllOn = this.configuration.ToRenderPolicy() == RenderPolicy.AllEnabled;
            if (preset == RenderPreset.Full &&
                !automationEnabled &&
                savedAllOn &&
                !this.ManualOverride.IsRestoreActive(now))
            {
                this.ManualOverride.ClearAll();
                clearedManual = true;
            }
            else
            {
                this.ManualOverride.EndTemporaryRestore();
                this.ManualOverride.Set(RenderArea.Game2DUi, policy.Game2DUiEnabled);
                this.ManualOverride.Set(RenderArea.WorldSpaceUi, policy.WorldSpaceUiEnabled);
                this.ManualOverride.Set(RenderArea.World3D, policy.World3DEnabled);
            }
        }

        var msg = clearedManual
            ? $"Preset {RenderPolicy.PresetLabel(preset)} requested; manual overrides cleared ({source})."
            : $"Preset {RenderPolicy.PresetLabel(preset)} requested ({source}).";
        this.Reevaluate(now, forceApply: true, msg);
    }

    public void SaveCurrentAsDefault(string source)
    {
        RenderPolicy effective;
        var now = this.utcNow();
        lock (this.gate)
        {
            effective = this.currentDecision.EffectivePolicy;
            this.configuration.SetEnabled(RenderArea.Game2DUi, effective.Game2DUiEnabled);
            this.configuration.SetEnabled(RenderArea.WorldSpaceUi, effective.WorldSpaceUiEnabled);
            this.configuration.SetEnabled(RenderArea.World3D, effective.World3DEnabled);
            this.savedAppliedThisLogin = true;
            this.ManualOverride.ClearAll();
        }

        this.saveConfiguration();
        this.Reevaluate(now, forceApply: false, $"Saved current policy as default: {RenderPolicy.PresetLabel(effective.MatchPreset())} ({source}).");
    }

    public void SetSavedArea(RenderArea area, bool enabled, string source)
    {
        var now = this.utcNow();
        lock (this.gate)
            this.configuration.SetEnabled(area, enabled);

        this.saveConfiguration();
        this.Reevaluate(now, forceApply: false, $"Saved {RenderPolicy.Label(area)} {(enabled ? "ON" : "OFF")} ({source}).");
    }

    public void RestoreAllTemporary(TimeSpan? duration = null, string source = "manual")
    {
        var now = this.utcNow();
        bool clearedInsteadOfPaused;
        lock (this.gate)
        {
            var automationEnabled = this.configuration.Automation?.Enabled ?? false;
            var savedAllOn = this.configuration.ToRenderPolicy() == RenderPolicy.AllEnabled;
            clearedInsteadOfPaused = duration is null && !automationEnabled && savedAllOn;
            if (clearedInsteadOfPaused)
                this.ManualOverride.ClearAll();
            else
                this.ManualOverride.StartTemporaryRestore(now, duration);
        }

        var msg = clearedInsteadOfPaused
            ? $"All rendering restored ON ({source})."
            : duration is { } d && d > TimeSpan.Zero
                ? $"Temporary restore ON for {d.TotalMinutes:0.#}m ({source}). Saved settings preserved."
                : $"Temporary restore ON ({source}). Saved settings preserved.";
        this.Reevaluate(now, forceApply: true, msg);
    }

    public void ResumeSaving(string source)
    {
        var now = this.utcNow();
        lock (this.gate)
            this.ManualOverride.ClearAll();

        this.Reevaluate(now, forceApply: true, $"Resumed saving policy ({source}).");
    }

    public void ApplySaved(string source)
    {
        var now = this.utcNow();
        lock (this.gate)
        {
            this.savedAppliedThisLogin = true;
            this.ManualOverride.ClearAll();
            this.currentContext = this.currentContext with { SavedAppliedThisLogin = true };
        }

        this.Reevaluate(now, forceApply: true, $"Saved rendering settings applied ({source}).");
    }

    public string GetAutomationStatusLine()
    {
        lock (this.gate)
            return this.automationSummary;
    }

    public AutomationUiState GetAutomationUiState(DateTime? utcNow = null)
    {
        var now = utcNow ?? this.utcNow();
        lock (this.gate)
        {
            var rules = this.configuration.Automation ?? new AutomationSettings();
            return PolicyResolver.BuildAutomationUiState(
                rules,
                in this.currentContext,
                in this.automationState,
                in this.currentDecision,
                now);
        }
    }

    public void SetAutomationSettings(AutomationSettings settings, string source = "ui")
    {
        var now = this.utcNow();
        var nextSettings = settings ?? new AutomationSettings();
        lock (this.gate)
        {
            this.configuration.Automation = nextSettings;
            if (!nextSettings.Enabled)
                this.automationState = AutomationState.Empty;
        }

        this.saveConfiguration();
        this.Reevaluate(now, forceApply: false, $"Automation settings updated ({source}).");
    }

    public void SetAutomationEnabled(bool enabled, string source)
    {
        var now = this.utcNow();
        lock (this.gate)
        {
            this.configuration.Automation ??= new AutomationSettings();
            this.configuration.Automation.Enabled = enabled;
            if (!enabled)
                this.automationState = AutomationState.Empty;
        }

        this.saveConfiguration();
        this.Reevaluate(now, forceApply: false, $"Automation {(enabled ? "enabled" : "disabled")} ({source}).");
    }

    public DateTime? GrantExternalRestoreLease(string owner, TimeSpan duration, string source = "ipc")
    {
        var now = this.utcNow();
        var expires = this.ExternalLeases.SetLease(owner, duration, now);
        if (expires is null)
            return null;

        this.Reevaluate(now, forceApply: true, $"External restore lease granted for '{owner}' ({source}).");
        return expires;
    }

    public bool RevokeExternalRestoreLease(string owner, string source = "ipc")
    {
        var removed = this.ExternalLeases.ClearLease(owner);
        if (removed)
            this.Reevaluate(this.utcNow(), forceApply: false, $"External restore lease cleared for '{owner}' ({source}).");
        return removed;
    }

    public void Dispose()
    {
        lock (this.gate)
        {
            if (this.disposed)
                return;
            this.disposed = true;
        }

        this.renderHooks.StatusChanged -= this.hookStatusHandler;
    }

    private ContextSnapshot BuildContextFromHooks(ContextSnapshot baseContext)
    {
        var w3 = this.renderHooks.World3D.Status;
        var g2 = this.renderHooks.Game2DUi.Status;
        var ws = this.renderHooks.WorldSpaceUi.Status;
        return baseContext with
        {
            World3DHookQuarantined = IsQuarantinedOrFailed(w3),
            Game2DHookQuarantined = IsQuarantinedOrFailed(g2),
            WorldSpaceHookQuarantined = IsQuarantinedOrFailed(ws),
            AnyHookStarting = IsStarting(w3) || IsStarting(g2) || IsStarting(ws),
        };
    }

    private static bool IsQuarantinedOrFailed(HookStatus status) =>
        status.InstallState is InstallState.Ambiguous or InstallState.ValidationFailed or
            InstallState.Quarantined or InstallState.HookFailed;

    private static bool IsStarting(HookStatus status) =>
        status.InstallState is InstallState.NotScanned or InstallState.Resolved;

    private void OnHookStatusChanged(RenderArea area, HookStatus status)
    {
        _ = area;
        _ = status;
        bool relevantChange;
        lock (this.gate)
        {
            if (this.disposed)
                return;

            var updated = this.BuildContextFromHooks(this.currentContext);
            relevantChange =
                updated.World3DHookQuarantined != this.currentContext.World3DHookQuarantined ||
                updated.Game2DHookQuarantined != this.currentContext.Game2DHookQuarantined ||
                updated.WorldSpaceHookQuarantined != this.currentContext.WorldSpaceHookQuarantined ||
                updated.AnyHookStarting != this.currentContext.AnyHookStarting;
            this.currentContext = updated;
        }

        if (relevantChange)
            this.Reevaluate(this.utcNow(), forceApply: false, logMessage: null);
    }

    private PolicyDecision Reevaluate(DateTime now, bool forceApply, string? logMessage)
    {
        PolicyDecision previous;
        PolicyDecision next;
        bool decisionChanged;
        bool stateChanged;
        bool shouldApplyHooks;
        RenderPolicy policyToApply;

        lock (this.gate)
        {
            if (this.disposed)
                return this.currentDecision;

            var expiredRestore = this.ManualOverride.ClearExpired(now);
            if (this.dutyPopUtc is { } pop && now - pop >= PolicyResolver.DutyPopSafetyWindow)
                this.dutyPopUtc = null;

            var context = this.currentContext with
            {
                AutoApplyAfterLogin = this.configuration.AutoApplyAfterLogin,
                SavedAppliedThisLogin = this.savedAppliedThisLogin,
                DutyPopUtc = this.dutyPopUtc,
                HasExternalRestoreLease = this.ExternalLeases.HasActiveLease(now),
            };
            this.currentContext = context;

            var rules = this.configuration.Automation ?? new AutomationSettings();
            var saved = this.configuration.ToRenderPolicy();
            previous = this.currentDecision;
            var previousSummary = this.automationSummary;

            var (resolved, nextState, summary) = PolicyResolver.Resolve(
                saved,
                this.ManualOverride,
                rules,
                in context,
                in this.automationState,
                now);

            this.automationState = nextState;
            this.automationSummary = summary;
            this.currentDecision = resolved;
            next = resolved;

            var wasSuppressed = previous.IsAnySuppressed;
            var isSuppressed = next.IsAnySuppressed;
            if (!wasSuppressed && isSuppressed)
                this.savingStartedUtc = now;
            else if (!isSuppressed)
                this.savingStartedUtc = null;

            this.RecordTraceChanges(now, previous, next);

            policyToApply = next.EffectivePolicy;
            decisionChanged = !previous.Equals(next);
            stateChanged = decisionChanged || expiredRestore || !string.Equals(previousSummary, summary, StringComparison.Ordinal);
            shouldApplyHooks = forceApply || this.lastAppliedPolicy != policyToApply;
            if (shouldApplyHooks)
            {
                this.lastAppliedPolicy = policyToApply;
                this.policyVersion++;
            }
        }

        if (shouldApplyHooks)
            this.ApplyLatestPolicySerialized();

        if (!string.IsNullOrWhiteSpace(logMessage))
            this.log.Push(logMessage);

        if (decisionChanged)
            this.DecisionChanged?.Invoke(next);
        if (stateChanged)
            this.StateChanged?.Invoke();

        return next;
    }

    // Lock order is strictly applyGate -> gate so hook StatusChanged callbacks never deadlock.
    private void ApplyLatestPolicySerialized()
    {
        lock (this.applyGate)
        {
            while (true)
            {
                RenderPolicy policy;
                lock (this.gate)
                {
                    if (this.policyVersion == this.appliedPolicyVersion)
                        break;

                    policy = this.currentDecision.EffectivePolicy;
                    this.appliedPolicyVersion = this.policyVersion;
                }

                this.renderHooks.SetPolicy(policy);
            }
        }
    }

    private void RecordTraceChanges(DateTime now, PolicyDecision previous, PolicyDecision next)
    {
        this.RecordIfChanged(now, previous.Game2DUi, next.Game2DUi);
        this.RecordIfChanged(now, previous.WorldSpaceUi, next.WorldSpaceUi);
        this.RecordIfChanged(now, previous.World3D, next.World3D);
    }

    private void RecordIfChanged(DateTime now, AreaDecision prev, AreaDecision next)
    {
        if (prev.Enabled == next.Enabled && prev.Source == next.Source && prev.Reason == next.Reason)
            return;

        this.Trace.Push(new PolicyTraceEntry(now, next.Area, next.Enabled, next.Source, next.Reason, next.Detail));
    }
}
