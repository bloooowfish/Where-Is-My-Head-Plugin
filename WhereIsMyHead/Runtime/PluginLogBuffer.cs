using System;
using System.Collections.Generic;
using System.Linq;

namespace WhereIsMyHead.Runtime;

internal sealed class PluginLogBuffer
{
    private readonly object gate = new();
    private readonly Queue<string> lines = new();

    public void Push(string line)
    {
        lock (this.gate)
        {
            this.lines.Enqueue($"{DateTime.Now:HH:mm:ss} {line}");
            while (this.lines.Count > 1000)
                this.lines.Dequeue();
        }
    }

    public string[] Snapshot(int maxLines = 1000)
    {
        lock (this.gate)
            return this.lines.TakeLast(Math.Max(0, maxLines)).ToArray();
    }

    public void Clear()
    {
        lock (this.gate)
            this.lines.Clear();
    }
}

