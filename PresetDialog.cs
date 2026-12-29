using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

internal sealed class PresetDialog : Window
{
    const string Ink = "#20242C", Muted = "#687184", Outline = "#E0E3EA", Blue = "#246AE1";
    readonly string config, snapshot;
    readonly int index;
    readonly TextBox nameBox = new TextBox(), textBox = new TextBox();
    readonly ComboBox model = Choice(), effort = Choice(), hotkey = Choice(), fillHotkey = Choice();
    readonly RadioButton agy, codex;
    readonly TextBlock hint = Caption("", "#858E9F");
    readonly TextBlock error = Caption("", "#B6332F");

    internal string SavedSnapshot { get; private set; }

    internal PresetDialog(string config, string snapshot, int index, Preset existing)
    {
        this.config = config;
        this.snapshot = snapshot;
        this.index = index;
        Title = existing == null ? "添加预设" : "编辑预设";
        Identify(this, "PresetDialog", Title);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.Height;
        Width = Math.Min(444, SystemParameters.WorkArea.Width - 16);
        MaxHeight = SystemParameters.WorkArea.Height - 12;
        UseLayoutRounding = true;
        FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI");
        FontSize = 13;
        Background = Paint("#FBFBFD");
        Foreground = Paint(Ink);
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

        var form = new StackPanel { Margin = new Thickness(22,18,22,20) };
        Content = new ScrollViewer { Content = form, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        form.Children.Add(Field("预设名称", "PresetName", nameBox));
        agy = Agent("agy", "Antigravity", "AgentAgy");
        codex = Agent("codex", "Codex", "AgentCodex");
        form.Children.Add(Group("智能体", Pair(agy, codex, 1)));
        form.Children.Add(Pair(Field("模型名称", "PresetModel", model),
                               Field("思考程度", "PresetEffort", effort), 1.35));
        hint.IsHitTestVisible = false;
        hint.Margin = new Thickness(10,0,10,0);
        hint.TextTrimming = TextTrimming.CharacterEllipsis;
        form.Children.Add(Field("填入文字 · 留空使用默认名称", "PresetText", textBox, hint));
        hotkey.ItemsSource = fillHotkey.ItemsSource = Enumerable.Range(1,9).Select(n => "Alt+" + n)
            .Concat(new[] { "Ctrl+Alt+1", "Ctrl+Alt+2", "Ctrl+Alt+3" }).ToArray();
        hotkey.ToolTip = fillHotkey.ToolTip = "选取或输入组合键，例如 Ctrl+Alt+3。清空即可取消绑定。";
        form.Children.Add(Pair(Field("切换快捷键 · 可选", "PresetHotkey", hotkey),
                               Field("填入快捷键 · 可选", "PresetFillHotkey", fillHotkey), 1));
        AutomationProperties.SetAutomationId(error, "PresetError");
        error.TextWrapping = TextWrapping.Wrap;
        error.Visibility = Visibility.Collapsed;
        error.Margin = new Thickness(0,0,0,10);
        form.Children.Add(error);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0,4,0,0) };
        var cancel = ActionButton("取消", "CancelPreset", false);
        cancel.IsCancel = true;
        var save = ActionButton(existing == null ? "保存预设" : "保存修改", "SavePreset", true);
        save.IsDefault = true;
        save.Click += Save;
        actions.Children.Add(cancel);
        actions.Children.Add(save);
        form.Children.Add(actions);

