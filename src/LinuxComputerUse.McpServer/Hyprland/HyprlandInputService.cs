using System.Globalization;
using ComputerUse.Core.Abstractions;
using ComputerUse.Core.Models;
using ComputerUse.Core.Overlay;
using ComputerUse.Core.Services;
using ComputerUse.Core.State;
using LinuxComputerUse.McpServer.Linux;

namespace LinuxComputerUse.McpServer.Hyprland;

public sealed class HyprlandInputService : LinuxInputBase
{
    public HyprlandInputService(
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

        string buttonHex = ResolveYdotoolClickCode(mouseButton);
        int count = Math.Clamp(clickCount, 1, 3);

        Overlay.SetActionLabel(ActionLabelFormatter.FormatClick(mouseButton, count, elementName));
        SmoothMoveMouse(win, screenX, screenY);
        Thread.Sleep(20);
        Overlay.ShowClickRipple(screenX, screenY);

        for (int i = 0; i < count; i++)
        {
            ThrowIfCancelled();
            RunYdotool(["click", buttonHex]);
            if (i + 1 < count) Thread.Sleep(45);
        }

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

        if (ProcessRunner.IsToolAvailable("wtype"))
        {
            var res = ProcessRunner.Run("wtype", ["--", text], timeoutMs: 15_000);
            if (res.ExitCode != 0)
            {
                throw new InvalidOperationException($"wtype failed (exit {res.ExitCode}): {res.Stderr.Trim()}");
            }
        }
        else
        {
            RunYdotool(["type", "--key-delay", "4", "--", text]);
        }

        if (markStale) State.MarkStale(windowId);
        if (transitionToThinking) Overlay.SetThinking(immediate: false);
    }

    public override void PressKey(long windowId, string keyChord, bool markStale = true, bool transitionToThinking = true)
    {
        ThrowIfCancelled();
        Safety.ValidateKeyChord(keyChord);

        var win = Windows.ActivateWindow(windowId);
        Overlay.ShowForWindow(win);

        var codes = KeyMap.ToEvdevCodes(keyChord);
        Overlay.SetActionLabel(ActionLabelFormatter.FormatPressKey(keyChord));

        var args = new List<string>(codes.Count * 2 + 1) { "key" };
        foreach (int code in codes)
        {
            args.Add($"{code}:1");
        }
        for (int i = codes.Count - 1; i >= 0; i--)
        {
            args.Add($"{codes[i]}:0");
        }

        RunYdotool(args);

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

        // ydotool mousemove -w: positive y scrolls up, negative y scrolls down; invert MCP scrollY (positive = down)
        int wy = -scrollY;
        int wx = scrollX;
        if (wx != 0 || wy != 0)
        {
            RunYdotool([
                "mousemove", "-w",
                "-x", wx.ToString(CultureInfo.InvariantCulture),
                "-y", wy.ToString(CultureInfo.InvariantCulture)
            ]);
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

        // 0x40 = left button down, 0x80 = left button up in ydotool
        RunYdotool(["click", "0x40"]);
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
            RunYdotool(["click", "0x80"]);
        }

        if (markStale) State.MarkStale(windowId);
        if (transitionToThinking) Overlay.SetThinking(immediate: false);
    }

    private void SmoothMoveMouse(WindowDetails win, int targetX, int targetY)
    {
        var (startX, startY) = GetStartCursor(win);
        var path = BezierMotion.GenerateGlidePath(startX, startY, targetX, targetY);

        // Subsample slightly so spawning ydotool stays crisp (~8-12 steps) while preserving Bezier feel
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
        RunYdotool([
            "mousemove", "--absolute",
            "-x", x.ToString(CultureInfo.InvariantCulture),
            "-y", y.ToString(CultureInfo.InvariantCulture)
        ]);
        RecordCursorPosition(x, y);
    }

    private static void RunYdotool(IReadOnlyList<string> args)
    {
        ProcessRunner.EnsureToolAvailable("ydotool", "injecting mouse/keyboard input on Hyprland (also ensure `ydotoold` daemon is running)");
        var res = ProcessRunner.Run("ydotool", args, timeoutMs: 10_000);
        if (res.ExitCode != 0)
        {
            string err = res.Stderr.Trim();
            string hint = err.Contains("socket", StringComparison.OrdinalIgnoreCase) || err.Contains("ydotoold", StringComparison.OrdinalIgnoreCase)
                ? " Ensure the `ydotoold` daemon is running (`systemctl --user enable --now ydotool` or `sudo ydotoold`)."
                : string.Empty;
            throw new InvalidOperationException($"ydotool failed (exit {res.ExitCode}): {err}.{hint}");
        }
    }

    private static string ResolveYdotoolClickCode(string? mouseButton)
    {
        return mouseButton?.Trim().ToLowerInvariant() switch
        {
            "right" => "0xC1",
            "middle" => "0xC2",
            _ => "0xC0"
        };
    }
}
