using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;

namespace LinuxComputerUse.McpServer.Linux;

public sealed record ProcessResult(int ExitCode, string Stdout, string Stderr);
public sealed record ProcessBytesResult(int ExitCode, byte[] StdoutBytes, string Stderr);

public static class ProcessRunner
{
    private static readonly ConcurrentDictionary<string, bool> ToolAvailabilityCache = new(StringComparer.Ordinal);

    private static readonly Dictionary<string, (string Arch, string Debian, string Fedora)> InstallHints = new(StringComparer.OrdinalIgnoreCase)
    {
        ["hyprctl"] = ("hyprland", "hyprland", "hyprland"),
        ["grim"] = ("grim", "grim", "grim"),
        ["ydotool"] = ("ydotool", "ydotool", "ydotool"),
        ["wtype"] = ("wtype", "wtype", "wtype"),
        ["wmctrl"] = ("wmctrl", "wmctrl", "wmctrl"),
        ["xdotool"] = ("xdotool", "xdotool", "xdotool"),
        ["xprop"] = ("xorg-xprop", "x11-utils", "xprop"),
        ["maim"] = ("maim", "maim", "maim"),
        ["import"] = ("imagemagick", "imagemagick", "ImageMagick"),
        ["gtk-launch"] = ("gtk3", "libgtk-3-bin", "gtk3"),
        ["python3"] = ("python", "python3", "python3")
    };

    public static bool IsToolAvailable(string toolName)
    {
        if (string.IsNullOrWhiteSpace(toolName)) return false;
        return ToolAvailabilityCache.GetOrAdd(toolName, static name =>
        {
            string? pathEnv = Environment.GetEnvironmentVariable("PATH");
            if (string.IsNullOrWhiteSpace(pathEnv)) return false;

            foreach (string dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                try
                {
                    string candidate = Path.Combine(dir, name);
                    if (File.Exists(candidate))
                    {
                        return true;
                    }
                }
                catch
                {
                    // Ignore inaccessible PATH entries
                }
            }
            return false;
        });
    }

    public static string FormatMissingToolMessage(string toolName, string purpose)
    {
        if (InstallHints.TryGetValue(toolName, out var pkgs))
        {
            return $"Required Linux tool '{toolName}' was not found in PATH (needed for {purpose}). " +
                   $"Install it with: Arch: `sudo pacman -S {pkgs.Arch}` | Debian/Ubuntu: `sudo apt install {pkgs.Debian}` | Fedora: `sudo dnf install {pkgs.Fedora}`.";
        }

        return $"Required Linux tool '{toolName}' was not found in PATH (needed for {purpose}). Please install '{toolName}' and ensure it is in PATH.";
    }

    public static void EnsureToolAvailable(string toolName, string purpose)
    {
        if (!IsToolAvailable(toolName))
        {
            throw new InvalidOperationException(FormatMissingToolMessage(toolName, purpose));
        }
    }

    public static ProcessResult Run(string fileName, IReadOnlyList<string> arguments, int timeoutMs = 10_000, string? stdinText = null)
    {
        using var proc = CreateProcess(fileName, arguments, redirectStdin: stdinText is not null);
        try
        {
            if (!proc.Start())
            {
                throw new InvalidOperationException($"Failed to start '{fileName}'.");
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or FileNotFoundException)
        {
            throw new InvalidOperationException(FormatMissingToolMessage(fileName, "Linux desktop automation"), ex);
        }

        if (stdinText is not null)
        {
            proc.StandardInput.Write(stdinText);
            proc.StandardInput.Close();
        }

        var stdoutTask = proc.StandardOutput.ReadToEndAsync();
        var stderrTask = proc.StandardError.ReadToEndAsync();

        if (!proc.WaitForExit(timeoutMs))
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
            throw new TimeoutException($"Command '{fileName} {string.Join(' ', arguments)}' timed out after {timeoutMs}ms.");
        }

        string stdout = stdoutTask.GetAwaiter().GetResult();
        string stderr = stderrTask.GetAwaiter().GetResult();
        return new ProcessResult(proc.ExitCode, stdout, stderr);
    }

    public static async Task<ProcessBytesResult> RunBytesAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        int timeoutMs = 15_000,
        CancellationToken ct = default)
    {
        using var proc = CreateProcess(fileName, arguments, redirectStdin: false);
        try
        {
            if (!proc.Start())
            {
                throw new InvalidOperationException($"Failed to start '{fileName}'.");
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or FileNotFoundException)
        {
            throw new InvalidOperationException(FormatMissingToolMessage(fileName, "window screenshot capture"), ex);
        }

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linkedCts.CancelAfter(timeoutMs);

        using var ms = new MemoryStream();
        var copyTask = proc.StandardOutput.BaseStream.CopyToAsync(ms, linkedCts.Token);
        var stderrTask = proc.StandardError.ReadToEndAsync(linkedCts.Token);

        try
        {
            await Task.WhenAll(copyTask, stderrTask).ConfigureAwait(false);
            await proc.WaitForExitAsync(linkedCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
            if (ct.IsCancellationRequested) throw;
            throw new TimeoutException($"Command '{fileName}' timed out after {timeoutMs}ms.");
        }

        return new ProcessBytesResult(proc.ExitCode, ms.ToArray(), await stderrTask.ConfigureAwait(false));
    }

    public static void StartDetached(string fileName, IReadOnlyList<string> arguments)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = false,
            RedirectStandardInput = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (string arg in arguments)
        {
            psi.ArgumentList.Add(arg);
        }

        try
        {
            Process.Start(psi);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or FileNotFoundException)
        {
            throw new InvalidOperationException(FormatMissingToolMessage(fileName, "launching desktop applications"), ex);
        }
    }

    private static Process CreateProcess(string fileName, IReadOnlyList<string> arguments, bool redirectStdin)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = false,
            RedirectStandardInput = redirectStdin,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            CreateNoWindow = true
        };
        foreach (string arg in arguments)
        {
            psi.ArgumentList.Add(arg);
        }

        return new Process { StartInfo = psi };
    }
}
