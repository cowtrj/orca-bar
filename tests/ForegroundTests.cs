// Compile from the source root:
// & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /platform:x64 /r:System.Drawing.dll /r:System.Windows.Forms.dll /out:out\ForegroundTests.exe tests\ForegroundTests.cs
// Run with the working directory set to the portable folder and Orca in front:
// ForegroundTests.exe <OrcaBar PID> [settleMs] [Alt+1] [Alt+2] ...
// Pass --menus instead of settleMs to verify menu dismissal and focus restoration.
// Optional key arguments check occupancy only. They never send a key or assert ownership.
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

internal static class ForegroundTests
{
    delegate bool Visitor(IntPtr window, IntPtr context);
    [DllImport("user32.dll")] static extern bool EnumWindows(Visitor visit, IntPtr context);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out int pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr window, StringBuilder text, int size);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr window, StringBuilder text, int size);
    [DllImport("user32.dll")] static extern bool GetLastInputInfo([In,Out] int[] input);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll",SetLastError=true)] static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr window, int id);

    static IntPtr orca, bar;
    static Process app;
    static int orcaPid, lastInput, settleMs = 500;
    static Point cursor;
    static readonly string OrcaPath = Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), @"Programs\orca\Orca.exe");
    static readonly string BarPath = Path.Combine(Environment.CurrentDirectory, "OrcaBar.exe");

    static void Require(bool ok, string why)
    {
        if (!ok) throw new InvalidOperationException(why);
    }

    static int InputTime()
    {
        int[] info = { 8, 0 };
        Require(GetLastInputInfo(info), "Cannot check user activity.");
        return info[1];
    }

    static void Idle()
    {
        Point now;
        Require(InputTime() == lastInput && GetCursorPos(out now) && now == cursor, "User activity detected.");
    }

    static bool Matches(IntPtr window, int pid, string title, string cls, bool prefix = false)
    {
        var text = new StringBuilder(256);
        int owner;
        return window != IntPtr.Zero && GetWindowThreadProcessId(window, out owner) != 0 && owner == pid &&
            GetWindowText(window, text, text.Capacity) > 0 && text.ToString() == title &&
            GetClassName(window, text, text.Capacity) > 0 &&
            (prefix ? text.ToString().StartsWith(cls, StringComparison.Ordinal) : text.ToString() == cls);
    }

    static bool IsBar(IntPtr window)
    {
        // A WPF window keeps its HWND when hidden. Include invisible windows in the search.
        return Matches(window, app.Id, "Orca 快切", "HwndWrapper[", true);
    }

    static void Guard(IntPtr foreground)
    {
        Require(!app.HasExited && IsBar(bar) && IsWindowEnabled(bar) &&
            String.Equals(app.MainModule.FileName, BarPath, StringComparison.OrdinalIgnoreCase), "Unexpected bar instance or active dialog.");
        Require(Matches(orca, orcaPid, "Orca", "Chrome_WidgetWin_1") && IsWindowEnabled(orca) &&
            IsWindowVisible(orca) && !IsIconic(orca), "Orca window changed.");
        using (var p = Process.GetProcessById(orcaPid))
            Require(String.Equals(p.MainModule.FileName, OrcaPath, StringComparison.OrdinalIgnoreCase), "Unexpected Orca executable.");
        Require(GetForegroundWindow() == foreground, "Unexpected foreground window.");
        Idle();
    }

    static void Sample(string state, long elapsed)
    {
        app.Refresh();
        int ex = GetWindowLong(bar, -20);
        Console.WriteLine("{0} t={1}ms WS={2:F2}MiB Private={3:F2}MiB NOACTIVATE={4} TOPMOST={5}",
            state, elapsed, app.WorkingSet64 / 1048576.0, app.PrivateMemorySize64 / 1048576.0,
            (ex & 0x08000000) != 0, (ex & 8) != 0);
        Require((ex & 0x08000008) == 0x08000008, "Missing NOACTIVATE or TOPMOST.");
    }

    static void CheckKeys(string[] args)
    {
        for (int i = 2; i < args.Length; i++) {
            Idle();
            if (RegisterHotKey(IntPtr.Zero, 137, 0x4001, args[i][4])) {
                Require(UnregisterHotKey(IntPtr.Zero, 137), "Could not release probe.");
                throw new InvalidOperationException(args[i] + " was free.");
            }
            Require(Marshal.GetLastWin32Error() == 1409, "Unexpected RegisterHotKey result.");
            Console.WriteLine("{0} occupied (owner unknown)", args[i]);
        }
    }

    static void Observe(IntPtr foreground, bool visible, string phase, string[] args, IntPtr previous)
    {
        var clock = Stopwatch.StartNew();
        // Activation can finish asynchronously when crossing input queues.
        // Accept only the previous window or a brief null handle during handoff.
        while (true) {
            IntPtr now = GetForegroundWindow();
            if (now == foreground) break;
            Idle();
            Require((now == previous || now == IntPtr.Zero) && clock.ElapsedMilliseconds < 750,
                "Windows did not activate the expected window.");
            Application.DoEvents();
            Thread.Sleep(10);
        }
        clock.Restart();
        long transition = -1;
        while (true) {
            Application.DoEvents();
            Idle();
            Require(GetForegroundWindow() == foreground, "Foreground changed during " + phase);
            long elapsed = clock.ElapsedMilliseconds;
            if (transition < 0) {
                Require(elapsed < 4000, "Visibility timeout: " + phase);
                if (IsWindowVisible(bar) == visible) {
                    transition = elapsed;
                    Guard(foreground);
                    Sample(phase, elapsed);
                    CheckKeys(args);
                }
            } else {
                Require(IsWindowVisible(bar) == visible, "Visibility changed again: " + phase);
                if (elapsed - transition >= settleMs) {
                    Guard(foreground);
                    Sample(phase + " stable", elapsed);
                    return;
                }
            }
            Thread.Sleep(10);
        }
    }

    // Target only the verified app's callback window / menu owner. No global input.
    [StructLayout(LayoutKind.Sequential)]
    struct TrayId { public uint size; public IntPtr hwnd; public uint id; public Guid guid; }
    [StructLayout(LayoutKind.Sequential)]
    struct GuiInfo {
        public int size, flags;
        public IntPtr active, focus, capture, menuOwner, moveSize, caret;
        public int left, top, right, bottom;
    }
    [DllImport("shell32.dll")] static extern int Shell_NotifyIconGetRect(ref TrayId icon, out Rectangle bounds);
    [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint thread,ref GuiInfo info);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window,int msg,IntPtr w,IntPtr l);

    static IntPtr TrayWindow()
    {
        IntPtr result=IntPtr.Zero;
        EnumWindows((h,arg)=>{
            int pid;
            if (GetWindowThreadProcessId(h,out pid)==0 || pid!=app.Id) return true;
            var cls=new StringBuilder(120);
            if (GetClassName(h,cls,cls.Capacity)==0 || !cls.ToString().StartsWith("WindowsForms10.")) return true;
            var icon=new TrayId { size=(uint)Marshal.SizeOf(typeof(TrayId)), hwnd=h, id=1 };
            Rectangle rect;
            if (Shell_NotifyIconGetRect(ref icon,out rect)<0) return true;
            result=h;
            return false;
        },IntPtr.Zero);
        return result;
    }

    static IntPtr MenuOwner()
    {
        int pid;
        var info=new GuiInfo { size=Marshal.SizeOf(typeof(GuiInfo)) };
        uint thread=GetWindowThreadProcessId(bar,out pid);
        Require(thread!=0 && pid==app.Id && GetGUIThreadInfo(thread,ref info), "Unknown bar thread.");
        return info.menuOwner;
    }

    static void MenuCase(bool tray, bool escape)
    {
        Guard(orca);
        IntPtr target=tray ? TrayWindow() : bar;
        int pid;
        Require(target!=IntPtr.Zero && GetWindowThreadProcessId(target,out pid)!=0 &&
                pid==app.Id && IsWindowVisible(bar) && MenuOwner()==IntPtr.Zero,"Unexpected menu target.");
        Guard(orca);
        Require(tray ? PostMessage(target,0x800,(IntPtr)1,(IntPtr)0x205) :
                       PostMessage(target,0x7b,bar,(IntPtr)(-1)), "Open failed.");
        var timer=Stopwatch.StartNew();
        IntPtr owner;
        while ((owner=MenuOwner())==IntPtr.Zero) {
            Idle();
            Require(timer.ElapsedMilliseconds<1500,"No native menu.");
            Thread.Sleep(10);
        }
        Thread.Sleep(250); // Longer than the foreground settle time.
        Guard(owner);
        Require(owner!=bar && IsWindowVisible(bar) && GetWindowThreadProcessId(owner,out pid)!=0 &&
                pid==app.Id && MenuOwner()==owner, "Menu failed to protect the pill.");
        timer.Restart();
        // Esc or a simulated WM_ACTIVATEAPP loss directed only to the transient owner.
        Require(PostMessage(owner,escape ? 0x100 : 0x1c,escape ? (IntPtr)27 : IntPtr.Zero,IntPtr.Zero),
                "Dismiss failed.");
        while (MenuOwner()!=IntPtr.Zero || GetForegroundWindow()!=orca) {
            Idle();
            Require(timer.ElapsedMilliseconds<1200,"Menu stuck or focus not restored.");
            Thread.Sleep(5);
        }
        long elapsed=timer.ElapsedMilliseconds;
        Thread.Sleep(260);
        Guard(orca);
        Require(IsWindowVisible(bar) && MenuOwner()==IntPtr.Zero,"Menu reappeared or bar hidden.");
        Console.WriteLine("PASS {0} / {1} in {2} ms",tray?"tray":"pill",escape?"Esc":"deactivation",elapsed);
    }


    static void Run(string[] args)
    {
        lastInput = InputTime();
        Require(unchecked((uint)(Environment.TickCount - lastInput)) >= 8000 && GetCursorPos(out cursor),
            "Need eight seconds of inactivity and an accessible desktop.");
        orca = GetForegroundWindow();
        Require(GetWindowThreadProcessId(orca, out orcaPid) != 0, "No foreground window.");
        int count = 0;
        Require(EnumWindows((h, context) => {
            if (IsBar(h)) { count++; bar = h; }
            return true;
        }, IntPtr.Zero) && count == 1, "Expected one OrcaBar window.");
        Guard(orca);
        Observe(orca, true, "initial", args, orca);
        if (args.Length==2 && args[1]=="--menus") {
            foreach (bool tray in new[]{false,true}) {
                MenuCase(tray,true);
                MenuCase(tray,false);
            }
            return;
        }
        using (var helper = new Form { Text = "Orca Bar foreground test", ShowInTaskbar = false,
            StartPosition = FormStartPosition.CenterScreen, Width = 260, Height = 74 }) {
            IntPtr handle = helper.Handle;
            for (int round = 1; round <= 2; round++) {
                Guard(orca);
                helper.Show();
                if (GetForegroundWindow() == orca) {
                    Guard(orca);
                    SetForegroundWindow(handle);
                }
                Observe(handle, false, "round " + round + " hidden", args, orca);
                Guard(handle);
                Require(SetForegroundWindow(orca), "Windows refused to return to Orca.");
                Observe(orca, true, "round " + round + " visible", args, handle);
                helper.Hide();
            }
        }
        Guard(orca);
        Console.WriteLine("PASS two foreground cycles, pointer unchanged.");
    }

    [STAThread]
    static int Main(string[] args)
    {
        try {
            int pid;
            if (args.Length == 0 || !int.TryParse(args[0], out pid) || pid <= 0 ||
                (args.Length > 1 && !(args.Length==2 && args[1]=="--menus") && (!int.TryParse(args[1], out settleMs) || settleMs < 100 || settleMs > 30000)))
                throw new ArgumentException("ForegroundTests <OrcaBar PID> [--menus | settleMs [Alt+1] [Alt+2] ...]");
            for (int i = 2; i < args.Length; i++)
                Require(args[i].Length == 5 && args[i].StartsWith("Alt+", StringComparison.OrdinalIgnoreCase) &&
                    args[i][4] >= '0' && args[i][4] <= '9', "Expected Alt+digit.");
            using (app = Process.GetProcessById(pid)) Run(args);
            return 0;
        } catch (Exception e) {
            Console.Error.WriteLine("STOP: " + e.Message);
            return 1;
        }
    }
}
