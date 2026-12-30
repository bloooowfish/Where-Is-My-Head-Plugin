using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Interface.ManagedFontAtlas;
using WhereIsMyHead.Localization;
using WhereIsMyHead.Runtime;

namespace WhereIsMyHead.Ui;

internal static class StandbyOverlayLayout
{
    public const float MaxDriftPixels = 12f;
    public const int DriftCycleMinutes = 12;

    public static bool ShouldShow(bool enabled, bool isLoggedIn, bool world3DEnabled, bool game2DUiEnabled) =>
        enabled && isLoggedIn && !world3DEnabled && !game2DUiEnabled;

    public static Vector2 ComputeDriftOffset(DateTime utcNow, float scale, bool reducedMotion)
    {
        if (reducedMotion)
            return Vector2.Zero;

        var safeScale = scale > 0f && float.IsFinite(scale) ? scale : 1f;
        var minuteIndex = (long)Math.Floor(utcNow.TimeOfDay.TotalMinutes);
        var step = ((minuteIndex % DriftCycleMinutes) + DriftCycleMinutes) % DriftCycleMinutes;
        var angle = step / (double)DriftCycleMinutes * (Math.PI * 2.0);
        var radius = MaxDriftPixels * safeScale;
        return new Vector2(
            (float)(Math.Sin(angle) * radius),
            (float)(Math.Cos(angle) * radius));
    }

    public static string? BuildStatusLine(bool inDutyQueue, int partyLength)
    {
        var hasParty = partyLength > 0;
        if (inDutyQueue && hasParty)
            return $"{Loc.T("recovery.duty_queue")} · {Loc.Tf("recovery.party_fmt", partyLength)}";
        if (inDutyQueue)
            return Loc.T("recovery.duty_queue");
        if (hasParty)
            return Loc.Tf("recovery.party_fmt", partyLength);
        return null;
    }
}

// Opt-in click-through OLED-friendly standby screen drawn BEFORE RecoveryBar in Blackout mode.
// Allocates its larger clock font ONLY when ShowBlackoutStandby is enabled.
internal sealed class StandbyOverlay : IDisposable
{
    private const string WindowTitle = "Where Is My Head Standby###WhereIsMyHeadStandby";
    private const ImGuiWindowFlags WindowFlags =
        ImGuiWindowFlags.NoInputs |
        ImGuiWindowFlags.NoNav |
        ImGuiWindowFlags.NoFocusOnAppearing |
        ImGuiWindowFlags.NoDecoration |
        ImGuiWindowFlags.NoMove |
        ImGuiWindowFlags.NoSavedSettings |
        ImGuiWindowFlags.NoBringToFrontOnFocus;

    private static readonly ushort[] ClockGlyphRanges = [0x0020, 0x003A, 0x0000];
    private static readonly Vector4 ScrimColor = new(0.02f, 0.02f, 0.03f, 0.92f);
    private static readonly Vector4 ClockColor = new(0.78f, 0.82f, 0.90f, 0.90f);
    private static readonly Vector4 MutedColor = new(0.55f, 0.60f, 0.68f, 0.85f);

    private readonly Configuration configuration;
    private readonly RenderPolicyCoordinator coordinator;
    private readonly HotkeyController hotkeys;
    private readonly Func<bool> isLoggedIn;

    private IFontHandle? clockFont;
    private DateTime lastTextBuildUtc = DateTime.MinValue;
    private string cachedClock = "00:00";
    private string cachedElapsedLine = string.Empty;
    private string? cachedStatus;
    private string cachedHotkeyHint = string.Empty;
    private bool disposed;

    public StandbyOverlay(
        Configuration configuration,
        RenderPolicyCoordinator coordinator,
        HotkeyController hotkeys,
        Func<bool> isLoggedIn)
    {
        this.configuration = configuration;
        this.coordinator = coordinator;
        this.hotkeys = hotkeys;
        this.isLoggedIn = isLoggedIn;
    }

    public void Draw()
    {
        if (this.disposed)
            return;

        var enabled = this.configuration.ShowBlackoutStandby;
        if (!enabled)
        {
            this.ReleaseClockFont();
            return;
        }

        var decision = this.coordinator.CurrentDecision;
        if (!StandbyOverlayLayout.ShouldShow(
                enabled,
                this.isLoggedIn(),
                decision.World3D.Enabled,
                decision.Game2DUi.Enabled))
        {
            return;
        }

        this.EnsureClockFont();

        var viewport = ImGui.GetMainViewport();
        if (viewport.Size.X <= 0f || viewport.Size.Y <= 0f)
            return;

        var now = DateTime.UtcNow;
        this.RefreshTextIfDue(now);

        ImGui.SetNextWindowViewport(viewport.ID);
        ImGui.SetNextWindowPos(viewport.Pos, ImGuiCond.Always);
        ImGui.SetNextWindowSize(viewport.Size, ImGuiCond.Always);

        ImGui.PushStyleColor(ImGuiCol.WindowBg, ScrimColor);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 0f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);

