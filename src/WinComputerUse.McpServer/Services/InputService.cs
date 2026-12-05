using System.Runtime.InteropServices;
using System.Windows.Automation;
using WinComputerUse.McpServer.Models;
using WinComputerUse.McpServer.Native;
using WinComputerUse.McpServer.Overlay;
using WinComputerUse.McpServer.Safety;
using WinComputerUse.McpServer.State;

namespace WinComputerUse.McpServer.Services;

public sealed class InputService
{
    private readonly WindowManager _windows;
    private readonly SafetyGuard _safety;
    private readonly SessionStateStore _state;
    private readonly IOverlayController _overlay;

    public InputService(
        WindowManager windows,
        SafetyGuard safety,
        SessionStateStore state,
        IOverlayController overlay)
    {
        _windows = windows;
        _safety = safety;
        _state = state;
        _overlay = overlay;
    }

    public void Click(
        long windowId,
        int? elementIndex = null,
        double? x = null,
        double? y = null,
        string? screenshotId = null,
        string mouseButton = "left",
        int clickCount = 1,
        bool markStale = true)
    {
        ThrowIfCancelled();
        var win = _windows.ActivateWindow(windowId);
        _overlay.ShowForWindow(win);

        int screenX, screenY;
        if (elementIndex.HasValue)
        {
            var snap = RequireFreshSnapshot(windowId);
            if (!snap.Elements.TryGetValue(elementIndex.Value, out var el))
            {
                throw new InvalidOperationException($"Element index {elementIndex.Value} not found in latest accessibility snapshot. Call get_window_state(include_text: true) to refresh.");
            }

            // If it's a single left click and element supports InvokePattern cleanly, still prefer coordinate click if visible,
            // falling back to InvokePattern if occluded or zero bounds.
            if (el.Width > 0 && el.Height > 0)
            {
                screenX = el.ScreenX;
                screenY = el.ScreenY;
            }
            else if (clickCount == 1 && mouseButton.StartsWith("l", StringComparison.OrdinalIgnoreCase) &&
                     el.Element != null && el.Element.TryGetCurrentPattern(InvokePattern.Pattern, out var invObj) && invObj is InvokePattern inv)
            {
                inv.Invoke();
                _state.MarkStale(windowId);
                return;
            }
            else
            {
                throw new InvalidOperationException($"Element [{elementIndex.Value}] has no clickable screen coordinates.");
            }
        }
        else if (x.HasValue && y.HasValue)
        {
            (screenX, screenY) = MapWindowPointToScreen(win, x.Value, y.Value, screenshotId);
        }
        else
        {
            throw new ArgumentException("Either element_index or both x and y coordinates must be provided.");
        }

        EnsurePointBelongsToWindow(win, screenX, screenY);

        var (downFlag, upFlag) = ResolveMouseButtons(mouseButton);
        int count = Math.Clamp(clickCount, 1, 3);

        SmoothMoveMouse(screenX, screenY);
        Thread.Sleep(20);
        _overlay.ShowClickRipple(screenX, screenY);

        for (int i = 0; i < count; i++)
        {
            ThrowIfCancelled();
            SendMouseFlags(downFlag);
            Thread.Sleep(25);
            SendMouseFlags(upFlag);
            if (i + 1 < count) Thread.Sleep(45);
        }

        if (markStale) _state.MarkStale(windowId);
    }

    public void MoveMouse(
        long windowId,
        int? elementIndex = null,
        double? x = null,
        double? y = null,
        string? screenshotId = null)
    {
        ThrowIfCancelled();
        var win = _windows.ActivateWindow(windowId);
        _overlay.ShowForWindow(win);

        int screenX, screenY;
        if (elementIndex.HasValue)
        {
            var snap = RequireFreshSnapshot(windowId);
            if (!snap.Elements.TryGetValue(elementIndex.Value, out var el))
            {
                throw new InvalidOperationException($"Element index {elementIndex.Value} not found in latest accessibility snapshot. Call get_window_state(include_text: true) to refresh.");
            }
            if (el.Width <= 0 || el.Height <= 0)
            {
                throw new InvalidOperationException($"Element [{elementIndex.Value}] has no hoverable screen coordinates.");
            }
            screenX = el.ScreenX;
            screenY = el.ScreenY;
        }
        else if (x.HasValue && y.HasValue)
        {
            (screenX, screenY) = MapWindowPointToScreen(win, x.Value, y.Value, screenshotId);
        }
        else
        {
            throw new ArgumentException("Either element_index or both x and y coordinates must be provided.");
        }

        EnsurePointBelongsToWindow(win, screenX, screenY);
        SmoothMoveMouse(screenX, screenY);
    }