        agy.Checked += (s,e) => SetModels(false);
        codex.Checked += (s,e) => SetModels(true);
        model.SelectionChanged += (s,e) => { if (model.SelectedItem != null) SetLevels((string)model.SelectedItem); };
        effort.SelectionChanged += (s,e) => Preview(model.Text, (string)effort.SelectedItem);
        // Editable ComboBox also accepts text which never becomes a selected list item.
        model.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((s,e) =>
            SetLevels(((TextBox)e.OriginalSource).Text)));
        effort.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((s,e) =>
            Preview(model.Text, ((TextBox)e.OriginalSource).Text)));
        textBox.TextChanged += (s,e) => hint.Visibility = textBox.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
        form.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((s,e) => error.Visibility=Visibility.Collapsed));
        if (existing == null) {
            agy.IsChecked = true;
            effort.SelectedIndex = 0;
        } else {
            nameBox.Text = existing.Title;
            (existing.Agent == "codex" ? codex : agy).IsChecked = true;
            // The editable combo may contain a model outside the suggestions.
            model.SelectedIndex = model.Items.IndexOf(existing.Model);
            model.Text = existing.Model;
            SetLevels(existing.Model);
            effort.SelectedItem = existing.Effort;
            Preview(existing.Model, existing.Effort);
            // Keep computed model/effort text as a preview, never a literal override.
            textBox.Text = existing.CustomText;
            hotkey.Text = existing.SwitchHotkey;
            fillHotkey.Text = existing.FillHotkey;
        }
        Loaded += (s,e) => nameBox.Focus();
    }

    void SetModels(bool gpt)
    {
        model.ItemsSource = gpt ? new[] { "GPT-6.3-Astra", "GPT-6.2-Astra" } : new[] { "Gemini Helium", "Gemini Neon" };
        model.SelectedIndex = 0;
        SetLevels(model.Text);
    }

    void SetLevels(string modelName)
    {
        int max = ModelOptions.MaxRank(modelName.Trim());
        if (effort.Items.Count != max+1) {
            int rank = ModelOptions.Rank(effort.Text);
            effort.ItemsSource = ModelOptions.Levels.Take(max+1).ToArray();
            effort.SelectedIndex = rank >= 0 && rank <= max ? rank : Math.Min(2,max);
        }
        Preview(modelName, effort.Text);
    }

    void Preview(string modelName, string level)
    {
        level = (level ?? "").Trim();
        int rank = ModelOptions.Rank(level);
        hint.Text = modelName.Trim() + " (" + (rank < 0 ? level : ModelOptions.Levels[rank]) + ")";
    }

    void Save(object sender, RoutedEventArgs args)
    {
        if (String.IsNullOrWhiteSpace(nameBox.Text)) { Fail("请输入预设名称。", nameBox); return; }
        if (String.IsNullOrWhiteSpace(model.Text)) { Fail("请输入模型名称。", model); return; }
        if (String.IsNullOrWhiteSpace(effort.Text)) { Fail("请选择或输入思考程度。", effort); return; }
        try {
            SavedSnapshot = Presets.Save(config, snapshot, index, nameBox.Text.Trim(), codex.IsChecked == true ? "codex" : "agy",
                model.Text.Trim(), effort.Text.Trim(), textBox.Text, hotkey.Text.Trim(), fillHotkey.Text.Trim());
        }
        catch (InvalidDataException ex) {
            Fail(ex.Message.Replace("switchHotkey", "切换快捷键").Replace("fillHotkey", "填入快捷键"));
            return;
        }
        catch (ArgumentException ex) { Fail(ex.Message); return; }
        catch (UnauthorizedAccessException) { Fail("没有写入权限，请检查预设目录和文件属性。"); return; }
        catch (IOException ex) { Fail("保存预设失败。" + ex.Message); return; }
        DialogResult = true;
    }

    void Fail(string message, Control focus = null)
    {
        if (focus != null) focus.Focus();
        error.Text = message;
        error.Visibility = Visibility.Visible;
        error.BringIntoView();
    }

    internal static SolidColorBrush Paint(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }
    static void Identify(DependencyObject control, string id, string name)
    {
        AutomationProperties.SetAutomationId(control, id);
        AutomationProperties.SetName(control, name);
    }
    internal static TextBlock Caption(string text, string color)
    {
        return new TextBlock { Text = text, Foreground = Paint(color), VerticalAlignment = VerticalAlignment.Center };
    }
    static ComboBox Choice()
    {
        return new ComboBox { IsEditable = true, IsTextSearchEnabled = false, MaxDropDownHeight = 190 };
    }
    static Grid Pair(UIElement first, UIElement second, double ratio)
    {
        var pair = new Grid();
        pair.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ratio, GridUnitType.Star) });
        pair.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        pair.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(second,2);
        pair.Children.Add(first);
        pair.Children.Add(second);
        return pair;
    }
    static StackPanel Group(string title, UIElement content)
    {
        var panel = new StackPanel { Margin = new Thickness(0,0,0,14) };
        var label = Caption(title, Muted);
        label.FontSize = 12;
        label.Margin = new Thickness(1,0,0,6);
        panel.Children.Add(label);
        panel.Children.Add(content);
        return panel;
    }
    static StackPanel Field(string title, string id, Control input, TextBlock watermark = null)
    {
        Identify(input,id,title);
        input.Foreground = Paint(Ink);
        input.Background = Brushes.White;
        input.BorderThickness = new Thickness(0);
        input.VerticalContentAlignment = VerticalAlignment.Center;
        input.Padding = new Thickness(input is TextBox ? 8 : 6,0,0,0);
        var grid = new Grid();
        grid.Children.Add(input);
        if (watermark != null) grid.Children.Add(watermark);
        var frame = new Border { Background = Brushes.White, BorderBrush = Paint(Outline), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9), Padding = new Thickness(1,4,4,4), Height = 36, Child = grid };
        input.IsKeyboardFocusWithinChanged += (s,e) => frame.BorderBrush = Paint(input.IsKeyboardFocusWithin ? "#5797F9" : Outline);
        return Group(title,frame);
    }
    static RadioButton Agent(string agent, string title, string id)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(AgentIcon.Create(agent,24));
        var label = Caption(title, Ink);
        label.Margin = new Thickness(8,0,0,0);
        label.FontWeight = FontWeights.SemiBold;
        row.Children.Add(label);
        var radio = new RadioButton { Content = row, GroupName = "Agent", Height = 40, Cursor = Cursors.Hand,
            BorderBrush = Paint(Outline), Background = Brushes.White, Template = ButtonFace(true, false) };
        Identify(radio,id,title);
        return radio;
    }
    internal static Button ActionButton(string title, string id, bool primary)
    {
        var button = new Button { Content = title, Height = 34, Width = primary ? 94 : 72, Cursor = Cursors.Hand,
            Margin = new Thickness(8,0,0,0), Background = primary ? Paint(Blue) : Brushes.White,
            BorderBrush = Paint(primary ? Blue : Outline), Foreground = primary ? Brushes.White : Paint(Ink),
            Template = ButtonFace(false,primary) };
        Identify(button,id,title);
        return button;
    }
    static ControlTemplate ButtonFace(bool radio, bool primary)
    {
        var surface = new FrameworkElementFactory(typeof(Border), "Surface");
        surface.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
        surface.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        surface.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
        surface.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(BorderBrushProperty));
        var body = new FrameworkElementFactory(typeof(ContentPresenter));
        body.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        body.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        surface.AppendChild(body);
        var template = new ControlTemplate(radio ? typeof(RadioButton) : typeof(Button)) { VisualTree = surface };
        var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(BackgroundProperty, Paint(primary ? "#1856C6" : "#F1F3F7"), "Surface"));
        template.Triggers.Add(hover);
        if (radio) {
            var selected = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
            selected.Setters.Add(new Setter(BackgroundProperty, Paint("#EFF5FF"), "Surface"));
            selected.Setters.Add(new Setter(BorderBrushProperty, Paint("#6AA3FA"), "Surface"));
            template.Triggers.Add(selected);
        }
        var focus = new Trigger { Property = IsKeyboardFocusedProperty, Value = true };
        focus.Setters.Add(new Setter(BorderBrushProperty, Paint(primary ? "#103F9F" : "#5797F9"), "Surface"));
        template.Triggers.Add(focus);
        var disabled = new Trigger { Property = IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(OpacityProperty, 0.36, "Surface"));
        template.Triggers.Add(disabled);
        return template;
    }
}
