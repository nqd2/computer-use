# Windows Computer Use (`win-computer-use`)

[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
[![.NET 10](https://img.shields.io/badge/.NET-10.0--windows-512BD4.svg)](https://dotnet.microsoft.com/)
[![MCP](https://img.shields.io/badge/Protocol-MCP%20stdio-10B981.svg)](https://modelcontextprotocol.io/)

<p align="center">
  <img src="assets/hero.jpg" alt="Windows Computer Use — Inner-glow window overlay, custom agent cursor with ripple, and Esc-to-cancel HUD" width="100%" />
</p>

A native **C# (.NET 10)** Windows desktop automation **MCP server & universal agent skill** — zero external NuGet dependencies in the runtime server, built directly on public Windows APIs (`Windows.Graphics.Capture`, `PrintWindow`, `UI Automation`, and Win32 `SendInput`).

Works with **any MCP-compatible AI coding agent**: Antigravity, Claude Code, Cursor, Windsurf, VS Code Copilot, and custom MCP clients.

---

## Features

- **Occluded-Capable Per-Window Capture**: Captures individual windows cleanly even when behind other apps via WinRT `Windows.Graphics.Capture` (with automatic `PrintWindow(PW_RENDERFULLCONTENT)` fallback) and logical-pixel DPI scale mapping (`PerMonitorV2`).
- **UI Automation Accessibility Tree**: Walks each window's live `AutomationElement` hierarchy to produce a compact indexed tree (`[0]`, `[1]`, … `element_index`), plus `focused_element`, `selected_text`, `selected_elements`, `document_text`, `set_value` (`ValuePattern`), and `perform_secondary_action` (`Expand`, `Collapse`, `Toggle`, `Select`, `Invoke`, `Scroll`).
- **Human-Like Cursor & Batched Execution**:
  - Smooth quadratic Bezier cursor glide with cubic ease-in-out (`click`, `move_mouse`, `scroll`, `drag`).
  - `run_actions` executes up to 25 sequential steps in a single MCP round-trip while checking for user cancellation between every step.
  - Full Unicode `SendInput` typing (`KEYEVENTF_UNICODE`) and X11/Windows keysym chord support (`Control_L+Shift_L+period`, `KP_0`, `Return`, etc.).
- **Native Per-Pixel Alpha HUD Overlay & `Esc` Kill-Switch**:
  - Click-through **inner-glow** blue border frame around the controlled window.
  - Soft black-with-white-outline custom agent cursor featuring an **intro fade-away ripple** on appearance and smooth alpha click ripples.
  - DPI-aware top pill banner (`"AI is using your computer · Esc to cancel"` — customizable via `WIN_CUA_AGENT_NAME`).
  - Global low-level keyboard hook (`WH_KEYBOARD_LL`) on `Escape` that immediately aborts active automation with `USER_CANCELLED`.
  - Excluded from screen captures via `WDA_EXCLUDEFROMCAPTURE` so agent screenshots stay 100% clean.
- **Hard-Enforced C# Safety Guardrails**:
  - Blocks terminals (`WindowsTerminal`, `cmd`, `powershell`, `pwsh`, `conhost`, `wsl`, etc.), Windows Run dialog, Win/Meta/Super key chords, `Ctrl+Alt+Delete`, UAC/lockscreen/security dialogs, password managers, and self-loop windows at the server layer.

---

## Architecture

```mermaid
flowchart LR
    Agent["Any MCP Agent"] <-->|"MCP stdio (JSON-RPC 2.0)"| Server["WinComputerUse.McpServer (.NET 10)"]
    subgraph Core["Native Windows Runtime"]
        Server --> Guard["SafetyGuard (Hard Denylist)"]
        Server --> State["SessionStateStore (Snapshots & Staleness)"]
        Server --> WinMgr["WindowManager (EnumWindows & Start Menu)"]
        Server --> Cap["WindowCaptureService (WGC + PrintWindow)"]
        Server --> UIA["UiAutomationService (UI Automation Tree)"]
        Server --> Input["InputService (SendInput + Bezier Glide)"]
        Server --> HUD["OverlayManager (STA Thread: Inner Glow + Cursor + Esc Hook)"]
    end
    HUD -->|"Esc pressed"| Cancel["Abort Active Action"]
    Cap & UIA & Input --> Target["Target Windows App (HWND)"]
```

---

## Requirements

- **Windows 10 (19041+) or Windows 11** (`win-x64`)
- **No .NET SDK required** when using the pre-built self-contained GitHub Release executable (`WinComputerUse.McpServer.exe`)
- *Optional*: [.NET 10 SDK](https://dotnet.microsoft.com/download) only if building from source or using the lightweight framework-dependent `.zip`

---

## Installation (Any Agent)

### Option 1: One-Line Installer (Recommended — No .NET SDK Required)

Downloads the latest pre-built `WinComputerUse.McpServer.exe` into `$env:USERPROFILE\.win-computer-use\bin\` and installs `SKILL.md`:

```powershell
irm https://raw.githubusercontent.com/nqd2/computer-use/main/scripts/install.ps1 | iex
```

Or clone and target a specific agent:

```powershell
git clone https://github.com/nqd2/computer-use.git
cd computer-use

.\scripts\install.ps1 -Agent antigravity   # Installs full Antigravity plugin bundle
.\scripts\install.ps1 -Agent claude        # Installs Claude skill + prints `claude mcp add`
.\scripts\install.ps1 -Agent cursor        # Installs Cursor skill + prints mcp.json snippet
.\scripts\install.ps1 -Agent windsurf      # Prints Windsurf mcp_config.json snippet
.\scripts\install.ps1 -Agent vscode        # Prints VS Code mcp.json snippet
.\scripts\install.ps1 -Agent generic       # Prints generic MCP JSON snippet
```

> Flags:
> - `-FrameworkDependent`: downloads the lightweight ~6 MB `.zip` instead of the self-contained `.exe` (requires .NET 10 Desktop Runtime).
> - `-FromSource`: compiles locally from C# source with `.NET 10 SDK`.

### Option 2: Install Skill via `skills` CLI + Pre-Built `.exe`

```bash
npx skills add nqd2/computer-use
```

Then download the pre-built executable from [GitHub Releases](https://github.com/nqd2/computer-use/releases/latest) (the bundled `SKILL.md` also guides your agent through this automatically):

```powershell
$binDir = "$env:USERPROFILE\.win-computer-use\bin"
New-Item -ItemType Directory -Path $binDir -Force | Out-Null
Invoke-WebRequest -Uri "https://github.com/nqd2/computer-use/releases/latest/download/WinComputerUse.McpServer.exe" `
  -OutFile "$binDir\WinComputerUse.McpServer.exe"
```

Register it in your MCP client config:

```json
{
  "mcpServers": {
    "win-computer-use": {
      "command": "C:\\Users\\<YOUR_USER>\\.win-computer-use\\bin\\WinComputerUse.McpServer.exe",
      "args": [],
      "env": {
        "WIN_CUA_AGENT_NAME": "AI"
      }
    }
  }
}
```

---

## Environment Variables

| Variable | Default | Description |
| :--- | :--- | :--- |
| `WIN_CUA_AGENT_NAME` | `AI` | Customizes the top HUD pill text (`"<Name> is using your computer · Esc to cancel"`). |
| `WIN_CUA_RECORDABLE_OVERLAY` | `0` | Set to `1` to disable `WDA_EXCLUDEFROMCAPTURE` when recording demo videos of the overlay and custom cursor. |

---

## MCP Tools (16 Tools)

| Tool | Description |
| :--- | :--- |
| `list_apps` | Lists running windowed apps and discovered Start Menu desktop shortcuts. |
| `list_windows` | Lists visible, non-cloaked, non-blocked top-level desktop windows. |
| `get_window` | Rehydrates and validates an open window by its opaque `id`. |
| `launch_app` | Launches an app by `id`, explicit `.exe` path, or URL. |
| `activate_window` | Restores (if minimized) and brings a target window to the foreground. |
| `get_window_state` | Captures an occluded-capable PNG screenshot and/or UI Automation tree with `element_index`. |
| `click` | Smoothly glides to and clicks an `element_index` or DPI-mapped `(x, y)` coordinate. |
| `move_mouse` | Smoothly glides the cursor to hover over an `element_index` or `(x, y)` without clicking. |
| `type_text` | Types literal Unicode text into the focused control via `SendInput`. |
| `press_key` | Presses a key or `+`-separated keyboard chord (`Return`, `Control_L+a`, `KP_0`, etc.). |
| `scroll` | Scrolls horizontally/vertically from a window-relative `(x, y)` coordinate. |
| `drag` | Smooth eased drag from `(from_x, from_y)` to `(to_x, to_y)`. |
| `set_value` | Sets an editable control's value directly via UI Automation `ValuePattern`. |
| `perform_secondary_action` | Invokes UIA patterns (`Expand`, `Collapse`, `Toggle`, `Select`, `Invoke`, `Scroll Up/Down/Left/Right`). |
| `run_actions` | Executes up to 25 ordered actions (`click`, `move_mouse`, `type_text`, `press_key`, `scroll`, `drag`, `wait`) in one call. |
| `release_control` | Dismisses the HUD overlay and resets any prior `Escape` cancellation state. |

---

## Development & Testing

```powershell
# Run unit tests (SafetyGuard, KeyMap, SessionStateStore, MCP JSON-RPC protocol)
dotnet test WinComputerUse.slnx -c Release
```

---

## License

[MIT](LICENSE) © 2026 [nqd2](https://github.com/nqd2)
