using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Utility;
using WhereIsMyHead.Runtime;

namespace WhereIsMyHead.Ui;

// Low-cost ImGui helpers with strict GlobalScale DPI scaling and zero SetWindowFontScale usage.
internal static class WimhWidgets
{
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

    public static Vector4 OverallStatusColor(OverallStatus status) => status switch
    {
        OverallStatus.Full => ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled],
        OverallStatus.Saving => ImGuiColors.SuccessForeground,
        OverallStatus.Starting => ImGuiColors.InfoForeground,
        OverallStatus.Paused => ImGuiColors.WarningForeground,
        OverallStatus.Attention => ImGuiColors.ErrorForeground,
        _ => ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled],
    };

    public static Vector4 PolicySourceColor(PolicySource source) => source switch
    {
        PolicySource.Safety => ImGuiColors.ErrorForeground,
        PolicySource.Manual => ImGuiColors.WarningForeground,
        PolicySource.AutoRestore => ImGuiColors.InfoForeground,
        PolicySource.AutoSave => ImGuiColors.SuccessForeground,
        _ => ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled],
    };

    // 3-primitive toggle switch: AddRectFilled (track), AddCircleFilled (knob), AddText (ON/OFF).
    // Never uses red for an intentional OFF state.
    public static bool ToggleSwitch(string id, bool active, out bool clicked)
    {
        var size = Px(52f, 22f);
        var pos = ImGui.GetCursorScreenPos();
        clicked = ImGui.InvisibleButton(id, size);
        var hovered = ImGui.IsItemHovered();

        var drawList = ImGui.GetWindowDrawList();
        var radius = size.Y * 0.5f;

        Vector4 trackVec;
        if (active)
        {
            trackVec = hovered
                ? new Vector4(0.24f, 0.66f, 0.44f, 1.00f)
                : new Vector4(0.18f, 0.55f, 0.36f, 1.00f);
        }
        else
        {
            trackVec = hovered
                ? new Vector4(0.34f, 0.37f, 0.43f, 1.00f)
                : new Vector4(0.25f, 0.27f, 0.32f, 1.00f);
        }

        // Primitive 1: track rounded rectangle
        drawList.AddRectFilled(pos, pos + size, ImGui.ColorConvertFloat4ToU32(trackVec), radius);

        // Primitive 2: knob circle
        var knobPad = Px(2.5f);
        var knobRadius = radius - knobPad;
        var knobX = active ? pos.X + size.X - radius : pos.X + radius;
        var knobCenter = new Vector2(knobX, pos.Y + radius);
        drawList.AddCircleFilled(knobCenter, knobRadius, ImGui.ColorConvertFloat4ToU32(new Vector4(0.95f, 0.96f, 0.98f, 1.00f)));

        // Primitive 3: ON/OFF text label
        var label = active ? "ON" : "OFF";
        var textSize = ImGui.CalcTextSize(label);
        var textY = pos.Y + (size.Y - textSize.Y) * 0.5f;
        var textX = active
            ? pos.X + Px(6f)
            : pos.X + size.X - textSize.X - Px(5f);
        drawList.AddText(new Vector2(textX, textY), ImGui.ColorConvertFloat4ToU32(new Vector4(0.96f, 0.97f, 0.99f, 0.95f)), label);

        return clicked ? !active : active;
    }

    // Compact rounded badge pairing semantic color with explicit text (never color-only).
    public static void StatusBadge(string text, Vector4 color)
    {
        var pad = Px(6f, 2f);
        var textSize = ImGui.CalcTextSize(text);
        var size = new Vector2(textSize.X + pad.X * 2f, textSize.Y + pad.Y * 2f);
        var pos = ImGui.GetCursorScreenPos();

        var drawList = ImGui.GetWindowDrawList();
        var bg = new Vector4(color.X, color.Y, color.Z, 0.20f);
        var border = new Vector4(color.X, color.Y, color.Z, 0.55f);
        var rounding = Px(4f);
        drawList.AddRectFilled(pos, pos + size, ImGui.ColorConvertFloat4ToU32(bg), rounding);
        drawList.AddRect(pos, pos + size, ImGui.ColorConvertFloat4ToU32(border), rounding, ImDrawFlags.None, Px(1f));
        drawList.AddText(pos + pad, ImGui.ColorConvertFloat4ToU32(color), text);

        ImGui.Dummy(size);
    }

    public static void DrawIcon(FontAwesomeIcon icon, Vector4? color = null, string? tooltip = null)
    {
        var handle = PluginServices.UiBuilder.IconFontFixedWidthHandle;
        var pushed = false;
        if (handle.Available)
        {
            handle.Push();
            pushed = true;
        }

        try
        {
            var text = icon.ToIconString();
            if (color is { } c)
                ImGui.TextColored(c, text);
            else
                ImGui.TextUnformatted(text);
        }
        finally
        {
            if (pushed)
                handle.Pop();
        }

        if (!string.IsNullOrEmpty(tooltip) && ImGui.IsItemHovered())
            ImGui.SetTooltip(tooltip);
    }

    public static bool IconButton(string id, FontAwesomeIcon icon, string tooltip, Vector2? size = null)
    {
        var handle = PluginServices.UiBuilder.IconFontFixedWidthHandle;
        var pushed = false;
        if (handle.Available)
        {
            handle.Push();
            pushed = true;
        }

        bool clicked;
        try
        {
            var label = $"{icon.ToIconString()}###{id}";
            clicked = size is { } s ? ImGui.Button(label, s) : ImGui.Button(label);
        }
        finally
        {
            if (pushed)
                handle.Pop();
        }

        if (!string.IsNullOrEmpty(tooltip) && ImGui.IsItemHovered())
            ImGui.SetTooltip(tooltip);

        return clicked;
    }

    public static bool PresetButton(string label, bool selected, float width)
    {
        if (selected)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, ImGui.GetStyle().Colors[(int)ImGuiCol.ButtonActive]);
            ImGui.PushStyleColor(ImGuiCol.Border, ImGuiColors.InfoForeground);
            ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, Px(1f));
        }

        try
        {
            return ImGui.Button(label, new Vector2(width, 0f));
        }
        finally
        {
            if (selected)
            {
                ImGui.PopStyleVar();
                ImGui.PopStyleColor(2);
            }
        }
    }

    public static bool FilterChip(string label, bool selected)
    {
        if (selected)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.24f, 0.44f, 0.68f, 0.90f));
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.29f, 0.50f, 0.76f, 0.95f));
        }
        else
        {
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.20f, 0.22f, 0.26f, 0.85f));
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.28f, 0.31f, 0.36f, 0.95f));
        }

        try
        {
            return ImGui.SmallButton(label);
        }
        finally
        {
            ImGui.PopStyleColor(2);
        }
    }

    public static void DrawWrapped(Vector4 color, string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, color);
        ImGui.TextWrapped(text);
        ImGui.PopStyleColor();
    }

    public static void DrawHelp(string text) => DrawWrapped(ImGuiColors.DalamudGrey, text);

    public static void VerticalSpace(float logicalPixels) =>
        ImGui.Dummy(new Vector2(0f, Px(logicalPixels)));
}
