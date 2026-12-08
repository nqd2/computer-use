using ComputerUse.Core.Abstractions;
using ComputerUse.Core.Models;
using ComputerUse.Core.State;

namespace LinuxComputerUse.McpServer.Linux;

public abstract class LinuxInputBase : IInputService
{
    protected readonly IWindowManager Windows;
    protected readonly ISafetyGuard Safety;
    protected readonly SessionStateStore State;
    protected readonly IOverlayController Overlay;

    private int _lastCursorX = 400;
    private int _lastCursorY = 300;
    private bool _hasCursorPosition;

    protected LinuxInputBase(
        IWindowManager windows,
        ISafetyGuard safety,
        SessionStateStore state,
        IOverlayController overlay)
    {
        Windows = windows;
        Safety = safety;
        State = state;
        Overlay = overlay;
    }

    public abstract void Click(
        long windowId,
        int? elementIndex = null,
        double? x = null,
        double? y = null,
        string? screenshotId = null,
        string mouseButton = "left",
        int clickCount = 1,
        bool markStale = true,
        bool transitionToThinking = true);

    public abstract void MoveMouse(
        long windowId,
        int? elementIndex = null,
        double? x = null,
        double? y = null,
        string? screenshotId = null,
        bool transitionToThinking = true);

    public abstract void TypeText(long windowId, string text, bool markStale = true, bool transitionToThinking = true);
    public abstract void PressKey(long windowId, string keyChord, bool markStale = true, bool transitionToThinking = true);

    public abstract void Scroll(
        long windowId,
        double x,
        double y,
        int scrollX,
        int scrollY,
        string? screenshotId = null,
        bool markStale = true,
        bool transitionToThinking = true);

    public abstract void Drag(
        long windowId,
        double fromX,
        double fromY,
        double toX,
        double toY,
        string? screenshotId = null,
        bool markStale = true,
        bool transitionToThinking = true);

    public void WaitCancelable(int milliseconds)
    {
        int remaining = Math.Clamp(milliseconds, 0, 10_000);
        const int slice = 40;
        while (remaining > 0)
        {
            ThrowIfCancelled();
            int step = Math.Min(slice, remaining);
            Thread.Sleep(step);
            remaining -= step;
        }
        ThrowIfCancelled();
    }

    public void MarkWindowStale(long windowId)
    {
        State.MarkStale(windowId);
    }

    protected void ThrowIfCancelled()
    {
        if (Overlay.IsCancelled)
        {
            throw new UserCancelledException();
        }
    }

    protected (int X, int Y) GetStartCursor(WindowDetails win)
    {
        if (_hasCursorPosition)
        {
            return (_lastCursorX, _lastCursorY);
        }

        int cx = win.Left + Math.Max(1, win.Width / 2);
        int cy = win.Top + Math.Max(1, win.Height / 2);
        return (cx, cy);
    }

    protected void RecordCursorPosition(int x, int y)
    {
        _lastCursorX = x;
        _lastCursorY = y;
        _hasCursorPosition = true;
        Overlay.UpdateCursorPosition(x, y);
    }

    protected (int ScreenX, int ScreenY, string? ElementName) ResolveTargetPoint(
        WindowDetails win,
        int? elementIndex,
        double? x,
        double? y,
        string? screenshotId)
    {
        if (elementIndex.HasValue)
        {
            var snap = RequireFreshSnapshot(win.Id);
            if (!snap.Elements.TryGetValue(elementIndex.Value, out var el))
            {
                throw new InvalidOperationException(
                    $"Element index {elementIndex.Value} not found in latest accessibility snapshot. Call get_window_state(include_text: true) to refresh.");
            }
            if (el.Width <= 0 || el.Height <= 0)
            {
                throw new InvalidOperationException($"Element [{elementIndex.Value}] has no clickable screen coordinates.");
            }
            return (el.ScreenX, el.ScreenY, el.Name);
        }

        if (x.HasValue && y.HasValue)
        {
            var (sx, sy) = MapWindowPointToScreen(win, x.Value, y.Value, screenshotId);
            return (sx, sy, null);
        }

        throw new ArgumentException("Either element_index or both x and y coordinates must be provided.");
    }

    protected WindowSnapshot RequireFreshSnapshot(long windowId)
    {
        var snap = State.GetLatest(windowId)
            ?? throw new InvalidOperationException("No state snapshot exists for this window. Call get_window_state first.");
        if (snap.IsStale)
        {
            throw new InvalidOperationException("The latest snapshot for this window is stale after prior input. Call get_window_state to refresh before referencing element_index.");
        }
        return snap;
    }

    protected (int ScreenX, int ScreenY) MapWindowPointToScreen(WindowDetails win, double x, double y, string? screenshotId)
    {
        WindowSnapshot? snap = !string.IsNullOrWhiteSpace(screenshotId)
            ? State.GetByScreenshotId(screenshotId)
            : State.GetLatest(win.Id);

        if (snap is not null && snap.WindowId == win.Id)
        {
            int sx = snap.OriginX + (int)Math.Round(x * snap.ScaleX);
            int sy = snap.OriginY + (int)Math.Round(y * snap.ScaleY);
            return (sx, sy);
        }

        return (win.Left + (int)Math.Round(x), win.Top + (int)Math.Round(y));
    }

    protected static void EnsurePointBelongsToWindow(WindowDetails win, int screenX, int screenY)
    {
        if (win.Width <= 0 || win.Height <= 0) return;

        // Allow small tolerance around window edges (e.g. client-side shadows/borders)
        const int pad = 8;
        int minX = win.Left - pad;
        int minY = win.Top - pad;
        int maxX = win.Left + win.Width + pad;
        int maxY = win.Top + win.Height + pad;

        if (screenX < minX || screenX > maxX || screenY < minY || screenY > maxY)
        {
            throw new SafetyViolationException(
                $"Blocked by SafetyGuard: Target point ({screenX},{screenY}) lies outside window '{win.Title}' bounds ({win.Left},{win.Top} {win.Width}x{win.Height}).");
        }
    }
}
