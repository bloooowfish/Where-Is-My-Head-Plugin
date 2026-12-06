using System;
using WhereIsMyHead.Hooking;

namespace WhereIsMyHead.Runtime;

// 창·단축키·명령어가 같은 규칙으로 저장 설정과 런타임 정책을 바꾸는 단일 진입점.
internal sealed class RenderControl
{
    private readonly Configuration configuration;
    private readonly RenderHookController renderHooks;
    private readonly PluginLogBuffer log;
    private readonly Action saveConfiguration;

    // saveConfiguration은 테스트가 PluginServices 없이 실행되도록 저장 동작을 바꿔 끼우는 용도다.
    public RenderControl(
        Configuration configuration,
        RenderHookController renderHooks,
        PluginLogBuffer log,
        Action? saveConfiguration = null)
    {
        this.configuration = configuration;
        this.renderHooks = renderHooks;
        this.log = log;
        this.saveConfiguration = saveConfiguration ?? configuration.Save;
    }

    public RenderPolicy SavedPolicy => this.configuration.ToRenderPolicy();

    public RenderPolicy RuntimePolicy => this.renderHooks.Policy;

    // 한 영역만 바꾼다. 자동 적용을 끈 재로그인 직후처럼 저장값과 런타임이 다를 때 다른 영역을 건드리지 않는다.
    public void Set(RenderArea area, bool enabled, string source)
    {
        this.configuration.SetEnabled(area, enabled);
        this.saveConfiguration();
        this.renderHooks.SetPolicy(this.RuntimePolicy.With(area, enabled));
        this.log.Push($"{RenderPolicy.Label(area)} {OnOff(enabled)} requested ({source}).");
    }

    // 토글은 화면에 보이는 런타임 상태를 기준으로 뒤집는다.
    public bool Toggle(RenderArea area, string source)
    {
        var enabled = !this.RuntimePolicy.IsEnabled(area);
        this.Set(area, enabled, source);
        return enabled;
    }

    public void SetAll(bool enabled, string source)
    {
        foreach (var area in new[] { RenderArea.Game2DUi, RenderArea.WorldSpaceUi, RenderArea.World3D })
            this.configuration.SetEnabled(area, enabled);
        this.saveConfiguration();
        this.renderHooks.SetPolicy(new RenderPolicy(enabled, enabled, enabled));
        this.log.Push($"All rendering {OnOff(enabled)} requested ({source}).");
    }

    public void ApplySaved(string source)
    {
        this.renderHooks.SetPolicy(this.SavedPolicy);
        this.log.Push($"Saved rendering settings requested ({source}).");
    }

    private static string OnOff(bool enabled) => enabled ? "ON" : "OFF";
}
