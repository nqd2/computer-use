using System.Diagnostics;
using System.Text;
using System.Text.Json;
using ComputerUse.Core.Abstractions;
using ComputerUse.Core.Models;
using ComputerUse.Core.Overlay;

namespace LinuxComputerUse.McpServer.Linux;

/// <summary>
/// Full visual parity Linux HUD overlay controller backed by a lightweight embedded Python3 GTK3 + Cairo helper
/// (using gtk-layer-shell on Hyprland and an RGBA click-through override-redirect window on X11).
/// Automatically and silently falls back to <see cref="NoopOverlayController"/> if Python3 / GTK3 / PyGObject is unavailable.
/// </summary>
public sealed class LinuxOverlayManager : IOverlayController
{
    private readonly LinuxSessionType _sessionType;
    private readonly NoopOverlayController _fallback = new();
    private readonly object _sync = new();

    private Process? _helperProcess;
    private StreamWriter? _stdin;
    private bool _initialized;
    private bool _useFallback;
    private bool _disposed;
    private volatile bool _isCancelled;

    public LinuxOverlayManager(LinuxSessionType sessionType)
    {
        _sessionType = sessionType;
    }

    public bool IsCancelled => _useFallback ? _fallback.IsCancelled : _isCancelled;

    public void ShowForWindow(WindowDetails window)
    {
        EnsureStarted();
        if (_useFallback)
        {
            _fallback.ShowForWindow(window);
            return;
        }

        SendCommand(new
        {
            cmd = "show_window",
            left = window.Left,
            top = window.Top,
            width = window.Width,
            height = window.Height
        });
    }

    public void UpdateCursorPosition(int screenX, int screenY)
    {
        if (_useFallback || !_initialized) return;
        SendCommand(new { cmd = "move_cursor", x = screenX, y = screenY });
    }

    public void ShowClickRipple(int screenX, int screenY)
    {
        if (_useFallback || !_initialized) return;
        SendCommand(new { cmd = "click_ripple", x = screenX, y = screenY });
    }

    public void SetActionLabel(string label)
    {
        if (_useFallback || !_initialized) return;
        SendCommand(new { cmd = "set_action", label });
    }

    public void SetThinking(bool immediate = false)
    {
        if (_useFallback || !_initialized) return;
        SendCommand(new { cmd = "set_thinking", immediate });
    }

    public void ResetCancellation()
    {
        _isCancelled = false;
        _fallback.ResetCancellation();
    }

