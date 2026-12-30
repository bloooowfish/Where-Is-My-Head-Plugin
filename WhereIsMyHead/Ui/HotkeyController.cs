using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.System.Framework;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using WhereIsMyHead.Runtime;

namespace WhereIsMyHead.Ui;

internal sealed class HotkeyController
{
    private static readonly HotkeyAction[] Actions = Enum.GetValues<HotkeyAction>();

    private readonly Configuration configuration;
    private readonly IKeyState keyState;
    private readonly RenderPolicyCoordinator coordinator;
    private readonly PluginLogBuffer log;
    private readonly HashSet<VirtualKey> keysHeldAtCaptureStart = [];
    // 시작 직후 이미 눌려 있던 키로 오작동하지 않게 눌린 상태로 시작한다.
    private readonly bool[] wasDown = Enumerable.Repeat(true, Actions.Length).ToArray();
    private VirtualKey[]? recordableKeys;
    private bool recordingDrawn;

    public HotkeyController(
        Configuration configuration,
        IKeyState keyState,
        RenderPolicyCoordinator coordinator,
        PluginLogBuffer log)
    {
        this.configuration = configuration;
        this.keyState = keyState;
        this.coordinator = coordinator;
        this.log = log;
    }

    public HotkeyAction? Recording { get; private set; }

    public static string Label(HotkeyAction action) => action switch
    {
        HotkeyAction.ToggleWorld3D => "3D world toggle",
        HotkeyAction.RestoreAll => "Restore all",
        _ => action.ToString(),
    };

    public static bool IsAssignableHotkey(VirtualKey key) => key is not (
        VirtualKey.NO_KEY or VirtualKey.ESCAPE or
        VirtualKey.LBUTTON or VirtualKey.RBUTTON or VirtualKey.MBUTTON or VirtualKey.XBUTTON1 or VirtualKey.XBUTTON2 or
        VirtualKey.SHIFT or VirtualKey.LSHIFT or VirtualKey.RSHIFT or
        VirtualKey.CONTROL or VirtualKey.LCONTROL or VirtualKey.RCONTROL or
        VirtualKey.MENU or VirtualKey.LMENU or VirtualKey.RMENU or VirtualKey.LWIN or VirtualKey.RWIN);

    public HotkeyBinding Get(HotkeyAction action)
    {
        var keyName = action.ToString();
        if (this.configuration.Hotkeys is not null &&
            this.configuration.Hotkeys.TryGetValue(keyName, out var entry) &&
            entry is not null)
        {
            return new(entry.Key, entry.Modifiers);
        }

        return action switch
        {
            HotkeyAction.ToggleWorld3D => new(this.configuration.World3DHotkey, this.configuration.World3DHotkeyModifiers),
            HotkeyAction.RestoreAll => new(this.configuration.RestoreAllHotkey, this.configuration.RestoreAllHotkeyModifiers),
            _ => HotkeyBinding.None,
        };
    }

    public string Describe(HotkeyAction action) => this.Get(action).Format(key => key.GetFancyName());

    public void CancelRecording() => this.Recording = null;

    // 녹화 중인 버튼이 이번 프레임에 그려지지 않았으면(섹션 접힘 등) 녹화를 끝내 단축키가 막힌 채로 남지 않게 한다.
    public void EndFrame()
    {
        if (!this.recordingDrawn)
            this.Recording = null;
        this.recordingDrawn = false;
    }

    public void ResetInput()
    {
        this.Recording = null;
        Array.Fill(this.wasDown, true);
    }

    // Framework.Update에서 호출되어 UI 숨김·컷신·렌더 오류 상황에서도 단축키가 동작한다.
    public void Update()
    {
        foreach (var action in Actions)
        {
            var binding = this.Get(action);
            var index = (int)action;
            if (!IsAssignableHotkey(binding.Key) || !this.IsValid(binding.Key))
                continue;

            var isDown = this.keyState[binding.Key];
            var pressed = isDown && !this.wasDown[index];
            this.wasDown[index] = isDown;
            if (pressed && binding.Matches(this.ReadModifiers()) && this.CanTrigger(action))
                this.Execute(action);
        }
    }

    public void DrawBinding(HotkeyAction action)
    {
        if (this.Recording == action)
        {
            this.recordingDrawn = true;
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("Press a key or Ctrl/Alt/Shift combination (Esc to cancel)");
            this.PollRecording(action);
            return;
        }

        var binding = this.Get(action);
        var label = binding.IsSet ? $"Hotkey: {this.Describe(action)}" : "Set Hotkey";
        if (ImGui.Button($"{label}###Hotkey{action}"))
            this.StartRecording(action);

        if (binding.IsSet)
        {
            ImGui.SameLine();
            if (ImGui.Button($"Clear###HotkeyClear{action}"))
                this.Save(action, HotkeyBinding.None);
        }
    }