        try
        {
            if (ImGui.Begin(WindowTitle, WindowFlags))
            {
                var drift = StandbyOverlayLayout.ComputeDriftOffset(
                    now,
                    WimhWidgets.Scale,
                    PluginServices.UiBuilder.ShouldUseReducedMotion);

                var centerX = viewport.Size.X * 0.5f + drift.X;
                var centerY = viewport.Size.Y * 0.44f + drift.Y;

                this.DrawCenteredClock(centerX, centerY);

                var nextY = centerY + WimhWidgets.Px(40f);
                DrawCenteredText(centerX, nextY, MutedColor, this.cachedElapsedLine);
                nextY += ImGui.GetTextLineHeight() + WimhWidgets.Px(8f);

                if (!string.IsNullOrEmpty(this.cachedStatus))
                {
                    DrawCenteredText(centerX, nextY, ClockColor, this.cachedStatus);
                    nextY += ImGui.GetTextLineHeight() + WimhWidgets.Px(8f);
                }

                DrawCenteredText(centerX, nextY, MutedColor, this.cachedHotkeyHint);
            }
        }
        finally
        {
            ImGui.End();
            ImGui.PopStyleVar(3);
            ImGui.PopStyleColor();
        }
    }

    public void Dispose()
    {
        if (this.disposed)
            return;

        this.disposed = true;
        this.ReleaseClockFont();
    }

    private void EnsureClockFont()
    {
        if (this.clockFont is not null)
            return;

        try
        {
            this.clockFont = PluginServices.UiBuilder.FontAtlas.NewDelegateFontHandle(e =>
            {
                e.OnPreBuild(tk => tk.AddDalamudDefaultFont(48f, ClockGlyphRanges));
            });
        }
        catch
        {
            this.clockFont = null;
        }
    }

    private void ReleaseClockFont()
    {
        if (this.clockFont is null)
            return;

        var font = this.clockFont;
        this.clockFont = null;
        try
        {
            font.Dispose();
        }
        catch
        {
            // Ignore disposal issues during plugin shutdown.
        }
    }

    private void RefreshTextIfDue(DateTime nowUtc)
    {
        if (nowUtc - this.lastTextBuildUtc < TimeSpan.FromSeconds(1))
            return;

        this.lastTextBuildUtc = nowUtc;
        this.cachedClock = DateTime.Now.ToString("HH:mm");
        var elapsed = this.coordinator.SavingStartedUtc is { } started ? nowUtc - started : TimeSpan.Zero;
        this.cachedElapsedLine = Loc.Tf("standby.saving_elapsed", DiagnosticPresentation.FormatDuration(elapsed));

        var inQueue = PluginServices.Condition[ConditionFlag.InDutyQueue];
        var partyLength = PluginServices.PartyList.Length;
        this.cachedStatus = StandbyOverlayLayout.BuildStatusLine(inQueue, partyLength);

        var restore = this.hotkeys.Get(HotkeyAction.RestoreAll);
        this.cachedHotkeyHint = restore.IsSet
            ? Loc.Tf("standby.restore_hint", this.hotkeys.Describe(HotkeyAction.RestoreAll))
            : Loc.T("standby.clock_hint");
    }

    private void DrawCenteredClock(float centerX, float centerY)
    {
        var handle = this.clockFont;
        var pushed = false;
        if (handle is { Available: true })
        {
            handle.Push();
            pushed = true;
        }

        try
        {
            var size = ImGui.CalcTextSize(this.cachedClock);
            ImGui.SetCursorPos(new Vector2(centerX - size.X * 0.5f, centerY - size.Y * 0.5f));
            ImGui.TextColored(ClockColor, this.cachedClock);
        }
        finally
        {
            if (pushed)
                handle!.Pop();
        }
    }

    private static void DrawCenteredText(float centerX, float y, Vector4 color, string text)
    {
        var size = ImGui.CalcTextSize(text);
        ImGui.SetCursorPos(new Vector2(centerX - size.X * 0.5f, y));
        ImGui.TextColored(color, text);
    }
}
