using System.Globalization;
using ComputerUse.Core.Abstractions;
using ComputerUse.Core.Models;
using ComputerUse.Core.Overlay;
using ComputerUse.Core.Services;
using ComputerUse.Core.State;
using LinuxComputerUse.McpServer.Linux;

namespace LinuxComputerUse.McpServer.X11;

public sealed class X11InputService : LinuxInputBase
{
    public X11InputService(
        IWindowManager windows,
        ISafetyGuard safety,
        SessionStateStore state,
        IOverlayController overlay)
        : base(windows, safety, state, overlay)
    {
    }

    public override void Click(
        long windowId,
        int? elementIndex = null,
        double? x = null,
        double? y = null,
        string? screenshotId = null,
        string mouseButton = "left",
        int clickCount = 1,
        bool markStale = true,
        bool transitionToThinking = true)
    {
        ThrowIfCancelled();
        var win = Windows.ActivateWindow(windowId);
        Overlay.ShowForWindow(win);

        var (screenX, screenY, elementName) = ResolveTargetPoint(win, elementIndex, x, y, screenshotId);
        EnsurePointBelongsToWindow(win, screenX, screenY);

        string button = ResolveX11Button(mouseButton);
        int count = Math.Clamp(clickCount, 1, 3);

        Overlay.SetActionLabel(ActionLabelFormatter.FormatClick(mouseButton, count, elementName));
        SmoothMoveMouse(win, screenX, screenY);
        Thread.Sleep(20);
        Overlay.ShowClickRipple(screenX, screenY);

        RunXdotool(["click", "--repeat", count.ToString(CultureInfo.InvariantCulture), "--delay", "45", button]);

        if (markStale) State.MarkStale(windowId);
        if (transitionToThinking) Overlay.SetThinking(immediate: false);
    }

    public override void MoveMouse(
        long windowId,
        int? elementIndex = null,
        double? x = null,
        double? y = null,
        string? screenshotId = null,
        bool transitionToThinking = true)
    {
        ThrowIfCancelled();
        var win = Windows.ActivateWindow(windowId);
        Overlay.ShowForWindow(win);

        var (screenX, screenY, elementName) = ResolveTargetPoint(win, elementIndex, x, y, screenshotId);
        EnsurePointBelongsToWindow(win, screenX, screenY);

        Overlay.SetActionLabel(ActionLabelFormatter.FormatHover(elementName));
        SmoothMoveMouse(win, screenX, screenY);
        if (transitionToThinking) Overlay.SetThinking(immediate: false);
    }

    public override void TypeText(long windowId, string text, bool markStale = true, bool transitionToThinking = true)
    {
        ThrowIfCancelled();
        var win = Windows.ActivateWindow(windowId);
        Overlay.ShowForWindow(win);

        if (string.IsNullOrEmpty(text))
        {
            if (transitionToThinking) Overlay.SetThinking(immediate: false);
            return;
        }

        Overlay.SetActionLabel(ActionLabelFormatter.FormatTypeText(text));
        RunXdotool(["type", "--clearmodifiers", "--delay", "4", "--", text]);

        if (markStale) State.MarkStale(windowId);
        if (transitionToThinking) Overlay.SetThinking(immediate: false);
    }

    public override void PressKey(long windowId, string keyChord, bool markStale = true, bool transitionToThinking = true)
    {
        ThrowIfCancelled();
        Safety.ValidateKeyChord(keyChord);

        var win = Windows.ActivateWindow(windowId);
        Overlay.ShowForWindow(win);

        string x11Chord = KeyMap.ToX11Chord(keyChord);
        Overlay.SetActionLabel(ActionLabelFormatter.FormatPressKey(keyChord));
        RunXdotool(["key", "--clearmodifiers", x11Chord]);

        if (markStale) State.MarkStale(windowId);
        if (transitionToThinking) Overlay.SetThinking(immediate: false);
    }

