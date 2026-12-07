---
name: win-computer-use
description: Control native Windows desktop applications using the win-computer-use MCP server (per-window occluded screenshots via Windows.Graphics.Capture, UI Automation accessibility tree with element_index, smooth Bezier cursor glide, batched run_actions, hard safety guardrails, and Esc-to-cancel HUD overlay). Use whenever automating native Windows apps instead of full-screen pixel clicking.
---

# Windows Computer Use (`win-computer-use`)

Use this skill to automate native Microsoft Windows desktop applications cleanly and reliably via the `win-computer-use` MCP server.

## First-Time Setup (If MCP Server Is Not Installed Yet)

If the `win-computer-use` MCP tools are not yet registered in your agent environment, install the pre-built self-contained Windows executable from the latest GitHub Release (no .NET SDK required):

1. **Download the executable to the standard binary path** (`$env:USERPROFILE\.win-computer-use\bin\WinComputerUse.McpServer.exe`):

   ```powershell
   $binDir = "$env:USERPROFILE\.win-computer-use\bin"
   New-Item -ItemType Directory -Path $binDir -Force | Out-Null
   Invoke-WebRequest -Uri "https://github.com/nqd2/computer-use/releases/latest/download/WinComputerUse.McpServer.exe" `
     -OutFile "$binDir\WinComputerUse.McpServer.exe"
   ```

   *(Optional: verify integrity against `https://github.com/nqd2/computer-use/releases/latest/download/SHA256SUMS.txt` using `Get-FileHash`.)*

2. **Register the MCP server in your agent**:
   - **Claude Code**:
     ```powershell
     claude mcp add win-computer-use -e WIN_CUA_AGENT_NAME=Claude -- "$env:USERPROFILE\.win-computer-use\bin\WinComputerUse.McpServer.exe"
     ```
   - **Antigravity / Cursor / Windsurf / VS Code / Generic MCP** — add to your client's `mcp_config.json` / `mcp.json`:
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
   - Or run the one-line universal installer:
     ```powershell
     irm https://raw.githubusercontent.com/nqd2/computer-use/main/scripts/install.ps1 | iex
     ```

## Core Workflow: Observe → Act → Refresh

1. **Discover & Select Target Window**
   - Call `list_windows` to inspect currently open, targetable windows, or `list_apps` to discover installed Start Menu apps and running processes.
   - If the target app is not open, call `launch_app` with its `id` from `list_apps`, an explicit `.exe` path, or a URL, then call `list_windows` to get its `window_id`.
   - Never guess a `window_id`. Always use an ID returned by `list_windows` or `list_apps`.

2. **Observe State (`get_window_state`)**
   - Default (`include_screenshot: true, include_text: false`): captures an occluded-capable PNG screenshot of the target window via `Windows.Graphics.Capture` (with `PrintWindow` fallback). Best for visual layouts, canvases, or apps with sparse accessibility trees.
   - Accessibility mode (`include_screenshot: false, include_text: true`): extracts the Windows UI Automation tree with `[0]`, `[1]`, ... `element_index` tags, `focused_element`, `selected_text`, `selected_elements`, `document_text`, and available secondary actions.
   - Request both (`include_screenshot: true, include_text: true`) when you need visual confirmation alongside element indexes.

3. **Act & Refresh**
   - Prefer `element_index` (`click`, `move_mouse`, `set_value`, `perform_secondary_action`) when the UI Automation tree exposes the target control cleanly.
   - Use `move_mouse` when you want to smoothly hover over a menu, tooltip, or player control without clicking.
   - When using pixel coordinates (`click`, `move_mouse`, `scroll`, `drag`), always pass the `screenshot_id` from the latest `get_window_state` so DPI/scale mapping stays exact.
   - For predictable multi-step sequences on a static UI (e.g., clicking several buttons, or clicking an input + typing + pressing `Return`), use `run_actions` to execute up to 25 steps in a single round-trip with smooth Bezier cursor glide, click ripples, and `Esc` cancellation checks between steps, then refresh with `get_window_state`.
   - Element indexes and `screenshot_id` values become **stale** immediately after any input action or batch. Always call `get_window_state` again before issuing the next state-dependent action.
   - Before `type_text`, verify focus (`focused_element` or visual caret). Use `press_key` for controls like `Return`, `Tab`, `Escape`, arrows, and chords (`Control_L+a`, `Control_L+s`, `Control_L+Shift_L+period`).

4. **Finish Cleanly**
   - When done automating, call `release_control` to immediately dismiss the inner-glow window border, custom cursor, and `"Esc to cancel"` pill banner.

## Handling `USER_CANCELLED` (Escape Kill-Switch)

- While automating, an inner-glow border, soft black-and-white custom cursor, and `"Esc to cancel"` pill are displayed (all excluded from screen capture via `WDA_EXCLUDEFROMCAPTURE`).
- If the user presses `Escape`, the server immediately cancels input and returns a `USER_CANCELLED` error.
- **Stop issuing app input immediately** and inform the user. Only call `release_control` to reset the cancellation flag once the user explicitly asks you to resume or start a new task.

## Safety Guardrails (Hard-Enforced by Server)

- Terminals (`WindowsTerminal`, `cmd`, `powershell`, `pwsh`, `conhost`, etc.), Windows Run dialog, Win/Meta key chords, `Ctrl+Alt+Delete`, UAC/authentication/lockscreen/security UIs, password managers, and host self-loop windows are hard-blocked at the C# server layer. Do not attempt to work around these blocks.
