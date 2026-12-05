using System.Diagnostics;
using System.IO;
using WinComputerUse.McpServer.Models;
using WinComputerUse.McpServer.Native;

namespace WinComputerUse.McpServer.Safety;

public sealed class SafetyViolationException : Exception
{
    public SafetyViolationException(string message) : base(message) { }
}

public sealed class UserCancelledException : Exception
{
    public UserCancelledException(string message = "USER_CANCELLED: The user pressed Escape to cancel computer use. Stop issuing further app input and inform the user.")
        : base(message) { }
}

public sealed class SafetyGuard
{
    private static readonly HashSet<string> BlockedProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        // Terminals & shells
        "WindowsTerminal", "wt", "cmd", "powershell", "pwsh", "conhost",
        "OpenConsole", "mintty", "alacritty", "wezterm-gui", "hyper", "bash", "wsl",
        // Security, UAC, auth, lock screen, Task Manager
        "LockApp", "consent", "CredentialUIBroker", "SecHealthUI", "Taskmgr",
        "mmc", "regedit", "UserAccountControlSettings", "WindowsSecurity",
        // Password managers
        "1Password", "Bitwarden", "KeePass", "KeePassXC", "Dashlane", "LastPass", "Enpass", "NordPass",
        // Host self-loop protection
        "Antigravity", "WinComputerUse.McpServer"
    };

    private static readonly HashSet<string> ForbiddenKeyTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "win", "lwin", "rwin", "windows", "meta", "meta_l", "meta_r",
        "super", "super_l", "super_r", "cmd", "command", "os", "os_l", "os_r"
    };

    private static readonly string[] BlockedTitleSubstrings =
    {
        "Windows Security",
        "User Account Control",
        "Credential Manager",
        "Sign in to",
        "1Password",
        "Bitwarden",
        "KeePass"
    };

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
            return string.Equals(proc.ProcessName, "LockApp", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public bool IsProcessBlocked(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return false;
        var clean = Path.GetFileNameWithoutExtension(processName.Trim());
        return BlockedProcesses.Contains(clean);
    }

    public bool IsWindowBlocked(string? processName, string? className, string? title, int processId = 0)
    {
        if (processId != 0 && processId == _currentPid) return true;
        if (IsProcessBlocked(processName)) return true;

        // Block Windows Run dialog (#32770 owned by explorer.exe with title "Run")
        if (string.Equals(processName, "explorer", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(className, "#32770", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(title?.Trim(), "Run", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(title))
        {
            foreach (var token in BlockedTitleSubstrings)
            {
                if (title.Contains(token, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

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

    public void ValidateLaunchTarget(string appIdOrPath)
    {
        if (string.IsNullOrWhiteSpace(appIdOrPath))
        {
            throw new SafetyViolationException("Launch target cannot be empty.");
        }

        var trimmed = appIdOrPath.Trim().Trim('"');
        var fileName = Path.GetFileNameWithoutExtension(trimmed);
        if (IsProcessBlocked(fileName) || IsProcessBlocked(trimmed))
        {
            throw new SafetyViolationException(
                $"Blocked by SafetyGuard: Launching '{appIdOrPath}' is prohibited (terminals, security tools, password managers, and host UIs are blocked).");
        }

        var ext = Path.GetExtension(trimmed);
        if (ext.Equals(".bat", StringComparison.OrdinalIgnoreCase) ||
            ext.Equals(".cmd", StringComparison.OrdinalIgnoreCase) ||
            ext.Equals(".ps1", StringComparison.OrdinalIgnoreCase) ||
            ext.Equals(".vbs", StringComparison.OrdinalIgnoreCase))
        {
            throw new SafetyViolationException(
                $"Blocked by SafetyGuard: Launching script file '{appIdOrPath}' via Computer Use is prohibited.");
        }
    }

    public void ValidateKeyChord(string keyChord)
    {
        if (string.IsNullOrWhiteSpace(keyChord))
        {
            throw new SafetyViolationException("Key chord cannot be empty.");
        }

        var parts = keyChord.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        bool hasCtrl = false;
        bool hasAlt = false;
        bool hasDel = false;

        foreach (var part in parts)
        {
            if (ForbiddenKeyTokens.Contains(part))
            {
                throw new SafetyViolationException(
                    $"Blocked by SafetyGuard: Key '{part}' in chord '{keyChord}' is prohibited (Windows/Meta/Super keys are blocked).");
            }

            if (part.Equals("ctrl", StringComparison.OrdinalIgnoreCase) ||
                part.Equals("control", StringComparison.OrdinalIgnoreCase) ||
                part.Equals("control_l", StringComparison.OrdinalIgnoreCase) ||
                part.Equals("control_r", StringComparison.OrdinalIgnoreCase))
            {
                hasCtrl = true;
            }
            else if (part.Equals("alt", StringComparison.OrdinalIgnoreCase) ||
                     part.Equals("alt_l", StringComparison.OrdinalIgnoreCase) ||
                     part.Equals("alt_r", StringComparison.OrdinalIgnoreCase))
            {
                hasAlt = true;
            }
            else if (part.Equals("delete", StringComparison.OrdinalIgnoreCase) ||
                     part.Equals("del", StringComparison.OrdinalIgnoreCase))
            {
                hasDel = true;
            }
        }

        if (hasCtrl && hasAlt && hasDel)
        {
            throw new SafetyViolationException("Blocked by SafetyGuard: Ctrl+Alt+Delete is prohibited.");
        }
    }
}