    public void Hide()
    {
        if (_useFallback || !_initialized) return;
        SendCommand(new { cmd = "hide" });
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            try
            {
                _stdin?.WriteLine("{\"cmd\":\"quit\"}");
                _stdin?.Flush();
                _stdin?.Dispose();
            }
            catch { }

            try
            {
                if (_helperProcess is not null && !_helperProcess.HasExited)
                {
                    if (!_helperProcess.WaitForExit(500))
                    {
                        _helperProcess.Kill(entireProcessTree: true);
                    }
                }
                _helperProcess?.Dispose();
            }
            catch { }

            _fallback.Dispose();
        }
    }

    private void EnsureStarted()
    {
        lock (_sync)
        {
            if (_initialized || _disposed) return;
            _initialized = true;

            if (!ProcessRunner.IsToolAvailable("python3"))
            {
                _useFallback = true;
                return;
            }

            try
            {
                string mode = _sessionType == LinuxSessionType.Hyprland ? "hyprland" : "x11";
                var psi = new ProcessStartInfo
                {
                    FileName = "python3",
                    UseShellExecute = false,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8,
                    CreateNoWindow = true
                };
                psi.ArgumentList.Add("-u");
                psi.ArgumentList.Add("-c");
                psi.ArgumentList.Add(HudOverlayPythonScript);
                psi.ArgumentList.Add(mode);

                var proc = new Process { StartInfo = psi };
                if (!proc.Start())
                {
                    _useFallback = true;
                    return;
                }

                // Wait briefly for {"event":"ready"} handshake; if GTK3/PyGObject is missing, helper exits quickly.
                string? readyLine = null;
                var readTask = proc.StandardOutput.ReadLineAsync();
                if (readTask.Wait(1500))
                {
                    readyLine = readTask.Result;
                }

                if (proc.HasExited || readyLine is null || !readyLine.Contains("ready", StringComparison.Ordinal))
                {
                    try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
                    proc.Dispose();
                    _useFallback = true;
                    return;
                }

                _helperProcess = proc;
                _stdin = proc.StandardInput;
                _useFallback = false;

                var readerThread = new Thread(() => ReadEventsLoop(proc))
                {
                    IsBackground = true,
                    Name = "LinuxOverlayEvents"
                };
                readerThread.Start();
            }
            catch
            {
                _useFallback = true;
            }
        }
    }

    private void SendCommand(object payload)
    {
        lock (_sync)
        {
            if (_useFallback || _disposed || _stdin is null || _helperProcess is null || _helperProcess.HasExited)
            {
                _useFallback = true;
                return;
            }

            try
            {
                string json = JsonSerializer.Serialize(payload);
                _stdin.WriteLine(json);
                _stdin.Flush();
            }
            catch
            {
                _useFallback = true;
            }
        }
    }

    private void ReadEventsLoop(Process proc)
    {
        try
        {
            while (!proc.HasExited)
            {
                string? line = proc.StandardOutput.ReadLine();
                if (line is null) break;
                if (line.Contains("\"escape\"", StringComparison.Ordinal))
                {
                    _isCancelled = true;
                }
            }
        }
        catch
        {
            // Helper exited
        }
    }

    private const string HudOverlayPythonScript = """
import json, math, sys, threading, time
import cairo
import gi
gi.require_version('Gtk', '3.0')
from gi.repository import Gtk, Gdk, GLib

MODE = sys.argv[1] if len(sys.argv) > 1 else "x11"
HAS_LAYER_SHELL = False
if MODE == "hyprland":
    try:
        gi.require_version('GtkLayerShell', '0.1')
        from gi.repository import GtkLayerShell
        HAS_LAYER_SHELL = True
    except Exception:
        HAS_LAYER_SHELL = False


class HudOverlay(Gtk.Window):
    def __init__(self):
        super().__init__(type=Gtk.WindowType.POPUP if not HAS_LAYER_SHELL else Gtk.WindowType.TOPLEVEL)
        self.set_app_paintable(True)
        self.set_decorated(False)
        self.set_skip_taskbar_hint(True)
        self.set_skip_pager_hint(True)
        self.set_keep_above(True)
        self.set_accept_focus(False)

        screen = self.get_screen()
        visual = screen.get_rgba_visual()
        if visual is not None:
            self.set_visual(visual)

        if HAS_LAYER_SHELL:
            GtkLayerShell.init_for_window(self)
            GtkLayerShell.set_layer(self, GtkLayerShell.Layer.OVERLAY)
            GtkLayerShell.set_keyboard_mode(self, GtkLayerShell.KeyboardMode.NONE)
            for edge in (GtkLayerShell.Edge.TOP, GtkLayerShell.Edge.BOTTOM, GtkLayerShell.Edge.LEFT, GtkLayerShell.Edge.RIGHT):
                GtkLayerShell.set_anchor(self, edge, True)
            GtkLayerShell.set_exclusive_zone(self, -1)

        self.win_rect = None
        self.cursor = None
        self.action_label = "Thinking..."
        self.is_thinking = True
        self.visible_hud = False
        self.ripples = []
        self.last_activity = time.monotonic()
        self.start_time = time.monotonic()

        self.connect("draw", self.on_draw)
        self.connect("realize", self.on_realize)
        GLib.timeout_add(33, self.on_tick)

    def on_realize(self, _widget):
        # Empty input region makes the overlay 100% click-through
        empty_region = cairo.Region(cairo.RectangleInt(0, 0, 0, 0))
        self.input_shape_combine_region(empty_region)
        if not HAS_LAYER_SHELL:
            display = Gdk.Display.get_default()
            monitor = display.get_primary_monitor() or display.get_monitor(0)
            if monitor:
                geo = monitor.get_geometry()
                self.move(geo.x, geo.y)
                self.resize(geo.width, geo.height)

    def on_tick(self):
        now = time.monotonic()
        if self.visible_hud and (now - self.last_activity) > 25.0:
            self.visible_hud = False
            self.hide()
            return True

        self.ripples = [r for r in self.ripples if (now - r["t0"]) < r["dur"]]
        if self.visible_hud:
            self.queue_draw()
        return True

    def handle_cmd(self, msg):
        cmd = msg.get("cmd")
        now = time.monotonic()
        self.last_activity = now

        if cmd == "quit":
            Gtk.main_quit()
            return False
        elif cmd == "hide":
            self.visible_hud = False
            self.hide()
        elif cmd == "show_window":
            left = int(msg.get("left", 0))
            top = int(msg.get("top", 0))
            width = max(1, int(msg.get("width", 100)))
            height = max(1, int(msg.get("height", 100)))
            first_show = not self.visible_hud
            self.win_rect = (left, top, width, height)
            self.visible_hud = True
            self.show_all()
            if first_show:
                cx, cy = left + width // 2, top + height // 2
                self.ripples.append({"x": cx, "y": cy, "t0": now, "dur": 0.55, "max_r": 46.0})
        elif cmd == "move_cursor":
            self.cursor = (int(msg.get("x", 0)), int(msg.get("y", 0)))
        elif cmd == "click_ripple":
            rx, ry = int(msg.get("x", 0)), int(msg.get("y", 0))
            self.cursor = (rx, ry)
            self.ripples.append({"x": rx, "y": ry, "t0": now, "dur": 0.42, "max_r": 34.0})
        elif cmd == "set_action":
            self.action_label = str(msg.get("label", ""))
            self.is_thinking = False
        elif cmd == "set_thinking":
            self.action_label = "Thinking..."
            self.is_thinking = True

        if self.visible_hud:
            self.queue_draw()
        return False

    def on_draw(self, _widget, cr):
        cr.set_operator(cairo.OPERATOR_CLEAR)
        cr.paint()
        cr.set_operator(cairo.OPERATOR_OVER)

        if not self.visible_hud or not self.win_rect:
            return False

        x, y, w, h = self.win_rect
        now = time.monotonic()

        # 1. 22px electric-blue inner-glow border (#339CFF)
        glow_steps = 11
        for i in range(glow_steps):
            inset = i * 2.0
            alpha = 0.28 * ((1.0 - (i / glow_steps)) ** 1.6)
            cr.set_source_rgba(0.20, 0.612, 1.0, alpha)
            cr.set_line_width(2.0)
            cr.rectangle(x + inset + 1, y + inset + 1, max(1, w - 2 * inset - 2), max(1, h - 2 * inset - 2))
            cr.stroke()

        # Crisp outer 2px border
        cr.set_source_rgba(0.20, 0.612, 1.0, 0.85)
        cr.set_line_width(2.0)
        cr.rectangle(x + 1, y + 1, max(1, w - 2), max(1, h - 2))
        cr.stroke()

        # 2. Top-center dark navy "Esc to cancel" banner (#111827)
        banner_text = "Esc to cancel"
        cr.select_font_face("Sans", cairo.FONT_SLANT_NORMAL, cairo.FONT_WEIGHT_BOLD)
        cr.set_font_size(12.5)
        ext = cr.text_extents(banner_text)
        bw = ext.width + 28
        bh = 28
        bx = x + (w - bw) / 2.0
        by = y + 10.0
        self._rounded_rect(cr, bx, by, bw, bh, 14.0)
        cr.set_source_rgba(0.067, 0.094, 0.153, 0.92)
        cr.fill_preserve()
        cr.set_source_rgba(0.20, 0.612, 1.0, 0.45)
        cr.set_line_width(1.0)
        cr.stroke()
        cr.set_source_rgba(0.95, 0.96, 0.98, 0.98)
        cr.move_to(bx + 14, by + 18.5)
        cr.show_text(banner_text)

        # 3. Dual-ring soft-blue click/intro ripples (#4A89DC / #5B9BF8)
        for r in self.ripples:
            p = min(1.0, (now - r["t0"]) / r["dur"])
            ease = 1.0 - (1.0 - p) ** 3
            alpha = (1.0 - p) * 0.85
            outer_r = 6.0 + ease * r["max_r"]
            inner_r = 4.0 + ease * (r["max_r"] * 0.62)
            cr.set_source_rgba(0.290, 0.537, 0.863, alpha)
            cr.set_line_width(2.2)
            cr.arc(r["x"], r["y"], outer_r, 0, 2 * math.pi)
            cr.stroke()
            cr.set_source_rgba(0.357, 0.608, 0.973, alpha * 0.75)
            cr.set_line_width(1.6)
            cr.arc(r["x"], r["y"], inner_r, 0, 2 * math.pi)
            cr.stroke()

        # 4. /browser-style white (#FFFFFF) dark-outlined (#1A1A1A) cursor + pill
        if self.cursor:
            cx, cy = self.cursor
            cr.save()
            cr.translate(cx, cy)
            cr.move_to(0, 0)
            cr.line_to(0, 19)
            cr.line_to(5.2, 14.8)
            cr.line_to(8.8, 22.0)
            cr.line_to(11.6, 20.6)
            cr.line_to(8.0, 13.4)
            cr.line_to(14.2, 13.4)
            cr.close_path()
            cr.set_source_rgba(1.0, 1.0, 1.0, 1.0)
            cr.fill_preserve()
            cr.set_source_rgba(0.102, 0.102, 0.102, 1.0)
            cr.set_line_width(1.6)
            cr.stroke()
            cr.restore()

            # Action pill (#F5F6F8) with optional 2x2 pulsing spinner (#E8EAED <-> #3A3F47)
            if self.action_label:
                cr.select_font_face("Sans", cairo.FONT_SLANT_NORMAL, cairo.FONT_WEIGHT_NORMAL)
                cr.set_font_size(12.0)
                text_ext = cr.text_extents(self.action_label)
                spinner_w = 18.0 if self.is_thinking else 0.0
                pw = text_ext.width + 20.0 + spinner_w
                ph = 26.0
                px = cx + 18.0
                py = cy + 16.0
                self._rounded_rect(cr, px, py, pw, ph, 13.0)
                cr.set_source_rgba(0.961, 0.965, 0.973, 0.96)
                cr.fill_preserve()
                cr.set_source_rgba(0.102, 0.102, 0.102, 0.16)
                cr.set_line_width(1.0)
                cr.stroke()

                tx = px + 10.0
                if self.is_thinking:
                    phase = (now - self.start_time) * 5.0
                    offsets = [(0, 0), (5.5, 0), (5.5, 5.5), (0, 5.5)]
                    for idx, (ox, oy) in enumerate(offsets):
                        pulse = 0.5 + 0.5 * math.sin(phase - idx * 1.1)
                        # Interpolate #3A3F47 -> #E8EAED
                        r_c = 0.227 + (0.910 - 0.227) * pulse
                        g_c = 0.247 + (0.918 - 0.247) * pulse
                        b_c = 0.278 + (0.929 - 0.278) * pulse
                        cr.set_source_rgba(r_c, g_c, b_c, 1.0)
                        cr.arc(tx + 3.0 + ox, py + 10.0 + oy, 2.0, 0, 2 * math.pi)
                        cr.fill()
                    tx += spinner_w

                cr.set_source_rgba(0.102, 0.102, 0.102, 0.95)
                cr.move_to(tx, py + 17.0)
                cr.show_text(self.action_label)

        return False

    @staticmethod
    def _rounded_rect(cr, x, y, w, h, r):
        cr.new_sub_path()
        cr.arc(x + w - r, y + r, r, -math.pi / 2, 0)
        cr.arc(x + w - r, y + h - r, r, 0, math.pi / 2)
        cr.arc(x + r, y + h - r, r, math.pi / 2, math.pi)
        cr.arc(x + r, y + r, r, math.pi, 3 * math.pi / 2)
        cr.close_path()


def start_stdin_reader(hud):
    def loop():
        for raw in sys.stdin:
            raw = raw.strip()
            if not raw:
                continue
            try:
                msg = json.loads(raw)
                GLib.idle_add(hud.handle_cmd, msg)
            except Exception:
                pass
        GLib.idle_add(Gtk.main_quit)
    t = threading.Thread(target=loop, daemon=True)
    t.start()


def start_escape_watcher():
    # Best-effort global Escape watcher using X11 XQueryKeymap (when DISPLAY is set)
    def loop():
        try:
            import ctypes
            libx11 = ctypes.CDLL("libX11.so.6")
            libx11.XOpenDisplay.restype = ctypes.c_void_p
            libx11.XOpenDisplay.argtypes = [ctypes.c_char_p]
            dpy = libx11.XOpenDisplay(None)
            if not dpy:
                return
            esc_code = libx11.XKeysymToKeycode(dpy, 0xFF1B)
            keymap = (ctypes.c_char * 32)()
            was_down = False
            while True:
                libx11.XQueryKeymap(dpy, keymap)
                byte_idx = esc_code >> 3
                bit_mask = 1 << (esc_code & 7)
                is_down = bool(keymap[byte_idx][0] & bit_mask)
                if is_down and not was_down:
                    sys.stdout.write(json.dumps({"event": "escape"}) + "\n")
                    sys.stdout.flush()
                was_down = is_down
                time.sleep(0.03)
        except Exception:
            pass
    t = threading.Thread(target=loop, daemon=True)
    t.start()


hud = HudOverlay()
start_stdin_reader(hud)
start_escape_watcher()
sys.stdout.write(json.dumps({"event": "ready", "mode": MODE, "layer_shell": HAS_LAYER_SHELL}) + "\n")
sys.stdout.flush()
Gtk.main()
""";
}
