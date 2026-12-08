using System.Buffers.Binary;
using System.Globalization;
using System.Text.Json;
using ComputerUse.Core.Abstractions;
using ComputerUse.Core.Models;
using LinuxComputerUse.McpServer.Linux;

namespace LinuxComputerUse.McpServer.Hyprland;

public sealed record HyprlandMonitor(
    int Id,
    string Name,
    int X,
    int Y,
    int Width,
    int Height,
    double Scale,
    bool Focused
);

public sealed class HyprlandCaptureService : IWindowCaptureService
{
    public async Task<CapturedImage> CaptureWindowAsync(WindowDetails window, CancellationToken ct = default)
    {
        ProcessRunner.EnsureToolAvailable("grim", "capturing Hyprland window screenshots");

        double monitorScale = 1.0;
        if (ProcessRunner.IsToolAvailable("hyprctl"))
        {
            try
            {
                var monRes = ProcessRunner.Run("hyprctl", ["-j", "monitors"], timeoutMs: 4000);
                if (monRes.ExitCode == 0)
                {
                    var monitors = ParseMonitorsJson(monRes.Stdout);
                    var matched = FindMonitorForWindow(monitors, window);
                    if (matched is not null && matched.Scale > 0)
                    {
                        monitorScale = matched.Scale;
                    }
                }
            }
            catch
            {
                // Fall back to default scale 1.0
            }
        }

        int width = Math.Max(1, window.Width);
        int height = Math.Max(1, window.Height);
        string geometry = string.Format(
            CultureInfo.InvariantCulture,
            "{0},{1} {2}x{3}",
            window.Left,
            window.Top,
            width,
            height);

        var result = await ProcessRunner.RunBytesAsync("grim", ["-g", geometry, "-"], timeoutMs: 15_000, ct: ct).ConfigureAwait(false);
        if (result.ExitCode != 0 || result.StdoutBytes.Length == 0)
        {
            throw new InvalidOperationException($"grim capture failed for geometry '{geometry}' (exit {result.ExitCode}): {result.Stderr.Trim()}");
        }

        var (imgWidth, imgHeight) = ReadPngDimensions(result.StdoutBytes, width, height);
        double scaleX = imgWidth > 0 ? (double)width / imgWidth : 1.0;
        double scaleY = imgHeight > 0 ? (double)height / imgHeight : 1.0;
        uint dpi = (uint)Math.Max(96, Math.Round(96.0 * monitorScale));

        string screenshotId = $"shot_{Guid.NewGuid():N}"[..17];
        var metadata = new ScreenshotMetadata(
            Id: screenshotId,
            Width: imgWidth,
            Height: imgHeight,
            OriginX: window.Left,
            OriginY: window.Top,
            Dpi: dpi,
            CaptureMethod: "HyprlandGrim",
            ZIndex: 0
        );

        return new CapturedImage(metadata, result.StdoutBytes, scaleX, scaleY);
    }

    public static List<HyprlandMonitor> ParseMonitorsJson(string json)
    {
        var list = new List<HyprlandMonitor>();
        if (string.IsNullOrWhiteSpace(json)) return list;

        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;

        foreach (var el in doc.RootElement.EnumerateArray())
        {
            int id = el.TryGetProperty("id", out var idProp) && idProp.TryGetInt32(out int i) ? i : 0;
            string name = el.TryGetProperty("name", out var nameProp) ? nameProp.GetString() ?? string.Empty : string.Empty;
            int x = el.TryGetProperty("x", out var xProp) && xProp.TryGetInt32(out int xv) ? xv : 0;
            int y = el.TryGetProperty("y", out var yProp) && yProp.TryGetInt32(out int yv) ? yv : 0;
            int width = el.TryGetProperty("width", out var wProp) && wProp.TryGetInt32(out int wv) ? wv : 0;
            int height = el.TryGetProperty("height", out var hProp) && hProp.TryGetInt32(out int hv) ? hv : 0;
            double scale = el.TryGetProperty("scale", out var sProp) && sProp.TryGetDouble(out double sv) && sv > 0 ? sv : 1.0;
            bool focused = el.TryGetProperty("focused", out var fProp) && fProp.ValueKind == JsonValueKind.True;

            list.Add(new HyprlandMonitor(id, name, x, y, width, height, scale, focused));
        }

        return list;
    }

    public static HyprlandMonitor? FindMonitorForWindow(IReadOnlyList<HyprlandMonitor> monitors, WindowDetails window)
    {
        if (monitors.Count == 0) return null;
        int cx = window.Left + window.Width / 2;
        int cy = window.Top + window.Height / 2;

        foreach (var m in monitors)
        {
            double logicalW = m.Width / Math.Max(0.1, m.Scale);
            double logicalH = m.Height / Math.Max(0.1, m.Scale);
            if (cx >= m.X && cx < m.X + logicalW && cy >= m.Y && cy < m.Y + logicalH)
            {
                return m;
            }
        }

        return monitors.FirstOrDefault(m => m.Focused) ?? monitors[0];
    }

    public static (int Width, int Height) ReadPngDimensions(byte[] pngBytes, int fallbackWidth, int fallbackHeight)
    {
        // Standard PNG signature (8 bytes) + IHDR length (4) + "IHDR" (4) + width (4 BE) + height (4 BE)
        if (pngBytes.Length >= 24 &&
            pngBytes[0] == 0x89 && pngBytes[1] == 0x50 && pngBytes[2] == 0x4E && pngBytes[3] == 0x47 &&
            pngBytes[12] == (byte)'I' && pngBytes[13] == (byte)'H' && pngBytes[14] == (byte)'D' && pngBytes[15] == (byte)'R')
        {
            int w = BinaryPrimitives.ReadInt32BigEndian(pngBytes.AsSpan(16, 4));
            int h = BinaryPrimitives.ReadInt32BigEndian(pngBytes.AsSpan(20, 4));
            if (w > 0 && h > 0)
            {
                return (w, h);
            }
        }
        return (fallbackWidth, fallbackHeight);
    }
}
