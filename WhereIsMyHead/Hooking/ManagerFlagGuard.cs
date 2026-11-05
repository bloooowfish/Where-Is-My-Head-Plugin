using System;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;

namespace WhereIsMyHead.Hooking;

internal sealed unsafe class ManagerFlagGuard : IDisposable
{
    private static readonly object Gate = new();
    private static Session activeSession;

    private readonly Manager* manager;
    private readonly bool previous;
    private readonly bool armed = true;
    private readonly bool active;
    private readonly bool suspended;

    private readonly record struct Session(
        nint Manager,
        bool Previous,
        bool Armed,
        int ThreadId,
        bool Active);

    public ManagerFlagGuard(Manager* manager, bool arm)
    {
        if (manager == null)
            return;

        this.manager = manager;
        var threadId = unchecked((int)NativeMethods.GetCurrentThreadId());

        lock (Gate)
        {
            if (arm)
            {
                // 필드 위치는 ClientStructs의 타입 정의를 따르고 별도 오프셋을 보관하지 않는다.
                this.previous = this.manager->Is3DRenderingDisabled;
                this.manager->Is3DRenderingDisabled = this.armed;
                this.active = true;
                activeSession = new((nint)manager, this.previous, this.armed, threadId, true);
                return;
            }

            if (activeSession.Active &&
                activeSession.Manager == (nint)manager &&
                activeSession.ThreadId == threadId &&
                this.manager->Is3DRenderingDisabled == activeSession.Armed)
            {
                this.previous = activeSession.Previous;
                this.manager->Is3DRenderingDisabled = this.previous;
                this.suspended = true;
            }
        }
    }

    public void Dispose()
    {
        lock (Gate)
        {
            if (this.suspended && this.manager != null)
            {
                if (activeSession.Active &&
                    activeSession.Manager == (nint)this.manager &&
                    activeSession.ThreadId == unchecked((int)NativeMethods.GetCurrentThreadId()) &&
                    this.manager->Is3DRenderingDisabled == this.previous)
                {
                    this.manager->Is3DRenderingDisabled = this.armed;
                }

                return;
            }

            if (!this.active || this.manager == null)
                return;

            // 게임이나 다른 코드가 값을 바꿨다면 그 변경을 덮어쓰지 않는다.
            if (this.manager->Is3DRenderingDisabled == this.armed)
                this.manager->Is3DRenderingDisabled = this.previous;

            if (activeSession.Active && activeSession.Manager == (nint)this.manager)
                activeSession = default;
        }
    }
}
