using System;
using System.Runtime.InteropServices;
using System.Windows.Threading;

// All hooks are installed on the WPF dispatcher. The native callbacks only
// schedule a single check, so a stale notification never chooses the target.
internal sealed class ForegroundFollow : IDisposable
{
    const uint Foreground=3, MinimizeStart=0x16, MinimizeEnd=0x17, Destroy=0x8001;
    const uint SkipOwnProcess=2; // WINEVENT_OUTOFCONTEXT is zero
    delegate void WinEvent(IntPtr hook, uint kind, IntPtr hwnd, int obj, int child, uint thread, uint time);
    [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module,
        WinEvent callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint process);
    [DllImport("kernel32.dll")] static extern uint GetCurrentProcessId();

    readonly WinEvent callback;
    readonly IntPtr foreground, minimize;
    readonly Action<bool> update;
    readonly DispatcherTimer settle=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(165) };
    readonly DispatcherTimer fallback=new DispatcherTimer();
    IntPtr destroy, watched;
    uint watchedPid;
    bool disposed;

    internal ForegroundFollow(Action<bool> update) {
        this.update=update;
        callback=OnEvent;
        foreground=SetWinEventHook(Foreground,Foreground,IntPtr.Zero,callback,0,0,SkipOwnProcess);
        minimize=SetWinEventHook(MinimizeStart,MinimizeEnd,IntPtr.Zero,callback,0,0,SkipOwnProcess);
        settle.Tick+=(s,e)=>{ settle.Stop(); Refresh(); };
        fallback.Interval=TimeSpan.FromSeconds(foreground==IntPtr.Zero || minimize==IntPtr.Zero ? 1 : 10);
        fallback.Tick+=(s,e)=>{ if (!settle.IsEnabled) Refresh(); };
        fallback.Start();
    }
    void OnEvent(IntPtr hook, uint kind, IntPtr hwnd, int obj, int child, uint thread, uint time) {
        if (kind==Destroy && (hwnd!=watched || obj!=0 || child!=0)) return;
        Schedule();
    }
    internal void Schedule() {
        if (!disposed && !settle.IsEnabled) settle.Start();
    }
    // Testable policy shared by live notifications and the missed-event fallback.
    internal static bool? Decide(bool orca, bool minimized, bool ownWindow, bool interacting, bool paused) {
        if (paused) return false;
        if (interacting || ownWindow) return null;
        return orca && !minimized;
    }
    internal bool Paused { get; set; }
    internal Func<bool> Interacting { get; set; }
    internal void Refresh() {
        if (disposed) return;
        var top=ChatClient.GetForegroundWindow();
        uint pid;
        GetWindowThreadProcessId(top,out pid);
        bool own=pid==GetCurrentProcessId();
        bool interacting=Interacting!=null && Interacting();
        bool orca=!own && ChatClient.IsOrca(top);
        bool? show=Decide(orca,orca && ChatClient.IsIconic(top),own,interacting,Paused);
        if (!show.HasValue) return;
        if (ChatClient.GetForegroundWindow()!=top) { Schedule(); return; }
        Watch(show.Value ? top : IntPtr.Zero,show.Value ? pid : 0);
        update(show.Value);
    }
    void Watch(IntPtr hwnd, uint pid) {
        if (hwnd==watched && pid==watchedPid) return;
        if (destroy!=IntPtr.Zero) UnhookWinEvent(destroy);
        watched=hwnd; watchedPid=pid;
        // Never subscribe to every desktop object's destruction.
        destroy=pid==0 ? IntPtr.Zero : SetWinEventHook(Destroy,Destroy,IntPtr.Zero,callback,pid,0,SkipOwnProcess);
    }
    public void Dispose() {
        disposed=true;
        settle.Stop(); fallback.Stop();
        Watch(IntPtr.Zero,0);
        if (foreground!=IntPtr.Zero) UnhookWinEvent(foreground);
        if (minimize!=IntPtr.Zero) UnhookWinEvent(minimize);
    }
}
