using System.Diagnostics;
using System.IO;
using ComputerUse.Core.Abstractions;
using ComputerUse.Core.Models;
using WinComputerUse.McpServer.Native;

namespace WinComputerUse.McpServer.Services;

public sealed class WindowManager : IWindowManager
{
    private readonly ISafetyGuard _safety;

    public WindowManager(ISafetyGuard safety)
    {
        _safety = safety;
    }

    public List<WindowDetails> EnumerateWindowDetails(bool includeBlocked = false)
    {
        var results = new List<WindowDetails>();
        var processCache = new Dictionary<uint, (string Name, string? Path)>();

        NativeMethods.EnumWindows((hWnd, lParam) =>
        {
            if (!NativeMethods.IsWindowVisible(hWnd)) return true;
            if (NativeMethods.IsWindowCloaked(hWnd)) return true;

            int exStyle = NativeMethods.GetWindowLong(hWnd, NativeMethods.GWL_EXSTYLE);
            if ((exStyle & NativeMethods.WS_EX_TOOLWINDOW) != 0) return true;

            string title = NativeMethods.GetWindowTitle(hWnd);
            if (string.IsNullOrWhiteSpace(title)) return true;

            if (!NativeMethods.TryGetExtendedBounds(hWnd, out var rect)) return true;
            if (rect.Width < 30 || rect.Height < 30) return true;

            _ = NativeMethods.GetWindowThreadProcessId(hWnd, out uint pid);
            if (pid == 0) return true;

            if (!processCache.TryGetValue(pid, out var procInfo))
            {
                procInfo = ResolveProcessInfo(pid);
                processCache[pid] = procInfo;
            }

            string className = NativeMethods.GetWindowClassName(hWnd);
            if (!includeBlocked && _safety.IsWindowBlocked(procInfo.Name, className, title, (int)pid))
            {
                return true;
            }

            uint dpi = NativeMethods.GetDpiForWindow(hWnd);
            if (dpi == 0) dpi = 96;

            string appId = !string.IsNullOrEmpty(procInfo.Path) ? procInfo.Path : procInfo.Name;
            results.Add(new WindowDetails(
                Id: hWnd.ToInt64(),
                App: appId,
                ProcessName: procInfo.Name,
                ExecutablePath: procInfo.Path,
                Title: title,
                ClassName: className,
                ProcessId: (int)pid,
                Left: rect.Left,
                Top: rect.Top,
                Width: rect.Width,
                Height: rect.Height,
                Dpi: dpi
            ));

            return true;
        }, nint.Zero);

        return results;
    }

    public List<WindowRef> ListWindows()
    {
        return EnumerateWindowDetails(includeBlocked: false)
            .Select(w => w.ToRef())
            .ToList();
    }

