using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Colors;
using WhereIsMyHead.Runtime;

namespace WhereIsMyHead.Ui;

// Low-cost, crisp ImGui widgets with strict GlobalScale DPI scaling and zero SetWindowFontScale usage.
internal static class WimhWidgets
{
    public static float Scale => WimhTheme.Scale;

    public static float Px(float value) => WimhTheme.Px(value);

    public static Vector2 Px(float x, float y) => WimhTheme.Px(x, y);

    public static Vector4 OverallStatusColor(OverallStatus status) => status switch
    {
        OverallStatus.Full => WimhTheme.ActiveTextMuted,
        OverallStatus.Saving => WimhTheme.Success,
        OverallStatus.Starting => WimhTheme.Info,
        OverallStatus.Paused => WimhTheme.Warning,
        OverallStatus.Attention => WimhTheme.Danger,
        _ => WimhTheme.ActiveTextMuted,
    };

    public static Vector4 PolicySourceColor(PolicySource source) => source switch
    {
        PolicySource.Safety => WimhTheme.Danger,
        PolicySource.Manual => WimhTheme.Warning,
        PolicySource.AutoRestore => WimhTheme.Info,
        PolicySource.AutoSave => WimhTheme.Success,
        _ => WimhTheme.ActiveTextMuted,
    };

    // Pure-pill 38x20 capsule toggle switch: no jammed ON/OFF text inside the pill.
    // Active = Success green, OFF = calm muted slate (never red for an intentional OFF).
    public static bool ToggleSwitch(string id, bool active, out bool clicked)
    {
        var size = Px(38f, 20f);
        var pos = ImGui.GetCursorScreenPos();
        clicked = ImGui.InvisibleButton(id, size);
        var hovered = ImGui.IsItemHovered();
        if (hovered)
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);

        var drawList = ImGui.GetWindowDrawList();
        var radius = size.Y * 0.5f;

        Vector4 trackVec;
        if (active)
        {
            trackVec = hovered
                ? new Vector4(0.30f, 0.89f, 0.60f, 1.00f)
                : WimhTheme.Success;
        }
        else
        {
            trackVec = hovered
                ? WimhTheme.Hex(0x3F4554)
                : WimhTheme.Hex(0x2F3441);
        }

        drawList.AddRectFilled(pos, pos + size, WimhTheme.U32(trackVec), radius);
        drawList.AddRect(
            pos,
            pos + size,
            WimhTheme.U32(active ? trackVec with { W = 0.85f } : WimhTheme.ActiveBorderStrong),
            radius);

        var knobPad = Px(2.5f);
        var knobRadius = radius - knobPad;
        var knobX = active ? pos.X + size.X - radius : pos.X + radius;
        var knobCenter = new Vector2(knobX, pos.Y + radius);
        drawList.AddCircleFilled(
            knobCenter + new Vector2(0f, Px(1f)),
            knobRadius,
            WimhTheme.U32(new Vector4(0f, 0f, 0f, 0.25f)));
        drawList.AddCircleFilled(
            knobCenter,
            knobRadius,
            WimhTheme.U32(new Vector4(0.97f, 0.98f, 1.00f, 1.00f)));

