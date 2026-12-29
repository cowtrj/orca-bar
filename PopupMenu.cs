using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Forms = System.Windows.Forms;

// The pill must never activate. Give the system menu loop a temporary
// foreground owner instead, for both the pill and the notification icon.
internal sealed class PopupMenu : Forms.NativeWindow, IDisposable
{
    const int ToolWindow=0x80, Popup=unchecked((int)0x80000000);
    const uint Disabled=3, Checked=8, Separator=0x800;
    const uint RightButton=2, ReturnCommand=0x100, NoNotify=0x80;
    [DllImport("user32.dll")] static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll")] static extern bool DestroyMenu(IntPtr menu);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern bool AppendMenu(IntPtr menu, uint flags, UIntPtr id, string text);
    [DllImport("user32.dll")] static extern int TrackPopupMenuEx(IntPtr menu, uint flags,
        int x, int y, IntPtr owner, ref Placement placement);
    [StructLayout(LayoutKind.Sequential)]
    struct Placement {
        internal int size, left, top, right, bottom;
    }
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd, int command);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd, int msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool EndMenu();

    readonly List<Action> commands=new List<Action>();
    IntPtr menu=CreatePopupMenu();
    bool tracking;

    internal void Add(string label, Action command, bool enabled=true, bool check=false) {
        commands.Add(enabled ? command : null);
        uint flags=(enabled ? 0 : Disabled) | (check ? Checked : 0);
        if (!AppendMenu(menu,flags,(UIntPtr)commands.Count,label.Replace("&","&&")))
            throw new InvalidOperationException("无法创建菜单");
    }
    internal void Divide() {
        if (!AppendMenu(menu,Separator,UIntPtr.Zero,null))
            throw new InvalidOperationException("无法创建菜单");
    }
    internal Action Show(System.Drawing.Point at) {
        // A zero-sized, non-taskbar popup lets Windows return activation
        // naturally when destroyed. Never force focus back after an outside click.
        CreateHandle(new Forms.CreateParams { Style=Popup, ExStyle=ToolWindow,
            X=at.X, Y=at.Y, Width=0, Height=0 });
        ShowWindow(Handle,4); // SW_SHOWNOACTIVATE
        SetForegroundWindow(Handle);
        if (ChatClient.GetForegroundWindow()!=Handle)
            throw new InvalidOperationException("未能激活菜单，请重试");
        tracking=true;
        try {
            // Keep the opening pointer off the first/last command even when
            // Windows places the menu above the taskbar instead of below it.
            var bounds=new Placement { size=Marshal.SizeOf(typeof(Placement)),
                left=at.X-2, top=at.Y-2, right=at.X+3, bottom=at.Y+3 };
            int id=TrackPopupMenuEx(menu,ReturnCommand|NoNotify|RightButton,at.X,at.Y,Handle,ref bounds);
            return id>0 && id<=commands.Count ? commands[id-1] : null;
        } finally {
            tracking=false;
            PostMessage(Handle,0,IntPtr.Zero,IntPtr.Zero); // WM_NULL after a notification-area menu
        }
    }
    protected override void WndProc(ref Forms.Message m) {
        // Also cover an activation change that did not originate in the mouse loop.
        if (tracking && ((m.Msg==0x1C && m.WParam==IntPtr.Zero) ||  // WM_ACTIVATEAPP
            (m.Msg==6 && (m.WParam.ToInt64() & 0xffff)==0))) EndMenu(); // WA_INACTIVE
        base.WndProc(ref m);
    }
    public void Dispose() {
        if (Handle!=IntPtr.Zero) DestroyHandle();
        if (menu!=IntPtr.Zero) { DestroyMenu(menu); menu=IntPtr.Zero; }
    }
}
