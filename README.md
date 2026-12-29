**English** · [简体中文](README.zh-CN.md)

# orcabar

One-click model & reasoning effort switcher for Orca Desktop on Windows.

A lightweight, always-on-top floating pill bar that never steals focus. Switch between Antigravity or Codex models and reasoning levels in Orca native chats—or append preset text to your draft without clearing it.

<p align="center">
  <img src="docs/images/capsule.png" alt="orcabar floating pill bar showing Antigravity and Codex presets" />
</p>

<p align="center">
  <img src="docs/images/manager.png" alt="orcabar preset manager window" width="600" />
</p>

## ✨ Features

- **Single-row pill UI**: Minimal, translucent-white floating capsule that stays out of your way and collapses to a compact dot.
- **One-click switch (even while generating)**: Switch models and reasoning efforts instantly in Orca native chats; verified working during Codex generation when the model menu remains interactive.
- **Append-only fill**: Click **↵** to append preset text (e.g. `Gemini Helium (Low)`) to the end of your draft without clearing it, without auto-sending, and without touching the clipboard.
- **Preset manager with agent icons**: Add, edit, delete, and reorder presets with recognizable Antigravity and Codex icons. Changes apply immediately.
- **Global hotkeys with conflict warning**: Bind global hotkeys for switching and filling; if a shortcut conflicts with another app, orcabar warns you while keeping the button usable.
- **Non-activating topmost & tray**: Always on top without stealing focus from your chat input, remembers its screen position, and minimizes to the system tray.

## 🚀 Quick Start

### Option 1: Download Release

1. Download [OrcaBar-1.0.0.zip](https://github.com/cowtrj/orca-bar/releases/download/v1.0.0/OrcaBar-1.0.0.zip) on Windows x64 (.NET Framework 4.8).
2. Extract the archive to a writable folder and run `OrcaBar.exe`.
3. Open an Antigravity native chat in Orca and click **汇报** (`Alt+1`, Gemini Helium · Low) or **深思** (`Alt+2`, Gemini Neon · High) to try switching. Your draft is preserved and focus returns to the input box.
4. For Codex, open a Codex native chat, right-click the floating bar → **Add Preset…** (`添加预设…`), pick Codex, a model, and a reasoning effort, then save. Each preset switches models within the currently active agent.

### Option 2: Build from Source

Run in Windows PowerShell 5.1 from the repository root:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -Zip
```

Output is written to `release\`. To build into a custom folder, pass `-Destination .\out\new-build`.

## 🎮 Common Actions

| Action | Result |
| --- | --- |
| Click icon or preset name | Switch model and reasoning effort. A white highlight marks the last successful switch; hover for details. |
| Click **↵** | Append preset text to the end of the draft (defaults to `Model (Effort)`). Does not auto-send or use the clipboard. |
| Right-click a preset or **↵** | Edit, delete, move left, or move right. Even after deleting the last item, you can click **+ Add Preset** (`+ 添加预设`). |
| Click tray icon or right-click blank area → **Manage Presets…** (`管理预设…`) | Manage all presets in one window with agent icons—add, edit, delete, and reorder. Changes and hotkeys take effect immediately. |
| Drag the 6-dot handle, click **−** / **+** | Move, collapse, or expand the single-row pill bar. Position is saved automatically; hide to tray or exit from the menu. |

## ⚙️ Configuration

You can also edit the UTF-8 `presets.json` file next to `OrcaBar.exe`, then right-click the bar and choose **Reload Config** (`重载配置`). Below is a complete Codex example (to keep existing presets, append just the object inside `presets`):

```json
{
  "presets": [
    {
      "name": "GPT Main",
      "agent": "codex",
      "model": "GPT-6.3-Astra",
      "effort": "Ultra",
      "switchHotkey": "Alt+3",
      "fillHotkey": "Ctrl+Alt+3"
    }
  ]
}
```

| Field | Description |
| --- | --- |
| `name` | Button label shown on the pill bar. |
| `agent` | Agent type: `agy` (Antigravity) or `codex` (Codex). |
| `model` | Exact model name available in Orca Desktop. |
| `effort` | Exact reasoning effort level available for that model. |
| `text` | Optional text appended by **↵**. Defaults to `Model (Effort)` when omitted. |
| `switchHotkey` | Optional global hotkey for switching. Omit to disable. |
| `fillHotkey` | Optional global hotkey for appending text. Omit to disable. |
| `accent` | Optional hex dot color when collapsed (e.g. `#2D7FF9`). |

> **Note:** In this version, use `text` and `switchHotkey` (not `fillText` or `hotkey`). For more Codex model and effort combinations, see [presets.codex.example.json](presets.codex.example.json).

## ⚠️ Known Limitations

- Built on **Windows UI Automation (UIA)** and depends on Orca's native chat window structure, controls, and installation path. Tested on Orca 1.4.324 (Chinese UI); future Orca updates may require adaptation.
- Switching during generation works when Orca's model menu remains interactive (verified for Codex). Whether the in-flight response adopts the new setting depends on Orca itself. Wait until generation finishes before using **↵** fill.
- Global shortcuts like `Alt+1` may conflict with Orca tab switching or other system/app hotkeys. Registration failures show a warning popup, and the button continues to work—right-click the preset to rebind.
- Independent open-source utility using **no official Orca API**; not affiliated with Orca, OpenAI, or Google.

## 🏷️ Icon Attribution

The [OpenAI Blossom](https://openai.com/brand/) and [Google Antigravity](https://antigravity.google/) icons belong to their respective trademark owners and are used solely for local model/agent identification in the UI.
