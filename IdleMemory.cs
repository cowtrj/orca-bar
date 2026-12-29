using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;

internal sealed class IdleMemory
{
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    [DllImport("psapi.dll")] static extern bool EmptyWorkingSet(IntPtr process);
    readonly DispatcherTimer timer=new DispatcherTimer(DispatcherPriority.ApplicationIdle);
    readonly Stopwatch lastTrim=new Stopwatch();
    readonly Func<bool> interacting;
    bool startup=true, hidden, used;

    internal IdleMemory(Func<bool> interacting) {
        this.interacting=interacting;
        timer.Tick+=(s,e)=>Run();
    }
    internal void AfterUse() {
        used=true;
        Schedule(hidden);
    }
    internal void Schedule(bool isHidden) {
        hidden=isHidden;
        timer.Stop();
        if (!startup && !hidden && !used) return;
        double delay=startup ? 5 : Math.Max(hidden ? 8 : 15,90-lastTrim.Elapsed.TotalSeconds);
        timer.Interval=TimeSpan.FromSeconds(delay);
        timer.Start();
    }
    void Run() {
        timer.Stop();
        if (interacting()) { Schedule(hidden); return; }
        // One-shot only. Coalesce bursts of commands and avoid trimming on rapid alt-tabs.
        // EmptyWorkingSet evicts resident pages, it does not free committed memory.
        GC.Collect(GC.MaxGeneration,used ? GCCollectionMode.Forced : GCCollectionMode.Optimized,false);
        EmptyWorkingSet(GetCurrentProcess());
        startup=false; used=false;
        lastTrim.Restart();
    }
    internal void Stop() { timer.Stop(); }
}
