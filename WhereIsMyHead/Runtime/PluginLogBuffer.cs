using System;

namespace WhereIsMyHead.Runtime;

internal readonly record struct PluginLogSnapshot(string[] Lines, int TotalCount, long Version);

internal sealed class PluginLogBuffer
{
    public const int Capacity = 1000;

    private readonly object gate = new();
    // 고정 크기 링 버퍼라 오래된 줄을 버릴 때 배열을 옮기지 않는다.
    private readonly string[] lines = new string[Capacity];
    private int start;
    private int count;
    private long version;

    // 창은 매 프레임 이 값만 비교하고, 바뀌었을 때만 Snapshot을 다시 만든다.
    public long Version
    {
        get { lock (this.gate) return this.version; }
    }

    public void Push(string line)
    {
        var entry = $"{DateTime.Now:HH:mm:ss} {line}";
        lock (this.gate)
        {
            if (this.count == Capacity)
            {
                this.lines[this.start] = entry;
                this.start = (this.start + 1) % Capacity;
            }
            else
            {
                this.lines[(this.start + this.count) % Capacity] = entry;
                this.count++;
            }

            this.version++;
        }
    }

    public PluginLogSnapshot Snapshot(int maxLines = Capacity)
    {
        lock (this.gate)
        {
            var take = Math.Clamp(maxLines, 0, this.count);
            var result = new string[take];
            var first = this.start + this.count - take;
            for (var i = 0; i < take; i++)
                result[i] = this.lines[(first + i) % Capacity];
            return new(result, this.count, this.version);
        }
    }

    public void Clear()
    {
        lock (this.gate)
        {
            Array.Clear(this.lines);
            this.start = 0;
            this.count = 0;
            this.version++;
        }
    }
}
