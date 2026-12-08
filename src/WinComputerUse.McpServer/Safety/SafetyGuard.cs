using System.Diagnostics;
using ComputerUse.Core.Abstractions;
using ComputerUse.Core.Models;
using ComputerUse.Core.Safety;
using WinComputerUse.McpServer.Native;

namespace WinComputerUse.McpServer.Safety;

public sealed class SafetyGuard : ISafetyGuard
{
    private readonly int _currentPid = Environment.ProcessId;

    public bool IsDesktopLocked()
    {
        var fg = NativeMethods.GetForegroundWindow();
        if (fg == nint.Zero) return false;
        _ = NativeMethods.GetWindowThreadProcessId(fg, out uint pid);
        if (pid == 0) return false;
        try
        {
            using var proc = Process.GetProcessById((int)pid);
            return SafetyRules.LockScreenProcesses.Contains(proc.ProcessName);
        }
        catch
        {
            return false;
        }
    }

    public bool IsProcessBlocked(string? processName) =>
        SafetyRules.IsProcessBlocked(processName);

    public bool IsWindowBlocked(string? processName, string? className, string? title, int processId = 0) =>
        SafetyRules.IsWindowBlocked(processName, className, title, processId, _currentPid);

    public void ValidateTargetWindow(WindowDetails window)
    {
        if (IsDesktopLocked())
        {
            throw new SafetyViolationException("The Windows desktop is currently locked (LockApp.exe). Ask the user to unlock the desktop before continuing.");
        }

        if (IsWindowBlocked(window.ProcessName, window.ClassName, window.Title, window.ProcessId))
        {
            throw new SafetyViolationException(
                $"Blocked by SafetyGuard: Automating '{window.ProcessName}' (window '{window.Title}') is prohibited by Windows Computer Use safety policy.");
        }
    }

    public void ValidateLaunchTarget(string appIdOrPath) =>
        SafetyRules.ValidateLaunchTarget(appIdOrPath);

    public void ValidateKeyChord(string keyChord) =>
        SafetyRules.ValidateKeyChord(keyChord);
}
