using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace WhereIsMyHead.Ui;

// Calm cool-blue / mint power-utility theme adapted from Polyphonic's PolyTheme.
// When custom dark theme is disabled, pushes only subtle rounding/padding and defers colors to Dalamud.
internal static class WimhTheme
{
    public const float RadiusSm = 5f;
    public const float RadiusMd = 7f;
    public const float RadiusLg = 10f;
    public const float RadiusPill = 999f;

    public static readonly Vector4 Bg = Hex(0x141519);
    public static readonly Vector4 Sidebar = Hex(0x0E0F13);
    public static readonly Vector4 Surface = Hex(0x1C1E25);
    public static readonly Vector4 SurfaceHover = Hex(0x242731);
    public static readonly Vector4 SurfaceActive = Hex(0x2C303D);

    public static readonly Vector4 Border = Hex(0x2A2D38);
    public static readonly Vector4 BorderStrong = Hex(0x3E4352);

    public static readonly Vector4 Input = Hex(0x0F1015);
    public static readonly Vector4 InputHover = Hex(0x171921);
    public static readonly Vector4 InputActive = Hex(0x1F222C);

    public static readonly Vector4 ButtonBg = Hex(0x292C36);
    public static readonly Vector4 ButtonHover = Hex(0x353947);
    public static readonly Vector4 ButtonActive = Hex(0x414656);

    public static readonly Vector4 Text = Hex(0xECEEF2);
    public static readonly Vector4 TextMuted = Hex(0x9BA3B0);
    public static readonly Vector4 TextFaint = Hex(0x646B7A);
    public static readonly Vector4 TextStrong = Hex(0xFFFFFF);
    public static readonly Vector4 Ink = Hex(0x111318);

    public static readonly Vector4 Accent = Hex(0x4C9AFF);
    public static readonly Vector4 AccentHover = Hex(0x6EB0FF);
    public static readonly Vector4 AccentActive = Hex(0x337CE0);
    public static readonly Vector4 AccentSoft = Hex(0x4C9AFF, 0.18f);
    public static readonly Vector4 AccentTo = Hex(0x2FD48F);

    public static readonly Vector4 Success = Hex(0x3DD68C);
    public static readonly Vector4 Warning = Hex(0xF5C542);
    public static readonly Vector4 Danger = Hex(0xE5484D);
    public static readonly Vector4 Info = Hex(0x5EA8FF);
    public static readonly Vector4 RowAlt = new(1f, 1f, 1f, 0.028f);

    private static readonly Stack<Scope> WindowScopes = new();
    private static readonly Dictionary<uint, float> CardHeights = [];
    private static Vector2 titleFramePadding;

    public static bool IsCustomDarkActive => WindowScopes.Count > 0 && WindowScopes.Peek().IsCustomDark;