    public override void Scroll(
        long windowId,
        double x,
        double y,
        int scrollX,
        int scrollY,
        string? screenshotId = null,
        bool markStale = true,
        bool transitionToThinking = true)
    {
        ThrowIfCancelled();
        var win = Windows.ActivateWindow(windowId);
        Overlay.ShowForWindow(win);

        var (screenX, screenY) = MapWindowPointToScreen(win, x, y, screenshotId);
        EnsurePointBelongsToWindow(win, screenX, screenY);

        Overlay.SetActionLabel(ActionLabelFormatter.FormatScroll(scrollX, scrollY));
        SmoothMoveMouse(win, screenX, screenY);

        if (scrollY != 0)
        {
            // X11 button 5 = scroll down, button 4 = scroll up
            string btn = scrollY > 0 ? "5" : "4";
            int repeat = Math.Clamp(Math.Abs(scrollY), 1, 20);
            RunXdotool(["click", "--repeat", repeat.ToString(CultureInfo.InvariantCulture), "--delay", "15", btn]);
        }

        if (scrollX != 0)
        {
            // X11 button 7 = scroll right, button 6 = scroll left
            string btn = scrollX > 0 ? "7" : "6";
            int repeat = Math.Clamp(Math.Abs(scrollX), 1, 20);
            RunXdotool(["click", "--repeat", repeat.ToString(CultureInfo.InvariantCulture), "--delay", "15", btn]);
        }

        if (markStale) State.MarkStale(windowId);
        if (transitionToThinking) Overlay.SetThinking(immediate: false);
    }

    public override void Drag(
        long windowId,
        double fromX,
        double fromY,
        double toX,
        double toY,
        string? screenshotId = null,
        bool markStale = true,
        bool transitionToThinking = true)
    {
        ThrowIfCancelled();
        var win = Windows.ActivateWindow(windowId);
        Overlay.ShowForWindow(win);

        var (startX, startY) = MapWindowPointToScreen(win, fromX, fromY, screenshotId);
        var (endX, endY) = MapWindowPointToScreen(win, toX, toY, screenshotId);
        EnsurePointBelongsToWindow(win, startX, startY);
        EnsurePointBelongsToWindow(win, endX, endY);

        Overlay.SetActionLabel(ActionLabelFormatter.FormatDrag());
        SmoothMoveMouse(win, startX, startY);
        Overlay.ShowClickRipple(startX, startY);

        RunXdotool(["mousedown", "1"]);
        try
        {
            Thread.Sleep(35);
            var dragPoints = BezierMotion.GenerateDragPath(startX, startY, endX, endY, steps: 16, stepDelayMs: 12);
            foreach (var pt in dragPoints)
            {
                ThrowIfCancelled();
                MoveAbsolute(pt.X, pt.Y);
                if (pt.DelayMs > 0) Thread.Sleep(pt.DelayMs);
            }
            Thread.Sleep(35);
        }
        finally
        {
            RunXdotool(["mouseup", "1"]);
        }

        if (markStale) State.MarkStale(windowId);
        if (transitionToThinking) Overlay.SetThinking(immediate: false);
    }

    private void SmoothMoveMouse(WindowDetails win, int targetX, int targetY)
    {
        var (startX, startY) = GetStartCursor(win);
        var path = BezierMotion.GenerateGlidePath(startX, startY, targetX, targetY);

        int stride = path.Count > 12 ? 2 : 1;
        for (int i = 0; i < path.Count; i += stride)
        {
            ThrowIfCancelled();
            var pt = path[i];
            MoveAbsolute(pt.X, pt.Y);
            if (pt.DelayMs > 0) Thread.Sleep(pt.DelayMs);
        }

        var last = path[^1];
        MoveAbsolute(last.X, last.Y);
    }

    private void MoveAbsolute(int x, int y)
    {
        RunXdotool([
            "mousemove", "--sync",
            x.ToString(CultureInfo.InvariantCulture),
            y.ToString(CultureInfo.InvariantCulture)
        ]);
        RecordCursorPosition(x, y);
    }

    private static void RunXdotool(IReadOnlyList<string> args)
    {
        ProcessRunner.EnsureToolAvailable("xdotool", "injecting mouse/keyboard input on X11");
        var res = ProcessRunner.Run("xdotool", args, timeoutMs: 10_000);
        if (res.ExitCode != 0)
        {
            throw new InvalidOperationException($"xdotool failed (exit {res.ExitCode}): {res.Stderr.Trim()}");
        }
    }

    private static string ResolveX11Button(string? mouseButton)
    {
        return mouseButton?.Trim().ToLowerInvariant() switch
        {
            "right" => "3",
            "middle" => "2",
            _ => "1"
        };
    }
}
