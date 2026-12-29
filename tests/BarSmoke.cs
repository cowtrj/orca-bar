// Build as a console application. Run in the portable folder with the bar PID.
// Disable the client's default pre-activation so Invoke models a non-activating click.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Automation;
using System.Windows.Forms;
using El = System.Windows.Automation.AutomationElement;
using Ct = System.Windows.Automation.ControlType;

internal static partial class BarSmoke
{
    delegate bool WindowVisitor(IntPtr h, IntPtr state);
    [DllImport("user32.dll")] static extern bool EnumWindows(WindowVisitor visitor, IntPtr state);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetLastInputInfo([In, Out] int[] info);
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int index);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder name, int size);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder title, int size);

    static readonly string BarPath = Path.Combine(Environment.CurrentDirectory, "OrcaBar.exe");
    static readonly string OrcaPath = Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), @"Programs\orca\Orca.exe");
    static readonly string[] Buttons = { "Switch0", "Switch1", "Fill0", "Fill1" };
    static IntPtr bar, orca;
    static int barPid, orcaPid, lastInput;

    static void Check(bool ok, string error)
    {
        if (!ok) throw new InvalidOperationException(error);
    }

    static int InputTime()
    {
        int[] i = { 8, 0 };
        Check(GetLastInputInfo(i), "Cannot verify last input.");
        return i[1];
    }

    static bool IsMatch(IntPtr h, int pid, string title, string windowClass, bool prefix)
    {
        int owner;
        var s = new StringBuilder(512);
        return h != IntPtr.Zero && GetWindowThreadProcessId(h, out owner) != 0 && owner == pid &&
               IsWindowVisible(h) && GetWindowText(h, s, s.Capacity) > 0 && s.ToString() == title &&
               GetClassName(h, s, s.Capacity) > 0 && (prefix
                 ? s.ToString().StartsWith(windowClass, StringComparison.Ordinal) : s.ToString() == windowClass);
    }

    static IntPtr ResolveBar()
    {
        // ShowInTaskbar=false can give WPF an invisible owner and a zero Process.MainWindowHandle.
        var matches = new List<IntPtr>();
        Check(EnumWindows(delegate(IntPtr h, IntPtr state) {
            if (IsMatch(h, barPid, "Orca 快切", "HwndWrapper[", true)) matches.Add(h);
            return true;
        }, IntPtr.Zero) && matches.Count == 1, "Bar window not unique or unavailable.");
        return matches[0];
    }

    static void Verify(IntPtr h, int pid, string exe, string title, string windowClass, bool prefix = false)
    {
        Check(IsMatch(h, pid, title, windowClass, prefix), "Window identity mismatch: " + title);
        using (var p = Process.GetProcessById(pid))
            Check(String.Equals(p.MainModule.FileName, exe, StringComparison.OrdinalIgnoreCase), "Unexpected image.");
    }

    static void Guard()
    {
        Verify(bar, barPid, BarPath, "Orca 快切", "HwndWrapper[", true);
        Verify(orca, orcaPid, OrcaPath, "Orca", "Chrome_WidgetWin_1");
        Check((GetWindowLong(bar, -20) & 0x08000008) == 0x08000008, "Missing NOACTIVATE or TOPMOST.");
        Check(lastInput == InputTime(), "User activity detected. Stopping.");
    }

    static El[] Visible(El root, Ct type, string id = null)
    {
        Condition c = new PropertyCondition(El.ControlTypeProperty, type);
        if (id != null) c = new AndCondition(c, new PropertyCondition(El.AutomationIdProperty, id));
        return root.FindAll(TreeScope.Descendants, c).Cast<El>().Where(e => !e.Current.IsOffscreen).ToArray();
    }

    static El Button(string id)
    {
        Guard();
        return Visible(El.FromHandle(bar), Ct.Button, id).SingleOrDefault();
    }

    static void Invoke(string id, IntPtr foreground, string label = null)
    {
        El button = Button(id);
        Check(button != null && button.Current.ProcessId == barPid && button.Current.IsEnabled &&
              (label == null || button.Current.Name.Contains(label)), "Unexpected button: " + id);
        var client = (NativeUIA.IUIAutomation2)new NativeUIA.CUIAutomation8Class();
        client.AutoSetFocus = 0;
        var element = client.ElementFromHandle(bar).FindFirst(NativeUIA.TreeScope.TreeScope_Descendants,
                client.CreatePropertyCondition(30011, id)); // AutomationId
        Check(element != null && element.CurrentProcessId == barPid && element.CurrentIsOffscreen == 0,
              "Bar button changed.");
        var invoke = (NativeUIA.IUIAutomationInvokePattern)element.GetCurrentPattern(10000);
        Guard();
        Check(GetForegroundWindow() == foreground, "Foreground changed before Invoke.");
        if (label != null)
        {
            // UIA Invoke carries no physical-click foreground permission. Only delegate our own.
            Check(AllowSetForegroundWindow(barPid), "Could not delegate foreground permission.");
            Guard();
            Check(GetForegroundWindow() == foreground, "Helper no longer owns foreground.");
        }
        invoke.Invoke();
    }

    static void Pause()
    {
        Application.DoEvents();
        Thread.Sleep(20);
        Check(lastInput == InputTime(), "User activity detected. Stopping.");
    }

    static void Toggle(bool expectExpanded)
    {
        Invoke("Fold", orca);
        var t = Stopwatch.StartNew();
        do
        {
            Pause();
            Check(GetForegroundWindow() == orca, "Folding changed foreground.");
            if (Button("Fold") != null && Buttons.All(id => (Button(id) != null) == expectExpanded) &&
                (expectExpanded || Visible(El.FromHandle(bar), Ct.Button).Length == 1))
            {
                Console.WriteLine("PASS expanded={0}, foreground=Orca", expectExpanded);
                return;
            }
        } while (t.ElapsedMilliseconds < 2000);
        throw new TimeoutException("Unexpected preset button visibility.");
    }

    static El NativeChat(El edit)
    {
        var w = TreeWalker.ControlViewWalker;
        var chat = w.GetParent(w.GetParent(edit));
        Check(edit.Current.ProcessId == orcaPid && !edit.Current.IsOffscreen &&
              chat.Current.ProcessId == orcaPid && chat.Current.ControlType == Ct.Group &&
              chat.Current.ClassName.StartsWith("native-chat-appearance ") && !chat.Current.IsOffscreen,
              "Expected the visible native chat composer.");
        return chat;
    }

    // Check the active chat and the matching default preset. Never request a different model.
    static int MatchingPreset()
    {
        Guard();
        El edit;
        try { edit = ChatClient.Composer(El.FromHandle(orca)); }
        catch (ChatClient.Refused) { return -1; }
        var chat = NativeChat(edit);
        var buttons = Visible(chat, Ct.Button);
        var send = buttons.Where(b => b.Current.Name == "发送" || b.Current.Name == "Send").ToArray();
        if (send.Length != 1 || send[0].Current.IsEnabled) return -1;
        string draft = ((ValuePattern)edit.GetCurrentPattern(ValuePattern.Pattern)).Current.Value;
        if (draft != "" && draft != "\n" && draft != "有问题尽管问，@ 或 /\n") return -1;
        var selectors = buttons.Where(b => b.Current.Name.EndsWith(", Antigravity")).ToArray();
        if (selectors.Length != 1 || !selectors[0].Current.IsEnabled ||
            ((ExpandCollapsePattern)selectors[0].GetCurrentPattern(ExpandCollapsePattern.Pattern))
                .Current.ExpandCollapseState != ExpandCollapseState.Collapsed) return -1;
        int i = Array.IndexOf(new[] { "Gemini Helium Low, Antigravity", "Gemini Neon High, Antigravity" },
                              selectors[0].Current.Name);
        if (i < 0) return -1;
        var defaults = new JavaScriptSerializer().Deserialize<Dictionary<string,
            Dictionary<string, string>[]>>(File.ReadAllText("presets.json"))["presets"];
        if (defaults.Length <= i || defaults[i]["model"] != (i == 0 ? "Gemini Helium" : "Gemini Neon") ||
            defaults[i]["effort"] != (i == 0 ? "Low" : "High")) return -1;
        return i;
    }

    static void TestHelper(bool change = false)
    {
        int i = MatchingPreset();
        string original = botTag == null ? null : selector.Current.Name;
        if (i < 0 && original == null) { Console.WriteLine("SKIP helper: need an idle, empty chat matching one default."); return; }
        var pos = new int[2]; var after = new int[2];
        Check(GetCursorPos(pos), "Pointer unavailable.");
        using (var form = new Form { Text = "OrcaBar smoke test", Width = 240, Height = 80,
                                    ShowInTaskbar = false, StartPosition = FormStartPosition.CenterScreen })
        {
            Guard();
            Check(GetForegroundWindow() == orca, "Initial foreground lost.");
            form.Show();
            Pause();
            var helper = form.Handle;
            Check(GetForegroundWindow() == helper && MatchingPreset() == i, "Helper not active or chat changed.");
            int target = change ? (original == null ? 1-i : (original.StartsWith("Gemini Helium ") ? 1 : 0)) : i;
            if (original != null)
            {
                VerifyChat(helper);
                Check(Empty() && selector.Current.Name == original &&
                      ((ExpandCollapsePattern)selector.GetCurrentPattern(ExpandCollapsePattern.Pattern))
                          .Current.ExpandCollapseState == ExpandCollapseState.Collapsed, "Chat changed while activating helper.");
            }
            Console.WriteLine("Helper in foreground, invoking Switch{0} using UIA and foreground grant.", target);
            Invoke("Switch" + target, helper, target == 0 ? "汇报" : "深思");
            var sw = Stopwatch.StartNew();
            string previous = null;
            bool barSeen = false, statusSeen = false;
            do
            {
                Pause();
                Guard();
                var fg = GetForegroundWindow();
                string owner = fg == orca ? "Orca" : fg == helper ? "helper" : fg == bar ? "bar" : "other";
                barSeen |= fg == bar;
                var status = Status();
                statusSeen = status.StartsWith("已切换 " + (target==0 ? "汇报" : "深思"));
                string line = "foreground=" + owner + " status=" + status;
                if (line != previous) Console.WriteLine("{0}ms {1}", sw.ElapsedMilliseconds, line);
                previous = line;
            } while (sw.ElapsedMilliseconds < 4500 && (!statusSeen || sw.ElapsedMilliseconds < 400));
            Check(statusSeen && !barSeen && GetForegroundWindow() == orca && MatchingPreset() == target,
                  "Missing status, unexpected foreground or changed chat state.");
            Check(GetCursorPos(after) && after.SequenceEqual(pos), "Pointer moved.");
            Console.WriteLine("PASS helper: foreground=Orca, expected combination, draft empty, pointer unchanged.");
        }
    }

    // x64 INPUT union. Only the explicit --keys live suite injects a chord.
    [StructLayout(LayoutKind.Explicit, Size=40)]
    struct Input {
        [FieldOffset(0)] public uint type;
        [FieldOffset(8)] public ushort vk;
        [FieldOffset(12)] public uint flags;
    }
    [DllImport("user32.dll")] static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);

    static void TestShortcut(int index, bool otherWindow, string key)
    {
        VerifyChat();
        CheckOthers();
        string title=index==0 ? "汇报" : "深思";
        Check(key=="Alt+1" || key=="Alt+2" || key=="Alt+3", "Only the three verified shortcuts are permitted.");
        var pos=new int[2]; var after=new int[2];
        Check(GetCursorPos(pos) && Empty() && !Status().Contains("占用"), "Shortcut preflight failed.");
        using (var helper=new Form { Text="OrcaBar hotkey test", ShowInTaskbar=false, Width=210, Height=80 }) {
            if (otherWindow) { helper.Show(); Pause(); }
            IntPtr expected=otherWindow ? helper.Handle : orca;
            VerifyChat(expected);
            var button=Button("Switch"+index);
            Check(button!=null && button.Current.AcceleratorKey==key &&
                  button.Current.Name=="切换 "+title && button.Current.ProcessId==barPid &&
                  Empty() && selector.Current.Name!=Selected[index], "Shortcut not registered or wrong precondition.");
            ushort digit=key[4];
            var keys=new[] { new Input{type=1,vk=0x12}, new Input{type=1,vk=digit},
                             new Input{type=1,vk=digit,flags=2}, new Input{type=1,vk=0x12,flags=2} };
            VerifyChat(expected);
            Check(new[]{0x10,0x11,0x12,0x5B,0x5C,0x31,0x32,0x33}.All(k=>GetAsyncKeyState(k)>=0) &&
                  GetForegroundWindow()==expected && lastInput==InputTime(), "User activity or foreground change.");
            Check(SendInput(4,keys,40)==4, "Keyboard event not accepted.");
            lastInput=InputTime();
            var clock=Stopwatch.StartNew();
            while (true) {
                Pause(); Guard();
                IntPtr current=GetForegroundWindow();
                Check(current==expected || current==orca || current==IntPtr.Zero, "Unexpected foreground.");
                if (current==orca && Status().StartsWith("已切换 "+title) && selector.Current.Name==Selected[index]) break;
                Check(clock.ElapsedMilliseconds<4500,"No hotkey response: "+Status());
            }
            VerifyChat();
            Check(Empty() && EditorFocused() && GetCursorPos(after) && pos.SequenceEqual(after), "Shortcut changed editor or pointer.");
            CheckOthers();
            Console.WriteLine("PASS {0} from {1}: {2}; focus restored, draft empty.", key, otherWindow?"helper":"Orca", Status());
        }
    }

    static El FindToast()
    {
        var sameProcess = new PropertyCondition(El.ProcessIdProperty, barPid);
        foreach (El window in El.RootElement.FindAll(TreeScope.Children, sameProcess))
        {
            if (window.Current.IsOffscreen) continue;
            var notice = Visible(window, Ct.Text, "Toast").SingleOrDefault();
            if (notice != null)
            {
                var box = window.Current.BoundingRectangle;
                var owner = El.FromHandle(bar).Current.BoundingRectangle;
                double delta = Math.Abs((box.Left+box.Width/2)-(owner.Left+owner.Width/2));
                if (box.Width <= owner.Width)
                    Check(delta <= 2, "Toast is off center by " + delta + " pixels.");
                return notice;
            }
        }
        return null;
    }

    // Only exercise the missing-editor path on a verified, non-chat Orca view.
    static void CheckToast()
    {
        const string expected = "未找到原生聊天输入框";
        bool noComposer = false;
        try { ChatClient.Composer(El.FromHandle(orca)); }
        catch (ChatClient.Refused e) { noComposer = e.Message == expected; }
        Check(noComposer && FindToast() == null, "Select a non-chat Orca view with no previous toast.");
        var pos = new int[2]; var after = new int[2];
        Check(GetCursorPos(pos), "Pointer unavailable.");
        var sw = Stopwatch.StartNew();
        Invoke("Switch0", orca);
        long appeared = -1;
        do
        {
            Pause();
            Guard();
            Check(GetForegroundWindow() == orca, "Error feedback changed foreground.");
            var toast = FindToast();
            if (toast != null && appeared < 0)
            {
                Check(toast.Current.Name == expected && Status() == expected &&
                      !toast.Current.BoundingRectangle.IsEmpty, "Unexpected toast.");
                appeared = sw.ElapsedMilliseconds;
                Console.WriteLine("Toast {0} after {1} ms, rect={2}", expected, appeared, toast.Current.BoundingRectangle);
            }
            if (toast == null && appeared >= 0)
            {
                long duration = sw.ElapsedMilliseconds - appeared;
                Check(duration >= 1650 && duration <= 3000, "Unexpected toast duration.");
                Check(GetCursorPos(after) && after.SequenceEqual(pos), "Pointer moved.");
                Console.WriteLine("PASS toast dismissed in {0} ms, foreground and pointer unchanged.", duration);
                return;
            }
        } while (sw.ElapsedMilliseconds < 4000);
        throw new TimeoutException("Toast missing or stuck: " + Status());
    }

    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            bool named = args.Length == 3 && (args[1]=="--pair" || args[1]=="--draft" || args[1]=="--helper" || args[1]=="--keys" || args[1]=="--keys-other" || args[1]=="--stream" || args[1]=="--codex") &&
                         !String.IsNullOrWhiteSpace(args[2]);
            bool toast = args.Length == 2 && args[1]=="--toast";
            Check((args.Length == 1 || (args.Length == 2 && args[1]=="--live") || named || toast) &&
                  Int32.TryParse(args[0], out barPid) && barPid > 0,
                  "Usage: BarSmoke <bar PID> [--live | --pair <botName> | --draft <botName> | --helper <botName> | --keys <botName> | --keys-other <botName> | --stream <botName> | --codex <botName> | --toast]");
            lastInput = InputTime();
            Check(unchecked((uint)(Environment.TickCount - lastInput)) > 8000, "Wait for 8s of inactivity.");
            orca = GetForegroundWindow();
            GetWindowThreadProcessId(orca, out orcaPid);
            bar = ResolveBar();
            Guard();
            Console.WriteLine("PASS WS_EX_NOACTIVATE and WS_EX_TOPMOST");
            if (toast) { CheckToast(); return 0; }
            if (named && args[1]=="--codex") { CodexLive(args[2]); return 0; }
            if (named && args[1]=="--stream") { Streaming(args[2]); return 0; }
            if (named) { Live(args[2], args[1]=="--draft", args[1]=="--helper" || args[1]=="--keys-other", args[1].StartsWith("--keys")); return 0; }
            bool expanded = Button("Switch0") != null;
            Toggle(!expanded);
            if (expanded) Toggle(true);
            if (args.Length==2) Live();
            else TestHelper();
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine("STOP: " + e.GetBaseException().Message); return 1; }
    }
}
