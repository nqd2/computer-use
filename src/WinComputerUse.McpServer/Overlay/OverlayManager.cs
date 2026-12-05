using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using WinComputerUse.McpServer.Models;
using WinComputerUse.McpServer.Native;

namespace WinComputerUse.McpServer.Overlay;

public sealed class OverlayManager : IOverlayController
{
    private readonly Thread _uiThread;
    private readonly ManualResetEventSlim _ready = new(false);
    private OverlayContext? _ctx;
    private volatile bool _isCancelled;
    private volatile bool _disposed;

    public bool IsCancelled => _isCancelled;

    public OverlayManager()
    {
        _uiThread = new Thread(RunUiThread)
        {
            IsBackground = true,
            Name = "WinComputerUse.OverlayUI"
        };
        _uiThread.SetApartmentState(ApartmentState.STA);
        _uiThread.Start();
        _ready.Wait(TimeSpan.FromSeconds(3));
    }

    public void ShowForWindow(WindowDetails window)
    {
        if (_disposed || _ctx == null) return;
        _ctx.InvokeOnUi(() => _ctx.ShowForBounds(new Rectangle(window.Left, window.Top, window.Width, window.Height)));
    }

    public void UpdateCursorPosition(int screenX, int screenY)
    {
        if (_disposed || _ctx == null) return;
        _ctx.InvokeOnUi(() => _ctx.UpdateCursor(screenX, screenY));
    }

    public void ShowClickRipple(int screenX, int screenY)
    {
        if (_disposed || _ctx == null) return;
        _ctx.InvokeOnUi(() => _ctx.ShowClickRipple(screenX, screenY));
    }

    public void ResetCancellation()
    {
        _isCancelled = false;
    }

    public void Hide()
    {
        if (_disposed || _ctx == null) return;
        _ctx.InvokeOnUi(() => _ctx.HideOverlay());
    }

    private void RunUiThread()
    {
        try
        {
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            _ctx = new OverlayContext(() => _isCancelled = true);
            _ready.Set();
            Application.Run(_ctx);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[OverlayManager] UI thread error: {ex.Message}");
            _ready.Set();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            _ctx?.InvokeOnUi(() =>
            {
                _ctx.Cleanup();
                Application.ExitThread();
            });
        }
        catch { }
        _ready.Dispose();
    }

    private sealed class OverlayContext : ApplicationContext
    {
        private readonly Action _onEscapePressed;
        private readonly BorderOverlayForm _borderForm;
        private readonly PillBannerForm _pillForm;
        private readonly ClickRippleForm _rippleForm;
        private readonly AgentCursorForm _cursorForm;
        private readonly System.Windows.Forms.Timer _idleTimer;
        private readonly NativeMethods.LowLevelKeyboardProc _hookProc;
        private nint _hookHandle = nint.Zero;
        private bool _visible;

        public OverlayContext(Action onEscapePressed)
        {
            _onEscapePressed = onEscapePressed;
            _borderForm = new BorderOverlayForm();
            _pillForm = new PillBannerForm();
            _rippleForm = new ClickRippleForm();
            _cursorForm = new AgentCursorForm();

            // Force handle creation on STA thread and exclude overlays from screen capture
            bool recordable = string.Equals(Environment.GetEnvironmentVariable("WIN_CUA_RECORDABLE_OVERLAY"), "1", StringComparison.OrdinalIgnoreCase);
            if (!recordable)
            {
                NativeMethods.SetWindowDisplayAffinity(_borderForm.Handle, NativeMethods.WDA_EXCLUDEFROMCAPTURE);
                NativeMethods.SetWindowDisplayAffinity(_pillForm.Handle, NativeMethods.WDA_EXCLUDEFROMCAPTURE);
                NativeMethods.SetWindowDisplayAffinity(_rippleForm.Handle, NativeMethods.WDA_EXCLUDEFROMCAPTURE);
                NativeMethods.SetWindowDisplayAffinity(_cursorForm.Handle, NativeMethods.WDA_EXCLUDEFROMCAPTURE);
            }
            else
            {
                _ = _borderForm.Handle;
                _ = _pillForm.Handle;
                _ = _rippleForm.Handle;
                _ = _cursorForm.Handle;
            }

            _hookProc = HookCallback;

            _idleTimer = new System.Windows.Forms.Timer { Interval = 8000 };
            _idleTimer.Tick += (_, _) => HideOverlay();
        }

