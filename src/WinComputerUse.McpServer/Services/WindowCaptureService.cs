using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using ComputerUse.Core.Abstractions;
using ComputerUse.Core.Models;
using WinComputerUse.McpServer.Native;
using WinRT;

namespace WinComputerUse.McpServer.Services;

public sealed class WindowCaptureService : IWindowCaptureService
{
    private const int MaxDimension = 1920;

    public async Task<CapturedImage> CaptureWindowAsync(WindowDetails window, CancellationToken ct = default)
    {
        nint hWnd = new(window.Id);
        byte[]? pngBytes = null;
        int rawWidth = window.Width;
        int rawHeight = window.Height;
        string method = "Windows.Graphics.Capture";

        try
        {
            var wgc = await TryCaptureWithWgcAsync(hWnd, ct).ConfigureAwait(false);
            if (wgc != null)
            {
                pngBytes = wgc.Value.PngBytes;
                rawWidth = wgc.Value.Width;
                rawHeight = wgc.Value.Height;
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[WindowCaptureService] WGC fallback to PrintWindow: {ex.Message}");
        }

        if (pngBytes == null)
        {
            method = "PrintWindow";
            var pw = CaptureWithPrintWindow(hWnd, window.Width, window.Height);
            pngBytes = pw.PngBytes;
            rawWidth = pw.Width;
            rawHeight = pw.Height;
        }

        // Downscale if larger than MaxDimension while keeping exact coordinate mapping
        (byte[] finalPng, int outW, int outH) = ResizeIfNeeded(pngBytes, rawWidth, rawHeight);

        double scaleX = outW > 0 ? (double)window.Width / outW : 1.0;
        double scaleY = outH > 0 ? (double)window.Height / outH : 1.0;

        string screenshotId = $"shot_{window.Id}_{Guid.NewGuid():N}";
        var meta = new ScreenshotMetadata(
            Id: screenshotId,
            Width: outW,
            Height: outH,
            OriginX: window.Left,
            OriginY: window.Top,
            Dpi: window.Dpi,
            CaptureMethod: method,
            ZIndex: 0
        );

        return new CapturedImage(meta, finalPng, scaleX, scaleY);
    }

    private static async Task<(byte[] PngBytes, int Width, int Height)?> TryCaptureWithWgcAsync(nint hWnd, CancellationToken ct)
    {
        if (!GraphicsCaptureSession.IsSupported()) return null;

        GraphicsCaptureItem? item = CreateCaptureItemForWindow(hWnd);
        if (item == null || item.Size.Width <= 0 || item.Size.Height <= 0) return null;

        using var deviceHolder = CreateDirect3DDevice();
        if (deviceHolder.Device == null) return null;

        using var framePool = Direct3D11CaptureFramePool.CreateFreeThreaded(
            deviceHolder.Device,
            DirectXPixelFormat.B8G8R8A8UIntNormalized,
            1,
            item.Size);

        using var session = framePool.CreateCaptureSession(item);
        session.IsCursorCaptureEnabled = false;

        var tcs = new TaskCompletionSource<Direct3D11CaptureFrame?>(TaskCreationOptions.RunContinuationsAsynchronously);
        framePool.FrameArrived += (sender, _) =>
        {
            var frame = sender.TryGetNextFrame();
            if (frame != null && !tcs.TrySetResult(frame))
            {
                frame.Dispose();
            }
        };

        session.StartCapture();

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromMilliseconds(1500));
        using var reg = timeoutCts.Token.Register(() => tcs.TrySetResult(null));

        using var capturedFrame = await tcs.Task.ConfigureAwait(false);
        if (capturedFrame == null) return null;

        using var softwareBitmap = await SoftwareBitmap.CreateCopyFromSurfaceAsync(capturedFrame.Surface).AsTask(ct).ConfigureAwait(false);
        using var stream = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream).AsTask(ct).ConfigureAwait(false);
        encoder.SetSoftwareBitmap(softwareBitmap);
        await encoder.FlushAsync().AsTask(ct).ConfigureAwait(false);

        stream.Seek(0);
        var bytes = new byte[stream.Size];
        using var reader = new DataReader(stream);
        await reader.LoadAsync((uint)stream.Size).AsTask(ct).ConfigureAwait(false);
        reader.ReadBytes(bytes);