        return clicked ? !active : active;
    }

    // Unified rounded track segmented control with elevated highlighted active pill segment.
    public static bool SegmentedControl(
        string id,
        ReadOnlySpan<string> labels,
        int selectedIndex,
        out int clickedIndex)
    {
        clickedIndex = -1;
        if (labels.Length == 0)
            return false;

        var totalWidth = MathF.Max(Px(120f), ImGui.GetContentRegionAvail().X);
        var height = MathF.Max(Px(30f), ImGui.GetFrameHeight() + Px(4f));
        var pad = Px(3f);
        var segWidth = (totalWidth - (pad * 2f)) / labels.Length;
        var outerMin = ImGui.GetCursorScreenPos();
        var outerMax = outerMin + new Vector2(totalWidth, height);
        var outerRounding = Px(WimhTheme.RadiusMd);
        var segRounding = Px(WimhTheme.RadiusSm);

        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(outerMin, outerMax, WimhTheme.U32(WimhTheme.ActiveInput), outerRounding);
        draw.AddRect(outerMin, outerMax, WimhTheme.U32(WimhTheme.ActiveBorder), outerRounding);

        var anyClicked = false;
        for (var i = 0; i < labels.Length; i++)
        {
            var segMin = new Vector2(outerMin.X + pad + (i * segWidth), outerMin.Y + pad);
            var segSize = new Vector2(segWidth, height - (pad * 2f));
            ImGui.SetCursorScreenPos(segMin);
            if (ImGui.InvisibleButton($"{id}_seg_{i}", segSize))
            {
                clickedIndex = i;
                anyClicked = true;
            }

            var hovered = ImGui.IsItemHovered();
            if (hovered)
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);

            var selected = i == selectedIndex;
            if (selected)
            {
                var activeBg = hovered ? WimhTheme.AccentHover : WimhTheme.Accent;
                draw.AddRectFilled(segMin, segMin + segSize, WimhTheme.U32(activeBg), segRounding);
            }
            else if (hovered)
            {
                draw.AddRectFilled(segMin, segMin + segSize, WimhTheme.U32(WimhTheme.ActiveSurfaceHover), segRounding);
            }

            var textSize = ImGui.CalcTextSize(labels[i]);
            var textPos = new Vector2(
                segMin.X + ((segSize.X - textSize.X) * 0.5f),
                segMin.Y + ((segSize.Y - textSize.Y) * 0.5f));
            var textColor = selected
                ? WimhTheme.ContrastText(WimhTheme.Accent)
                : (hovered ? WimhTheme.ActiveTextStrong : WimhTheme.ActiveTextMuted);
            draw.PushClipRect(segMin, segMin + segSize, true);
            draw.AddText(textPos, WimhTheme.U32(textColor), labels[i]);
            draw.PopClipRect();
        }

        ImGui.SetCursorScreenPos(new Vector2(outerMin.X, outerMax.Y));
        ImGui.Dummy(new Vector2(totalWidth, 0f));
        return anyClicked;
    }

    public static bool PrimaryButton(string label, Vector2? size = null)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, WimhTheme.Accent);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, WimhTheme.AccentHover);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, WimhTheme.AccentActive);
        ImGui.PushStyleColor(ImGuiCol.Text, WimhTheme.ContrastText(WimhTheme.Accent));
        var clicked = ImGui.Button(label, size ?? Vector2.Zero);
        if (ImGui.IsItemHovered())
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        ImGui.PopStyleColor(4);
        return clicked;
    }

    public static bool SecondaryButton(string label, Vector2? size = null)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, WimhTheme.ActiveButtonBg);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, WimhTheme.ActiveButtonHover);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, WimhTheme.ActiveButtonActive);
        ImGui.PushStyleColor(ImGuiCol.Text, WimhTheme.ActiveTextStrong);
        var clicked = ImGui.Button(label, size ?? Vector2.Zero);
        if (ImGui.IsItemHovered())
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        ImGui.PopStyleColor(4);
        return clicked;
    }

    public static bool NavItem(
        string id,
        FontAwesomeIcon icon,
        string label,
        bool selected,
        float width,
        Vector4? dotColor = null)
    {
        var height = MathF.Max(Px(28f), ImGui.GetTextLineHeight() + Px(9f));
        var size = new Vector2(width, height);
        var pos = ImGui.GetCursorScreenPos();

        var clicked = ImGui.InvisibleButton(id, size);
        var hovered = ImGui.IsItemHovered();
        if (hovered)
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);

        var draw = ImGui.GetWindowDrawList();
        var rounding = Px(WimhTheme.RadiusMd);
        if (selected)
        {
            draw.AddRectFilled(pos, pos + size, WimhTheme.U32(WimhTheme.AccentSoft), rounding);
            var barX = pos.X + Px(2f);
            draw.AddRectFilled(
                new Vector2(barX, pos.Y + Px(6f)),
                new Vector2(barX + Px(3f), pos.Y + height - Px(6f)),
                WimhTheme.U32(WimhTheme.Accent),
                Px(2f));
        }
        else if (hovered)
        {
            draw.AddRectFilled(pos, pos + size, WimhTheme.U32(WimhTheme.ActiveSurfaceHover), rounding);
        }

        var iconColor = selected ? WimhTheme.AccentHover : (hovered ? WimhTheme.ActiveText : WimhTheme.ActiveTextMuted);
        var textColor = selected ? WimhTheme.ActiveTextStrong : (hovered ? WimhTheme.ActiveText : WimhTheme.ActiveTextMuted);
        var iconStr = icon.ToIconString();

        var handle = PluginServices.UiBuilder.IconFontFixedWidthHandle;
        var pushed = false;
        if (handle.Available)
        {
            handle.Push();
            pushed = true;
        }

        try
        {
            var iconSize = ImGui.CalcTextSize(iconStr);
            var iconPos = new Vector2(pos.X + Px(11f), pos.Y + ((height - iconSize.Y) * 0.5f));
            draw.AddText(iconPos, WimhTheme.U32(iconColor), iconStr);
        }
        finally
        {
            if (pushed)
                handle.Pop();
        }

        var textSize = ImGui.CalcTextSize(label);
        var textPos = new Vector2(pos.X + Px(34f), pos.Y + ((height - textSize.Y) * 0.5f));
        var rightReserve = Px(dotColor.HasValue ? 18f : 8f);
        draw.PushClipRect(pos, pos + size - new Vector2(rightReserve, 0f), true);
        draw.AddText(textPos, WimhTheme.U32(textColor), label);
        draw.PopClipRect();

        if (dotColor is { } dc)
        {
            var dotCenter = new Vector2(pos.X + width - Px(10f), pos.Y + (height * 0.5f));
            draw.AddCircleFilled(dotCenter, Px(4.5f), WimhTheme.U32(dc with { W = 0.28f }), 12);
            draw.AddCircleFilled(dotCenter, Px(3f), WimhTheme.U32(dc), 12);
        }

        return clicked;
    }

    public static void ThinProgressBar(float fraction, float heightPx, Vector4 fillColor)
    {
        var clamped = Math.Clamp(fraction, 0f, 1f);
        var width = MathF.Max(Px(20f), ImGui.GetContentRegionAvail().X);
        var height = Px(heightPx);
        var pos = ImGui.GetCursorScreenPos();
        var size = new Vector2(width, height);
        var rounding = height * 0.5f;

        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(pos, pos + size, WimhTheme.U32(WimhTheme.ActiveInput), rounding);
        if (clamped > 0.005f)
        {
            var fillW = MathF.Max(height, width * clamped);
            draw.AddRectFilled(
                pos,
                pos + new Vector2(MathF.Min(fillW, width), height),
                WimhTheme.U32(fillColor),
                rounding);
        }

        ImGui.Dummy(size);
    }

    public static void PillBadge(string text, Vector4 color)
    {
        var padX = Px(7f);
        var padY = Px(2f);
        var textSize = ImGui.CalcTextSize(text);
        var badgeSize = new Vector2(textSize.X + (padX * 2f), textSize.Y + (padY * 2f));
        var pos = ImGui.GetCursorScreenPos();
        var lineH = MathF.Max(badgeSize.Y, ImGui.GetTextLineHeight());
        pos.Y += MathF.Max(0f, (lineH - badgeSize.Y) * 0.5f);

        ImGui.Dummy(new Vector2(badgeSize.X, lineH));

        var draw = ImGui.GetWindowDrawList();
        var max = pos + badgeSize;
        var rounding = badgeSize.Y * 0.5f;
        draw.AddRectFilled(pos, max, WimhTheme.U32(color with { W = 0.16f }), rounding);
        draw.AddRect(pos, max, WimhTheme.U32(color with { W = 0.50f }), rounding);
        draw.AddText(new Vector2(pos.X + padX, pos.Y + padY), WimhTheme.U32(color), text);
    }

    public static void StatusBadge(string text, Vector4 color) => PillBadge(text, color);

    public static void StatusDot(Vector4 color, float radiusPx = 4f)
    {
        var r = Px(radiusPx);
        var frameH = ImGui.GetTextLineHeight();
        var pos = ImGui.GetCursorScreenPos();
        var center = new Vector2(pos.X + r + Px(1f), pos.Y + (frameH * 0.5f));
        var draw = ImGui.GetWindowDrawList();
        draw.AddCircleFilled(center, r + Px(2f), WimhTheme.U32(color with { W = 0.25f }), 12);
        draw.AddCircleFilled(center, r, WimhTheme.U32(color), 12);
        ImGui.Dummy(new Vector2((r * 2f) + Px(3f), frameH));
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

    // DrawList-centered icon button: zero FramePadding clipping at any DPI scale.
    public static bool IconButton(string id, FontAwesomeIcon icon, string tooltip, Vector2? size = null, bool subtle = false)
    {
        var btnSize = size ?? new Vector2(ImGui.GetFrameHeight(), ImGui.GetFrameHeight());
        var pos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton($"###{id}", btnSize);
        var hovered = ImGui.IsItemHovered();
        var active = ImGui.IsItemActive();
        if (hovered)
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);

        var draw = ImGui.GetWindowDrawList();
        var rounding = Px(WimhTheme.RadiusSm);

        if (!subtle)
        {
            var bg = active ? WimhTheme.ActiveButtonActive : (hovered ? WimhTheme.ActiveButtonHover : WimhTheme.ActiveButtonBg);
            draw.AddRectFilled(pos, pos + btnSize, WimhTheme.U32(bg), rounding);
            draw.AddRect(pos, pos + btnSize, WimhTheme.U32(WimhTheme.ActiveBorderStrong), rounding);
        }
        else if (active || hovered)
        {
            var bg = active ? WimhTheme.ActiveButtonActive : WimhTheme.ActiveSurfaceHover;
            draw.AddRectFilled(pos, pos + btnSize, WimhTheme.U32(bg), rounding);
        }

        var handle = PluginServices.UiBuilder.IconFontFixedWidthHandle;
        var pushed = false;
        if (handle.Available)
        {
            handle.Push();
            pushed = true;
        }

        try
        {
            var iconStr = icon.ToIconString();
            var iconSz = ImGui.CalcTextSize(iconStr);
            var iconPos = new Vector2(
                MathF.Round(pos.X + ((btnSize.X - iconSz.X) * 0.5f)),
                MathF.Round(pos.Y + ((btnSize.Y - iconSz.Y) * 0.5f)));
            var iconCol = hovered || active ? WimhTheme.ActiveTextStrong : WimhTheme.ActiveText;
            draw.AddText(iconPos, WimhTheme.U32(iconCol), iconStr);
        }
        finally
        {
            if (pushed)
                handle.Pop();
        }

        if (!string.IsNullOrEmpty(tooltip) && hovered)
            ImGui.SetTooltip(tooltip);

        return clicked;
    }

    // Icon + CaretDown button with zero raw Unicode arrows.
    public static bool IconCaretButton(string id, FontAwesomeIcon icon, Vector2 size, string? tooltip = null)
    {
        var pos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton(id, size);
        var hovered = ImGui.IsItemHovered();
        var active = ImGui.IsItemActive();
        if (hovered)
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);

        var draw = ImGui.GetWindowDrawList();
        var bg = active ? WimhTheme.ActiveButtonActive : (hovered ? WimhTheme.ActiveButtonHover : WimhTheme.ActiveButtonBg);
        var rounding = Px(WimhTheme.RadiusSm);
        draw.AddRectFilled(pos, pos + size, WimhTheme.U32(bg), rounding);
        draw.AddRect(pos, pos + size, WimhTheme.U32(WimhTheme.ActiveBorderStrong), rounding);

        var handle = PluginServices.UiBuilder.IconFontFixedWidthHandle;
        var pushed = false;
        if (handle.Available)
        {
            handle.Push();
            pushed = true;
        }

        try
        {
            var leftStr = icon.ToIconString();
            var rightStr = FontAwesomeIcon.CaretDown.ToIconString();
            var leftSz = ImGui.CalcTextSize(leftStr);
            var rightSz = ImGui.CalcTextSize(rightStr);
            var gap = Px(3f);
            var totalW = leftSz.X + gap + rightSz.X;
            var startX = pos.X + ((size.X - totalW) * 0.5f);
            var textCol = WimhTheme.U32(WimhTheme.ActiveTextStrong);
            draw.AddText(new Vector2(startX, pos.Y + ((size.Y - leftSz.Y) * 0.5f)), textCol, leftStr);
            draw.AddText(new Vector2(startX + leftSz.X + gap, pos.Y + ((size.Y - rightSz.Y) * 0.5f)), textCol, rightStr);
        }
        finally
        {
            if (pushed)
                handle.Pop();
        }

        if (!string.IsNullOrEmpty(tooltip) && hovered)
            ImGui.SetTooltip(tooltip);

        return clicked;
    }

    public static bool PresetButton(string label, bool selected, float width)
    {
        if (selected)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, WimhTheme.AccentSoft);
            ImGui.PushStyleColor(ImGuiCol.Border, WimhTheme.Accent);
            ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, Px(1f));
        }

        try
        {
            var clicked = ImGui.Button(label, new Vector2(width, 0f));
            if (ImGui.IsItemHovered())
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            return clicked;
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
            ImGui.PushStyleColor(ImGuiCol.Button, WimhTheme.AccentSoft);
            ImGui.PushStyleColor(ImGuiCol.Border, WimhTheme.Accent);
            ImGui.PushStyleColor(ImGuiCol.Text, WimhTheme.ActiveTextStrong);
        }
        else
        {
            ImGui.PushStyleColor(ImGuiCol.Button, WimhTheme.ActiveInput);
            ImGui.PushStyleColor(ImGuiCol.Border, WimhTheme.ActiveBorder);
            ImGui.PushStyleColor(ImGuiCol.Text, WimhTheme.ActiveTextMuted);
        }

        try
        {
            var clicked = ImGui.SmallButton(label);
            if (ImGui.IsItemHovered())
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            return clicked;
        }
        finally
        {
            ImGui.PopStyleColor(3);
        }
    }

    public static void DrawWrapped(Vector4 color, string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, color);
        ImGui.TextWrapped(text);
        ImGui.PopStyleColor();
    }

    public static void DrawHelp(string text) => DrawWrapped(WimhTheme.ActiveTextMuted, text);

    public static void VerticalSpace(float logicalPixels) =>
        ImGui.Dummy(new Vector2(0f, Px(logicalPixels)));
}
