using System.Globalization;
using ComputerUse.Core.Abstractions;
using ComputerUse.Core.Models;
using LinuxComputerUse.McpServer.Linux;

namespace LinuxComputerUse.McpServer.X11;

public sealed class X11WindowManager : IWindowManager
{
    private readonly ISafetyGuard _safety;

    public X11WindowManager(ISafetyGuard safety)
    {
        _safety = safety;
    }

    public List<WindowRef> ListWindows()
    {
        return GetAllVisibleWindows()
            .Select(w => w.ToRef())
            .ToList();
    }

    public List<AppInfo> ListApps()
    {
        var running = ListWindows();
        return LinuxDesktopApps.BuildAppList(running, _safety);
    }

    public WindowDetails GetWindowDetails(long windowId)
    {
        var match = GetAllVisibleWindows().FirstOrDefault(w => w.Id == windowId);
        if (match is null)
        {
            throw new InvalidOperationException($"X11 window 0x{windowId:x} ({windowId}) was not found. Call list_windows to refresh.");
        }

        _safety.ValidateTargetWindow(match);
        return match;
    }

    public void LaunchApp(string appIdOrPath)
    {
        LinuxDesktopApps.Launch(appIdOrPath, _safety, preferHyprctl: false);
    }

    public WindowDetails ActivateWindow(long windowId)
    {
        var details = GetWindowDetails(windowId);
        ProcessRunner.EnsureToolAvailable("xdotool", "activating X11 windows");

        var res = ProcessRunner.Run("xdotool", ["windowactivate", "--sync", windowId.ToString(CultureInfo.InvariantCulture)]);
        if (res.ExitCode != 0)
        {
            throw new InvalidOperationException($"xdotool windowactivate failed (exit {res.ExitCode}): {res.Stderr.Trim()}");
        }

        Thread.Sleep(50);
        return GetWindowDetails(windowId);
    }

    private List<WindowDetails> GetAllVisibleWindows()
    {
        ProcessRunner.EnsureToolAvailable("wmctrl", "listing X11 windows");
        var res = ProcessRunner.Run("wmctrl", ["-lpGx"]);
        if (res.ExitCode != 0)
        {
            throw new InvalidOperationException($"wmctrl -lpGx failed (exit {res.ExitCode}): {res.Stderr.Trim()}");
        }

        return ParseWmctrlOutput(res.Stdout, _safety);
    }

    /// <summary>
    /// Parses `wmctrl -lpGx` output lines:
    /// `0x04000003  0 12345  100  200 1280 720  firefox.Firefox  hostname  Mozilla Firefox`
    /// </summary>
    public static List<WindowDetails> ParseWmctrlOutput(string output, ISafetyGuard? safety = null)
    {
        var list = new List<WindowDetails>();
        if (string.IsNullOrWhiteSpace(output)) return list;

        using var reader = new StringReader(output);
        string? rawLine;
        while ((rawLine = reader.ReadLine()) is not null)
        {
            string line = rawLine.Trim();
            if (line.Length == 0) continue;

            // Split into at most 10 fields: wid, desktop, pid, x, y, w, h, wm_class, host, title...
            var fields = SplitFirstNFields(line, 9);
            if (fields.Count < 9) continue;

            if (!TryParseWindowId(fields[0], out long windowId)) continue;
            if (!int.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int desktop)) continue;
            if (desktop < 0) continue; // Skip sticky desktop/panel surfaces

            int.TryParse(fields[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int pid);
            if (!int.TryParse(fields[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int left)) continue;
            if (!int.TryParse(fields[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out int top)) continue;
            if (!int.TryParse(fields[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out int width)) continue;
            if (!int.TryParse(fields[6], NumberStyles.Integer, CultureInfo.InvariantCulture, out int height)) continue;

            if (width <= 0 || height <= 0) continue;

            string rawWmClass = fields[7];
            string title = fields.Count >= 10 ? fields[9] : string.Empty;

            // wm_class is typically "instance.ClassName"
            string className = rawWmClass;
            int dot = rawWmClass.IndexOf('.');
            if (dot >= 0 && dot + 1 < rawWmClass.Length)
            {
                className = rawWmClass[(dot + 1)..];
            }

            string procName = LinuxSafetyGuard.ReadProcComm(pid)
                ?? (dot > 0 ? rawWmClass[..dot] : className);
            string appName = string.IsNullOrWhiteSpace(className) ? procName : className;

            if (safety is not null && safety.IsWindowBlocked(procName, className, title, pid))
            {
                continue;
            }

            list.Add(new WindowDetails(
                Id: windowId,
                App: string.IsNullOrWhiteSpace(appName) ? "unknown" : appName,
                ProcessName: string.IsNullOrWhiteSpace(procName) ? appName : procName,
                ExecutablePath: null,
                Title: title,
                ClassName: className,
                ProcessId: pid,
                Left: left,
                Top: top,
                Width: width,
                Height: height,
                Dpi: 96
            ));
        }

        return list;
    }

    private static bool TryParseWindowId(string token, out long id)
    {
        id = 0;
        if (string.IsNullOrWhiteSpace(token)) return false;
        if (token.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            return long.TryParse(token.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out id);
        }
        return long.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out id);
    }

    private static List<string> SplitFirstNFields(string line, int fixedFields)
    {
        var result = new List<string>(fixedFields + 1);
        int i = 0;
        int len = line.Length;

        while (i < len && result.Count < fixedFields)
        {
            while (i < len && char.IsWhiteSpace(line[i])) i++;
            if (i >= len) break;

            int start = i;
            while (i < len && !char.IsWhiteSpace(line[i])) i++;
            result.Add(line[start..i]);
        }

        while (i < len && char.IsWhiteSpace(line[i])) i++;
        if (i < len)
        {
            result.Add(line[i..].TrimEnd());
        }

        return result;
    }
}
