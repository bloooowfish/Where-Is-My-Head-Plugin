using FFXIVClientStructs.FFXIV.Client.Graphics.Render;

namespace WhereIsMyHead.Hooking;

// 렌더 호출마다 생성되므로 힙 할당이 없는 struct로 둔다. ref struct라 박싱이나 필드 보관 같은
// 복사가 컴파일 단계에서 막히고, using의 패턴 기반 Dispose로만 정리된다.
internal readonly unsafe ref struct ManagerFlagGuard
{
    private const bool Armed = true;
    private static readonly object Gate = new();
    private static Session activeSession;

    private readonly Manager* manager;
    private readonly bool previous;
    private readonly bool active;
    private readonly bool suspended;
    private readonly int threadId;

    private readonly record struct Session(
        nint Manager,
        bool Previous,
        bool Armed,
        int ThreadId,
        bool Active);

    public ManagerFlagGuard(Manager* manager, bool arm)
        : this(manager, arm, unchecked((int)NativeMethods.GetCurrentThreadId()))
    {
    }

    public ManagerFlagGuard(Manager* manager, bool arm, int threadId)
    {
        if (manager == null)
            return;

        // 관찰 전용 guard는 같은 스레드가 연 세션이 있을 때만 일한다. 같은 스레드의 기록은 잠금 없이도 보이고,
        // 다른 스레드의 세션은 아래 ThreadId 조건에서 어차피 제외된다.
        if (!arm && !activeSession.Active)
            return;

        this.manager = manager;
        this.threadId = threadId;

        lock (Gate)
        {
            if (arm)
            {
                // 필드 위치는 ClientStructs의 타입 정의를 따르고 별도 오프셋을 보관하지 않는다.
                this.previous = this.manager->Is3DRenderingDisabled;
                this.manager->Is3DRenderingDisabled = Armed;
                this.active = true;
                activeSession = new((nint)manager, this.previous, Armed, threadId, true);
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
        if (!this.active && !this.suspended)
            return;

        lock (Gate)
        {
            if (this.suspended)
            {
                if (activeSession.Active &&
                    activeSession.Manager == (nint)this.manager &&
                    activeSession.ThreadId == this.threadId &&
                    this.manager->Is3DRenderingDisabled == this.previous)
                {
                    this.manager->Is3DRenderingDisabled = Armed;
                }

                return;
            }

            // 게임이나 다른 코드가 값을 바꿨다면 그 변경을 덮어쓰지 않는다.
            if (this.manager->Is3DRenderingDisabled == Armed)
                this.manager->Is3DRenderingDisabled = this.previous;

            if (activeSession.Active && activeSession.Manager == (nint)this.manager)
                activeSession = default;
        }
    }
}
