using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;
using El = System.Windows.Automation.AutomationElement;
using Ct = System.Windows.Automation.ControlType;

// Optional live regression suite. Use only in a verified idle chat with no draft.
internal static partial class BarSmoke
{
    [DllImport("imm32.dll")] static extern IntPtr ImmGetDefaultIMEWnd(IntPtr h);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr SendMessageTimeout(
        IntPtr h, int msg, int op, int mode, int flags, int timeout, out IntPtr result);
    [DllImport("user32.dll")] static extern bool GetCursorPos([Out] int[] xy);
    static El editor, selector, sender, botTag, codexTab;
    const string CodexTabName="关闭选项卡 Codex Chat";
    static string botLabel;
    static Dictionary<string,string> untouched;
    static ValuePattern value;
    static TextPattern text;
    static string Status() {
        return El.FromHandle(bar).Current.ItemStatus ?? "";
    }
    static bool Empty() {
        var v = value.Current.Value;
        return !sender.Current.IsEnabled && (v == "" || v == "\n" || v == "有问题尽管问，@ 或 /\n");
    }
    static void VerifyChat(IntPtr? foreground=null) {
        Guard();
        Check(GetForegroundWindow()==(foreground ?? orca) && editor.Current.ProcessId==orcaPid && !editor.Current.IsOffscreen
             && !selector.Current.IsOffscreen && sender.Current.ProcessId == orcaPid, "Orca chat changed.");
        if (botTag!=null)
            Check(botTag.Current.ProcessId==orcaPid && !botTag.Current.IsOffscreen && botTag.Current.Name==botLabel,
                  "Expected bot is no longer active.");
        if (codexTab!=null)
            Check(codexTab.Current.ProcessId==orcaPid && !codexTab.Current.IsOffscreen &&
                  codexTab.Current.Name==CodexTabName && selector.Current.ProcessId==orcaPid,
                  "Codex tab changed.");
    }
    // Keep the baseline in memory only. Never print any non-target draft.
    static Dictionary<string,string> OtherEditors() {
        VerifyChat();
        return Visible(El.FromHandle(orca),Ct.Edit)
            .Where(e=>e.Current.ProcessId==orcaPid && e.Current.ClassName.StartsWith("tiptap ProseMirror ") &&
                      !Automation.Compare(e,editor))
            .ToDictionary(e=>String.Join(".",e.GetRuntimeId()),
                          e=>((ValuePattern)e.GetCurrentPattern(ValuePattern.Pattern)).Current.Value);
    }
    static void CheckOthers() {
        var now=OtherEditors();
        Check(now.Count==untouched.Count && untouched.All(e=>now.ContainsKey(e.Key) && now[e.Key]==e.Value),
              "A non-target editor changed.");
    }
    static void Until(Func<bool> done, string message) {
        var timer=Stopwatch.StartNew();
        while (!done()) {
            Check(timer.ElapsedMilliseconds<4500, message+" / "+Status());
            Pause();
            VerifyChat();
        }
    }
    static readonly string[] FillText = { "Gemini Helium (Low)", "Gemini Neon (High)" };
    static readonly string[] Selected = { "Gemini Helium Low, Antigravity", "Gemini Neon High, Antigravity" };
    static bool Matches(string expected) {
        // Compare both UIA representations, preserving whitespace and line breaks.
        return value.Current.Value.Replace("\r\n","\n")==expected &&
               text.DocumentRange.GetText(-1).Replace("\r\n","\n")==expected;
    }
    static bool EditorFocused() {
        return editor.Current.HasKeyboardFocus && Automation.Compare(El.FocusedElement,editor);
    }
    [StructLayout(LayoutKind.Sequential)]
    struct GuiInfo {
        public int size, flags;
        public IntPtr active, focus, capture, menu, move, caret;
        public int left, top, right, bottom;
    }
    [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint id, ref GuiInfo info);
    static bool ComposerReady() {
        int owner;
        var info = new GuiInfo { size = Marshal.SizeOf(typeof(GuiInfo)) };
        uint thread = GetWindowThreadProcessId(orca, out owner);
        if (thread == 0 || owner != orcaPid || !GetGUIThreadInfo(thread, ref info) ||
            info.active != orca || info.focus != orca || !EditorFocused()) return false;
        var selection = text.GetSelection();
        var editorBox = editor.Current.BoundingRectangle;
        return selection.Length == 1 && selection[0].GetBoundingRectangles()
                .Any(box => box.Height > 0 && editorBox.IntersectsWith(box));
    }
    static void CheckStableFocus() {
        Check(ComposerReady(),"Expected TipTap selection and native Orca keyboard focus.");
        Thread.Sleep(140);
        VerifyChat();
        Check(ComposerReady(),"Delayed focus loss after the picker closed.");
    }
    // Exercise the unwind path without choosing a model or sending text.
    static void MissingModel(string initial) {
        VerifyChat();
        Check(Empty() && selector.Current.Name == initial, "Unexpected live chat.");
        bool rejected = false;
        try {
            new ChatClient(orca).Switch(new Preset { Model="Gemini __missing_test_model__", Effort="Low" });
        } catch (ChatClient.Refused e) {
            rejected = e.Message == "模型列表中未找到该项";
        }
        Check(rejected && Empty() && selector.Current.Name == initial, "Expected a safe model refusal.");
        CheckStableFocus();
        CheckOthers();
        Console.WriteLine("PASS native focus and caret recovered after a missing model.");
    }
    static void AssertDraft(string expected, string model) {
        VerifyChat();
        Check(selector.Current.Name==model, "Model or effort mismatch.");
        Check(EditorFocused() && sender.Current.IsEnabled && Matches(expected), "Draft or focus mismatch.");
    }
    static void ClearTestDraft(params string[] known) {
        VerifyChat();
        if (Empty()) return;
        Check(known.Any(Matches), "Draft changed. No text was removed.");
        VerifyChat();
        Check(known.Any(Matches), "Draft changed before cleanup.");
        value.SetValue("");
        Until(Empty,"Cleanup failed.");
    }
    static void Press(string id, string prefix, bool burst=false, string expectedFill=null) {
        CheckOthers();
        string before=Status();
        var pos=new int[2]; var after=new int[2];
        Check(GetCursorPos(pos),"Pointer unavailable.");
        var clock=Stopwatch.StartNew();
        Invoke(id,orca);
        if (burst) { Invoke("Switch0",orca); Invoke("Switch1",orca); Invoke("Switch0",orca); }
        var picker=(ExpandCollapsePattern)selector.GetCurrentPattern(ExpandCollapsePattern.Pattern);
        long opened=-1, closed=-1;
        Until(() => {
            var message=Status();
            if (picker.Current.ExpandCollapseState==ExpandCollapseState.Expanded) {
                if (opened<0) opened=clock.ElapsedMilliseconds;
            } else if (opened>=0 && closed<0) closed=clock.ElapsedMilliseconds;
            bool fresh = message != before ||
                         (expectedFill!=null && sender.Current.IsEnabled && Matches(expectedFill));
            return fresh && !message.StartsWith("正在") && !message.StartsWith("操作中");
        },"No new status");
        string result=Status();
        Console.WriteLine("{0} -> {1}, observed={2}ms",id,result,clock.ElapsedMilliseconds);
        if (closed>=0) Console.WriteLine("Picker observed {0} ms",closed-opened);
        Check(result.StartsWith(prefix) || (expectedFill!=null && result.StartsWith("已追加")),"Unexpected result.");
        if (burst) Check(result.Contains("忽略 3 次"),"Rapid calls were not merged.");
        // A picker opened by the user must keep its own focus on refusal.
        if (result.StartsWith("已")) CheckStableFocus();
        CheckOthers();
        Check(GetCursorPos(after) && after.SequenceEqual(pos),"Pointer moved.");
    }
    static int Ime(int op,int mode=0) {
        VerifyChat();
        Check(editor.Current.HasKeyboardFocus && Automation.Compare(El.FocusedElement,editor),"Editor not focused.");
        var ime=ImmGetDefaultIMEWnd(orca);
        int owner;
        var cls=new System.Text.StringBuilder(128);
        Check(ime!=IntPtr.Zero && GetWindowThreadProcessId(ime,out owner)!=0 && owner==orcaPid &&
              GetClassName(ime,cls,128)>0 && cls.ToString()=="IME","IME identity mismatch");
        IntPtr result;
        Check(SendMessageTimeout(ime,0x283,op,mode,2,300,out result)!=IntPtr.Zero,"IME not responding.");
        return result.ToInt32();
    }
    static void CheckFill(int index, bool switchWithDraft) {
        string draft=FillText[index], original=selector.Current.Name;
        Check(Empty(),"Existing draft.");
        try {
            Press("Fill"+index,"已填入",expectedFill:draft);
            AssertDraft(draft,original);
            if (switchWithDraft) {
                int target=original==Selected[0] ? 1 : 0;
                Press("Switch"+target,"已切换");
                AssertDraft(draft,Selected[target]);
            }
        } finally {
            ClearTestDraft(draft);
        }
    }
    static void MultilineDraft(string[] selected, int[] sequence, int first, int second, string firstText, string secondText) {
        const string seed="草稿 Draft 1\n中文 English 2";
        string once=seed+" "+firstText, twice=once+" "+secondText;
        CheckOthers();
        Check(Empty() && !value.Current.IsReadOnly, "Expected an empty editable composer.");
        VerifyChat();
        editor.SetFocus();
        Until(EditorFocused,"Editor not focused.");
        VerifyChat();
        Check(Empty() && EditorFocused(), "Composer changed before seeding.");
        try {
            value.SetValue(seed);
            Until(()=>Matches(seed) && sender.Current.IsEnabled, "Multiline seed not confirmed.");
            Console.WriteLine("Seed verified: two lines, Chinese and English.");
            foreach (int next in sequence) {
                Press("Switch"+next,"已切换");
                AssertDraft(seed,selected[next]);
                Console.WriteLine("Verified model={0}, draft and focus intact.",selected[next]);
            }
            string last=selected[sequence.Last()];
            Press("Fill"+first,"已填入",expectedFill:once);
            AssertDraft(once,last);
            Press("Fill"+second,"已填入",expectedFill:twice);
            AssertDraft(twice,last);
            Console.WriteLine("PASS preserved draft across {0} switches and 2 appends, Value/Text and focus verified.",sequence.Length);
        } finally {
            ClearTestDraft(seed,once,twice);
        }
    }
    static void CodexLive(string expectedBot) {
        Guard();
        const string model="GPT-6.3-Astra";
        const string firstText="GPT-6.3-Astra (Extra high)", secondText="GPT-6.3-Astra (Ultra)";
        string[] levels={"Low","Medium","High","Extra high","Max","Ultra","Persistent","High"};
        string[] labels={"Low","Med","High","极高","Max","极致","持续","High"};
        string[] selected=new string[levels.Length];
        var presets=Presets.Load("presets.json");
        Check(presets.Count==levels.Length,"Use the eight Codex test presets.");
        for (int i=0;i<levels.Length;i++) {
            string expected=i==7 ? "GPT-6.2-Astra" : model;
            Check(presets[i].Model==expected && presets[i].Effort==levels[i],"Unexpected Codex test preset "+i);
            selected[i]=expected+" "+labels[i]+" Fast, Codex";
            var change=Button("Switch"+i);
            Check(change!=null && change.Current.Name=="切换 "+presets[i].Title,"Codex switch button mismatch "+i);
        }
        Check(presets[3].Text==firstText && presets[5].Text==secondText,"Unexpected Codex fill text.");
        foreach (int i in new[]{3,5}) {
            var fill=Button("Fill"+i);
            Check(fill!=null && fill.Current.Name=="填入 "+presets[i].Title,"Codex fill button mismatch "+i);
        }
        var root=El.FromHandle(orca);
        codexTab=Visible(root,Ct.Button).SingleOrDefault(e=>e.Current.Name==CodexTabName);
        Check(codexTab!=null && codexTab.Current.ProcessId==orcaPid,"Expected one Codex Chat tab.");
        editor=ChatClient.Composer(root);
        var buttons=Visible(NativeChat(editor),Ct.Button);
        botLabel="复制 "+expectedBot;
        botTag=buttons.SingleOrDefault(e=>e.Current.Name==botLabel);
        Check(botTag!=null,"Expected the specified Codex worktree.");
        sender=buttons.Single(e=>e.Current.Name=="发送");
        selector=buttons.Single(e=>e.Current.Name.EndsWith(", Codex") && e.Current.Name.StartsWith("GPT-"));
        Check(selector.Current.Name==selected[4],"Expected GPT-6.3-Astra Max Fast, Codex at the start.");
        value=(ValuePattern)editor.GetCurrentPattern(ValuePattern.Pattern);
        text=(TextPattern)editor.GetCurrentPattern(TextPattern.Pattern);
        var menu=(ExpandCollapsePattern)selector.GetCurrentPattern(ExpandCollapsePattern.Pattern);
        VerifyChat();
        Check(Empty() && menu.Current.ExpandCollapseState==ExpandCollapseState.Collapsed,"Codex chat busy.");
        untouched=OtherEditors();
        Console.WriteLine("Verified Codex Chat, initial={0}, other editors={1}",selected[4],untouched.Count);
        try {
            MultilineDraft(selected,new[]{5,6,4,3,2,1,0,7,2},3,5,firstText,secondText);
        } finally {
            VerifyChat();
            Check(Empty(),"Codex draft remains. Verify the composer.");
            if (selector.Current.Name!=selected[4]) {
                    Check(new[]{model,"GPT-6.2-Astra"}.Any(name=>labels.Any(x=>
                        selector.Current.Name==name+" "+x+" Fast, Codex")),"Unexpected Codex selector. Verify the model manually.");
                new ChatClient(orca).Switch(presets[4]);
            }
            CheckOthers();
            Check(Empty() && selector.Current.Name==selected[4] && EditorFocused(),"Check original Codex selection and focus.");
            Console.WriteLine("Restored {0}, empty=True otherEditorsUnchanged=True focused=True",selected[4]);
        }
    }
    // Only observe an already running turn. Never start a turn or activate Stop.
    static void Streaming(string name) {
        Guard();
        editor=ChatClient.Composer(El.FromHandle(orca));
        var controls=Visible(NativeChat(editor),Ct.Button);
        botLabel="复制 "+name;
        botTag=controls.Single(e=>e.Current.Name==botLabel);
        sender=controls.SingleOrDefault(e=>e.Current.Name=="停止智能体");
        Check(sender!=null,"No active generation. No UI actions taken.");
        selector=controls.Single(e=>e.Current.Name.EndsWith(", Antigravity") && e.Current.Name.StartsWith("Gemini "));
        string initial=selector.Current.Name;
        var m=System.Text.RegularExpressions.Regex.Match(initial,@"^(Gemini (Helium|Neon)) (Low|Med|High), Antigravity$");
        Check(m.Success,"Unsupported model.");
        int index=m.Groups[2].Value=="Helium" ? 0 : 1;
        var menu=(ExpandCollapsePattern)selector.GetCurrentPattern(ExpandCollapsePattern.Pattern);
        value=(ValuePattern)editor.GetCurrentPattern(ValuePattern.Pattern);
        text=(TextPattern)editor.GetCurrentPattern(TextPattern.Pattern);
        string original=value.Current.Value;
        string originalText=text.DocumentRange.GetText(-1);
        Check(original=="有问题尽管问，@ 或 /\n" && menu.Current.ExpandCollapseState==ExpandCollapseState.Collapsed,
              "Requires a running turn with an empty editor and closed picker.");
        var presets=Presets.Load("presets.json");
        Check(presets.Count>index && presets[index].Model==m.Groups[1].Value &&
              presets[index].Effort==(index==0 ? "Low" : "High") && initial!=Selected[index],
              "Need a different verified effort on the same model.");
        Check(Button("Switch"+index).Current.Name=="切换 "+presets[index].Title,"Unexpected preset button.");
        untouched=OtherEditors();
        Console.WriteLine("Streaming: {0}, selector enabled={1}, editor enabled={2}",initial,selector.Current.IsEnabled,editor.Current.IsEnabled);
        try {
            VerifyChat();
            Check(sender.Current.Name=="停止智能体" && value.Current.Value==original, "Turn or draft changed.");
            Press("Switch"+index,"已切换");
            VerifyChat();
            Check(sender.Current.Name=="停止智能体" && selector.Current.Name==Selected[index] && EditorFocused() &&
                  value.Current.Value==original && text.DocumentRange.GetText(-1)==originalText, "Check streaming state or editor.");
            Console.WriteLine("PASS streaming change to {0}; draft and focus verified.", Selected[index]);
        } finally {
            VerifyChat();
            if (selector.Current.Name==Selected[index] && value.Current.Value==original)
                new ChatClient(orca).Switch(new Preset {Model=m.Groups[1].Value,Effort=m.Groups[3].Value});
            CheckOthers();
            Check(selector.Current.Name==initial && value.Current.Value==original,"Check restored state.");
            Console.WriteLine("Restored {0}, last action button={1}",initial,sender.Current.Name);
        }
    }
    static void Live(string expectedBot=null, bool draftMode=false, bool helperOnly=false, bool keys=false) {
        Guard();
        Check(Buttons.All(id=>Button(id)!=null), "Expand the bar first.");
        var presets=Presets.Load("presets.json");
        Check(presets.Count>=2 && presets[0].Model=="Gemini Helium" && presets[0].Effort=="Low" &&
              presets[1].Model=="Gemini Neon" && presets[1].Effort=="High" &&
              presets[0].Text=="Gemini Helium (Low)" && presets[1].Text=="Gemini Neon (High)","Use default presets.");
        if (helperOnly || keys)
            Check(presets.Count==2 && presets[0].Title=="汇报" && presets[1].Title=="深思" &&
                  Button("Switch0").Current.Name=="切换 汇报" && Button("Switch1").Current.Name=="切换 深思",
                  "Helper requires the two default Gemini buttons.");
        editor=ChatClient.Composer(El.FromHandle(orca));
        var chat=NativeChat(editor);
        var buttons=Visible(chat,Ct.Button);
        if (expectedBot!=null) {
            botLabel="复制 "+expectedBot;
            botTag=buttons.SingleOrDefault(e=>e.Current.Name==botLabel);
            Check(botTag!=null && botTag.Current.ProcessId==orcaPid, "Wrong bot. No action taken.");
        }
        sender=buttons.Single(e=>e.Current.Name=="发送");
        selector=buttons.Single(e=>e.Current.Name.EndsWith(", Antigravity") && e.Current.Name.StartsWith("Gemini "));
        var m=System.Text.RegularExpressions.Regex.Match(selector.Current.Name,@"^(Gemini (Helium|Neon)) (Low|Med|High), Antigravity$");
        Check(m.Success,"Unsupported initial model.");
        value=(ValuePattern)editor.GetCurrentPattern(ValuePattern.Pattern);
        text=(TextPattern)editor.GetCurrentPattern(TextPattern.Pattern);
        var menu=(ExpandCollapsePattern)selector.GetCurrentPattern(ExpandCollapsePattern.Pattern);
        Check(Empty() && menu.Current.ExpandCollapseState==ExpandCollapseState.Collapsed,"Chat busy.");
        untouched=OtherEditors();
        if (botTag!=null) Console.WriteLine("Verified bot, other visible Tiptap editors={0}",untouched.Count);
        Console.WriteLine("Initial: "+m.Value);
        try {
            VerifyChat();
            if (expectedBot!=null) {
                int target=m.Groups[2].Value=="Helium" ? 1 : 0;
                if (keys) {
                    TestShortcut(target,helperOnly,presets[target].SwitchHotkey);
                    if (!helperOnly) TestShortcut(1-target,false,presets[1-target].SwitchHotkey);
                    return;
                }
                if (helperOnly) {
                    TestHelper();
                    VerifyChat();
                    Check(Empty() && selector.Current.Name==m.Value,
                          "Chat changed while switching foreground.");
                    return;
                }
                if (draftMode) {
                    MultilineDraft(Selected,new[]{target,1-target,target},0,1,FillText[0],FillText[1]);
                    return;
                }
                Press("Switch"+target,"已切换");
                Check(MatchingPreset()==target && Automation.Compare(El.FocusedElement,editor),"Focus or model mismatch.");
                CheckFill(target,false);
                Check(MatchingPreset()==target, "Fill changed the combination.");
                return;
            }
            menu.Expand();
            try {
                Until(()=>menu.Current.ExpandCollapseState==ExpandCollapseState.Expanded,"Cannot open picker");
                Press("Switch0","请先关闭模型菜单");
                Check(selector.Current.Name==m.Value,"Unexpected model change.");
            } finally {
                VerifyChat();
                if (menu.Current.ExpandCollapseState==ExpandCollapseState.Expanded) menu.Collapse();
                Until(()=>menu.Current.ExpandCollapseState==ExpandCollapseState.Collapsed,"Cannot close picker.");
            }
            MissingModel(m.Value);
            for (int i=0;i<6;i++) {
                int index=(i+(m.Value.Contains("Helium Low") ? 1 : 0))%2;
                Press("Switch"+index,"已切换",i==1);
                Check(MatchingPreset()==index && Automation.Compare(El.FocusedElement,editor),"Focus or model mismatch.");
            }
            VerifyChat();
            int start=Ime(1);
            Check(Ime(5)==1 && (start==1024 || start==1025),"Unsupported input method.");
            try {
                foreach (int mode in new[] {start,start^1}) {
                    if (Ime(1)!=mode) Ime(2,mode);
                    Until(()=>Ime(1)==mode,"Cannot verify IME mode.");
                    Console.WriteLine("IME="+mode);
                    for(int i=0;i<4;i++) {
                        CheckFill(i%2,i==0);
                        Check(Ime(1)==mode,"IME state changed.");
                    }
                }
            } finally {
                if (Ime(1)!=start) Ime(2,start);
                Until(()=>Ime(1)==start,"IME not restored.");
                Console.WriteLine("IME restored="+start);
            }
            TestHelper();
        } finally {
            VerifyChat();
            if (selector.Current.Name!=m.Value && Empty())
                new ChatClient(orca).Switch(new Preset { Model=m.Groups[1].Value, Effort=m.Groups[3].Value=="Med"?"Medium":m.Groups[3].Value });
            Check(Empty() && selector.Current.Name==m.Value,"Verify draft or selection.");
            if (helperOnly && keys) Check(EditorFocused(),"Focus not restored.");
            CheckOthers();
            Console.WriteLine("Restored original, empty=True otherEditorsUnchanged=True focused="+editor.Current.HasKeyboardFocus);
        }
    }
}
