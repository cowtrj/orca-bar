# Orca Bar · Orca 快切

Windows 上的轻量悬浮条，常驻置顶、点击不抢焦点。在 Orca 原生聊天里一键切换 Antigravity 或 Codex 的模型与思考等级，也能把预设文字追加到草稿末尾。

## 快速开始

1. 在 Windows x64（.NET Framework 4.8）上下载 [OrcaBar-1.0.0.zip](https://github.com/cowtrj/orca-bar/releases/download/v1.0.0/OrcaBar-1.0.0.zip)，完整解压到可写目录，双击 `OrcaBar.exe`。
2. 打开 Orca 的 Antigravity 原生聊天，点击 **汇报**（`Alt+1`，Gemini Helium · Low）或 **深思**（`Alt+2`，Gemini Neon · High）试用。切换会保留草稿，并将焦点还给输入框。
3. 使用 Codex 时，打开 Codex 原生聊天，右击悬浮条 → **添加预设…**，选择 Codex、模型和思考等级，保存后即可使用。预设只切换当前智能体内的模型。

## 常用操作

| 操作 | 效果 |
| --- | --- |
| 点击图标或预设名 | 切换模型与思考等级。白底标记最近一次成功切换，悬停可查看详情 |
| 点击 **↵** | 在草稿末尾追加文字，默认如 `Gemini Helium (Low)`。不自动发送，不使用剪贴板 |
| 右击预设名或 **↵** | 编辑、删除、左移或右移。删除最后一项后仍可点 **+ 添加预设** |
| 点击托盘图标或右击空白处 → **管理预设…** | 按智能体图标辨认预设，集中增删、编辑和排序。改动与快捷键立即生效 |
| 拖动六点把手，点击 **−** 或 **+** | 移动、收起或展开 A4 云雾纯白单行胶囊。自动记住位置，也可从菜单隐藏到托盘或退出 |

## 自定义预设

也可编辑程序旁的 UTF-8 文件 `presets.json`，保存后右击选择 **重载配置**。以下是一个完整的 Codex 示例。保留原预设时，只需将数组中的单个对象追加到现有 `presets` 数组。

```json
{
  "presets": [
    {
      "name": "GPT 主力",
      "agent": "codex",
      "model": "GPT-6.3-Astra",
      "effort": "Ultra",
      "switchHotkey": "Alt+3",
      "fillHotkey": "Ctrl+Alt+3"
    }
  ]
}
```

- `name` 是按钮名，`agent` 可填 `agy` 或 `codex`。按 Orca 实际可选项填写 `model` 和 `effort`，更多示例见 [Codex 配置](presets.codex.example.json)。
- 可选的 `text` 指定填入文字，省略时使用 `模型名 (思考等级)`。`switchHotkey` 和 `fillHotkey` 分别绑定全局切换键和填入键，省略即关闭。`accent` 设置收起时的圆点颜色，如 `#2D7FF9`。
- 本版的填入文字和切换键字段为 `text`、`switchHotkey`，请勿写成 `fillText`、`hotkey`。

## 使用限制

- 本工具通过 Windows UI Automation 操作原生聊天，依赖 Orca 的窗口、安装路径和控件结构。已在中文 Orca 1.4.324 上测试，客户端更新后可能需要适配。
- 生成中若模型面板仍可操作，就能尝试切换。已验证 Codex 生成中能改档，当前回复是否采用新档位取决于客户端。填入请等生成结束。
- `Alt+数字` 可能与 Orca 切换标签页或其他软件冲突。注册失败会弹出提示，按钮仍可用，可右击预设改键。

从源码构建时，在项目根目录用 Windows PowerShell 5.1 运行 `powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -Zip`，输出在 `release\`。已有构建可用 `-Destination .\out\new-build` 指定新目录。

本项目独立开发，与 Orca、OpenAI 和 Google 无官方关联。[OpenAI Blossom](https://openai.com/brand/) 和 [Google Antigravity](https://antigravity.google/) 图标归各自权利人所有，仅用于在本地界面识别智能体。
