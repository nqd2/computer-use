# Desktop Computer Use (`win-computer-use`)

MIT License · .NET 10 · MCP stdio · Windows 10/11 & Linux (Hyprland / X11)

![Desktop Computer Use — Inner-glow window overlay, custom agent cursor with live action pill, and Esc-to-cancel HUD](assets/hero.jpg)

Native **C# (.NET 10)** desktop automation MCP server and skill with zero external runtime NuGet dependencies — built on per-window capture, live accessibility tree indexing, smooth Bezier cursor motion, `/browser`-style HUD feedback, and hard-enforced safety guardrails.

---

## Key Features

- **Occluded Per-Window Capture**: Captures individual windows cleanly even when behind other apps (`Windows.Graphics.Capture` + `PrintWindow` on Windows; `grim` on Hyprland and `maim` / `import` on X11) with exact logical-to-physical DPI mapping.
- **Accessibility Tree Indexing**: Extracts compact `[0]`, `[1]`, … `element_index` controls, focus, selections, `set_value`, and `perform_secondary_action` via Windows UI Automation (and AT-SPI2 on Linux with graceful screenshot fallback).
- **Smooth Motion & Batched Actions**: Quadratic Bezier cursor glide with cubic ease-in-out, full Unicode typing, keyboard chord support, and `run_actions` batches (up to 25 steps per call).
- **`/browser`-Style Live HUD & `Esc` Kill-Switch**:
  - Click-through electric-blue inner-glow window border and top-center `"Esc to cancel"` banner.
  - White dark-outlined pointer arrow, animated 2×2 pulsing `"Thinking..."` spinner, live `#F5F6F8` action label pill, and dual-ring soft-blue click ripples.
  - Global `Esc` kill-switch immediately aborts active automation (`USER_CANCELLED`).
  - Excluded from screenshots (`WDA_EXCLUDEFROMCAPTURE` on Windows) so agent captures stay clean.

---

## MCP Tools

| Tool | Purpose |
| :--- | :--- |
| `list_apps` | List running windowed apps and installed desktop launchers. |
| `list_windows` | List visible, non-blocked top-level desktop windows. |
| `get_window` | Rehydrate and validate a window by its opaque `id`. |
| `launch_app` | Launch an app by `id`, executable path, or URL. |
| `activate_window` | Restore and focus a target window. |
| `get_window_state` | Capture a per-window PNG screenshot and/or indexed accessibility tree. |
| `click` | Glide to and click an `element_index` or DPI-mapped `(x, y)` coordinate. |
| `move_mouse` | Smoothly hover over an `element_index` or `(x, y)` without clicking. |
| `type_text` | Type literal Unicode text into the focused control. |
| `press_key` | Press a key or `+`-separated chord (`Return`, `Control_L+s`, etc.). |
| `scroll` | Scroll horizontally or vertically at a window-relative `(x, y)` point. |
| `drag` | Smooth eased drag from `(from_x, from_y)` to `(to_x, to_y)`. |
| `set_value` | Set an editable control's value directly via accessibility APIs. |
| `perform_secondary_action` | Invoke `Expand`, `Collapse`, `Toggle`, `Select`, `Invoke`, or `Scroll`. |
| `run_actions` | Run up to 25 ordered steps in one round-trip with per-step cancel checks. |
| `release_control` | Dismiss the HUD overlay and clear any `Esc` cancellation state. |

---

## Safety Guardrails

Enforced at the server layer before any input is dispatched:

- **Blocked apps & dialogs**: Terminals (`WindowsTerminal`, `cmd`, `powershell`, `pwsh`, `kitty`, `alacritty`, `wezterm`, `foot`, `ghostty`, `gnome-terminal`, `konsole`, `xterm`, etc.), Windows Run dialog, lockscreens (`LockApp`, `hyprlock`, `swaylock`, `i3lock`), UAC/polkit/pinentry security prompts, and password managers (`1Password`, `Bitwarden`, `KeePass`, `KeePassXC`).
- **Blocked chords**: `Win` / `Super` / `Meta` shortcuts, `Ctrl+Alt+Delete`, and Linux VT switches (`Ctrl+Alt+F1..F12`).
- **Self-loop protection**: Host agent windows are automatically excluded from targeting.
