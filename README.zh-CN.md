[English](README.md) · **简体中文**

# orcabar

Windows 上 Orca 桌面端一键切换模型悬浮条。

切回 Orca 时自动显示，切到其他应用、最小化或关闭 Orca 时自动隐藏。在 Orca 原生聊天里一键切换 Antigravity 或 Codex 的模型与思考等级，也能把预设文字追加到草稿末尾。

<p align="center">
  <img src="docs/images/capsule.png" alt="orcabar 主悬浮胶囊条，展示 Antigravity 与 Codex 预设" />
</p>

<p align="center">
  <img src="docs/images/manager.png" alt="orcabar 管理预设窗口" width="600" />
</p>

## ✨ 核心功能

- **单行胶囊界面**：清爽的云雾纯白单行悬浮条，不遮挡聊天内容，可收起为小圆点。
- **一键切换（生成中也可尝试）**：在 Orca 原生聊天中快速切换模型与思考等级；已验证 Codex 生成中菜单可交互时能直接改档。
- **仅追加填入**：点击 **↵** 把预设文字（默认如 `Gemini Helium (Low)`）追加到草稿末尾，不清空现有草稿、不自动发送、不使用剪贴板。
- **预设管理与图标辨认**：支持带 Antigravity / Codex 图标的预设增删、编辑和排序，修改立即生效。
- **全局快捷键与冲突提示**：支持为切换和填入分别绑定全局快捷键；注册冲突时会弹出提示，按钮仍可正常点击。
- **跟随 Orca 显隐**，置顶不抢输入焦点。打开菜单或编辑预设时，胶囊保持可见。自动隐藏期间仍可使用全局快捷键。
- **可选开机自启动**，登录 Windows 后让悬浮条在托盘待命，不会启动 Orca。

## 🚀 快速开始

### 方式一：下载 Release

1. 在 Windows x64（.NET Framework 4.8）上下载 [OrcaBar-1.1.3.zip](https://github.com/cowtrj/orca-bar/releases/download/v1.1.3/OrcaBar-1.1.3.zip)。悬浮条以 32 位进程运行。
2. 完整解压到可写目录，双击运行 `OrcaBar.exe`，切回 Orca 即可看到胶囊。升级时请先退出旧版，保留原有的 `presets.json`。
3. 打开 Orca 的 Antigravity 原生聊天，点击 **汇报**（`Alt+1`，Gemini Helium · Low）或 **深思**（`Alt+2`，Gemini Neon · High）试用。切换会保留草稿，并将焦点还给输入框。
4. 想用 GPT 时，右击悬浮条 → **添加预设…**，选择 Codex、模型和思考等级并保存。如果 Orca 的模型菜单同时提供两种智能体，在 Gemini 对话中点击 GPT 预设就能原地切换，点 Gemini 预设即可切回。

**跨智能体切换**可能从下一条消息生效。在 bot 主聊天中切换还可能改变该 bot 的默认智能体。若 Orca 弹出确认框，请自行核对影响范围并决定是否确认。确认后如需补设档位，再点一次预设。悬浮条不会代为确认。

切换后，悬浮条会复核 Windows 键盘焦点和聊天框内的光标位置，让微软拼音候选框跟随光标。即使模型选择失败，只要原聊天和草稿未变、菜单已关闭且无需确认，也会尝试恢复输入焦点。请在切换前完成拼音选词，等切换结束后再继续输入。

### 方式二：从源码构建

在项目根目录用 Windows PowerShell 5.1 运行：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -Zip
```

构建输出位于 `release\`。如需输出到其他目录，可附加 `-Destination .\out\new-build`。

## 🎮 常用操作

| 操作 | 效果 |
| --- | --- |
| 点击图标或预设名 | 切换模型与思考等级。白底标记最近一次成功切换。详情可在**管理预设…**中查看。 |
| 点击 **↵** | 在草稿末尾追加文字，默认如 `Gemini Helium (Low)`。不自动发送，不使用剪贴板。 |
| 右击预设名或 **↵** | 编辑、删除、左移或右移。删除最后一项后仍可点击 **+ 添加预设**。 |
| 点击托盘图标或右击空白处 → **管理预设…** | 按智能体图标辨认预设，集中增删、编辑和排序。改动与快捷键立即生效。 |
| 拖动六点把手，点击 **−** 或 **+** | 移动、收起或展开胶囊，自动记住位置。 |
| 托盘或胶囊菜单 → **开机自启动** | 仅对当前 Windows 用户生效，首次使用默认关闭。移动目录后，若旧程序已不存在，手动运行一次新位置的程序即可更新路径。 |
| **隐藏到托盘** / **恢复自动显示** | 手动隐藏后暂停跟随，可在托盘恢复或重启悬浮条。选择 **退出** 会同时释放快捷键。 |

显隐由 Windows 前台事件驱动，定期复核窗口状态。只有执行切换或填入时才查询聊天控件。悬浮条采用软件渲染，在启动后和持续空闲时回收内存，打开编辑器或切换模型后占用可能回升。

按 **Esc**、点击菜单外部或切换窗口，都可以收起胶囊和托盘菜单。菜单关闭后，胶囊会继续跟随前台窗口。悬停预设名和 **↵** 时不再弹出详情。

## ⚙️ 配置说明

也可直接编辑程序旁的 UTF-8 文件 `presets.json`，保存后右击悬浮条选择 **重载配置**。以下是一个完整的 Codex 示例（保留原预设时，只需将数组中的单个对象追加到现有 `presets` 数组）：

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

| 字段 | 说明 |
| --- | --- |
| `name` | 悬浮条上显示的按钮名称。 |
| `agent` | 智能体类型：`agy`（Antigravity）或 `codex`（Codex）。 |
| `model` | 与 Orca 桌面端实际可选项一致的模型名称。 |
| `effort` | 该模型对应的思考等级。 |
| `text` | 可选，点击 **↵** 时追加的文字；省略时默认使用 `模型名 (思考等级)`。 |
| `switchHotkey` | 可选，全局切换快捷键；省略即关闭。 |
| `fillHotkey` | 可选，全局填入快捷键；省略即关闭。 |
| `accent` | 可选，收起时的圆点颜色，如 `#2D7FF9`。 |

> **提示：** 本版本的填入文字和切换键字段为 `text`、`switchHotkey`，请勿写成 `fillText` 或 `hotkey`。更多 Codex 模型与档位示例见 [presets.codex.example.json](presets.codex.example.json)。

## ⚠️ 已知限制

- 基于 **Windows UI Automation（UIA）** 操作原生聊天，依赖 Orca 的窗口、安装路径和控件结构。已在中文 Orca 1.4.324 上测试，客户端更新后可能需要适配。
- 生成中若模型面板仍可交互，即可尝试切换（已验证 Codex 生成中能改档）；当前回复是否采用新档位取决于客户端。追加填入请等生成结束后使用。
- `Alt+1` 等全局快捷键可能与 Orca 切换标签页或其他软件冲突。注册失败会弹出提示，按钮仍可用，可右击预设改键。
- 本工具独立开发，**不使用 Orca 官方 API**，与 Orca、OpenAI 和 Google 无官方关联。

## 🏷️ 图标归属说明

[OpenAI Blossom](https://openai.com/brand/) 与 [Google Antigravity](https://antigravity.google/) 图标归各自权利人所有，仅用于在本地界面中识别对应模型与智能体。
