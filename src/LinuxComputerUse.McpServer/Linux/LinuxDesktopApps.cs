using ComputerUse.Core.Abstractions;
using ComputerUse.Core.Models;

namespace LinuxComputerUse.McpServer.Linux;

public sealed record DesktopAppEntry(
    string DesktopId,
    string Name,
    string Exec,
    string? StartupWmClass,
    bool NoDisplay,
    bool Hidden,
    bool Terminal
);

public static class LinuxDesktopApps
{
    public static List<DesktopAppEntry> DiscoverInstalledApps(ISafetyGuard? safety = null)
    {
        var dirs = new List<string> { "/usr/share/applications" };
        string? home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(home))
        {
            dirs.Add(Path.Combine(home, ".local", "share", "applications"));
        }

        string? xdgDataDirs = Environment.GetEnvironmentVariable("XDG_DATA_DIRS");
        if (!string.IsNullOrWhiteSpace(xdgDataDirs))
        {
            foreach (string d in xdgDataDirs.Split(':', StringSplitOptions.RemoveEmptyEntries))
            {
                string appDir = Path.Combine(d, "applications");
                if (!dirs.Contains(appDir, StringComparer.Ordinal))
                {
                    dirs.Add(appDir);
                }
            }
        }

        var byId = new Dictionary<string, DesktopAppEntry>(StringComparer.OrdinalIgnoreCase);

        foreach (string dir in dirs)
        {
            if (!Directory.Exists(dir)) continue;
            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(dir, "*.desktop", SearchOption.TopDirectoryOnly);
            }
            catch
            {
                continue;
            }

