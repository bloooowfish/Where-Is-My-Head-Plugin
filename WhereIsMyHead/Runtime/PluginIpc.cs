using System;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;

namespace WhereIsMyHead.Runtime;

// Pure, Dalamud-free payload mapping and validation for WhereIsMyHead IPC v1.
internal static class PluginIpcPayload
{
    public const string GetStateEndpoint = "WhereIsMyHead.v1.GetState";
    public const string StateChangedEndpoint = "WhereIsMyHead.v1.StateChanged";
    public const string RequestRestoreEndpoint = "WhereIsMyHead.v1.RequestRestore";
    public const int MaxOwnerLength = 128;

    public static (bool Game2DUi, bool WorldSpaceUi, bool World3D, bool IsAnySuppressed, string State, string Reason)
        FromDecision(in PolicyDecision decision) =>
        (
            decision.Game2DUi.Enabled,
            decision.WorldSpaceUi.Enabled,
            decision.World3D.Enabled,
            decision.IsAnySuppressed,
            decision.Status.ToString(),
            decision.Summary
        );

    public static (bool Game2DUi, bool WorldSpaceUi, bool World3D, string State)
        ToChangedMessage(in PolicyDecision decision) =>
        (
            decision.Game2DUi.Enabled,
            decision.WorldSpaceUi.Enabled,
            decision.World3D.Enabled,
            decision.Status.ToString()
        );

    public static bool ValidateRestoreRequest(
        string? owner,
        int seconds,
        out string normalizedOwner,
        out int clampedSeconds)
    {
        clampedSeconds = Math.Clamp(seconds, ExternalRestoreLeases.MinLeaseSeconds, ExternalRestoreLeases.MaxLeaseSeconds);
        if (string.IsNullOrWhiteSpace(owner))
        {
            normalizedOwner = string.Empty;
            return false;
        }

        normalizedOwner = owner.Trim();
        if (normalizedOwner.Length > MaxOwnerLength)
        {
            normalizedOwner = string.Empty;
            return false;
        }

        return true;
    }
}

// Dalamud IPC v1 provider. Deliberately exposes NO external suppress/turn-off endpoint.
internal sealed class PluginIpc : IDisposable
{
    private readonly object gate = new();
    private readonly RenderPolicyCoordinator coordinator;
    private readonly PluginLogBuffer? log;
    private readonly ICallGateProvider<(bool Game2DUi, bool WorldSpaceUi, bool World3D, bool IsAnySuppressed, string State, string Reason)> getState;
    private readonly ICallGateProvider<bool, bool, bool, string, object?> stateChanged;
    private readonly ICallGateProvider<string, int, bool> requestRestore;

    private (bool Game2DUi, bool WorldSpaceUi, bool World3D, string State)? lastChangedMessage;
    private bool disposed;

    public PluginIpc(
        IDalamudPluginInterface pluginInterface,
        RenderPolicyCoordinator coordinator,
        PluginLogBuffer? log = null)
    {
        this.coordinator = coordinator;
        this.log = log;

        this.getState = pluginInterface.GetIpcProvider<(bool, bool, bool, bool, string, string)>(
            PluginIpcPayload.GetStateEndpoint);
        this.stateChanged = pluginInterface.GetIpcProvider<bool, bool, bool, string, object?>(
            PluginIpcPayload.StateChangedEndpoint);
        this.requestRestore = pluginInterface.GetIpcProvider<string, int, bool>(
            PluginIpcPayload.RequestRestoreEndpoint);

        this.getState.RegisterFunc(this.HandleGetState);
        this.requestRestore.RegisterFunc(this.HandleRequestRestore);

        var initial = this.coordinator.CurrentDecision;
        this.lastChangedMessage = PluginIpcPayload.ToChangedMessage(in initial);
        this.coordinator.DecisionChanged += this.OnDecisionChanged;
    }

    public void Dispose()
    {
        lock (this.gate)
        {
            if (this.disposed)
                return;
            this.disposed = true;
        }

        this.coordinator.DecisionChanged -= this.OnDecisionChanged;
        this.getState.UnregisterFunc();
        this.requestRestore.UnregisterFunc();
    }

    private (bool Game2DUi, bool WorldSpaceUi, bool World3D, bool IsAnySuppressed, string State, string Reason)
        HandleGetState()
    {
        var decision = this.coordinator.CurrentDecision;
        return PluginIpcPayload.FromDecision(in decision);
    }

    private bool HandleRequestRestore(string owner, int seconds)
    {
        try
        {
            if (!PluginIpcPayload.ValidateRestoreRequest(owner, seconds, out var normalizedOwner, out var clampedSeconds))
                return false;

            var expires = this.coordinator.GrantExternalRestoreLease(
                normalizedOwner,
                TimeSpan.FromSeconds(clampedSeconds),
                "ipc");
            return expires is not null;
        }
        catch (Exception ex)
        {
            this.log?.Push($"[IPC] RequestRestore failed: {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    private void OnDecisionChanged(PolicyDecision decision)
    {
        _ = decision;
        // Read CurrentDecision directly so overlapping re-evaluations never broadcast a stale tuple.
        var current = this.coordinator.CurrentDecision;
        var message = PluginIpcPayload.ToChangedMessage(in current);

        lock (this.gate)
        {
            if (this.disposed || this.lastChangedMessage == message)
                return;
            this.lastChangedMessage = message;
        }

        try
        {
            this.stateChanged.SendMessage(message.Game2DUi, message.WorldSpaceUi, message.World3D, message.State);
        }
        catch (Exception ex)
        {
            this.log?.Push($"[IPC] StateChanged send failed: {ex.GetType().Name}: {ex.Message}");
        }
    }
}