        return (bytes, softwareBitmap.PixelWidth, softwareBitmap.PixelHeight);
    }

    private static GraphicsCaptureItem? CreateCaptureItemForWindow(nint hWnd)
    {
        var factory = GraphicsCaptureItem.As<NativeMethods.IGraphicsCaptureItemInterop>();
        var iid = NativeMethods.GraphicsCaptureItemIid;
        nint itemPtr = factory.CreateForWindow(hWnd, ref iid);
        if (itemPtr == nint.Zero) return null;
        try
        {
            return MarshalInterface<GraphicsCaptureItem>.FromAbi(itemPtr);
        }
        finally
        {
            Marshal.Release(itemPtr);
        }
    }

    private sealed class D3DDeviceHolder : IDisposable
    {
        public IDirect3DDevice? Device { get; init; }
        public nint D3DDevicePtr { get; init; }
        public nint ContextPtr { get; init; }
        public nint DxgiDevicePtr { get; init; }

        public void Dispose()
        {
            Device?.Dispose();
            if (DxgiDevicePtr != nint.Zero) Marshal.Release(DxgiDevicePtr);
            if (ContextPtr != nint.Zero) Marshal.Release(ContextPtr);
            if (D3DDevicePtr != nint.Zero) Marshal.Release(D3DDevicePtr);
        }
    }

    private static D3DDeviceHolder CreateDirect3DDevice()
    {
        const int D3D_DRIVER_TYPE_HARDWARE = 1;
        const uint D3D11_CREATE_DEVICE_BGRA_SUPPORT = 0x20;
        const uint D3D11_SDK_VERSION = 7;

        int hr = NativeMethods.D3D11CreateDevice(
            nint.Zero,
            D3D_DRIVER_TYPE_HARDWARE,
            nint.Zero,
            D3D11_CREATE_DEVICE_BGRA_SUPPORT,
            nint.Zero,
            0,
            D3D11_SDK_VERSION,
            out nint d3dDevice,
            out _,
            out nint context);

        if (hr < 0 || d3dDevice == nint.Zero)
        {
            return new D3DDeviceHolder();
        }

        var dxgiIid = NativeMethods.IDXGIDeviceIid;
        hr = Marshal.QueryInterface(d3dDevice, in dxgiIid, out nint dxgiDevice);
        if (hr < 0 || dxgiDevice == nint.Zero)
        {
            Marshal.Release(context);
            Marshal.Release(d3dDevice);
            return new D3DDeviceHolder();
        }

        hr = NativeMethods.CreateDirect3D11DeviceFromDXGIDevice(dxgiDevice, out nint inspectable);
        if (hr < 0 || inspectable == nint.Zero)
        {
            Marshal.Release(dxgiDevice);
            Marshal.Release(context);
            Marshal.Release(d3dDevice);
            return new D3DDeviceHolder();
        }

        try
        {
            var winrtDevice = MarshalInterface<IDirect3DDevice>.FromAbi(inspectable);
            return new D3DDeviceHolder
            {
                Device = winrtDevice,
                D3DDevicePtr = d3dDevice,
                ContextPtr = context,
                DxgiDevicePtr = dxgiDevice
            };
        }
        finally
        {
            Marshal.Release(inspectable);
        }
    }

    private static (byte[] PngBytes, int Width, int Height) CaptureWithPrintWindow(nint hWnd, int width, int height)
    {
        int w = Math.Max(1, width);
        int h = Math.Max(1, height);

        using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            nint hdc = g.GetHdc();
            try
            {
                bool ok = NativeMethods.PrintWindow(hWnd, hdc, NativeMethods.PW_RENDERFULLCONTENT);
                if (!ok)
                {
                    NativeMethods.PrintWindow(hWnd, hdc, 0);
                }
            }
            finally
            {
                g.ReleaseHdc(hdc);
            }
        }

        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        return (ms.ToArray(), w, h);
    }

    private static (byte[] PngBytes, int Width, int Height) ResizeIfNeeded(byte[] pngBytes, int width, int height)
    {
        if (width <= MaxDimension && height <= MaxDimension)
        {
            return (pngBytes, width, height);
        }

        double ratio = Math.Min((double)MaxDimension / width, (double)MaxDimension / height);
        int newW = Math.Max(1, (int)Math.Round(width * ratio));
        int newH = Math.Max(1, (int)Math.Round(height * ratio));

        using var srcStream = new MemoryStream(pngBytes);
        using var src = new Bitmap(srcStream);
        using var dst = new Bitmap(newW, newH, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(dst))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(src, 0, 0, newW, newH);
        }

        using var outStream = new MemoryStream();
        dst.Save(outStream, ImageFormat.Png);
        return (outStream.ToArray(), newW, newH);
    }
}
