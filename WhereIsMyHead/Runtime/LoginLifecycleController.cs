using System;
using System.Collections.Generic;
using System.Threading;
using Dalamud.Plugin.Services;

namespace WhereIsMyHead.Runtime;

internal interface ILoginLifecycleSource
{
    event Action? Login;
    event Action<int, int>? Logout;
    event Action<uint>? TerritoryChanged;

    bool IsLoggedIn { get; }
}

internal sealed class DalamudLoginLifecycleSource(IClientState clientState) : ILoginLifecycleSource
{
    private readonly Dictionary<Action<int, int>, IClientState.LogoutDelegate> logoutHandlers = [];

    public event Action? Login
    {
        add => clientState.Login += value!;
        remove => clientState.Login -= value!;
    }

    public event Action<int, int>? Logout
    {
        add
        {
            if (value is null)
                return;

            IClientState.LogoutDelegate wrapper = (type, code) => value(type, code);
            this.logoutHandlers[value] = wrapper;
            clientState.Logout += wrapper;
        }

        remove
        {
            if (value is null)
                return;

            if (this.logoutHandlers.Remove(value, out var wrapper))
                clientState.Logout -= wrapper;
        }
    }

    public event Action<uint>? TerritoryChanged
    {
        add => clientState.TerritoryChanged += value!;
        remove => clientState.TerritoryChanged -= value!;
    }

    public bool IsLoggedIn => clientState.IsLoggedIn;
}

internal sealed class LoginLifecycleController : IDisposable
{
    private readonly ILoginLifecycleSource source;
    private readonly IRenderHookController renderHooks;
    private readonly IRuntimeConfiguration config;
    private readonly CancellationToken token;
    private readonly Action? openWindow;
    private readonly Action<string>? activity;
    private readonly RenderPolicyCoordinator? coordinator;
    private bool started;
    private bool disposed;

    public LoginLifecycleController(
        ILoginLifecycleSource source,
        IRenderHookController renderHooks,
        IRuntimeConfiguration config,
        CancellationToken token,
        Action? openWindow = null,
        Action<string>? activity = null,
        RenderPolicyCoordinator? coordinator = null)
    {
        this.source = source;
        this.renderHooks = renderHooks;
        this.config = config;
        this.token = token;
        this.openWindow = openWindow;
        this.activity = activity;
        this.coordinator = coordinator;
    }

    public void Start()
    {
        if (this.disposed || this.started)
            return;

        this.started = true;
        this.source.Login += this.OnLogin;
        this.source.Logout += this.OnLogout;
        this.source.TerritoryChanged += this.OnTerritoryChanged;

        if (this.source.IsLoggedIn)
            this.ApplyLoggedInPolicy();
        else
            this.coordinator?.MarkLoggedIn(false);
    }

    public void Dispose()
    {
        if (this.disposed)
            return;

        this.disposed = true;
        if (!this.started)
            return;

        this.source.Login -= this.OnLogin;
        this.source.Logout -= this.OnLogout;
        this.source.TerritoryChanged -= this.OnTerritoryChanged;
    }

    // 자동 적용을 끈 경우 첫 로그인도 재로그인과 같게, 모두 켠 런타임 정책으로 시작한다.
    public static RenderPolicy InitialPolicy(IRuntimeConfiguration config) =>
        config.AutoApplyAfterLogin ? RenderPolicy.FromConfiguration(config) : RenderPolicy.AllEnabled;

    private bool IsAlive => !this.disposed && !this.token.IsCancellationRequested;

    private void OnLogin()
    {
        if (!this.IsAlive)
            return;

        this.ApplyLoggedInPolicy();
    }

    private void OnLogout(int type, int code)
    {
        _ = type;
        _ = code;
        if (!this.IsAlive)
            return;

        if (this.coordinator is not null)
            this.coordinator.MarkLoggedIn(false);
        else
            this.renderHooks.SetPolicy(RenderPolicy.AllEnabled);
        this.renderHooks.ResetObservation();
        this.activity?.Invoke("[Lifecycle] Logged out; runtime rendering enabled. Saved settings retained.");
    }

    private void OnTerritoryChanged(uint territoryType)
    {
        if (!this.IsAlive)
            return;

        var recovered = this.renderHooks.RecoverQuarantined();
        this.activity?.Invoke(recovered
            ? $"[Lifecycle] Territory changed ({territoryType}); quarantined hook reset for retry."
            : $"[Lifecycle] Territory changed ({territoryType}); active hook state retained.");
    }

    private void ApplyLoggedInPolicy()
    {
        if (!this.IsAlive)
            return;

        this.renderHooks.InstallIfNeeded();
        if (this.coordinator is not null)
        {
            this.coordinator.MarkLoggedIn(true);
            this.activity?.Invoke(this.config.AutoApplyAfterLogin
                ? "[Lifecycle] Logged in; saved rendering settings applied."
                : "[Lifecycle] Logged in; automatic apply disabled. Runtime policy retained.");
        }
        else if (this.config.AutoApplyAfterLogin)
        {
            this.renderHooks.SetPolicy(RenderPolicy.FromConfiguration(this.config));
            this.activity?.Invoke("[Lifecycle] Logged in; saved rendering settings applied.");
        }
        else
        {
            this.activity?.Invoke("[Lifecycle] Logged in; automatic apply disabled. Runtime policy retained.");
        }
        if (this.config.OpenOnLogin)
            this.openWindow?.Invoke();
    }
}
