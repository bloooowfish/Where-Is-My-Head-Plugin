using System;
using System.Collections.Generic;
using Dalamud.Configuration;
using Dalamud.Game.ClientState.Keys;
using WhereIsMyHead.Runtime;
using WhereIsMyHead.Ui;

namespace WhereIsMyHead;

[Serializable]
internal sealed class SerializedHotkeyBinding
{
    public VirtualKey Key { get; set; } = VirtualKey.NO_KEY;
    public HotkeyModifiers Modifiers { get; set; }
}

[Serializable]
internal sealed class Configuration : IPluginConfiguration, IRuntimeConfiguration
{
    public const int CurrentVersion = 3;

    public int Version { get; set; } = CurrentVersion;
    public bool OpenOnLogin { get; set; }
    public bool AutoApplyAfterLogin { get; set; } = true;
    public bool Game2DUiEnabled { get; set; } = true;
    public bool WorldSpaceUiEnabled { get; set; } = true;
    public bool World3DEnabled { get; set; } = true;
    public VirtualKey World3DHotkey { get; set; } = VirtualKey.NO_KEY;
    // 기존 설정 파일에는 없으므로 기본값 None(조합키 없음)으로 읽힌다.
    public HotkeyModifiers World3DHotkeyModifiers { get; set; }
    public VirtualKey RestoreAllHotkey { get; set; } = VirtualKey.NO_KEY;
    public HotkeyModifiers RestoreAllHotkeyModifiers { get; set; }
    public bool ShowDtrVram { get; set; } = true;
    public bool ShowRecoveryBar { get; set; } = true;
    public RecoveryBarCorner RecoveryBarCorner { get; set; } = RecoveryBarCorner.BottomRight;

    // v2 properties
    public bool OnboardingCompleted { get; set; }
    public bool ConfirmGame2DOff { get; set; } = true;
    public bool HasConfirmedGame2DOffOnce { get; set; }
    public AutomationSettings Automation { get; set; } = new();
    public DtrDisplayMode DtrDisplayMode { get; set; } = DtrDisplayMode.VramOnly;
    public bool ShowBlackoutStandby { get; set; }
    public bool AutoTrimOnMinimize { get; set; }
    public bool EnableNvmlPower { get; set; }
    public bool EcoFpsLimitEnabled { get; set; }
    public int EcoFpsLimit { get; set; } = 30;
    public bool UseCustomDarkTheme { get; set; } = true;
    public Dictionary<string, SerializedHotkeyBinding> Hotkeys { get; set; } = new();

    public RenderPolicy ToRenderPolicy() => RenderPolicy.FromConfiguration(this);

    public void SetEnabled(RenderArea area, bool enabled)
    {
        switch (area)
        {
            case RenderArea.Game2DUi:
                this.Game2DUiEnabled = enabled;
                break;
            case RenderArea.WorldSpaceUi:
                this.WorldSpaceUiEnabled = enabled;
                break;
            case RenderArea.World3D:
                this.World3DEnabled = enabled;
                break;
        }
    }

    public bool MigrateIfNeeded()
    {
        var changed = false;

        if (this.Automation is null)
        {
            this.Automation = new AutomationSettings();
            changed = true;
        }

        if (this.Hotkeys is null)
        {
            this.Hotkeys = new Dictionary<string, SerializedHotkeyBinding>();
            changed = true;
        }

        if (this.Version < 2)
        {
            var hasCustomV1 =
                !this.Game2DUiEnabled ||
                !this.WorldSpaceUiEnabled ||
                !this.World3DEnabled ||
                !this.AutoApplyAfterLogin ||
                this.OpenOnLogin ||
                !this.ShowDtrVram ||
                !this.ShowRecoveryBar ||
                this.RecoveryBarCorner != RecoveryBarCorner.BottomRight ||
                this.World3DHotkey != VirtualKey.NO_KEY ||
                this.RestoreAllHotkey != VirtualKey.NO_KEY;

            if (hasCustomV1)
                this.OnboardingCompleted = true;

            this.DtrDisplayMode = this.ShowDtrVram ? DtrDisplayMode.VramOnly : DtrDisplayMode.Hidden;

            if (this.World3DHotkey != VirtualKey.NO_KEY && !this.Hotkeys.ContainsKey(nameof(HotkeyAction.ToggleWorld3D)))
            {
                this.Hotkeys[nameof(HotkeyAction.ToggleWorld3D)] = new SerializedHotkeyBinding
                {
                    Key = this.World3DHotkey,
                    Modifiers = this.World3DHotkeyModifiers,
                };
            }

            if (this.RestoreAllHotkey != VirtualKey.NO_KEY && !this.Hotkeys.ContainsKey(nameof(HotkeyAction.RestoreAll)))
            {
                this.Hotkeys[nameof(HotkeyAction.RestoreAll)] = new SerializedHotkeyBinding
                {
                    Key = this.RestoreAllHotkey,
                    Modifiers = this.RestoreAllHotkeyModifiers,
                };
            }

            this.Version = 2;
            changed = true;
        }

        if (this.Version < CurrentVersion)
        {
            if (this.DtrDisplayMode == DtrDisplayMode.Compact)
                this.DtrDisplayMode = DtrDisplayMode.VramOnly;

            this.Version = CurrentVersion;
            changed = true;
        }

        var clampedFps = this.EcoFpsLimit <= 0 ? 30 : Math.Clamp(this.EcoFpsLimit, 1, 240);
        if (clampedFps != this.EcoFpsLimit)
        {
            this.EcoFpsLimit = clampedFps;
            changed = true;
        }

        return changed;
    }

    public void Save() => PluginServices.PluginInterface.SavePluginConfig(this);
}
