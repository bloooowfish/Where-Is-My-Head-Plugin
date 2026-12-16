using System;
using Dalamud.Configuration;
using Dalamud.Game.ClientState.Keys;
using WhereIsMyHead.Runtime;
using WhereIsMyHead.Ui;

namespace WhereIsMyHead;

[Serializable]
internal sealed class Configuration : IPluginConfiguration, IRuntimeConfiguration
{
    public int Version { get; set; } = 1;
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

    public void Save() => PluginServices.PluginInterface.SavePluginConfig(this);
}