        public void InvokeOnUi(Action action)
        {
            try
            {
                if (_pillForm.IsDisposed) return;
                if (_pillForm.InvokeRequired)
                {
                    _pillForm.BeginInvoke(action);
                }
                else
                {
                    action();
                }
            }
            catch { }
        }

        public void ShowForBounds(Rectangle bounds)
        {
            _idleTimer.Stop();

            _borderForm.ShowForTargetBounds(bounds);

            _pillForm.UpdateSizeForDpi();
            var screen = Screen.FromRectangle(bounds);
            int pillX = screen.WorkingArea.Left + (screen.WorkingArea.Width - _pillForm.Width) / 2;
            int pillY = screen.WorkingArea.Top + 14;
            _pillForm.Location = new Point(pillX, pillY);
            if (!_pillForm.Visible)
            {
                NativeMethods.ShowWindow(_pillForm.Handle, NativeMethods.SW_SHOWNOACTIVATE);
                _pillForm.Visible = true;
            }

            _visible = true;
            InstallHookIfNeeded();
            _idleTimer.Start();
        }

        public void UpdateCursor(int screenX, int screenY)
        {
            bool wasHidden = !_cursorForm.IsShown;
            _cursorForm.MoveTo(screenX, screenY);
            if (wasHidden)
            {
                // Soft intro ripple + fade away when custom cursor first appears so user can spot it effortlessly
                _rippleForm.TriggerIntroAt(screenX, screenY);
            }
        }

        public void ShowClickRipple(int screenX, int screenY)
        {
            _rippleForm.TriggerClickAt(screenX, screenY);
        }

        public void HideOverlay()
        {
            _idleTimer.Stop();
            _visible = false;
            UninstallHook();
            _borderForm.HideOverlay();
            if (_pillForm.Visible) _pillForm.Hide();
            _rippleForm.HideOverlay();
            _cursorForm.HideOverlay();
        }

        public void Cleanup()
        {
            HideOverlay();
            _idleTimer.Dispose();
            _borderForm.Dispose();
            _pillForm.Dispose();
            _rippleForm.Dispose();
            _cursorForm.Dispose();
        }

        private void InstallHookIfNeeded()
        {
            if (_hookHandle != nint.Zero) return;
            nint mod = NativeMethods.GetModuleHandle(null);
            _hookHandle = NativeMethods.SetWindowsHookEx(NativeMethods.WH_KEYBOARD_LL, _hookProc, mod, 0);
        }

        private void UninstallHook()
        {
            if (_hookHandle == nint.Zero) return;
            NativeMethods.UnhookWindowsHookEx(_hookHandle);
            _hookHandle = nint.Zero;
        }

        private nint HookCallback(int nCode, nint wParam, nint lParam)
        {
            if (nCode >= 0 && _visible && (wParam == NativeMethods.WM_KEYDOWN || wParam == NativeMethods.WM_SYSKEYDOWN))
            {
                var info = Marshal.PtrToStructure<NativeMethods.KBDLLHOOKSTRUCT>(lParam);
                if (info.vkCode == NativeMethods.VK_ESCAPE)
                {
                    _onEscapePressed();
                    InvokeOnUi(HideOverlay);
                }
            }
            return NativeMethods.CallNextHookEx(_hookHandle, nCode, wParam, lParam);
        }
    }

    private sealed class BorderOverlayForm : Form
    {
        private bool _isShown;