    public static Vector4 ActiveText => IsCustomDarkActive ? Text : ImGui.GetStyle().Colors[(int)ImGuiCol.Text];
    public static Vector4 ActiveTextStrong => IsCustomDarkActive ? TextStrong : ImGui.GetStyle().Colors[(int)ImGuiCol.Text];
    public static Vector4 ActiveTextMuted => IsCustomDarkActive ? TextMuted : ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled];
    public static Vector4 ActiveTextFaint => IsCustomDarkActive ? TextFaint : ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled];
    public static Vector4 ActiveSurface => IsCustomDarkActive ? Surface : ImGui.GetStyle().Colors[(int)ImGuiCol.ChildBg] with { W = MathF.Max(0.35f, ImGui.GetStyle().Colors[(int)ImGuiCol.ChildBg].W) };
    public static Vector4 ActiveSidebar => IsCustomDarkActive ? Sidebar : ImGui.GetStyle().Colors[(int)ImGuiCol.FrameBg] with { W = 0.55f };
    public static Vector4 ActiveBorder => IsCustomDarkActive ? Border : ImGui.GetStyle().Colors[(int)ImGuiCol.Border];
    public static Vector4 ActiveBorderStrong => IsCustomDarkActive ? BorderStrong : ImGui.GetStyle().Colors[(int)ImGuiCol.Border];
    public static Vector4 ActiveInput => IsCustomDarkActive ? Input : ImGui.GetStyle().Colors[(int)ImGuiCol.FrameBg];
    public static Vector4 ActiveButtonBg => IsCustomDarkActive ? ButtonBg : ImGui.GetStyle().Colors[(int)ImGuiCol.Button];
    public static Vector4 ActiveButtonHover => IsCustomDarkActive ? ButtonHover : ImGui.GetStyle().Colors[(int)ImGuiCol.ButtonHovered];
    public static Vector4 ActiveButtonActive => IsCustomDarkActive ? ButtonActive : ImGui.GetStyle().Colors[(int)ImGuiCol.ButtonActive];
    public static Vector4 ActiveSurfaceHover => IsCustomDarkActive ? SurfaceHover : ImGui.GetStyle().Colors[(int)ImGuiCol.HeaderHovered];

    public static float Scale
    {
        get
        {
            var scale = ImGuiHelpers.GlobalScale;
            return scale > 0f ? scale : 1f;
        }
    }

    public static float Px(float value) => value * Scale;
    public static Vector2 Px(float x, float y) => new(x * Scale, y * Scale);
    public static uint U32(Vector4 color) => ImGui.GetColorU32(color);

    public static Vector4 ContrastText(Vector4 bg)
    {
        var lum = (0.2126f * bg.X) + (0.7152f * bg.Y) + (0.0722f * bg.Z);
        return lum > 0.45f ? Ink : TextStrong;
    }

    public static void InvalidateCardHeights() => CardHeights.Clear();

    public static void PushForWindow(bool useCustomDarkTheme)
    {
        titleFramePadding = ImGui.GetStyle().FramePadding;
        var s = new Scope(useCustomDarkTheme);

        if (useCustomDarkTheme)
        {
            s.Color(ImGuiCol.WindowBg, Bg);
            s.Color(ImGuiCol.ChildBg, Vector4.Zero);
            s.Color(ImGuiCol.PopupBg, Surface);
            s.Color(ImGuiCol.Border, BorderStrong);
            s.Color(ImGuiCol.BorderShadow, Vector4.Zero);
            s.Color(ImGuiCol.Text, Text);
            s.Color(ImGuiCol.TextDisabled, TextFaint);
            s.Color(ImGuiCol.TextSelectedBg, AccentSoft);
            s.Color(ImGuiCol.TitleBg, Sidebar);
            s.Color(ImGuiCol.TitleBgActive, Sidebar);
            s.Color(ImGuiCol.TitleBgCollapsed, Sidebar);
            s.Color(ImGuiCol.MenuBarBg, Sidebar);

            s.Color(ImGuiCol.FrameBg, Input);
            s.Color(ImGuiCol.FrameBgHovered, InputHover);
            s.Color(ImGuiCol.FrameBgActive, InputActive);
            s.Color(ImGuiCol.CheckMark, Accent);
            s.Color(ImGuiCol.SliderGrab, Accent);
            s.Color(ImGuiCol.SliderGrabActive, AccentHover);

            s.Color(ImGuiCol.Button, ButtonBg);
            s.Color(ImGuiCol.ButtonHovered, ButtonHover);
            s.Color(ImGuiCol.ButtonActive, ButtonActive);
            s.Color(ImGuiCol.Header, AccentSoft);
            s.Color(ImGuiCol.HeaderHovered, SurfaceHover);
            s.Color(ImGuiCol.HeaderActive, SurfaceActive);
            s.Color(ImGuiCol.Separator, Border);
            s.Color(ImGuiCol.SeparatorHovered, BorderStrong);
            s.Color(ImGuiCol.SeparatorActive, Accent);
            s.Color(ImGuiCol.ResizeGrip, Border);
            s.Color(ImGuiCol.ResizeGripHovered, BorderStrong);
            s.Color(ImGuiCol.ResizeGripActive, Accent);

            s.Color(ImGuiCol.Tab, Vector4.Zero);
            s.Color(ImGuiCol.TabHovered, SurfaceHover);
            s.Color(ImGuiCol.TabActive, AccentSoft);
            s.Color(ImGuiCol.TabUnfocused, Vector4.Zero);
            s.Color(ImGuiCol.TabUnfocusedActive, AccentSoft);

            s.Color(ImGuiCol.TableHeaderBg, Surface);
            s.Color(ImGuiCol.TableBorderStrong, BorderStrong);
            s.Color(ImGuiCol.TableBorderLight, Border);
            s.Color(ImGuiCol.TableRowBg, Vector4.Zero);
            s.Color(ImGuiCol.TableRowBgAlt, RowAlt);

            s.Color(ImGuiCol.ScrollbarBg, Vector4.Zero);
            s.Color(ImGuiCol.ScrollbarGrab, BorderStrong);
            s.Color(ImGuiCol.ScrollbarGrabHovered, TextFaint);
            s.Color(ImGuiCol.ScrollbarGrabActive, TextMuted);
            s.Color(ImGuiCol.NavHighlight, Accent);
            s.Var(ImGuiStyleVar.FrameBorderSize, 1f);
            s.Var(ImGuiStyleVar.ChildBorderSize, 1f);
        }

        // Always apply crisp consistent layout rounding and breathing room.
        s.Var(ImGuiStyleVar.WindowRounding, Px(8f));
        s.Var(ImGuiStyleVar.FrameRounding, Px(RadiusSm));
        s.Var(ImGuiStyleVar.GrabRounding, Px(RadiusSm));
        s.Var(ImGuiStyleVar.ChildRounding, Px(RadiusMd));
        s.Var(ImGuiStyleVar.PopupRounding, Px(RadiusMd));
        s.Var(ImGuiStyleVar.ScrollbarRounding, Px(RadiusPill));
        s.Var(ImGuiStyleVar.TabRounding, Px(RadiusSm));
        s.Var(ImGuiStyleVar.ItemSpacing, Px(8f, 7f));
        s.Var(ImGuiStyleVar.WindowPadding, Px(12f, 11f));
        s.Var(ImGuiStyleVar.ScrollbarSize, Px(10f));

        WindowScopes.Push(s);
    }

    public static IDisposable WindowContent() =>
        ImRaii.PushStyle(ImGuiStyleVar.FramePadding, Px(8f, 5f), WindowScopes.Count > 0);

    public static void PopForWindow()
    {
        if (WindowScopes.Count > 0)
            WindowScopes.Pop().Dispose();
    }

    public static void TitleBarAccent()
    {
        if (!IsCustomDarkActive)
            return;

        var winPos = ImGui.GetWindowPos();
        var winSize = ImGui.GetWindowSize();
        var draw = ImGui.GetWindowDrawList();
        draw.PushClipRect(winPos, winPos + winSize, false);
        var padY = titleFramePadding.Y;
        var y = winPos.Y + ImGui.GetFontSize() + (padY * 2f);
        draw.AddRectFilledMultiColor(
            new Vector2(winPos.X, y),
            new Vector2(winPos.X + winSize.X, y + Px(2f)),
            U32(Accent),
            U32(AccentTo),
            U32(AccentTo),
            U32(Accent));
        draw.PopClipRect();
    }

    public static void GradientDivider()
    {
        var p = ImGui.GetCursorScreenPos();
        var w = MathF.Max(20f, ImGui.GetContentRegionAvail().X);
        var h = Px(1.5f);
        var dl = ImGui.GetWindowDrawList();
        var from = U32(Accent);
        var to = U32(AccentTo with { W = 0f });
        dl.AddRectFilledMultiColor(p, p + new Vector2(w, h), from, to, to, from);
        ImGui.Dummy(new Vector2(w, h + Px(4f)));
    }

    public static void SubtleDivider()
    {
        ImGui.Dummy(new Vector2(0f, Px(2f)));
        var p = ImGui.GetCursorScreenPos();
        var w = MathF.Max(20f, ImGui.GetContentRegionAvail().X);
        ImGui.GetWindowDrawList().AddLine(p, new Vector2(p.X + w, p.Y), U32(ActiveBorder), 1f);
        ImGui.Dummy(new Vector2(w, Px(3f)));
    }

    public static void CardHeader(FontAwesomeIcon icon, string title, string? subtitle = null)
    {
        WimhWidgets.DrawIcon(icon, AccentHover);
        ImGui.SameLine(0f, Px(7f));
        ImGui.TextColored(ActiveTextStrong, title);

        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            ImGui.PushStyleColor(ImGuiCol.Text, ActiveTextMuted);
            ImGui.TextWrapped(subtitle);
            ImGui.PopStyleColor();
        }

        ImGui.Spacing();
    }

    public static CardScope Card(
        string id,
        float padding = 12f,
        Vector4? bgOverride = null,
        Vector4? borderOverride = null) =>
        new(id, new Vector2(Px(padding)), bgOverride ?? ActiveSurface, borderOverride ?? ActiveBorder);

    public static CardScope Card(
        string id,
        float paddingX,
        float paddingY,
        Vector4? bgOverride = null,
        Vector4? borderOverride = null) =>
        new(id, Px(paddingX, paddingY), bgOverride ?? ActiveSurface, borderOverride ?? ActiveBorder);

    public static Vector4 Hex(uint rgb, float a = 1f) => new(
        ((rgb >> 16) & 0xFF) / 255f,
        ((rgb >> 8) & 0xFF) / 255f,
        (rgb & 0xFF) / 255f,
        a);

    internal sealed class CardScope : IDisposable
    {
        private readonly uint key;
        private readonly Vector2 pad;
        private readonly bool drawn;
        private readonly Vector4 bg;
        private readonly Vector4 border;
        private readonly Vector2 min;
        private readonly float width;
        private readonly float height;

        public CardScope(string id, Vector2 pad, Vector4 bg, Vector4 border)
        {
            this.pad = pad;
            this.bg = bg;
            this.border = border;
            var label = $"###wimhcard_{id}";
            this.key = ImGui.GetID(label);
            if (!CardHeights.TryGetValue(this.key, out this.height))
                this.height = (pad.Y * 2f) + ImGui.GetFrameHeight();

            this.min = ImGui.GetCursorScreenPos();
            this.width = MathF.Max(Px(60f), ImGui.GetContentRegionAvail().X);

            ImGui.PushStyleColor(ImGuiCol.ChildBg, Vector4.Zero);
            ImGui.PushStyleColor(ImGuiCol.Border, Vector4.Zero);
            ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, Px(RadiusMd));
            ImGui.PushStyleVar(ImGuiStyleVar.ChildBorderSize, 0f);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, pad);

            this.drawn = ImGui.BeginChild(
                label,
                new Vector2(0f, this.height),
                true,
                ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.AlwaysUseWindowPadding);

            ImGui.PushStyleColor(ImGuiCol.Border, ActiveBorderStrong);
        }

        public void Dispose()
        {
            var measured = this.height;
            if (this.drawn)
            {
                measured = MathF.Max(
                    (this.pad.Y * 2f) + ImGui.GetFrameHeight(),
                    ImGui.GetCursorPosY() - ImGui.GetStyle().ItemSpacing.Y + this.pad.Y);
                CardHeights[this.key] = measured;
            }

            ImGui.PopStyleColor();
            ImGui.EndChild();
            ImGui.PopStyleVar(3);
            ImGui.PopStyleColor(2);

            var max = this.min + new Vector2(this.width, measured);
            var rounding = Px(RadiusMd);
            var draw = ImGui.GetWindowDrawList();

            if (IsCustomDarkActive)
            {
                draw.AddRectFilled(
                    this.min + new Vector2(0f, Px(2f)),
                    max + new Vector2(0f, Px(2f)),
                    U32(new Vector4(0f, 0f, 0f, 0.22f)),
                    rounding);
            }

            draw.AddRectFilled(this.min, max, U32(this.bg), rounding);
            draw.AddRect(this.min, max, U32(this.border), rounding);

            if (IsCustomDarkActive)
            {
                draw.AddLine(
                    new Vector2(this.min.X + rounding, this.min.Y + 0.5f),
                    new Vector2(max.X - rounding, this.min.Y + 0.5f),
                    U32(new Vector4(1f, 1f, 1f, 0.055f)));
            }

            var delta = measured - this.height;
            if (Math.Abs(delta) > 0.5f)
            {
                ImGui.SetCursorPosY(ImGui.GetCursorPosY() + delta - ImGui.GetStyle().ItemSpacing.Y);
                ImGui.Dummy(Vector2.Zero);
            }
        }
    }

    private sealed class Scope : IDisposable
    {
        private int colors;
        private int vars;

        public Scope(bool isCustomDark) => this.IsCustomDark = isCustomDark;

        public bool IsCustomDark { get; }

        public void Color(ImGuiCol col, Vector4 value)
        {
            ImGui.PushStyleColor(col, value);
            this.colors++;
        }

        public void Var(ImGuiStyleVar var, float value)
        {
            ImGui.PushStyleVar(var, value);
            this.vars++;
        }

        public void Var(ImGuiStyleVar var, Vector2 value)
        {
            ImGui.PushStyleVar(var, value);
            this.vars++;
        }

        public void Dispose()
        {
            if (this.colors > 0)
                ImGui.PopStyleColor(this.colors);
            if (this.vars > 0)
                ImGui.PopStyleVar(this.vars);
        }
    }
}
