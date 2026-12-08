using System.Globalization;
using ComputerUse.Core.Abstractions;
using ComputerUse.Core.Models;
using LinuxComputerUse.McpServer.Hyprland;
using LinuxComputerUse.McpServer.Linux;

namespace LinuxComputerUse.McpServer.X11;

public sealed class X11CaptureService : IWindowCaptureService
{
    public async Task<CapturedImage> CaptureWindowAsync(WindowDetails window, CancellationToken ct = default)
    {
        string wid = window.Id.ToString(CultureInfo.InvariantCulture);
        byte[] pngBytes;
        string captureMethod;

        if (ProcessRunner.IsToolAvailable("maim"))
        {
            var res = await ProcessRunner.RunBytesAsync("maim", ["-i", wid, "-u"], timeoutMs: 15_000, ct: ct).ConfigureAwait(false);
            if (res.ExitCode == 0 && res.StdoutBytes.Length > 0)
            {
                pngBytes = res.StdoutBytes;
                captureMethod = "X11Maim";
            }
            else if (ProcessRunner.IsToolAvailable("import"))
            {
                (pngBytes, captureMethod) = await CaptureWithImportAsync(wid, ct).ConfigureAwait(false);
            }
            else
            {
                throw new InvalidOperationException($"maim capture failed for window {wid} (exit {res.ExitCode}): {res.Stderr.Trim()}");
            }
        }
        else if (ProcessRunner.IsToolAvailable("import"))
        {
            (pngBytes, captureMethod) = await CaptureWithImportAsync(wid, ct).ConfigureAwait(false);
        }
        else
        {
            throw new InvalidOperationException(ProcessRunner.FormatMissingToolMessage("maim", "capturing X11 window screenshots (or install ImageMagick `import`)"));
        }

        int fallbackW = Math.Max(1, window.Width);
        int fallbackH = Math.Max(1, window.Height);
        var (imgWidth, imgHeight) = HyprlandCaptureService.ReadPngDimensions(pngBytes, fallbackW, fallbackH);
        double scaleX = imgWidth > 0 ? (double)fallbackW / imgWidth : 1.0;
        double scaleY = imgHeight > 0 ? (double)fallbackH / imgHeight : 1.0;

        string screenshotId = $"shot_{Guid.NewGuid():N}"[..17];
        var metadata = new ScreenshotMetadata(
            Id: screenshotId,
            Width: imgWidth,
            Height: imgHeight,
            OriginX: window.Left,
            OriginY: window.Top,
            Dpi: window.Dpi > 0 ? window.Dpi : 96,
            CaptureMethod: captureMethod,
            ZIndex: 0
        );

        return new CapturedImage(metadata, pngBytes, scaleX, scaleY);
    }

    private static async Task<(byte[] Bytes, string Method)> CaptureWithImportAsync(string wid, CancellationToken ct)
    {
        var res = await ProcessRunner.RunBytesAsync("import", ["-window", wid, "png:-"], timeoutMs: 15_000, ct: ct).ConfigureAwait(false);
        if (res.ExitCode != 0 || res.StdoutBytes.Length == 0)
        {
            throw new InvalidOperationException($"ImageMagick import capture failed for window {wid} (exit {res.ExitCode}): {res.Stderr.Trim()}");
        }
        return (res.StdoutBytes, "X11Import");
    }
}