    private void StartRecording(HotkeyAction action)
    {
        this.recordableKeys ??= this.keyState.GetValidVirtualKeys()
            .Concat(this.keyState.GetExtendedVirtualKeys())
            .Where(key => key == VirtualKey.ESCAPE || IsAssignableHotkey(key))
            .Distinct()
            .OrderBy(key => key != VirtualKey.ESCAPE)
            .ToArray();
        this.keysHeldAtCaptureStart.Clear();
        foreach (var key in this.recordableKeys)
        {
            if (this.keyState[key])
                this.keysHeldAtCaptureStart.Add(key);
        }

        this.Recording = action;
        this.recordingDrawn = true;
    }

    private void PollRecording(HotkeyAction action)
    {
        foreach (var key in this.recordableKeys!)
        {
            if (!this.keyState[key])
                this.keysHeldAtCaptureStart.Remove(key);
            else if (!this.keysHeldAtCaptureStart.Contains(key))
            {
                this.Recording = null;
                if (key != VirtualKey.ESCAPE)
                    this.Save(action, new HotkeyBinding(key, this.ReadModifiers().Flags));
                break;
            }
        }
    }

    private void Save(HotkeyAction action, HotkeyBinding binding)
    {
        this.configuration.Hotkeys ??= new Dictionary<string, SerializedHotkeyBinding>();
        if (binding.IsSet)
        {
            this.configuration.Hotkeys[action.ToString()] = new SerializedHotkeyBinding
            {
                Key = binding.Key,
                Modifiers = binding.Modifiers,
            };
        }
        else
        {
            this.configuration.Hotkeys.Remove(action.ToString());
        }

        // Keep legacy v1 fields in sync for backwards compatibility.
        switch (action)
        {
            case HotkeyAction.ToggleWorld3D:
                this.configuration.World3DHotkey = binding.Key;
                this.configuration.World3DHotkeyModifiers = binding.Modifiers;
                break;
            case HotkeyAction.RestoreAll:
                this.configuration.RestoreAllHotkey = binding.Key;
                this.configuration.RestoreAllHotkeyModifiers = binding.Modifiers;
                break;
        }

        this.configuration.Save();
        this.wasDown[(int)action] = true;
        this.log.Push(binding.IsSet
            ? $"{Label(action)} hotkey set to {this.Describe(action)}."
            : $"{Label(action)} hotkey cleared.");
    }

    // 게임이 공용 키와 좌/우 키 중 어느 쪽만 갱신해도 놓치지 않게 모두 확인한다.
    private ModifierState ReadModifiers() => new(
        this.IsDown(VirtualKey.CONTROL) || this.IsDown(VirtualKey.LCONTROL) || this.IsDown(VirtualKey.RCONTROL),
        this.IsDown(VirtualKey.MENU) || this.IsDown(VirtualKey.LMENU) || this.IsDown(VirtualKey.RMENU),
        this.IsDown(VirtualKey.SHIFT) || this.IsDown(VirtualKey.LSHIFT) || this.IsDown(VirtualKey.RSHIFT),
        this.IsDown(VirtualKey.LWIN) || this.IsDown(VirtualKey.RWIN));

    private bool IsValid(VirtualKey key) =>
        this.keyState.IsVirtualKeyValid(key) || this.keyState.IsExtendedVirtualKeyValid(key);

    private bool IsDown(VirtualKey key) => this.IsValid(key) && this.keyState[key];

    private unsafe bool CanTrigger(HotkeyAction action)
    {
        if (this.Recording is not null || !PluginServices.ClientState.IsLoggedIn || ImGui.GetIO().WantTextInput)
            return false;

        var framework = Framework.Instance();
        if (framework == null || framework->WindowInactive)
            return false;

        // Game 2D UI가 꺼져 있으면 채팅 입력창이 보이지 않아 포커스를 풀 수 없으므로,
        // 전부 복구 단축키만은 게임 텍스트 입력 상태와 관계없이 동작한다.
        if (action == HotkeyAction.RestoreAll && !this.coordinator.CurrentDecision.Game2DUi.Enabled)
            return true;

        var atkModule = RaptureAtkModule.Instance();
        return atkModule != null &&
            AtkModule.MemberFunctionPointers.IsTextInputActive != null &&
            !atkModule->IsTextInputActive();
    }

    private void Execute(HotkeyAction action)
    {
        switch (action)
        {
            case HotkeyAction.ToggleWorld3D:
                this.coordinator.ToggleManualArea(RenderArea.World3D, "hotkey");
                break;
            case HotkeyAction.RestoreAll:
                this.coordinator.RestoreAllTemporary(source: "hotkey");
                break;
        }
    }
}
