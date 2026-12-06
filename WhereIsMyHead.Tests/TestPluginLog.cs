using System;
using System.Reflection;
using Dalamud.Plugin.Services;

namespace WhereIsMyHead.Tests;

// 격리 경로는 PluginServices.Log에 기록하므로, 테스트에서는 아무 일도 하지 않는 로거를 넣는다.
public class TestPluginLog : DispatchProxy
{
    private static readonly object Gate = new();

    public static void Install()
    {
        lock (Gate)
        {
            if (PluginServices.Log is not null)
                return;

            var log = Create<IPluginLog, TestPluginLog>();
            typeof(PluginServices)
                .GetProperty(nameof(PluginServices.Log), BindingFlags.Static | BindingFlags.NonPublic)!
                .SetValue(null, log);
        }
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
        targetMethod?.ReturnType is { IsValueType: true } type && type != typeof(void)
            ? Activator.CreateInstance(type)
            : null;
}
