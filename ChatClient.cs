using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using El = System.Windows.Automation.AutomationElement;
using Ct = System.Windows.Automation.ControlType;

// One UIA binding per action. Never search another window after binding.
internal sealed class ChatClient
{
    public sealed class Refused : Exception { public Refused(string reason) : base(reason) { } }
    private delegate bool EnumProc(IntPtr h, IntPtr arg);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc visit, IntPtr arg);
    [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] internal static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr p, uint flags, StringBuilder file, ref int size);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint id, ref GuiInfo info);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint flag);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)]
    static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, int w, int l, uint flags, uint timeout, out IntPtr result);
    [StructLayout(LayoutKind.Sequential)]
    struct GuiInfo {
        public int size, flags;
        public IntPtr active, focus, capture, menu, move, caret;
        public int left, top, right, bottom;
    }

    static readonly string AppPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                                 @"Programs\orca\Orca.exe");
    static readonly Regex Selector = new Regex(
        @"^(?<model>Gemini [^,\r\n]+?|GPT-[^,\r\n]+?) (?<level>Low|Med|Medium|High|极高|XHigh|Extra high|Max|极致|Ultra|持续|Persistent)(?<tier> Fast| 快速)?, (?<provider>Antigravity|Codex)$");
    readonly string provider, tier;
    const string Prompt = "有问题尽管问，@ 或 /";
    readonly IntPtr hwnd;
    readonly int pid;
    readonly El root, chat, edit, selector;
    readonly bool generating;
    readonly ValuePattern value;
    readonly TextPattern text;
    readonly ExpandCollapsePattern menu;
    static void Check(bool ok, string reason) { if (!ok) throw new Refused(reason); }
    static bool Until(Func<bool> done, int timeout) {
        var clock = Stopwatch.StartNew();
        while (!done()) {
            if (clock.ElapsedMilliseconds >= timeout) return false;
            Thread.Sleep(16);
        }
        return true;
    }
    static void Wait(Func<bool> done, string reason, int timeout = 2200) {
        Check(Until(done, timeout), reason);
    }
    static string ClassName(IntPtr h) {
        var s = new StringBuilder(128);
        GetClassName(h, s, s.Capacity);
        return s.ToString();
    }
    // Also used by foreground tracking. No UIA search or module enumeration here.
    internal static bool IsOrca(IntPtr h) {
        if (h == IntPtr.Zero || !IsWindowVisible(h) || ClassName(h) != "Chrome_WidgetWin_1") return false;
        var title = new StringBuilder(128);
        GetWindowText(h, title, title.Capacity);
        int owner;
        if (title.ToString() != "Orca" || GetWindowThreadProcessId(h, out owner) == 0) return false;
        IntPtr p=OpenProcess(0x1000,false,owner); // PROCESS_QUERY_LIMITED_INFORMATION
        if (p==IntPtr.Zero) return false;
        try {
            var file=new StringBuilder(AppPath.Length+1);
            int size=file.Capacity, current;
            return QueryFullProcessImageName(p,0,file,ref size) &&
                   String.Equals(file.ToString(),AppPath,StringComparison.OrdinalIgnoreCase) &&
                   GetWindowThreadProcessId(h,out current)!=0 && current==owner;
        } finally { CloseHandle(p); }
    }
    static IntPtr Pick(IntPtr foreground) {
        if (IsOrca(foreground)) return foreground;
        var found = new List<IntPtr>();
        EnumWindows((h, arg) => { if (IsOrca(h)) found.Add(h); return true; }, IntPtr.Zero);
        Check(found.Count != 0, "找不到 Orca 窗口");
        Check(found.Count == 1, "请先选中目标 Orca 窗口");
        return found[0];
    }
    static El[] Find(El parent, Ct type, string name = null) {
        Condition c = new PropertyCondition(El.ControlTypeProperty, type);
        if (name != null) c = new AndCondition(c, new PropertyCondition(El.NameProperty, name));
        return parent.FindAll(TreeScope.Descendants, c).Cast<El>().Where(e => !e.Current.IsOffscreen).ToArray();
    }
    static El Only(IEnumerable<El> items, string reason) {
        El[] matches = items.Take(2).ToArray();
        Check(matches.Length == 1, reason);
        return matches[0];
    }
    static El Above(El e) {
        var walk = TreeWalker.ControlViewWalker;
        var parent = walk.GetParent(e);
        var grand = parent == null ? null : walk.GetParent(parent);
        Check(grand != null, "Orca 控件结构有变化");
        return grand;
    }
    // The Item sidebar also uses TipTap. Only count editors whose wrapper is
    // directly inside the native chat surface, never an editor in a sibling pane.
    internal static El Composer(El root) {
        int owner = root.Current.ProcessId;
        var candidates = Find(root, Ct.Edit).Where(e => {
            if (e.Current.ProcessId != owner ||
                !e.Current.ClassName.StartsWith("tiptap ProseMirror ", StringComparison.Ordinal)) return false;
            var surface = Above(e);
            return surface.Current.ProcessId == owner && surface.Current.ControlType == Ct.Group &&
                   !surface.Current.IsOffscreen &&
                   surface.Current.ClassName.StartsWith("native-chat-appearance ", StringComparison.Ordinal);
        }).Take(2).ToArray();
        Check(candidates.Length != 0, "未找到原生聊天输入框");
        Check(candidates.Length == 1, "请只保留一个原生聊天");
        return candidates[0];
    }
    static T Pattern<T>(El e, AutomationPattern pattern) where T : class {
        object p;
        Check(e.TryGetCurrentPattern(pattern, out p) && p is T, "当前控件不支持此操作");
        return (T)p;
    }
    void VerifyWindow() {
        int owner;
        Check(GetWindowThreadProcessId(hwnd, out owner) != 0 && owner == pid && !IsIconic(hwnd) &&
              root.Current.ProcessId == pid && root.Current.Name == "Orca" &&
              root.Current.ClassName == "Chrome_WidgetWin_1" && IsWindowVisible(hwnd), "Orca 窗口已变化");
    }
    void Guard(El e) {
        VerifyWindow();
        Check(!chat.Current.IsOffscreen && !edit.Current.IsOffscreen && Automation.Compare(Above(edit), chat) &&
              !selector.Current.IsOffscreen &&
              selector.Current.ProcessId == pid &&
              Selector.Match(Current).Groups["provider"].Value == provider, "当前聊天已变化");
        Check(e.Current.ProcessId == pid && !e.Current.IsOffscreen, "目标控件已消失");
        // The native picker briefly disables its controls while applying each choice.
        Wait(() => e.Current.IsEnabled, generating ? "当前客户端生成中暂不可切换" : "控件忙，请稍后重试", 800);
        VerifyWindow();
        Check(e.Current.ProcessId == pid && !e.Current.IsOffscreen, "目标控件已变化");
        Check(GetForegroundWindow() == hwnd, "请切回 Orca 重试");
    }
    string Draft(El send) {
        string v = value.Current.Value;
        // Chromium exposes the empty ProseMirror placeholder as actual text.
        return !send.Current.IsEnabled && edit.Current.Name == Prompt && v == Prompt + "\n" ? "" : v;
    }
    bool Expanded { get { return menu.Current.ExpandCollapseState == ExpandCollapseState.Expanded; } }
    string Current { get { return selector.Current.Name; } }

    internal ChatClient(IntPtr foreground) {
        hwnd = Pick(foreground);
        Check(!IsIconic(hwnd), "请先还原 Orca 窗口");
        GetWindowThreadProcessId(hwnd, out pid);
        root = El.FromHandle(hwnd);
        VerifyWindow();
        edit = Composer(root);
        chat = Above(edit);
        Check(chat.Current.ClassName.StartsWith("native-chat-appearance "), "请切到 Orca 原生聊天");
        var buttons = Find(chat, Ct.Button);
        selector = Only(buttons.Where(b => Selector.IsMatch(b.Current.Name)), "请切到支持的 Gemini 或 GPT 对话");
        var selected = Selector.Match(Current);
        provider = selected.Groups["provider"].Value;
        tier = selected.Groups["tier"].Value;
        Check((provider == "Codex") == ModelOptions.IsGpt(selected.Groups["model"].Value), "模型与智能体不匹配");
        // The same runtime ID can change from Send to Stop while a turn is
        // streaming. Never bind a model switch to that mutable action button.
        generating = buttons.Any(b => b.Current.Name == "停止智能体");
        menu = Pattern<ExpandCollapsePattern>(selector, ExpandCollapsePattern.Pattern);
        value = Pattern<ValuePattern>(edit, ValuePattern.Pattern);
        text = Pattern<TextPattern>(edit, TextPattern.Pattern);
        Check(!Expanded, "请先关闭模型菜单");
        Check(!value.Current.IsReadOnly && edit.Current.IsEnabled, "当前输入框不可写");
        Check(GetForegroundWindow() == foreground, "前台窗口已改变，请重试");
        if (hwnd != foreground) {
            VerifyWindow();
            Check(IsOrca(hwnd) && SetForegroundWindow(hwnd), "请先切回 Orca");
            Wait(() => GetForegroundWindow() == hwnd, "请先切回 Orca", 500);
        }
        Guard(edit);
    }

    static bool Focused(El e) {
        return e.Current.HasKeyboardFocus && Automation.Compare(El.FocusedElement, e);
    }
    void Focus(El e) {
        Guard(e);
        e.SetFocus();
        Wait(() => Focused(e), "未能聚焦目标控件", 800);
    }
    bool CaretAtEnd() {
        var selection = text.GetSelection();
        if (selection.Length != 1) return false;
        var range = selection[0];
        return range.CompareEndpoints(TextPatternRangeEndpoint.Start, range, TextPatternRangeEndpoint.End) == 0 &&
               range.CompareEndpoints(TextPatternRangeEndpoint.End, text.DocumentRange, TextPatternRangeEndpoint.End) >= 0;
    }
    internal void Fill(string draft) {
        var send = Only(Find(chat, Ct.Button, "发送"), "请等待当前对话空闲后填入");
        Check(!String.IsNullOrWhiteSpace(draft) && !draft.Any(c => Char.IsControl(c) || c == '\u2028' || c == '\u2029'),
              "预设文字须为非空单行");
        string before = Draft(send);
        Focus(edit);
        Guard(edit);
        Check(Focused(edit) && send.Current.Name == "发送" && Draft(send) == before && GetForegroundWindow() == hwnd, "输入框已变化");
        string suffix = before.Length != 0 && !Char.IsWhiteSpace(before[before.Length-1]) ? " " + draft : draft;
        if (before.Length == 0 && !send.Current.IsEnabled) {
            value.SetValue(draft);
        } else {
            // Never round-trip the existing document through SetValue: UIA can omit
            // blank paragraphs, mentions and other non-text nodes. Append only.
            var end = text.DocumentRange;
            end.MoveEndpointByRange(TextPatternRangeEndpoint.Start, end, TextPatternRangeEndpoint.End);
            Guard(edit);
            end.Select();
            Wait(CaretAtEnd, "无法确认末尾光标，已停止", 700);
            Guard(edit);
            Check(send.Current.Name == "发送" && Draft(send) == before && CaretAtEnd(), "草稿或光标已变化");
            foreach (char ch in suffix) {
                IntPtr result;
                Check(SendMessageTimeout(Renderer(edit), 0x102, ch, 1, 2, 300, out result) != IntPtr.Zero,
                      "追加中断，请核对草稿");
            }
        }
        string expected = before + suffix;
        Wait(() => value.Current.Value == expected && text.DocumentRange.GetText(-1) == expected &&
                   send.Current.IsEnabled, "请核对已填入的文字", 1200);
        Guard(edit);
        Check(Focused(edit), "已写入，请核对输入框");
    }

    // Only the verified renderer receives arrows or printable UTF-16 characters.
    IntPtr Renderer(El expected) {
        int owner;
        var g = new GuiInfo { size = Marshal.SizeOf(typeof(GuiInfo)) };
        uint tid = GetWindowThreadProcessId(hwnd, out owner);
        Check(tid != 0 && owner == pid && GetGUIThreadInfo(tid, ref g) && g.active == hwnd &&
            GetAncestor(g.focus, 2) == hwnd && GetWindowThreadProcessId(g.focus, out owner) == tid &&
            owner == pid && ClassName(g.focus) == "Chrome_RenderWidgetHostHWND" &&
            expected.Current.ProcessId == pid && Focused(expected) && GetForegroundWindow() == hwnd,
            "目标控件失焦，已停止");
        return g.focus;
    }
    void Arrow(El slider, bool right) {
        int vk = right ? 0x27 : 0x25;
        int flags = 1 | ((right ? 0x4D : 0x4B) << 16) | (1 << 24);
        Guard(slider);
        foreach (uint msg in new uint[] { 0x100, 0x101 }) {
            Check(Expanded, "模型菜单已关闭");
            IntPtr result;
            Check(SendMessageTimeout(Renderer(slider), msg, vk, flags, 2, 300, out result) != IntPtr.Zero, "滑块响应超时");
            flags |= unchecked((int)0xC0000000);
        }
    }
    El Open() {
        Guard(selector);
        Wait(() => Find(root, Ct.Slider, "推理强度").Length == 0, "请先关闭其他模型面板", 500);
        Guard(selector);
        menu.Expand();
        El slider = null;
        Wait(() => Expanded && (slider = Find(root, Ct.Slider, "推理强度").SingleOrDefault()) != null,
             "找不到推理强度滑块");
        var popup = Above(slider);
        Check(popup.Current.ControlType == Ct.Window && slider.Current.ClassName.StartsWith("group/effort ") &&
              Pattern<SelectionItemPattern>(Only(Find(popup, Ct.TabItem, provider), "找不到模型面板"),
              SelectionItemPattern.Pattern).Current.IsSelected, "当前智能体已变化");
        return slider;
    }
    void ClosePicker() {
        if (!Expanded) return;
        Guard(selector);
        menu.Collapse();
        Wait(() => !Expanded && Find(root, Ct.Slider, "推理强度").Length==0, "请手动关闭模型菜单");
    }
    bool Matches(string model, int level) {
        var match = Selector.Match(Current);
        return match.Success && match.Groups["provider"].Value == provider && match.Groups["tier"].Value == tier &&
               match.Groups["model"].Value == model && ModelOptions.Rank(match.Groups["level"].Value) == level;
    }
    void Adjust(El slider, string model, int target, bool refreshed=false) {
        // The old Codex picker can stay disabled after changing models. Rebind
        // once within the same verified chat, with no replay of previous input.
        if (!refreshed && provider == "Codex" && !Until(() => slider.Current.IsEnabled, 410)) {
            ClosePicker();
            Adjust(Open(), model, target, true);
            return;
        }
        var range = Pattern<RangeValuePattern>(slider, RangeValuePattern.Pattern);
        var label = Pattern<ValuePattern>(slider, ValuePattern.Pattern);
        Wait(() => slider.Current.IsEnabled && !slider.Current.IsOffscreen &&
                   Matches(model, ModelOptions.Rank(label.Current.Value)), "请核对模型、档位和 Fast 状态");
        Check(range.Current.Minimum == 0 && !range.Current.IsReadOnly && range.Current.Maximum >= 1 &&
              range.Current.Maximum <= 7 && (provider == "Codex" || range.Current.Maximum == 3),
              "该模型的档位布局未支持");
        Focus(slider);
        // Codex models expose different stop counts. Follow the labels rather than
        // treating an index from one model as an effort on another.
        int current = ModelOptions.Rank(label.Current.Value);
        int direction = Math.Sign(target - current);
        while (current != target) {
            if (!refreshed && provider == "Codex" && !Until(() => slider.Current.IsEnabled, 410)) {
                ClosePicker();
                Adjust(Open(), model, target, true);
                return;
            }
            Check(current >= 0 && Matches(model, current) && Math.Sign(target-current) == direction, "目标档位不可用");
            double next = range.Current.Value + direction;
            Check(next >= 0 && next <= range.Current.Maximum, "当前模型不支持该档位");
            Arrow(slider, direction > 0);
            Wait(() => range.Current.Value == next &&
                       ModelOptions.Rank(label.Current.Value) != current &&
                       Matches(model, ModelOptions.Rank(label.Current.Value)), "档位未确认，请核对");
            int actual = ModelOptions.Rank(label.Current.Value);
            Check(Math.Sign(actual-current) == direction, "滑块方向异常");
            current = actual;
        }
    }
    internal void Switch(Preset p) {
        int level = ModelOptions.Rank(p.Effort);
        Check(level >= 0 && level <= ModelOptions.MaxRank(p.Model), "未知思考程度");
        Check((provider=="Codex") == ModelOptions.IsGpt(p.Model), "请先打开对应智能体的聊天");
        string original = value.Current.Value;
        if (generating && !selector.Current.IsEnabled) throw new Refused("当前客户端生成中暂不可切换");
        bool opened = false;
        try {
            if (!Matches(p.Model, level)) {
                opened = true;
                El slider = Open();
                if (Selector.Match(Current).Groups["model"].Value != p.Model) {
                    var item = Only(Find(Above(slider), Ct.ListItem, p.Model), "模型列表中未找到该项");
                    var invoke = Pattern<InvokePattern>(item, InvokePattern.Pattern);
                    Guard(item);
                    invoke.Invoke();
                    Wait(() => Selector.Match(Current).Groups["model"].Value == p.Model, "模型未确认，请核对");
                }
                if (!Matches(p.Model, level)) Adjust(Expanded ? slider : Open(), p.Model, level);
            }
        } finally {
            if (opened) ClosePicker();
        }
        Focus(edit);
        Guard(edit);
        Check(Matches(p.Model, level) && Focused(edit), "请核对模型与输入焦点");
        Check(value.Current.Value == original, "输入框内容已变化，请核对");
    }
}