    public void TypeText(long windowId, string text, bool markStale = true)
    {
        ThrowIfCancelled();
        var win = _windows.ActivateWindow(windowId);
        _overlay.ShowForWindow(win);

        if (string.IsNullOrEmpty(text)) return;

        foreach (char ch in text)
        {
            ThrowIfCancelled();
            if (ch == '\r') continue;
            if (ch == '\n')
            {
                SendVirtualKey(0x0D, extended: false, keyUp: false);
                SendVirtualKey(0x0D, extended: false, keyUp: true);
                Thread.Sleep(10);
                continue;
            }

            var inputs = new[]
            {
                new NativeMethods.INPUT
                {
                    type = NativeMethods.INPUT_KEYBOARD,
                    U = new NativeMethods.InputUnion
                    {
                        ki = new NativeMethods.KEYBDINPUT
                        {
                            wVk = 0,
                            wScan = ch,
                            dwFlags = NativeMethods.KEYEVENTF_UNICODE
                        }
                    }
                },
                new NativeMethods.INPUT
                {
                    type = NativeMethods.INPUT_KEYBOARD,
                    U = new NativeMethods.InputUnion
                    {
                        ki = new NativeMethods.KEYBDINPUT
                        {
                            wVk = 0,
                            wScan = ch,
                            dwFlags = NativeMethods.KEYEVENTF_UNICODE | NativeMethods.KEYEVENTF_KEYUP
                        }
                    }
                }
            };

            _ = NativeMethods.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<NativeMethods.INPUT>());
            Thread.Sleep(4);
        }