        public BorderOverlayForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            Size = new Size(100, 100);
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= NativeMethods.WS_EX_LAYERED
                            | NativeMethods.WS_EX_TRANSPARENT
                            | NativeMethods.WS_EX_TOPMOST
                            | NativeMethods.WS_EX_NOACTIVATE
                            | NativeMethods.WS_EX_TOOLWINDOW;
                return cp;
            }
        }

        public void ShowForTargetBounds(Rectangle bounds)
        {
            int w = Math.Max(32, bounds.Width);
            int h = Math.Max(32, bounds.Height);

            using var bmp = RenderInnerGlowFrame(w, h);
            if (!_isShown)
            {
                NativeMethods.ShowWindow(Handle, NativeMethods.SW_SHOWNOACTIVATE);
                _isShown = true;
            }
            ApplyPerPixelBitmap(Handle, bmp, bounds.Left, bounds.Top);
        }

        public void HideOverlay()
        {
            if (!_isShown) return;
            NativeMethods.ShowWindow(Handle, NativeMethods.SW_HIDE);
            _isShown = false;
        }

        private static Bitmap RenderInnerGlowFrame(int width, int height)
        {
            var bmp = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using var g = Graphics.FromImage(bmp);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            // Inner stroke glow: crisp vibrant blue at outer rim, smoothly fading inward to transparent
            const int glowDepth = 22;
            const float cornerRadius = 10f;

            for (int i = 0; i < glowDepth; i++)
            {
                float t = i / (float)(glowDepth - 1);
                // Strong vivid rim fading smoothly inward (matches reference inner-glow gradient)
                int alpha = i == 0
                    ? 235
                    : (int)Math.Round(210 * Math.Pow(1.0 - t, 2.15));
                if (alpha <= 1) continue;

                // Blend slightly from bright sky blue (#1E90FF) at rim to deep electric blue (#0066FF) inward
                int r = (int)Math.Round(28 * (1f - t) + 0 * t);
                int gr = (int)Math.Round(152 * (1f - t) + 98 * t);
                int b = 255;

                float inset = i + 0.5f;
                float rw = width - inset * 2f;
                float rh = height - inset * 2f;
                if (rw <= 4 || rh <= 4) break;

                float rad = Math.Max(2f, cornerRadius - i * 0.35f);
                using var path = CreateRoundedRectF(inset, inset, rw, rh, rad);
                using var pen = new Pen(Color.FromArgb(alpha, r, gr, b), 1.6f);
                g.DrawPath(pen, path);
            }

            return bmp;
        }

        private static GraphicsPath CreateRoundedRectF(float x, float y, float w, float h, float radius)
        {
            float d = Math.Min(radius * 2f, Math.Min(w, h));
            var path = new GraphicsPath();
            path.AddArc(x, y, d, d, 180, 90);
            path.AddArc(x + w - d, y, d, d, 270, 90);
            path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            path.AddArc(x, y + h - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    private sealed class PillBannerForm : Form
    {
        private static readonly string BannerText = ResolveBannerText();
        private static readonly Color KeyColor = Color.FromArgb(255, 1, 2, 3);
        private static readonly Color PillBg = Color.FromArgb(240, 18, 22, 32);
        private static readonly Color AccentColor = Color.FromArgb(255, 51, 156, 255);

        private static string ResolveBannerText()
        {
            var agent = Environment.GetEnvironmentVariable("WIN_CUA_AGENT_NAME")?.Trim();
            string label = string.IsNullOrWhiteSpace(agent) ? "AI" : agent;
            return $"{label} is using your computer  ·  Esc to cancel";
        }

        public PillBannerForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            Size = new Size(460, 42);
            BackColor = KeyColor;
            TransparencyKey = KeyColor;
            DoubleBuffered = true;
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= NativeMethods.WS_EX_LAYERED
                            | NativeMethods.WS_EX_TRANSPARENT
                            | NativeMethods.WS_EX_TOPMOST
                            | NativeMethods.WS_EX_NOACTIVATE
                            | NativeMethods.WS_EX_TOOLWINDOW;
                return cp;
            }
        }

        public void UpdateSizeForDpi()
        {
            float scale = DeviceDpi / 96f;
            if (scale <= 0f) scale = 1f;

            using var g = CreateGraphics();
            using var font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            var textSize = g.MeasureString(BannerText, font, PointF.Empty, StringFormat.GenericTypographic);

            int padLeft = (int)Math.Ceiling(16 * scale);
            int dotSize = (int)Math.Ceiling(10 * scale);
            int dotGap = (int)Math.Ceiling(10 * scale);
            int padRight = (int)Math.Ceiling(20 * scale);
            int padY = (int)Math.Ceiling(10 * scale);

            int targetW = padLeft + dotSize + dotGap + (int)Math.Ceiling(textSize.Width) + padRight;
            int targetH = Math.Max((int)Math.Ceiling(textSize.Height) + padY * 2, (int)Math.Ceiling(38 * scale));

            if (Width != targetW || Height != targetH)
            {
                Size = new Size(targetW, targetH);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

            float scale = DeviceDpi / 96f;
            if (scale <= 0f) scale = 1f;

            var rect = new Rectangle(2, 2, Width - 5, Height - 5);
            int radius = Math.Max(8, (rect.Height - 2) / 2);
            using var path = CreateRoundedRect(rect, radius);
            using var bgBrush = new SolidBrush(PillBg);
            using var borderPen = new Pen(AccentColor, Math.Max(1.5f, 1.5f * scale));
            e.Graphics.FillPath(bgBrush, path);
            e.Graphics.DrawPath(borderPen, path);

            int padLeft = (int)Math.Ceiling(16 * scale);
            int dotSize = (int)Math.Ceiling(10 * scale);
            int dotGap = (int)Math.Ceiling(10 * scale);
            int dotY = (Height - dotSize) / 2;

            using var dotBrush = new SolidBrush(AccentColor);
            e.Graphics.FillEllipse(dotBrush, padLeft, dotY, dotSize, dotSize);

            using var font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            var textSize = e.Graphics.MeasureString(BannerText, font, PointF.Empty, StringFormat.GenericTypographic);
            float textX = padLeft + dotSize + dotGap;
            float textY = (Height - textSize.Height) / 2f;

            using var textBrush = new SolidBrush(Color.White);
            e.Graphics.DrawString(BannerText, font, textBrush, textX, textY, StringFormat.GenericTypographic);
        }

        private static GraphicsPath CreateRoundedRect(Rectangle bounds, int radius)
        {
            int d = radius * 2;
            var path = new GraphicsPath();
            path.AddArc(bounds.Left, bounds.Top, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Top, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.Left, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    private static void ApplyPerPixelBitmap(nint hWnd, Bitmap bitmap, int left, int top)
    {
        nint screenDc = NativeMethods.GetDC(nint.Zero);
        nint memDc = NativeMethods.CreateCompatibleDC(screenDc);
        nint hBitmap = nint.Zero;
        nint oldBitmap = nint.Zero;
        try
        {
            hBitmap = bitmap.GetHbitmap(Color.FromArgb(0));
            oldBitmap = NativeMethods.SelectObject(memDc, hBitmap);

            var size = new NativeMethods.SIZE { cx = bitmap.Width, cy = bitmap.Height };
            var srcPt = new NativeMethods.POINT { X = 0, Y = 0 };
            var dstPt = new NativeMethods.POINT { X = left, Y = top };
            var blend = new NativeMethods.BLENDFUNCTION
            {
                BlendOp = NativeMethods.AC_SRC_OVER,
                BlendFlags = 0,
                SourceConstantAlpha = 255,
                AlphaFormat = NativeMethods.AC_SRC_ALPHA
            };

            NativeMethods.UpdateLayeredWindow(hWnd, screenDc, ref dstPt, ref size, memDc, ref srcPt, 0, ref blend, NativeMethods.ULW_ALPHA);
        }
        finally
        {
            if (oldBitmap != nint.Zero) NativeMethods.SelectObject(memDc, oldBitmap);
            if (hBitmap != nint.Zero) NativeMethods.DeleteObject(hBitmap);
            NativeMethods.DeleteDC(memDc);
            NativeMethods.ReleaseDC(nint.Zero, screenDc);
        }
    }

    private sealed class AgentCursorForm : Form
    {
        private const int CanvasSize = 64;
        private const int TipOffsetX = 12;
        private const int TipOffsetY = 10;
        private readonly Bitmap _cursorBitmap;
        private bool _isShown;

        public bool IsShown => _isShown;

        public AgentCursorForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            Size = new Size(CanvasSize, CanvasSize);
            _cursorBitmap = RenderSoftBlackWhiteCursor();
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= NativeMethods.WS_EX_LAYERED
                            | NativeMethods.WS_EX_TRANSPARENT
                            | NativeMethods.WS_EX_TOPMOST
                            | NativeMethods.WS_EX_NOACTIVATE
                            | NativeMethods.WS_EX_TOOLWINDOW;
                return cp;
            }
        }

        public void MoveTo(int screenX, int screenY)
        {
            int left = screenX - TipOffsetX;
            int top = screenY - TipOffsetY;
            if (!_isShown)
            {
                NativeMethods.ShowWindow(Handle, NativeMethods.SW_SHOWNOACTIVATE);
                _isShown = true;
            }
            ApplyPerPixelBitmap(Handle, _cursorBitmap, left, top);
        }

        public void HideOverlay()
        {
            if (!_isShown) return;
            NativeMethods.ShowWindow(Handle, NativeMethods.SW_HIDE);
            _isShown = false;
        }

        private static Bitmap RenderSoftBlackWhiteCursor()
        {
            var bmp = new Bitmap(CanvasSize, CanvasSize, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using var g = Graphics.FromImage(bmp);
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);

            // Slightly larger soft macOS-inspired arrow (~32px) so it stands out cleanly around/over system pointer
            PointF[] pts =
            {
                new(TipOffsetX, TipOffsetY),
                new(TipOffsetX, TipOffsetY + 29.0f),
                new(TipOffsetX + 7.2f, TipOffsetY + 22.5f),
                new(TipOffsetX + 12.8f, TipOffsetY + 33.5f),
                new(TipOffsetX + 17.2f, TipOffsetY + 31.2f),
                new(TipOffsetX + 11.6f, TipOffsetY + 20.2f),
                new(TipOffsetX + 21.0f, TipOffsetY + 19.8f)
            };

            // Soft translucent drop shadow
            using (var shadowPath = new GraphicsPath())
            {
                var shadowPts = pts.Select(p => new PointF(p.X + 1.8f, p.Y + 2.8f)).ToArray();
                shadowPath.AddPolygon(shadowPts);
                using var shadowPen = new Pen(Color.FromArgb(75, 0, 0, 0), 5.5f) { LineJoin = LineJoin.Round };
                using var shadowBrush = new SolidBrush(Color.FromArgb(65, 0, 0, 0));
                g.DrawPath(shadowPen, shadowPath);
                g.FillPath(shadowBrush, shadowPath);
            }

            // Crisp soft white outer border + deep black core
            using var path = new GraphicsPath();
            path.AddPolygon(pts);
            using var whiteOutline = new Pen(Color.FromArgb(250, 255, 255, 255), 4.4f) { LineJoin = LineJoin.Round };
            using var blackFill = new SolidBrush(Color.FromArgb(250, 18, 20, 25));
            g.DrawPath(whiteOutline, path);
            g.FillPath(blackFill, path);

            return bmp;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _cursorBitmap.Dispose();
            base.Dispose(disposing);
        }
    }

    private sealed class ClickRippleForm : Form
    {
        private const int CanvasSize = 128;
        private readonly System.Windows.Forms.Timer _animTimer;
        private int _frame;
        private int _totalFrames = 18;
        private int _centerX;
        private int _centerY;
        private bool _isIntro;
        private bool _isShown;

        public ClickRippleForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            Size = new Size(CanvasSize, CanvasSize);

            _animTimer = new System.Windows.Forms.Timer { Interval = 16 };
            _animTimer.Tick += (_, _) =>
            {
                _frame++;
                if (_frame >= _totalFrames)
                {
                    HideOverlay();
                }
                else
                {
                    RenderFrame();
                }
            };
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= NativeMethods.WS_EX_LAYERED
                            | NativeMethods.WS_EX_TRANSPARENT
                            | NativeMethods.WS_EX_TOPMOST
                            | NativeMethods.WS_EX_NOACTIVATE
                            | NativeMethods.WS_EX_TOOLWINDOW;
                return cp;
            }
        }

        public void TriggerIntroAt(int screenX, int screenY)
        {
            _isIntro = true;
            _totalFrames = 28; // ~450ms soft fade-away intro ripple
            StartAt(screenX, screenY);
        }

        public void TriggerClickAt(int screenX, int screenY)
        {
            _isIntro = false;
            _totalFrames = 18; // ~290ms crisp click ripple
            StartAt(screenX, screenY);
        }

        public void HideOverlay()
        {
            _animTimer.Stop();
            if (!_isShown) return;
            NativeMethods.ShowWindow(Handle, NativeMethods.SW_HIDE);
            _isShown = false;
        }

        private void StartAt(int screenX, int screenY)
        {
            _animTimer.Stop();
            _frame = 0;
            _centerX = screenX;
            _centerY = screenY;
            if (!_isShown)
            {
                NativeMethods.ShowWindow(Handle, NativeMethods.SW_SHOWNOACTIVATE);
                _isShown = true;
            }
            RenderFrame();
            _animTimer.Start();
        }

        private void RenderFrame()
        {
            float p = _frame / (float)_totalFrames;
            // Ease-out cubic for expansion & smooth fade-away
            float eased = 1f - (float)Math.Pow(1f - p, 3);
            float fade = (float)Math.Pow(1f - p, 1.6);

            using var bmp = new Bitmap(CanvasSize, CanvasSize, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.HighQuality;
                g.Clear(Color.Transparent);

                float cx = CanvasSize / 2f;
                float cy = CanvasSize / 2f;

                if (_isIntro)
                {
                    // Soft double-ring intro ripple (subtle glow fill + white/sky outer halo fading away)
                    float outerR = 8f + eased * 40f;
                    int fillAlpha = (int)(50 * fade);
                    if (fillAlpha > 1)
                    {
                        using var fillBrush = new SolidBrush(Color.FromArgb(fillAlpha, 51, 156, 255));
                        g.FillEllipse(fillBrush, cx - outerR, cy - outerR, outerR * 2, outerR * 2);
                    }

                    int outerAlpha = (int)(195 * fade);
                    if (outerAlpha > 1)
                    {
                        using var outerPen = new Pen(Color.FromArgb(outerAlpha, 255, 255, 255), 2.5f * (1f - p * 0.45f));
                        g.DrawEllipse(outerPen, cx - outerR, cy - outerR, outerR * 2, outerR * 2);
                    }

                    float innerR = 4f + eased * 24f;
                    int innerAlpha = (int)(160 * fade);
                    if (innerAlpha > 1)
                    {
                        using var innerPen = new Pen(Color.FromArgb(innerAlpha, 51, 156, 255), 2.0f);
                        g.DrawEllipse(innerPen, cx - innerR, cy - innerR, innerR * 2, innerR * 2);
                    }
                }
                else
                {
                    // Crisp click ripple
                    float r = 6f + eased * 28f;
                    int fillAlpha = (int)(45 * fade);
                    if (fillAlpha > 1)
                    {
                        using var fillBrush = new SolidBrush(Color.FromArgb(fillAlpha, 51, 156, 255));
                        g.FillEllipse(fillBrush, cx - r, cy - r, r * 2, r * 2);
                    }

                    int ringAlpha = (int)(220 * fade);
                    if (ringAlpha > 1)
                    {
                        using var pen = new Pen(Color.FromArgb(ringAlpha, 51, 156, 255), Math.Max(1.4f, 3.2f * (1f - p * 0.5f)));
                        g.DrawEllipse(pen, cx - r, cy - r, r * 2, r * 2);
                    }
                }
            }

            ApplyPerPixelBitmap(Handle, bmp, _centerX - CanvasSize / 2, _centerY - CanvasSize / 2);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _animTimer.Dispose();
            base.Dispose(disposing);
        }
    }
}
