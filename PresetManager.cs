using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

internal enum PresetChange { Edit, Delete, Earlier, Later }

internal sealed class PresetManager : Window
{
    const string Ink="#20242C", Muted="#687184", Outline="#E0E3EA";
    readonly StackPanel rows = new StackPanel();
    readonly TextBlock count = PresetDialog.Caption("", Muted);
    readonly TextBlock status = PresetDialog.Caption("", "#B6332F");
    readonly Action<Preset,PresetChange> change;

    internal PresetManager(Action<Preset,PresetChange> change)
    {
        this.change=change;
        Title="管理预设";
        AutomationProperties.SetAutomationId(this,"PresetManager");
        WindowStartupLocation=WindowStartupLocation.CenterScreen;
        ShowInTaskbar=false;
        ResizeMode=ResizeMode.CanResizeWithGrip;
        Width=Math.Min(656,SystemParameters.WorkArea.Width-16);
        MinWidth=Math.Min(Width,548);
        MaxHeight=SystemParameters.WorkArea.Height-12;
        MinHeight=Math.Min(MaxHeight,258);
        SizeToContent=SizeToContent.Height;
        UseLayoutRounding=true;
        FontFamily=new FontFamily("Segoe UI, Microsoft YaHei UI");
        FontSize=13;
        TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
        Background=PresetDialog.Paint("#FBFBFD");
        Foreground=PresetDialog.Paint(Ink);

        var panel=new DockPanel { Margin=new Thickness(18,15,18,16) };
        Content=panel;
        var header=new DockPanel { Margin=new Thickness(3,0,3,12) };
        count.FontSize=12;
        DockPanel.SetDock(count,Dock.Right);
        header.Children.Add(count);
        var title=PresetDialog.Caption("胶囊显示顺序",Ink);
        title.FontSize=15;
        title.FontWeight=FontWeights.SemiBold;
        header.Children.Add(title);
        DockPanel.SetDock(header,Dock.Top);
        panel.Children.Add(header);

        var footer=new DockPanel { Margin=new Thickness(0,10,0,0), LastChildFill=false };
        var add=PresetDialog.ActionButton("+ 添加预设","ManagerAdd",true);
        add.Margin=new Thickness(0);
        add.Width=104;
        add.Click+=(s,e)=>change(null,PresetChange.Edit);
        footer.Children.Add(add);
        var close=PresetDialog.ActionButton("关闭","ManagerClose",false);
        close.IsCancel=true;
        DockPanel.SetDock(close,Dock.Right);
        footer.Children.Add(close);
        DockPanel.SetDock(footer,Dock.Bottom);
        panel.Children.Add(footer);
        status.Visibility=Visibility.Collapsed;
        status.TextWrapping=TextWrapping.Wrap;
        AutomationProperties.SetAutomationId(status,"ManagerStatus");
        DockPanel.SetDock(status,Dock.Bottom);
        panel.Children.Add(status);
        panel.Children.Add(new ScrollViewer { Content=rows, VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled, Focusable=false, MaxHeight=432 });
    }

    internal void Message(string text)
    {
        status.Text=text;
        status.Visibility=String.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    static TextBlock Line(string text, string color, double size)
    {
        var line=PresetDialog.Caption(text,color);
        line.FontSize=size;
        line.TextTrimming=TextTrimming.CharacterEllipsis;
        line.ToolTip=text;
        return line;
    }

    Button Command(Preset p, int index, string title, string id, string verb, PresetChange op, bool enabled=true)
    {
        var b=PresetDialog.ActionButton(title,id+index,false);
        b.Width=title.Length==1 ? 32 : 48;
        b.Height=30;
        b.Margin=new Thickness(5,0,0,0);
        b.IsEnabled=enabled;
        b.ToolTip=verb+"「"+p.Title+"」";
        AutomationProperties.SetName(b,(string)b.ToolTip);
        if (op==PresetChange.Delete) b.Foreground=PresetDialog.Paint("#B63B38");
        b.Click+=(s,e)=>change(p,op);
        return b;
    }

    internal void Refresh(IList<Preset> items, int reveal)
    {
        rows.Children.Clear();
        count.Text=items.Count+" 项  ·  更改立即生效";
        if (items.Count==0) {
            var empty=PresetDialog.Caption("暂无预设，点击下方「+ 添加预设」开始。",Muted);
            empty.HorizontalAlignment=HorizontalAlignment.Center;
            empty.Margin=new Thickness(0,30,0,30);
            rows.Children.Add(empty);
        }
        for (int i=0;i<items.Count;i++) {
            var p=items[i];
            var row=new DockPanel();
            var icon=AgentIcon.Create(p.Agent,32);
            icon.Margin=new Thickness(0,0,11,0);
            row.Children.Add(icon);
            var actions=new StackPanel { Orientation=Orientation.Horizontal, VerticalAlignment=VerticalAlignment.Center };
            actions.Children.Add(Command(p,i,"↑","Up","上移",PresetChange.Earlier,i>0));
            actions.Children.Add(Command(p,i,"↓","Down","下移",PresetChange.Later,i+1<items.Count));
            actions.Children.Add(Command(p,i,"编辑","Edit","编辑",PresetChange.Edit));
            actions.Children.Add(Command(p,i,"删除","Delete","删除",PresetChange.Delete));
            DockPanel.SetDock(actions,Dock.Right);
            row.Children.Add(actions);
            var keys=new StackPanel { Width=134, VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(8,0,0,0) };
            keys.Children.Add(Line(p.SwitchHotkey.Length>0 ? "切换  "+p.SwitchHotkey : "未绑定切换键",Muted,12));
            if (p.FillHotkey.Length>0) keys.Children.Add(Line("填入  "+p.FillHotkey,Muted,12));
            DockPanel.SetDock(keys,Dock.Right);
            row.Children.Add(keys);
            var details=new StackPanel { VerticalAlignment=VerticalAlignment.Center };
            var label=Line(p.Title,Ink,14);
            label.FontWeight=FontWeights.SemiBold;
            details.Children.Add(label);
            details.Children.Add(Line(p.Model+"  ·  "+p.Effort,Muted,12));
            row.Children.Add(details);
            var card=new Border { Background=Brushes.White, BorderBrush=PresetDialog.Paint(Outline),
                BorderThickness=new Thickness(1), CornerRadius=new CornerRadius(13), Padding=new Thickness(12,8,10,8),
                Margin=new Thickness(0,0,0,7), Child=row };
            rows.Children.Add(card);
            if (i==reveal) card.Loaded+=(s,e)=>card.BringIntoView();
        }
    }
}