            foreach (string file in files)
            {
                try
                {
                    string desktopId = Path.GetFileNameWithoutExtension(file);
                    string content = File.ReadAllText(file);
                    var entry = ParseDesktopEntry(content, desktopId);
                    if (entry is null || entry.NoDisplay || entry.Hidden || entry.Terminal)
                    {
                        continue;
                    }

                    string execBinary = ExtractExecBinary(entry.Exec);
                    if (safety is not null &&
                        (safety.IsProcessBlocked(execBinary) ||
                         safety.IsProcessBlocked(entry.DesktopId) ||
                         safety.IsProcessBlocked(entry.StartupWmClass)))
                    {
                        continue;
                    }

                    byId[entry.DesktopId] = entry;
                }
                catch
                {
                    // Skip unreadable .desktop files
                }
            }
        }

        return byId.Values.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static DesktopAppEntry? ParseDesktopEntry(string content, string desktopId)
    {
        if (string.IsNullOrWhiteSpace(content)) return null;

        bool inDesktopEntry = false;
        string? type = null;
        string? name = null;
        string? exec = null;
        string? wmClass = null;
        bool noDisplay = false;
        bool hidden = false;
        bool terminal = false;

        using var reader = new StringReader(content);
        string? rawLine;
        while ((rawLine = reader.ReadLine()) is not null)
        {
            string line = rawLine.Trim();
            if (line.Length == 0 || line[0] == '#') continue;

            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                if (inDesktopEntry) break;
                inDesktopEntry = string.Equals(line, "[Desktop Entry]", StringComparison.Ordinal);
                continue;
            }

            if (!inDesktopEntry) continue;

            int eq = line.IndexOf('=');
            if (eq <= 0) continue;

            string key = line[..eq].Trim();
            string val = line[(eq + 1)..].Trim();

            switch (key)
            {
                case "Type":
                    type = val;
                    break;
                case "Name":
                    name ??= val;
                    break;
                case "Exec":
                    exec = val;
                    break;
                case "StartupWMClass":
                    wmClass = val;
                    break;
                case "NoDisplay":
                    noDisplay = val.Equals("true", StringComparison.OrdinalIgnoreCase);
                    break;
                case "Hidden":
                    hidden = val.Equals("true", StringComparison.OrdinalIgnoreCase);
                    break;
                case "Terminal":
                    terminal = val.Equals("true", StringComparison.OrdinalIgnoreCase);
                    break;
            }
        }

        if (!string.Equals(type, "Application", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(exec))
        {
            return null;
        }

        return new DesktopAppEntry(desktopId, name, exec, wmClass, noDisplay, hidden, terminal);
    }

    public static List<AppInfo> BuildAppList(List<WindowRef> runningWindows, ISafetyGuard? safety = null)
    {
        var map = new Dictionary<string, AppInfo>(StringComparer.OrdinalIgnoreCase);

        foreach (var w in runningWindows)
        {
            string key = string.IsNullOrWhiteSpace(w.App) ? "unknown" : w.App;
            if (!map.TryGetValue(key, out var info))
            {
                info = new AppInfo(key, key, true, new List<WindowRef>());
                map[key] = info;
            }
            info.Windows.Add(w);
        }

        foreach (var entry in DiscoverInstalledApps(safety))
        {
            string matchKey = entry.StartupWmClass ?? entry.DesktopId;
            if (map.ContainsKey(matchKey) || map.ContainsKey(entry.DesktopId))
            {
                continue;
            }

            map[entry.DesktopId] = new AppInfo(entry.DesktopId, entry.Name, false, new List<WindowRef>());
        }

        return map.Values
            .OrderByDescending(a => a.IsRunning)
            .ThenBy(a => a.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static void Launch(string appIdOrPath, ISafetyGuard safety, bool preferHyprctl)
    {
        safety.ValidateLaunchTarget(appIdOrPath);

        string target = appIdOrPath.Trim();
        var installed = DiscoverInstalledApps(safety);
        var match = installed.FirstOrDefault(e =>
            e.DesktopId.Equals(target, StringComparison.OrdinalIgnoreCase) ||
            e.Name.Equals(target, StringComparison.OrdinalIgnoreCase) ||
            (!string.IsNullOrWhiteSpace(e.StartupWmClass) && e.StartupWmClass.Equals(target, StringComparison.OrdinalIgnoreCase)));

        if (match is not null)
        {
            if (ProcessRunner.IsToolAvailable("gtk-launch"))
            {
                ProcessRunner.StartDetached("gtk-launch", [match.DesktopId]);
                return;
            }

            string cleanCmd = StripDesktopFieldCodes(match.Exec);
            if (preferHyprctl && ProcessRunner.IsToolAvailable("hyprctl"))
            {
                var res = ProcessRunner.Run("hyprctl", ["dispatch", "exec", cleanCmd]);
                if (res.ExitCode == 0) return;
            }

            var tokens = SplitCommandTokens(cleanCmd);
            if (tokens.Count > 0)
            {
                ProcessRunner.StartDetached(tokens[0], tokens.Skip(1).ToList());
                return;
            }
        }

        if (preferHyprctl && ProcessRunner.IsToolAvailable("hyprctl"))
        {
            var res = ProcessRunner.Run("hyprctl", ["dispatch", "exec", target]);
            if (res.ExitCode == 0) return;
        }

        if (ProcessRunner.IsToolAvailable("gtk-launch") && !target.Contains('/') && !target.Contains(' '))
        {
            var res = ProcessRunner.Run("gtk-launch", [target], timeoutMs: 5000);
            if (res.ExitCode == 0) return;
        }

        var directTokens = SplitCommandTokens(target);
        if (directTokens.Count == 0)
        {
            throw new InvalidOperationException($"Cannot launch empty command '{appIdOrPath}'.");
        }

        ProcessRunner.StartDetached(directTokens[0], directTokens.Skip(1).ToList());
    }

    public static string ExtractExecBinary(string execLine)
    {
        var tokens = SplitCommandTokens(StripDesktopFieldCodes(execLine));
        foreach (string token in tokens)
        {
            if (token == "env" || token.Contains('=')) continue;
            return Path.GetFileName(token);
        }
        return string.Empty;
    }

    public static string StripDesktopFieldCodes(string execLine)
    {
        if (string.IsNullOrWhiteSpace(execLine)) return string.Empty;
        var tokens = SplitCommandTokens(execLine);
        var kept = new List<string>(tokens.Count);
        foreach (string tok in tokens)
        {
            if (tok.Length == 2 && tok[0] == '%' && char.IsLetter(tok[1]))
            {
                continue;
            }
            kept.Add(tok);
        }
        return string.Join(' ', kept);
    }

    private static List<string> SplitCommandTokens(string command)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(command)) return result;

        var current = new System.Text.StringBuilder();
        char? quote = null;
        for (int i = 0; i < command.Length; i++)
        {
            char c = command[i];
            if (quote.HasValue)
            {
                if (c == quote.Value)
                {
                    quote = null;
                }
                else
                {
                    current.Append(c);
                }
            }
            else if (c is '"' or '\'')
            {
                quote = c;
            }
            else if (char.IsWhiteSpace(c))
            {
                if (current.Length > 0)
                {
                    result.Add(current.ToString());
                    current.Clear();
                }
            }
            else
            {
                current.Append(c);
            }
        }

        if (current.Length > 0)
        {
            result.Add(current.ToString());
        }

        return result;
    }
}
