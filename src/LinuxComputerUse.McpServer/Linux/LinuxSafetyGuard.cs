using ComputerUse.Core.Abstractions;
using ComputerUse.Core.Models;
using ComputerUse.Core.Safety;

namespace LinuxComputerUse.McpServer.Linux;

public sealed class LinuxSafetyGuard : ISafetyGuard
{
    private static readonly HashSet<string> LinuxLockScreenProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "hyprlock",
        "swaylock",
        "i3lock",
        "gtklock",
        "xscreensaver",
        "gnome-screensaver",
        "slock"
    };

    private readonly int _currentPid;
    private readonly Func<IEnumerable<string>> _runningProcessNamesProvider;
    private readonly Func<int, string?> _processNameByPidProvider;
    private readonly HashSet<int> _ancestorPids;

    public LinuxSafetyGuard(
        int? currentPid = null,
        Func<IEnumerable<string>>? runningProcessNamesProvider = null,
        Func<int, string?>? processNameByPidProvider = null,
        IEnumerable<int>? ancestorPids = null)
    {
        _currentPid = currentPid ?? Environment.ProcessId;
        _runningProcessNamesProvider = runningProcessNamesProvider ?? ReadProcRunningProcessNames;
        _processNameByPidProvider = processNameByPidProvider ?? ReadProcComm;
        _ancestorPids = ancestorPids is not null
            ? new HashSet<int>(ancestorPids)
            : CollectAncestorPids(_currentPid);
    }

    public bool IsDesktopLocked()
    {
        try
        {
            foreach (string procName in _runningProcessNamesProvider())
            {
                if (SafetyRules.LockScreenProcesses.Contains(procName) ||
                    LinuxLockScreenProcesses.Contains(procName))
                {
                    return true;
                }
            }
        }
        catch
        {
            // Ignore /proc enumeration failures
        }
        return false;
    }

    public bool IsProcessBlocked(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return false;
        if (LinuxLockScreenProcesses.Contains(processName.Trim())) return true;
        return SafetyRules.IsProcessBlocked(processName);
    }

    public bool IsWindowBlocked(string? processName, string? className, string? title, int processId = 0)
    {
        if (processId != 0 && (processId == _currentPid || _ancestorPids.Contains(processId)))
        {
            return true;
        }

        string? resolvedProc = processName;
        if (string.IsNullOrWhiteSpace(resolvedProc) && processId > 0)
        {
            resolvedProc = _processNameByPidProvider(processId);
        }

        if (IsProcessBlocked(resolvedProc)) return true;
        if (IsProcessBlocked(className)) return true;

        return SafetyRules.IsWindowBlocked(resolvedProc, className, title, processId, _currentPid);
    }

    public void ValidateTargetWindow(WindowDetails window)
    {
        if (IsDesktopLocked())
        {
            throw new SafetyViolationException("Blocked by SafetyGuard: The Linux desktop session is currently locked.");
        }

        if (IsWindowBlocked(window.ProcessName, window.ClassName, window.Title, window.ProcessId))
        {
            throw new SafetyViolationException(
                $"Blocked by SafetyGuard: Interacting with '{window.App}' ('{window.Title}') is prohibited (terminals, lockscreens, polkit/auth prompts, password managers, and host UIs are blocked).");
        }
    }

    public void ValidateLaunchTarget(string appIdOrPath)
    {
        if (IsDesktopLocked())
        {
            throw new SafetyViolationException("Blocked by SafetyGuard: The Linux desktop session is currently locked.");
        }

        SafetyRules.ValidateLaunchTarget(appIdOrPath);
    }

    public void ValidateKeyChord(string keyChord)
    {
        SafetyRules.ValidateKeyChord(keyChord);
    }

    public static string? ReadProcComm(int pid)
    {
        if (pid <= 0) return null;
        try
        {
            string commPath = $"/proc/{pid}/comm";
            if (File.Exists(commPath))
            {
                return File.ReadAllText(commPath).Trim();
            }
        }
        catch
        {
            // Process may have exited or be inaccessible
        }
        return null;
    }

    private static IEnumerable<string> ReadProcRunningProcessNames()
    {
        if (!Directory.Exists("/proc"))
        {
            yield break;
        }

        IEnumerable<string> dirs;
        try
        {
            dirs = Directory.EnumerateDirectories("/proc");
        }
        catch
        {
            yield break;
        }

        foreach (string dir in dirs)
        {
            string name = Path.GetFileName(dir);
            if (!int.TryParse(name, out int pid) || pid <= 0) continue;
            string? comm = ReadProcComm(pid);
            if (!string.IsNullOrWhiteSpace(comm))
            {
                yield return comm;
            }
        }
    }

    private static HashSet<int> CollectAncestorPids(int startPid)
    {
        var result = new HashSet<int>();
        if (!Directory.Exists("/proc")) return result;

        int current = startPid;
        for (int depth = 0; depth < 16 && current > 1; depth++)
        {
            int parent = ReadParentPid(current);
            if (parent <= 1 || parent == current || !result.Add(parent))
            {
                break;
            }
            current = parent;
        }
        return result;
    }

    private static int ReadParentPid(int pid)
    {
        try
        {
            string statPath = $"/proc/{pid}/stat";
            if (!File.Exists(statPath)) return 0;
            string content = File.ReadAllText(statPath);
            int closeParen = content.LastIndexOf(')');
            if (closeParen < 0 || closeParen + 2 >= content.Length) return 0;

            // Fields after ") ": state ppid pgrp ...
            string[] fields = content[(closeParen + 2)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length >= 2 && int.TryParse(fields[1], out int ppid))
            {
                return ppid;
            }
        }
        catch
        {
            // Ignore unreadable /proc/<pid>/stat
        }
        return 0;
    }
}
