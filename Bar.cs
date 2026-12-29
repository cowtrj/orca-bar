using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using IOPath = System.IO.Path;
using Path = System.Windows.Shapes.Path;

internal sealed class Bar : Window
{
    const string AppName = "Orca 快切";
    const string Outline = "#E0E3EA", Working = "#93C5FD", Success = "#34D399";
    readonly string config = IOPath.Combine(AppDomain.CurrentDomain.BaseDirectory, "presets.json");
    readonly string state = IOPath.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OrcaQuickBar", "window.txt");
    readonly StackPanel rows = Row();
    readonly ScrollViewer list = new ScrollViewer();
    readonly Border pill = new Border();
    readonly Border separator = new Border();
    readonly SolidColorBrush stroke = new SolidColorBrush(Parse(Outline));
    readonly Ellipse compactDot = Dot(7, "#BAC1CF");
    readonly Popup toast = new Popup();
    readonly TextBlock notice = Label("", 12, "#20242C");
    readonly Dictionary<int, Action> shortcuts = new Dictionary<int, Action>();
    readonly Dictionary<Preset, Button> buttons = new Dictionary<Preset, Button>();
    readonly Forms.NotifyIcon tray = new Forms.NotifyIcon();
    readonly Forms.ContextMenuStrip menu = new Forms.ContextMenuStrip();
    readonly Forms.ToolStripMenuItem startup = new Forms.ToolStripMenuItem("开机自启动");
    ForegroundFollow follow;
    IdleMemory memory;
    string startupNotice;
    List<Preset> items = new List<Preset>();
    string snapshot;
    Preset menuTarget, openingTarget;
    PresetManager manager;
    PresetDialog editor;
    bool confirming;
    bool DialogOpen { get { return manager!=null || editor!=null || confirming; } }
    readonly DispatcherTimer releaseKeys = new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(25) };
    Button fold;
    Canvas grip;
    Preset active;
    IntPtr hwnd;
    bool folded, busy, exiting, ready;
    int ignore, serial, toastVersion;
    Point dragStart;
    double x0, y0;
    static readonly Brush None = Brushes.Transparent;
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int n);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int n, int v);
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);

    [STAThread]
    public static void Main() {
        bool owner;
        using (var mutex = new Mutex(true, @"Local\OrcaQuickBar.v1", out owner)) {
            if (!owner) { MessageBox.Show("快切已在运行，可从托盘图标显示。", AppName); return; }
            try {
                // A 40-DIP strip doesn't need a persistent hardware rendering context.
                RenderOptions.ProcessRenderMode=RenderMode.SoftwareOnly;
                var app=new Application { ShutdownMode=ShutdownMode.OnMainWindowClose };
                var bar=new Bar();
                app.MainWindow=bar;
                // Register tray/hotkeys on a real, initially hidden HWND. Run(window)
                // would show it over whichever application happened to be in front.
                new WindowInteropHelper(bar).EnsureHandle();
                bar.StartFollowing();
                app.Run();
            } catch (Exception e) { MessageBox.Show("启动失败，请检查运行环境。\n" + e.Message, AppName); }
        }
    }
    static Color Parse(string hex) { return (Color)ColorConverter.ConvertFromString(hex); }
    static SolidColorBrush ColorOf(string hex) {
        var b = new SolidColorBrush(Parse(hex));
        b.Freeze(); return b;
    }
    static DropShadowEffect Shadow(double blur, double depth, double opacity) {
        return new DropShadowEffect { BlurRadius=blur, ShadowDepth=depth, Direction=270,
            Color=Parse("#181E2D"), Opacity=opacity };
    }
    static StackPanel Row() {
        return new StackPanel { Orientation=Orientation.Horizontal, VerticalAlignment=VerticalAlignment.Center };
    }
    static Ellipse Dot(double size, string color) {
        return new Ellipse { Width=size, Height=size, Fill=ColorOf(color), VerticalAlignment=VerticalAlignment.Center };
    }
    static TextBlock Label(string s, double size, string color) {
        return new TextBlock { Text=s, FontSize=size, Foreground=ColorOf(color),
            TextTrimming=TextTrimming.CharacterEllipsis, VerticalAlignment=VerticalAlignment.Center };
    }
    static Path Glyph(string data, string color) {
        return new Path { Data=Geometry.Parse(data), Stroke=ColorOf(color), StrokeThickness=1.5,
            StrokeLineJoin=PenLineJoin.Round, StrokeStartLineCap=PenLineCap.Round, StrokeEndLineCap=PenLineCap.Round,
            Width=14, Height=14, VerticalAlignment=VerticalAlignment.Center };
    }
    static void Identify(DependencyObject el, string id, string name) {
        AutomationProperties.SetAutomationId(el, id);
        AutomationProperties.SetName(el, name);
    }
    static Button Key(string id, string name, UIElement content, bool main, string hoverColor, Action click) {
        var b = new Button { Content=content, Background=None, Cursor=Cursors.Hand, Focusable=false, IsTabStop=false,
            Height=main ? 26 : 22, Padding=main ? new Thickness(8,2,9,2) : new Thickness(0),
            BorderThickness=new Thickness(0) };
        if (!main) b.Width=22;
        Identify(b, id, name);
        var shell = new FrameworkElementFactory(typeof(Border), "Face");
        shell.SetValue(Border.CornerRadiusProperty,new CornerRadius(main ? 14 : 11));
        shell.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(BackgroundProperty));
        shell.SetValue(Border.PaddingProperty,new TemplateBindingExtension(PaddingProperty));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        presenter.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        shell.AppendChild(presenter);
        var t = new ControlTemplate(typeof(Button)) { VisualTree = shell };
        var hover = new Trigger { Property=IsMouseOverProperty, Value=true };
        hover.Setters.Add(new Setter(BackgroundProperty, ColorOf(hoverColor), "Face"));
        t.Triggers.Add(hover);
        var down = new Trigger { Property=ButtonBase.IsPressedProperty, Value=true };
        down.Setters.Add(new Setter(OpacityProperty, 0.68)); t.Triggers.Add(down);
        b.Template=t;
        b.Click += (s,e) => click();
        return b;
    }
    static Button IconKey(string id, string name, Path icon, string hover, string ink, Action click) {
        var button=Key(id,name,icon,false,hover,click);
        var normal=icon.Stroke;
        var dark=ColorOf(ink);
        button.MouseEnter += (s,e) => icon.Stroke=dark;
        button.MouseLeave += (s,e) => icon.Stroke=normal;
        return button;
    }
    static Canvas Grip() {
        var handle = new Canvas { Width=9, Height=14, Margin=new Thickness(3,0,7,0),
            VerticalAlignment=VerticalAlignment.Center, Opacity=0.42, Background=None };
        for (int i=0; i<6; i++) {
            var dot=Dot(2.5,"#6B7280");
            Canvas.SetLeft(dot,0.5+5.5*(i%2)); Canvas.SetTop(dot,0.25+5.5*(i/2));
            handle.Children.Add(dot);
        }
        return handle;
    }
    Bar() {
        Title=AppName;
        Topmost=true; ShowActivated=false; ShowInTaskbar=false; Focusable=false;
        WindowStyle=WindowStyle.None; ResizeMode=ResizeMode.NoResize;
        AllowsTransparency=true; Background=None;
        SizeToContent=SizeToContent.WidthAndHeight;
        FontFamily=new FontFamily("Segoe UI, Microsoft YaHei UI");
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        WindowStartupLocation=WindowStartupLocation.Manual;
        Left=SystemParameters.WorkArea.Right-350; Top=SystemParameters.WorkArea.Top+100;

        var layer=new Grid { Margin=new Thickness(12), Height=40 };
        Content=layer;
        // Render the shadow separately so it never rasterizes the type or icons.
        var cloud=ColorOf("#FBFBFD");
        layer.Children.Add(new Border { CornerRadius=new CornerRadius(20), Background=cloud,
            Effect=Shadow(16,4,0.12), IsHitTestVisible=false });
        pill.Background=cloud; pill.BorderBrush=stroke; pill.BorderThickness=new Thickness(1);
        pill.CornerRadius=new CornerRadius(20); pill.Padding=new Thickness(8,4,6,4);
        pill.Cursor=Cursors.SizeAll;
        var body=Row(); pill.Child=body; layer.Children.Add(pill);
        grip=Grip();
        body.Children.Add(grip);
        list.Content=rows; list.Focusable=false; list.IsTabStop=false;
        list.VerticalScrollBarVisibility=ScrollBarVisibility.Disabled;
        list.HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden;
        list.MaxWidth=Math.Max(120,SystemParameters.WorkArea.Width-108);
        list.PreviewMouseWheel += (s,e) => {
            list.ScrollToHorizontalOffset(list.HorizontalOffset-Math.Sign(e.Delta)*125);
            e.Handled=true;
        };
        body.Children.Add(list);
        separator.Width=1; separator.Height=15; separator.Margin=new Thickness(3,0,3,0);
        separator.Background=ColorOf("#E2E5EC");
        body.Children.Add(separator);
        compactDot.Margin=new Thickness(3,0,8,0);
        body.Children.Add(compactDot);
        fold=IconKey("Fold","收起或展开",Glyph("M2.5,7 L11.5,7","#8C93A3"),
                     "#E9ECF2","#20242C",() => Fold(!folded));
        body.Children.Add(fold);
        Fold(false);
        ConfigureToast();

        // ButtonBase handles its own press. Other parts of the pill are drag targets.
        pill.MouseLeftButtonDown += (s,e) => {
            DismissToast();
            dragStart=PointToScreen(e.GetPosition(this)); x0=Left; y0=Top;
            pill.CaptureMouse(); e.Handled=true;
        };
        pill.MouseMove += (s,e) => {
            if (!pill.IsMouseCaptured || e.LeftButton!=MouseButtonState.Pressed) return;
            var delta=PointToScreen(e.GetPosition(this))-dragStart;
            var d=PresentationSource.FromVisual(this).CompositionTarget.TransformFromDevice.Transform(delta);
            Left=x0+d.X; Top=y0+d.Y;
        };
        pill.MouseLeftButtonUp += (s,e) => {
            if (pill.IsMouseCaptured) { pill.ReleaseMouseCapture(); Constrain(); Save(); }
        };
        SourceInitialized += Init;
        Loaded += (s,e) => {
            ready=true; Constrain();
            if (startupNotice!=null) { Error(startupNotice); startupNotice=null; }
        };
        PreviewMouseRightButtonUp += (s,e) => {
            e.Handled=true;
            OpenMenu(PointToScreen(e.GetPosition(this)));
        };
        IsVisibleChanged += (s,e) => {
            if (!IsVisible) DismissToast();
            if (memory!=null) memory.Schedule(!IsVisible);
        };
        pill.LostMouseCapture+=(s,e)=>Recheck();
        Closing += (s,e) => {
            if (DialogOpen) { e.Cancel=true; return; }
            if (busy) { e.Cancel=true; exiting=true; Error("完成当前操作后退出"); }
        };
        Closed += (s,e) => {
            if (follow!=null) follow.Dispose();
            if (memory!=null) memory.Stop();
            releaseKeys.Stop(); DismissToast(); Save(); DropKeys();
            tray.Visible=false; tray.Icon.Dispose(); tray.Dispose(); menu.Dispose();
        };
    }
    bool Interacting() {
        return DialogOpen || menu.Visible || pill.IsMouseCaptureWithin;
    }
    void StartFollowing() {
        memory=new IdleMemory(()=>Interacting() || busy || releaseKeys.IsEnabled || toast.IsOpen);
        follow=new ForegroundFollow(visible=>{
            if (visible==IsVisible) return;
            if (visible) { Show(); if (ready) Constrain(); }
            else Hide();
        }) { Interacting=Interacting };
        follow.Refresh();
        memory.Schedule(!IsVisible);
    }
    void Recheck() {
        if (follow!=null) follow.Schedule();
    }
    void ToggleStartup() {
        try {
            bool enabled=Startup.Enabled();
            if (enabled!=startup.Checked) {
                startup.Checked=enabled;
                Error("自启动状态已变化，请重新选择");
                return;
            }
            Startup.SetEnabled(!enabled);
            startup.Checked=Startup.Enabled();
            Confirm(startup.Checked ? "已开启开机自启动" : "已关闭开机自启动");
        } catch (InvalidOperationException ex) { Error(ex.Message); }
    }
    void Init(object sender, EventArgs e) {
        hwnd = new WindowInteropHelper(this).Handle;
        const int style = -20, flags = 0x08000000 | 0x80;
        SetWindowLong(hwnd,style,GetWindowLong(hwnd,style) | flags);
        if ((GetWindowLong(hwnd,style) & flags) != flags) throw new InvalidOperationException("无法设置非激活样式");
        HwndSource.FromHwnd(hwnd).AddHook(Message);
        menu.ShowImageMargin=false; menu.ShowCheckMargin=true;
        var edit=PresetCommand("编辑",PresetChange.Edit);
        var delete=PresetCommand("删除",PresetChange.Delete);
        var left=PresetCommand("左移",PresetChange.Earlier);
        var right=PresetCommand("右移",PresetChange.Later);
        var divider=new Forms.ToolStripSeparator();
        menu.Items.Add(divider);
        var add=menu.Items.Add("添加预设…", null, (s,a) => Dispatcher.BeginInvoke(new Action(AddPreset)));
        var manage=menu.Items.Add("管理预设…", null, (s,a) => Dispatcher.BeginInvoke(new Action(ManagePresets)));
        menu.Items.Add(new Forms.ToolStripSeparator());
        var reload=menu.Items.Add("重载配置", null, (s,a) => Reload());
        menu.Items.Add("打开 presets.json", null, (s,a) => {
            try {
                if (!File.Exists(config)) { Error("未找到 presets.json"); return; }
                Process.Start(IOPath.Combine(Environment.SystemDirectory,"notepad.exe"),"\""+config+"\"");
            } catch { Error("配置文件打开失败"); }
        });
        menu.Items.Add("打开配置目录", null, (s,a) => {
            try { Process.Start(new ProcessStartInfo(AppDomain.CurrentDomain.BaseDirectory) { UseShellExecute=true }); }
            catch { Error("配置目录打开失败"); }
        });
        menu.Items.Add(new Forms.ToolStripSeparator());
        startup.Click+=(s,a)=>ToggleStartup();
        menu.Items.Add(startup);
        var compact=menu.Items.Add("收起预设", null, (s,a) => Fold(!folded));
        var toggle=menu.Items.Add("隐藏到托盘", null, (s,a) => Toggle());
        menu.Items.Add("退出", null, (s,a) => Close());
        menu.Opening += (s,a) => {
            if (DialogOpen) { a.Cancel=true; ActivateDialog(); return; }
            // A tray opening has no target, even after a segment menu was dismissed.
            menuTarget=openingTarget;
            int index=items.IndexOf(menuTarget);
            edit.Visible=delete.Visible=left.Visible=right.Visible=divider.Visible=index>=0;
            if (index>=0) {
                string name=menuTarget.Title.Replace("&","&&");
                edit.Text="编辑「"+name+"」…";
                delete.Text="删除「"+name+"」";
                edit.Enabled=delete.Enabled=!busy;
                left.Enabled=!busy && index>0;
                right.Enabled=!busy && index+1<items.Count;
            }
            try { startup.Checked=Startup.Enabled(); startup.Enabled=true; startup.Text="开机自启动"; }
            catch (InvalidOperationException ex) {
                startup.Checked=false; startup.Enabled=false; startup.Text="开机自启动 · "+ex.Message;
            }
            toggle.Text=follow!=null && follow.Paused ? "恢复自动显示" : "隐藏到托盘";
            compact.Text=folded ? "展开预设" : "收起预设";
            compact.Enabled=!busy && items.Count>0;
            toggle.Enabled=add.Enabled=manage.Enabled=reload.Enabled=!busy;
        };
        menu.Closed+=(s,a)=>Recheck();
        tray.Text=AppName;
        tray.Icon=System.Drawing.Icon.ExtractAssociatedIcon(System.Reflection.Assembly.GetExecutingAssembly().Location);
        tray.ContextMenuStrip=menu;
        tray.MouseClick += (s,a) => { if (a.Button == Forms.MouseButtons.Left) OpenMenu(); };
        tray.Visible=true;
        Reload(true);
        LoadPosition();
        try {
            bool moved=Startup.RepairMovedPath();
            startup.Checked=Startup.Enabled();
            if (moved) Report("开机自启动路径已更新");
        } catch (InvalidOperationException ex) { Error(ex.Message); }
    }
    Forms.ToolStripItem PresetCommand(string title,PresetChange op) {
        return menu.Items.Add(title,null,(s,e) => {
            Preset target=menuTarget;
            Dispatcher.BeginInvoke(new Action(() => {
                if (target!=null && !DialogOpen) ChangePreset(target,op);
            }));
        });
    }
    void ActivateDialog() {
        if (editor!=null) editor.Activate();
        else if (manager!=null && !confirming) manager.Activate();
    }
    void OpenMenu(Point? screen=null) {
        if (DialogOpen) { ActivateDialog(); return; }
        if (menu.Visible) return;
        var at=Forms.Cursor.Position;
        if (screen.HasValue) {
            at=new System.Drawing.Point((int)screen.Value.X,(int)screen.Value.Y);
            // Hit-test the segment, including the fill glyph, its padding and the icon.
            if (list.IsVisible && new Rect(list.RenderSize).Contains(list.PointFromScreen(screen.Value))) {
                foreach (var segment in rows.Children.OfType<Border>()) {
                    if (!new Rect(segment.RenderSize).Contains(segment.PointFromScreen(screen.Value))) continue;
                    openingTarget=segment.Tag as Preset;
                    break;
                }
            }
        }
        try { menu.Show(at); }
        finally { openingTarget=null; }
    }
    void AddPreset() {
        if (!DialogOpen) ChangePreset(null,PresetChange.Edit);
    }
    void ManagePresets() {
        if (busy || DialogOpen) return;
        DismissToast();
        try {
            manager=new PresetManager(ChangePreset);
            if (IsVisible) manager.Owner=this;
            manager.Refresh(items,-1);
            manager.ShowDialog();
        } catch (Exception) { Error("无法打开预设管理窗口"); }
        finally { manager=null; memory.AfterUse(); Recheck(); }
    }
    void ChangePreset(Preset target, PresetChange op) {
        if (busy || editor!=null || confirming) return;
        int index=items.IndexOf(target);
        if (target!=null && index<0) { Error("预设已更新，请重新选择"); return; }
        int selected=items.IndexOf(active);
        int reveal=index;
        Window owner=manager!=null ? (Window)manager : this;
        DismissToast();
        try {
            string saved;
            if (op==PresetChange.Edit) {
                editor=new PresetDialog(config,snapshot,index,target);
                if (owner.IsVisible) editor.Owner=owner;
                if (editor.ShowDialog()!=true) return;
                saved=editor.SavedSnapshot;
                if (index<0) reveal=items.Count;
            } else if (op==PresetChange.Delete) {
                confirming=true;
                if (MessageBox.Show(owner,"删除预设「"+target.Title+"」？","删除预设",
                    MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
                saved=Presets.Delete(config,snapshot,index);
                if (selected==index) selected=-1;
                else if (selected>index) selected--;
                reveal=Math.Min(index,items.Count-2);
            } else {
                int delta=op==PresetChange.Earlier ? -1 : 1;
                reveal=index+delta;
                saved=Presets.Move(config,snapshot,index,delta);
                if (selected==index) selected=reveal;
                else if (selected==reveal) selected=index;
            }
            if (folded) Fold(false);
            Reload(false,saved,selected,reveal);
        } catch (InvalidDataException e) { Error(e.Message); }
          catch (Exception) { Error("无法更新预设，请检查并重载配置"); }
        finally { editor=null; confirming=false; memory.AfterUse(); Recheck(); }
    }
    void HotkeyPressed(int id) {
        Action action;
        if (DialogOpen || menu.Visible || !shortcuts.TryGetValue(id,out action)) return;
        if (busy || releaseKeys.IsEnabled) { ignore++; Report("操作中，已忽略连点"); return; }
        var original=ChatClient.GetForegroundWindow();
        var wait=Stopwatch.StartNew();
        EventHandler run=null;
        run=(s,e) => {
            // Wait for Alt/Ctrl/Shift to lift before the client sends slider arrows.
            bool held=GetAsyncKeyState(0x12)<0 || GetAsyncKeyState(0x11)<0 || GetAsyncKeyState(0x10)<0;
            if (held && wait.ElapsedMilliseconds<1600) return;
            releaseKeys.Stop(); releaseKeys.Tick-=run;
            if (DialogOpen || menu.Visible || !shortcuts.ContainsKey(id)) return;
            if (held) { Error("请松开快捷键后重试"); return; }
            if (original!=ChatClient.GetForegroundWindow()) { Error("前台窗口已改变，请重试"); return; }
            action();
        };
        releaseKeys.Tick+=run;
        releaseKeys.Start();
    }
    IntPtr Message(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) {
        if (msg==0x21) { handled=true; return new IntPtr(3); } // WM_MOUSEACTIVATE → MA_NOACTIVATE
        if (msg==0x46 && l!=IntPtr.Zero) {
            // WPF SizeToContent also moves/resizes the HWND. Suppress implicit activation there.
            int offset = 2 * IntPtr.Size + 4 * sizeof(int); // WINDOWPOS.flags
            Marshal.WriteInt32(l, offset, Marshal.ReadInt32(l, offset) | 0x10); // SWP_NOACTIVATE
        }
        if (msg==0x7B && w==hwnd) {
            handled=true;
            long coords=l.ToInt64();
            OpenMenu(coords==-1 ? pill.PointToScreen(new Point(8,pill.ActualHeight))
                                : new Point((short)coords,(short)(coords>>16)));
        }
        if (msg==0x312) { handled=true; HotkeyPressed(w.ToInt32()); }
        return IntPtr.Zero;
    }

    void ConfigureToast() {
        var line=Row();
        var dot=Dot(6,"#E77654"); dot.Margin=new Thickness(0,0,7,0);
        line.Children.Add(dot);
        notice.MaxWidth=280; notice.TextWrapping=TextWrapping.Wrap;
        AutomationProperties.SetAutomationId(notice,"Toast");
        line.Children.Add(notice);
        var bubble=new Border { Background=Brushes.White, BorderBrush=ColorOf(Outline), BorderThickness=new Thickness(1),
            Padding=new Thickness(12,6,12,6), Margin=new Thickness(10,9,10,6), CornerRadius=new CornerRadius(15),
            Child=line, Effect=Shadow(10,2,0.13) };
        // Popup placement measures the child's render size without its own margin.
        // Keep shadow clearance inside that size so both centers really coincide.
        var space=new Grid();
        space.Children.Add(bubble);
        toast.Child=space; toast.PlacementTarget=pill; toast.Placement=PlacementMode.Custom;
        // Native Top placement follows the system's left/right-handed menu setting.
        // Center the bubble independently and let WPF choose the visible side.
        toast.CustomPopupPlacementCallback=(size,target,offset) => {
            double x=(target.Width-size.Width)/2;
            return new[] {
                new CustomPopupPlacement(new Point(x,-size.Height-3),PopupPrimaryAxis.Horizontal),
                new CustomPopupPlacement(new Point(x,target.Height+3),PopupPrimaryAxis.Horizontal)
            };
        };
        toast.AllowsTransparency=true; toast.StaysOpen=true;
        toast.Focusable=false; toast.IsHitTestVisible=false;
    }
    void DismissToast() {
        toastVersion++;
        toast.IsOpen=false;
        toast.Child.BeginAnimation(OpacityProperty,null);
    }
    void Report(string message) {
        // Preserve diagnostics for assistive technology without a persistent status row.
        AutomationProperties.SetItemStatus(this,message);
        grip.ToolTip=String.IsNullOrEmpty(message) ? "拖动位置 · 右键菜单" : message;
    }
    void Frame(string color) {
        stroke.BeginAnimation(SolidColorBrush.ColorProperty,null);
        stroke.Color=Parse(color);
    }
    void Error(string message) {
        if (manager!=null) manager.Message(message);
        DismissToast(); Report(message);
        if (!busy) Frame(Outline);
        if (!ready || !IsVisible) {
            // No floating error over unrelated applications. Keep failed
            // hotkeys and setup errors discoverable even before the first show.
            if (follow==null) startupNotice=message;
            else if (manager==null && tray.Visible)
                tray.ShowBalloonTip(2600,AppName,message,Forms.ToolTipIcon.Warning);
            return;
        }
        notice.Text=message;
        toast.IsOpen=true;
        int version=toastVersion;
        var fade=new DoubleAnimation(1,0,TimeSpan.FromMilliseconds(240)) { BeginTime=TimeSpan.FromMilliseconds(1960) };
        fade.Completed += (s,e) => { if (version==toastVersion) toast.IsOpen=false; };
        toast.Child.BeginAnimation(OpacityProperty,fade);
    }
    void Confirm(string message) {
        DismissToast(); Report(message);
        Frame(Outline);
        var flash=new ColorAnimation(Parse(Success),Parse(Outline),TimeSpan.FromMilliseconds(600));
        flash.EasingFunction=new QuadraticEase { EasingMode=EasingMode.EaseInOut };
        stroke.BeginAnimation(SolidColorBrush.ColorProperty,flash);
    }
    void SelectPreset(Preset next) {
        active=next;
        foreach (var pair in buttons) {
            bool on=pair.Key==active;
            pair.Value.Background=on ? Brushes.White : None;
            pair.Value.Effect=on ? Shadow(4,1,0.10) : null;
            AutomationProperties.SetItemStatus(pair.Value,on ? "最近切换" : "");
        }
        compactDot.Fill=ColorOf(active==null ? "#BAC1CF" : active.Accent);
        compactDot.ToolTip=active==null ? "尚未切换" : active.Title;
    }
    void Toggle() {
        if (follow==null) return;
        follow.Paused=!follow.Paused;
        if (follow.Paused) Hide();
        else Recheck();
    }
    void Fold(bool value) {
        if (items.Count==0) value=false;
        folded=value;
        list.Visibility=folded ? Visibility.Collapsed : Visibility.Visible;
        separator.Visibility=folded || items.Count==0 ? Visibility.Collapsed : Visibility.Visible;
        compactDot.Visibility=folded ? Visibility.Visible : Visibility.Collapsed;
        ((Path)fold.Content).Data=Geometry.Parse(value ? "M2.5,7 L11.5,7 M7,2.5 L7,11.5" : "M2.5,7 L11.5,7");
        fold.ToolTip=value ? "展开预设" : "收起预设 · 右键可隐藏到托盘";
        if (ready) { DismissToast(); Constrain(); Save(); }
    }
    void LoadPosition() {
        Fold(false);
        try {
            if (!File.Exists(state)) return;
            var data=File.ReadAllLines(state);
            var x=Double.Parse(data[0],CultureInfo.InvariantCulture);
            var y=Double.Parse(data[1],CultureInfo.InvariantCulture);
            if (Math.Abs(x)<100000 && Math.Abs(y)<100000 && data.Length==3) {
                Left=x; Top=y; Fold(data[2]=="1");
            }
        } catch { Error("位置读取失败，使用默认位置"); }
    }
    void Constrain() {
        if (!IsVisible) return;
        UpdateLayout();
        var scale=PresentationSource.FromVisual(this).CompositionTarget.TransformToDevice;
        var center=new System.Drawing.Point((int)((Left+ActualWidth/2)*scale.M11),(int)((Top+20)*scale.M22));
        var a=Forms.Screen.FromPoint(center).WorkingArea;
        list.MaxWidth=Math.Max(120,a.Width/scale.M11-108);
        UpdateLayout();
        Left=Math.Max(a.Left/scale.M11, Math.Min(Left,a.Right/scale.M11-ActualWidth));
        Top=Math.Max(a.Top/scale.M22, Math.Min(Top,a.Bottom/scale.M22-ActualHeight));
    }
    void Save() {
        if (!ready) return;
        try {
            Directory.CreateDirectory(IOPath.GetDirectoryName(state));
            File.WriteAllLines(state,new[] { Left.ToString(CultureInfo.InvariantCulture), Top.ToString(CultureInfo.InvariantCulture), folded ? "1" : "0" });
        } catch { Error("无法保存位置"); }
    }
    void DropKeys() {
        foreach (int id in shortcuts.Keys) UnregisterHotKey(hwnd,id);
        shortcuts.Clear();
    }
    bool Bind(string spec, Action action) {
        if (String.IsNullOrEmpty(spec)) return true;
        uint mods, vk;
        int id = 1 + serial++ % 0xB000;
        if (!Hotkey.TryParse(spec,out mods,out vk) || !RegisterHotKey(hwnd,id,mods|0x4000,vk)) return false;
        shortcuts.Add(id,action);
        return true;
    }
    void EmptyButton() {
        var add=Key("AddPreset","添加预设",Label("+ 添加预设",12,"#246AE1"),true,"#E6E9F0",AddPreset);
        add.Background=ColorOf("#F1F3F7");
        rows.Children.Add(add);
        fold.Visibility=separator.Visibility=Visibility.Collapsed;
    }
    void Reload(bool initial=false, string saved=null, int selected=-1, int reveal=-1) {
        if (busy) { Error("请等操作完成再加载"); return; }
        string current;
        List<Preset> loaded;
        try { loaded=Presets.Load(config,out current); }
        catch (InvalidDataException e) {
            if (initial) EmptyButton();
            Error(e.Message); return;
        }
        // Follow the selected row through edit, swap and deletion even with duplicate names.
        // Never reuse an index against a file replaced by another writer.
        if (saved==null || current!=saved) {
            selected=loaded.FindIndex(p => active!=null && p.Model==active.Model &&
                                           p.Effort==active.Effort && p.Title==active.Title);
            reveal=-1;
        }
        items=loaded; snapshot=current;
        DropKeys(); buttons.Clear(); rows.Children.Clear();
        fold.Visibility=Visibility.Visible;
        if (items.Count==0 && folded) Fold(false);
        separator.Visibility=folded ? Visibility.Collapsed : Visibility.Visible;
        if (items.Count==0) EmptyButton();
        var failed=new List<string>();
        for (int i=0; i<items.Count; i++) {
            Preset p=items[i];
            Action write=() => Request(p,true);
            Action change=() => Request(p,false);
            var content=Row();
            var icon=AgentIcon.Create(p.Agent,22); icon.Margin=new Thickness(0,0,4,0);
            content.Children.Add(icon);
            var label=Label(p.Title,12,"#20242C"); label.FontWeight=FontWeights.SemiBold; label.MaxWidth=154;
            content.Children.Add(label);
            var main=Key("Switch"+i,"切换 "+p.Title,content,true,"#E6E9F0",change);
            string details=p.Title+"  ·  "+(p.Agent=="agy" ? "Antigravity (agy)" : "Codex (codex)")+
                "\n模型　"+p.Model+" ("+p.Effort+")\n填入　"+p.Text+
                "\n切换键　"+(p.SwitchHotkey=="" ? "未绑定" : p.SwitchHotkey)+
                "　填入键　"+(p.FillHotkey=="" ? "未绑定" : p.FillHotkey);
            main.ToolTip=details;
            AutomationProperties.SetHelpText(main,details);
            buttons.Add(p,main);
            var fill=IconKey("Fill"+i,"填入 "+p.Title,Glyph("M12,3 L12,8 L2.5,8 M5.75,4.75 L2.5,8 L5.75,11.25","#7C8494"),
                             "#E2E6EF","#1A1D24",write);
            fill.ToolTip="追加填入名称到输入框（只填不发）\n"+details;
            AutomationProperties.SetHelpText(fill,(string)fill.ToolTip);
            var pair=Row(); pair.Children.Add(main); pair.Children.Add(fill);
            rows.Children.Add(new Border { Tag=p, Background=ColorOf("#F1F3F7"), CornerRadius=new CornerRadius(15),
                Padding=new Thickness(2), Margin=new Thickness(i==0 ? 0 : 4,0,0,0), Child=pair });
            if (!Bind(p.SwitchHotkey,change)) failed.Add(p.SwitchHotkey);
            else AutomationProperties.SetAcceleratorKey(main,p.SwitchHotkey);
            if (!Bind(p.FillHotkey,write)) failed.Add(p.FillHotkey);
            else AutomationProperties.SetAcceleratorKey(fill,p.FillHotkey);
        }
        SelectPreset(selected>=0 && selected<items.Count ? items[selected] : null);
        if (manager!=null) { manager.Message(""); manager.Refresh(items,reveal); }
        if (reveal<0) list.ScrollToLeftEnd();
        if (ready) Constrain();
        if (reveal>=0 && reveal<items.Count) ((FrameworkElement)rows.Children[reveal]).BringIntoView();
        if (saved!=null && current!=saved) Error("配置已被外部修改，已载入最新文件");
        else if (failed.Count!=0) Error("快捷键 "+String.Join("、",failed)+" 已被占用或不可用");
        else if (initial) Report("");
        else Confirm("预设已更新");
    }

    // The UI dispatcher owns the gate. One MTA thread at a time touches UIA.
    void Request(Preset p, bool fill) {
        if (DialogOpen || !items.Contains(p)) return;
        if (releaseKeys.IsEnabled) { Report("请先松开快捷键"); return; }
        if (busy) { ignore++; Report("操作中，已忽略连点"); return; }
        var foreground=ChatClient.GetForegroundWindow();
        busy=true; ignore=0;
        DismissToast(); Frame(Working);
        Report((fill ? "正在填入 " : "正在切换 ")+p.Title);
        ThreadPool.QueueUserWorkItem(_ => {
            var timer=Stopwatch.StartNew();
            string result;
            bool ok=false;
            try {
                var chat=new ChatClient(foreground);
                if (fill) chat.Fill(p.Text); else chat.Switch(p);
                result=(fill ? "已填入，未发送" : "已切换 "+p.Title);
                ok=true;
            } catch (ChatClient.Refused e) { result=e.Message; }
              catch (ElementNotAvailableException) { result="对话已变化，请重试"; }
              catch (Exception) { result="控件不可用，请核对 Orca"; }
            timer.Stop();
            Dispatcher.BeginInvoke(new Action(() => {
                busy=false;
                if (ok) result += "  ·  "+timer.ElapsedMilliseconds+" ms";
                if (ignore>0) result += "  ·  忽略 "+ignore+" 次";
                if (ok) {
                    if (!fill) SelectPreset(p);
                    Confirm(result);
                } else Error(result);
                memory.AfterUse(); Recheck();
                if (exiting) Close();
            }));
        });
    }
}
