using ComputerUse.Core.Models;

namespace ComputerUse.Core.Safety;

public static class SafetyRules
{
    public static readonly IReadOnlySet<string> BlockedProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        // Windows terminals & shells
        "WindowsTerminal", "wt", "cmd", "powershell", "pwsh", "conhost",
        "OpenConsole", "mintty", "hyper", "bash", "wsl",
        // Linux terminals & shells
        "alacritty", "wezterm", "wezterm-gui", "kitty", "foot", "ghostty",
        "gnome-terminal", "gnome-terminal-server", "konsole", "xterm", "uxterm",
        "urxvt", "rxvt", "tilix", "terminator", "xfce4-terminal", "mate-terminal",
        "st", "sakura", "guake", "yakuake", "zsh", "sh", "fish",
        // Windows security, UAC, auth, lock screen, Task Manager
        "LockApp", "consent", "CredentialUIBroker", "SecHealthUI", "Taskmgr",
        "mmc", "regedit", "UserAccountControlSettings", "WindowsSecurity",
        // Linux lock screens, polkit, auth & privilege dialogs
        "hyprlock", "swaylock", "i3lock", "gtklock", "xscreensaver", "slock",
        "polkit", "polkit-gnome-authentication-agent-1", "polkit-kde-authentication-agent-1",
        "hyprpolkitagent", "lxpolkit", "mate-polkit", "gcr-prompter",
        "pinentry", "pinentry-gtk-2", "pinentry-qt", "pinentry-gnome3",
        "sudo", "pkexec", "kdesu", "gksu",
        // Password managers (cross-platform)
        "1Password", "Bitwarden", "KeePass", "KeePassXC", "Dashlane", "LastPass", "Enpass", "NordPass",
        // Host self-loop protection
        "Antigravity", "WinComputerUse.McpServer", "LinuxComputerUse.McpServer"
    };

    public static readonly IReadOnlySet<string> LockScreenProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "LockApp", "hyprlock", "swaylock", "i3lock", "gtklock", "xscreensaver", "slock"
    };

    public static readonly IReadOnlySet<string> ForbiddenKeyTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "win", "lwin", "rwin", "windows", "meta", "meta_l", "meta_r",
        "super", "super_l", "super_r", "cmd", "command", "os", "os_l", "os_r"
    };

    public static readonly IReadOnlyList<string> BlockedTitleSubstrings = new[]
    {
        "Windows Security",
        "User Account Control",
        "Credential Manager",
        "Authentication Required",
        "Authenticate",
        "PolicyKit",
        "Sign in to",
        "1Password",
        "Bitwarden",
        "KeePass"
    };

    private static readonly HashSet<string> BlockedScriptExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".bat", ".cmd", ".ps1", ".vbs", ".sh", ".bash", ".zsh"
    };

    public static bool IsProcessBlocked(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return false;
        var trimmed = processName.Trim();
        // Handle both Windows paths and POSIX paths
        int lastSlash = trimmed.LastIndexOfAny(['\\', '/']);
        string filePart = lastSlash >= 0 ? trimmed[(lastSlash + 1)..] : trimmed;
        string clean = filePart.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? filePart[..^4]
            : filePart;
        return BlockedProcesses.Contains(clean) || BlockedProcesses.Contains(filePart);
    }

    public static bool IsWindowBlocked(string? processName, string? className, string? title, int processId = 0, int currentPid = 0)
    {
        if (processId != 0 && currentPid != 0 && processId == currentPid) return true;
        if (IsProcessBlocked(processName)) return true;
        if (IsProcessBlocked(className)) return true;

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

    public static void ValidateLaunchTarget(string appIdOrPath)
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
        if (BlockedScriptExtensions.Contains(ext))
        {
            throw new SafetyViolationException(
                $"Blocked by SafetyGuard: Launching script file '{appIdOrPath}' via Computer Use is prohibited.");
        }
    }

    public static void ValidateKeyChord(string keyChord)
    {
        if (string.IsNullOrWhiteSpace(keyChord))
        {
            throw new SafetyViolationException("Key chord cannot be empty.");
        }

        var parts = keyChord.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        bool hasCtrl = false;
        bool hasAlt = false;
        bool hasDel = false;
        bool hasVtFunctionKey = false;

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
            else if (IsVtFunctionKey(part))
            {
                hasVtFunctionKey = true;
            }
        }

        if (hasCtrl && hasAlt && hasDel)
        {
            throw new SafetyViolationException("Blocked by SafetyGuard: Ctrl+Alt+Delete is prohibited.");
        }

        if (hasCtrl && hasAlt && hasVtFunctionKey)
        {
            throw new SafetyViolationException($"Blocked by SafetyGuard: Virtual terminal switch chord '{keyChord}' (Ctrl+Alt+F1..F12) is prohibited.");
        }
    }

    private static bool IsVtFunctionKey(string token)
    {
        if (token.Length is < 2 or > 3) return false;
        if (token[0] is not ('f' or 'F')) return false;
        return int.TryParse(token.AsSpan(1), out int n) && n is >= 1 and <= 12;
    }
}
