using System.Globalization;
using System.Text.Json;
using ComputerUse.Core.Abstractions;
using ComputerUse.Core.Models;
using LinuxComputerUse.McpServer.Linux;

namespace LinuxComputerUse.McpServer.Hyprland;

public sealed class HyprlandWindowManager : IWindowManager
{
    private readonly ISafetyGuard _safety;

    public HyprlandWindowManager(ISafetyGuard safety)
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
            throw new InvalidOperationException($"Hyprland window 0x{windowId:x} ({windowId}) was not found. Call list_windows to refresh.");
        }

        _safety.ValidateTargetWindow(match);
        return match;
    }

    public void LaunchApp(string appIdOrPath)
    {
        LinuxDesktopApps.Launch(appIdOrPath, _safety, preferHyprctl: true);
    }

    public WindowDetails ActivateWindow(long windowId)
    {
        var details = GetWindowDetails(windowId);
        ProcessRunner.EnsureToolAvailable("hyprctl", "focusing Hyprland windows");

        var res = ProcessRunner.Run("hyprctl", ["dispatch", "focuswindow", $"address:0x{windowId:x}"]);
        if (res.ExitCode != 0)
        {
            throw new InvalidOperationException($"hyprctl focuswindow failed (exit {res.ExitCode}): {res.Stderr.Trim()}");
        }

        Thread.Sleep(60);
        return GetWindowDetails(windowId);
    }

    private List<WindowDetails> GetAllVisibleWindows()
    {
        ProcessRunner.EnsureToolAvailable("hyprctl", "listing Hyprland windows");
        var res = ProcessRunner.Run("hyprctl", ["-j", "clients"]);
        if (res.ExitCode != 0)
        {
            throw new InvalidOperationException($"hyprctl -j clients failed (exit {res.ExitCode}): {res.Stderr.Trim()}");
        }

        return ParseClientsJson(res.Stdout, _safety);
    }

    public static List<WindowDetails> ParseClientsJson(string json, ISafetyGuard? safety = null)
    {
        var list = new List<WindowDetails>();
        if (string.IsNullOrWhiteSpace(json)) return list;

        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;

        foreach (var el in doc.RootElement.EnumerateArray())
        {
            bool mapped = !el.TryGetProperty("mapped", out var mappedProp) || mappedProp.GetBoolean();
            bool hidden = el.TryGetProperty("hidden", out var hiddenProp) && hiddenProp.GetBoolean();
            if (!mapped || hidden) continue;

            string addressStr = el.TryGetProperty("address", out var addrProp) ? addrProp.GetString() ?? string.Empty : string.Empty;
            if (!TryParseHexAddress(addressStr, out long windowId)) continue;

            int pid = el.TryGetProperty("pid", out var pidProp) && pidProp.TryGetInt32(out int p) ? p : 0;
            string wmClass = el.TryGetProperty("class", out var classProp) ? classProp.GetString() ?? string.Empty : string.Empty;
            if (string.IsNullOrWhiteSpace(wmClass) && el.TryGetProperty("initialClass", out var initClassProp))
            {
                wmClass = initClassProp.GetString() ?? string.Empty;
            }

            string title = el.TryGetProperty("title", out var titleProp) ? titleProp.GetString() ?? string.Empty : string.Empty;
            if (string.IsNullOrWhiteSpace(title) && el.TryGetProperty("initialTitle", out var initTitleProp))
            {
                title = initTitleProp.GetString() ?? string.Empty;
            }

            int left = 0, top = 0, width = 0, height = 0;
            if (el.TryGetProperty("at", out var atProp) && atProp.ValueKind == JsonValueKind.Array && atProp.GetArrayLength() >= 2)
            {
                left = atProp[0].GetInt32();
                top = atProp[1].GetInt32();
            }

            if (el.TryGetProperty("size", out var sizeProp) && sizeProp.ValueKind == JsonValueKind.Array && sizeProp.GetArrayLength() >= 2)
            {
                width = sizeProp[0].GetInt32();
                height = sizeProp[1].GetInt32();
            }

            if (width <= 0 || height <= 0) continue;

            string procName = LinuxSafetyGuard.ReadProcComm(pid) ?? wmClass;
            string appName = string.IsNullOrWhiteSpace(wmClass) ? procName : wmClass;

            if (safety is not null && safety.IsWindowBlocked(procName, wmClass, title, pid))
            {
                continue;
            }

            list.Add(new WindowDetails(
                Id: windowId,
                App: string.IsNullOrWhiteSpace(appName) ? "unknown" : appName,
                ProcessName: string.IsNullOrWhiteSpace(procName) ? appName : procName,
                ExecutablePath: null,
                Title: title,
                ClassName: wmClass,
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

    public static bool TryParseHexAddress(string? address, out long value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(address)) return false;
        string trimmed = address.Trim();
        if (trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[2..];
        }
        return long.TryParse(trimmed, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
    }
}