    public List<AppInfo> ListApps()
    {
        var openWindows = EnumerateWindowDetails(includeBlocked: false);
        var appsByKey = new Dictionary<string, AppInfo>(StringComparer.OrdinalIgnoreCase);

        foreach (var win in openWindows)
        {
            string key = win.App;
            if (!appsByKey.TryGetValue(key, out var appInfo))
            {
                appInfo = new AppInfo(
                    Id: key,
                    DisplayName: win.ProcessName,
                    IsRunning: true,
                    Windows: new List<WindowRef>()
                );
                appsByKey[key] = appInfo;
            }
            appInfo.Windows.Add(win.ToRef());
        }

        // Also discover common Start Menu shortcuts for launch_app discovery
        foreach (var shortcut in DiscoverStartMenuShortcuts())
        {
            if (_safety.IsProcessBlocked(shortcut.DisplayName)) continue;
            if (!appsByKey.ContainsKey(shortcut.Id))
            {
                appsByKey[shortcut.Id] = new AppInfo(
                    Id: shortcut.Id,
                    DisplayName: shortcut.DisplayName,
                    IsRunning: false,
                    Windows: new List<WindowRef>()
                );
            }
        }

        return appsByKey.Values
            .OrderByDescending(a => a.IsRunning)
            .ThenBy(a => a.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public WindowDetails GetWindowDetails(long windowId)
    {
        nint hWnd = new(windowId);
        if (hWnd == nint.Zero || !NativeMethods.IsWindow(hWnd))
        {
            throw new InvalidOperationException($"Window handle {windowId} is no longer valid or open.");
        }

        _ = NativeMethods.GetWindowThreadProcessId(hWnd, out uint pid);
        var (procName, procPath) = ResolveProcessInfo(pid);
        string title = NativeMethods.GetWindowTitle(hWnd);
        string className = NativeMethods.GetWindowClassName(hWnd);
        _ = NativeMethods.TryGetExtendedBounds(hWnd, out var rect);
        uint dpi = NativeMethods.GetDpiForWindow(hWnd);
        if (dpi == 0) dpi = 96;

        var details = new WindowDetails(
            Id: windowId,
            App: !string.IsNullOrEmpty(procPath) ? procPath : procName,
            ProcessName: procName,
            ExecutablePath: procPath,
            Title: title,
            ClassName: className,
            ProcessId: (int)pid,
            Left: rect.Left,
            Top: rect.Top,
            Width: rect.Width,
            Height: rect.Height,
            Dpi: dpi
        );

        _safety.ValidateTargetWindow(details);
        return details;
    }

    public void LaunchApp(string appIdOrPath)
    {
        _safety.ValidateLaunchTarget(appIdOrPath);

        string target = appIdOrPath.Trim().Trim('"');
        var psi = new ProcessStartInfo
        {
            FileName = target,
            UseShellExecute = true
        };

        var proc = Process.Start(psi);
        if (proc != null)
        {
            try
            {
                proc.WaitForInputIdle(2000);
            }
            catch
            {
                // Non-GUI wrapper or already exited launcher; ignore
            }
        }
        Thread.Sleep(350);
    }

    public WindowDetails ActivateWindow(long windowId)
    {
        var details = GetWindowDetails(windowId);
        nint hWnd = new(windowId);

        if (NativeMethods.IsIconic(hWnd))
        {
            NativeMethods.ShowWindow(hWnd, NativeMethods.SW_RESTORE);
            Thread.Sleep(120);
        }

        nint fg = NativeMethods.GetForegroundWindow();
        if (fg != hWnd)
        {
            uint fgThread = fg != nint.Zero ? NativeMethods.GetWindowThreadProcessId(fg, out _) : 0;
            uint targetThread = NativeMethods.GetWindowThreadProcessId(hWnd, out _);
            uint currentThread = NativeMethods.GetCurrentThreadId();

            bool attachedFg = false;
            bool attachedTarget = false;
            try
            {
                if (fgThread != 0 && fgThread != currentThread)
                    attachedFg = NativeMethods.AttachThreadInput(currentThread, fgThread, true);
                if (targetThread != 0 && targetThread != currentThread)
                    attachedTarget = NativeMethods.AttachThreadInput(currentThread, targetThread, true);

                NativeMethods.BringWindowToTop(hWnd);
                NativeMethods.SetForegroundWindow(hWnd);
            }
            finally
            {
                if (attachedTarget) NativeMethods.AttachThreadInput(currentThread, targetThread, false);
                if (attachedFg) NativeMethods.AttachThreadInput(currentThread, fgThread, false);
            }

            Thread.Sleep(120);
        }

        return GetWindowDetails(windowId);
    }

    private static (string Name, string? Path) ResolveProcessInfo(uint pid)
    {
        try
        {
            using var proc = Process.GetProcessById((int)pid);
            string name = proc.ProcessName;
            string? path = null;
            try
            {
                path = proc.MainModule?.FileName;
            }
            catch
            {
                // Elevated or UWP process where MainModule is restricted
            }
            return (name, path);
        }
        catch
        {
            return ("unknown", null);
        }
    }

    private static IEnumerable<(string Id, string DisplayName)> DiscoverStartMenuShortcuts()
    {
        var dirs = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
            Environment.GetFolderPath(Environment.SpecialFolder.StartMenu)
        };

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int limit = 120;

        foreach (var root in dirs)
        {
            if (string.IsNullOrEmpty(root)) continue;
            string programsDir = Path.Combine(root, "Programs");
            if (!Directory.Exists(programsDir)) continue;

            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(programsDir, "*.lnk", SearchOption.AllDirectories);
            }
            catch
            {
                continue;
            }

            foreach (var file in files)
            {
                if (limit <= 0) yield break;
                string name = Path.GetFileNameWithoutExtension(file);
                if (string.IsNullOrWhiteSpace(name)) continue;
                if (name.Contains("Uninstall", StringComparison.OrdinalIgnoreCase)) continue;
                if (seen.Add(name))
                {
                    limit--;
                    yield return (file, name);
                }
            }
        }
    }
}