        if (markStale) _state.MarkStale(windowId);
    }

    public void PressKey(long windowId, string keyChord, bool markStale = true)
    {
        ThrowIfCancelled();
        _safety.ValidateKeyChord(keyChord);
        var keys = KeyMap.ParseChord(keyChord);

        var win = _windows.ActivateWindow(windowId);
        _overlay.ShowForWindow(win);

        // Press all keys down in order, then release in reverse order
        for (int i = 0; i < keys.Count; i++)
        {
            ThrowIfCancelled();
            SendVirtualKey(keys[i].Vk, keys[i].Extended, keyUp: false);
            Thread.Sleep(15);
        }

        for (int i = keys.Count - 1; i >= 0; i--)
        {
            SendVirtualKey(keys[i].Vk, keys[i].Extended, keyUp: true);
            Thread.Sleep(15);
        }

        if (markStale) _state.MarkStale(windowId);
    }

    public void Scroll(long windowId, double x, double y, int scrollX, int scrollY, string? screenshotId = null, bool markStale = true)
    {
        ThrowIfCancelled();
        var win = _windows.ActivateWindow(windowId);
        _overlay.ShowForWindow(win);

        var (screenX, screenY) = MapWindowPointToScreen(win, x, y, screenshotId);
        EnsurePointBelongsToWindow(win, screenX, screenY);

        SmoothMoveMouse(screenX, screenY);
        Thread.Sleep(20);

        // Positive scrollY in API means scroll down -> negative Win32 WHEEL_DELTA
        if (scrollY != 0)
        {
            int wheelDelta = -scrollY;
            SendMouseWheel(NativeMethods.MOUSEEVENTF_WHEEL, wheelDelta);
        }

        if (scrollX != 0)
        {
            SendMouseWheel(NativeMethods.MOUSEEVENTF_HWHEEL, scrollX);
        }

        if (markStale) _state.MarkStale(windowId);
    }

    public void Drag(long windowId, double fromX, double fromY, double toX, double toY, string? screenshotId = null, bool markStale = true)
    {
        ThrowIfCancelled();
        var win = _windows.ActivateWindow(windowId);
        _overlay.ShowForWindow(win);

        var (startX, startY) = MapWindowPointToScreen(win, fromX, fromY, screenshotId);
        var (endX, endY) = MapWindowPointToScreen(win, toX, toY, screenshotId);
        EnsurePointBelongsToWindow(win, startX, startY);

        SmoothMoveMouse(startX, startY);
        Thread.Sleep(30);
        _overlay.ShowClickRipple(startX, startY);
        SendMouseFlags(NativeMethods.MOUSEEVENTF_LEFTDOWN);
        Thread.Sleep(35);

        const int steps = 22;
        try
        {
            for (int i = 1; i <= steps; i++)
            {
                ThrowIfCancelled();
                double t = (double)i / steps;
                double eased = EaseInOutCubic(t);
                int curX = (int)Math.Round(startX + (endX - startX) * eased);
                int curY = (int)Math.Round(startY + (endY - startY) * eased);
                MoveMouseAbsolute(curX, curY);
                Thread.Sleep(11);
            }
        }
        finally
        {
            SendMouseFlags(NativeMethods.MOUSEEVENTF_LEFTUP);
        }

        if (markStale) _state.MarkStale(windowId);
    }

    public void WaitCancelable(int milliseconds)
    {
        int clamped = Math.Clamp(milliseconds, 0, 5000);
        int elapsed = 0;
        while (elapsed < clamped)
        {
            ThrowIfCancelled();
            int slice = Math.Min(50, clamped - elapsed);
            Thread.Sleep(slice);
            elapsed += slice;
        }
    }

    public void MarkWindowStale(long windowId) => _state.MarkStale(windowId);

    private WindowSnapshot RequireFreshSnapshot(long windowId)
    {
        var snap = _state.GetLatest(windowId);
        if (snap == null)
        {
            throw new InvalidOperationException("No window state observation exists for this window. Call get_window_state first.");
        }
        if (snap.IsStale)
        {
            throw new InvalidOperationException("The last window observation is stale after a prior action. Call get_window_state again before using element_index.");
        }
        return snap;
    }

    private (int ScreenX, int ScreenY) MapWindowPointToScreen(WindowDetails win, double x, double y, string? screenshotId)
    {
        if (!string.IsNullOrWhiteSpace(screenshotId))
        {
            var snap = _state.GetByScreenshotId(screenshotId);
            if (snap == null || snap.WindowId != win.Id)
            {
                throw new InvalidOperationException($"screenshotId '{screenshotId}' is not cached for window {win.Id}. Call get_window_state to capture a fresh screenshot.");
            }
            if (snap.IsStale)
            {
                throw new InvalidOperationException($"screenshotId '{screenshotId}' is stale after a prior action. Call get_window_state to refresh.");
            }
            int sx = snap.OriginX + (int)Math.Round(x * snap.ScaleX);
            int sy = snap.OriginY + (int)Math.Round(y * snap.ScaleY);
            return (sx, sy);
        }

        return (win.Left + (int)Math.Round(x), win.Top + (int)Math.Round(y));
    }

    private static void EnsurePointBelongsToWindow(WindowDetails win, int screenX, int screenY)
    {
        nint hit = NativeMethods.WindowFromPoint(new NativeMethods.POINT { X = screenX, Y = screenY });
        if (hit == nint.Zero) return;

        nint rootHit = NativeMethods.GetAncestor(hit, NativeMethods.GA_ROOT);
        if (rootHit == nint.Zero) rootHit = hit;

        _ = NativeMethods.GetWindowThreadProcessId(rootHit, out uint hitPid);
        if (rootHit.ToInt64() != win.Id && hitPid != (uint)win.ProcessId)
        {
            string hitTitle = NativeMethods.GetWindowTitle(rootHit);
            throw new InvalidOperationException(
                $"Target point ({screenX}, {screenY}) is currently covered by another window ('{hitTitle}'). Call activate_window and refresh get_window_state before retrying.");
        }
    }

    private void ThrowIfCancelled()
    {
        if (_overlay.IsCancelled)
        {
            throw new UserCancelledException();
        }
    }

    private static (uint Down, uint Up) ResolveMouseButtons(string button) => button.Trim().ToLowerInvariant() switch
    {
        "left" or "l" => (NativeMethods.MOUSEEVENTF_LEFTDOWN, NativeMethods.MOUSEEVENTF_LEFTUP),
        "right" or "r" => (NativeMethods.MOUSEEVENTF_RIGHTDOWN, NativeMethods.MOUSEEVENTF_RIGHTUP),
        "middle" or "m" => (NativeMethods.MOUSEEVENTF_MIDDLEDOWN, NativeMethods.MOUSEEVENTF_MIDDLEUP),
        _ => throw new ArgumentException($"Unsupported mouse_button '{button}'. Use left, right, or middle.")
    };

    private void SmoothMoveMouse(int targetX, int targetY)
    {
        if (!NativeMethods.GetCursorPos(out var start))
        {
            MoveMouseAbsolute(targetX, targetY);
            return;
        }

        double dx = targetX - start.X;
        double dy = targetY - start.Y;
        double dist = Math.Sqrt(dx * dx + dy * dy);

        if (dist < 4.0)
        {
            MoveMouseAbsolute(targetX, targetY);
            return;
        }

        // Human-like adaptive glide: 140ms..320ms depending on distance, subtle arc via quadratic Bezier
        double durationMs = Math.Clamp(120.0 + dist * 0.16, 140.0, 320.0);
        int steps = Math.Clamp((int)Math.Round(durationMs / 10.0), 12, 32);
        int stepDelayMs = Math.Max(6, (int)Math.Round(durationMs / steps));

        // Slight perpendicular arc (capped at 22px) so motion feels natural instead of robotic straight line
        double arcMagnitude = Math.Min(22.0, dist * 0.06);
        double nx = -dy / dist;
        double ny = dx / dist;
        double ctrlX = (start.X + targetX) * 0.5 + nx * arcMagnitude;
        double ctrlY = (start.Y + targetY) * 0.5 + ny * arcMagnitude;

        for (int i = 1; i <= steps; i++)
        {
            ThrowIfCancelled();
            double t = EaseInOutCubic((double)i / steps);
            double omt = 1.0 - t;

            double px = omt * omt * start.X + 2.0 * omt * t * ctrlX + t * t * targetX;
            double py = omt * omt * start.Y + 2.0 * omt * t * ctrlY + t * t * targetY;

            MoveMouseAbsolute((int)Math.Round(px), (int)Math.Round(py));
            if (i < steps) Thread.Sleep(stepDelayMs);
        }

        MoveMouseAbsolute(targetX, targetY);
    }

    private static double EaseInOutCubic(double t) =>
        t < 0.5 ? 4.0 * t * t * t : 1.0 - Math.Pow(-2.0 * t + 2.0, 3.0) / 2.0;

    private void MoveMouseAbsolute(int screenX, int screenY)
    {
        int vx = NativeMethods.GetSystemMetrics(NativeMethods.SM_XVIRTUALSCREEN);
        int vy = NativeMethods.GetSystemMetrics(NativeMethods.SM_YVIRTUALSCREEN);
        int vw = Math.Max(1, NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVIRTUALSCREEN));
        int vh = Math.Max(1, NativeMethods.GetSystemMetrics(NativeMethods.SM_CYVIRTUALSCREEN));

        int normX = (int)Math.Round((screenX - vx) * 65535.0 / Math.Max(1, vw - 1));
        int normY = (int)Math.Round((screenY - vy) * 65535.0 / Math.Max(1, vh - 1));

        var input = new[]
        {
            new NativeMethods.INPUT
            {
                type = NativeMethods.INPUT_MOUSE,
                U = new NativeMethods.InputUnion
                {
                    mi = new NativeMethods.MOUSEINPUT
                    {
                        dx = normX,
                        dy = normY,
                        dwFlags = NativeMethods.MOUSEEVENTF_MOVE | NativeMethods.MOUSEEVENTF_ABSOLUTE | NativeMethods.MOUSEEVENTF_VIRTUALDESK
                    }
                }
            }
        };

        _ = NativeMethods.SendInput(1, input, Marshal.SizeOf<NativeMethods.INPUT>());
        _overlay.UpdateCursorPosition(screenX, screenY);
    }

    private static void SendMouseFlags(uint flags)
    {
        var input = new[]
        {
            new NativeMethods.INPUT
            {
                type = NativeMethods.INPUT_MOUSE,
                U = new NativeMethods.InputUnion
                {
                    mi = new NativeMethods.MOUSEINPUT { dwFlags = flags }
                }
            }
        };
        _ = NativeMethods.SendInput(1, input, Marshal.SizeOf<NativeMethods.INPUT>());
    }

    private static void SendMouseWheel(uint flag, int delta)
    {
        var input = new[]
        {
            new NativeMethods.INPUT
            {
                type = NativeMethods.INPUT_MOUSE,
                U = new NativeMethods.InputUnion
                {
                    mi = new NativeMethods.MOUSEINPUT
                    {
                        dwFlags = flag,
                        mouseData = unchecked((uint)delta)
                    }
                }
            }
        };
        _ = NativeMethods.SendInput(1, input, Marshal.SizeOf<NativeMethods.INPUT>());
    }

    private static void SendVirtualKey(ushort vk, bool extended, bool keyUp)
    {
        uint flags = 0;
        if (extended) flags |= NativeMethods.KEYEVENTF_EXTENDEDKEY;
        if (keyUp) flags |= NativeMethods.KEYEVENTF_KEYUP;

        var input = new[]
        {
            new NativeMethods.INPUT
            {
                type = NativeMethods.INPUT_KEYBOARD,
                U = new NativeMethods.InputUnion
                {
                    ki = new NativeMethods.KEYBDINPUT
                    {
                        wVk = vk,
                        dwFlags = flags
                    }
                }
            }
        };
        _ = NativeMethods.SendInput(1, input, Marshal.SizeOf<NativeMethods.INPUT>());
    }
}
