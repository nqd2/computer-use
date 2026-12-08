using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using ComputerUse.Core.Abstractions;
using ComputerUse.Core.Models;
using ComputerUse.Core.Overlay;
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

    public void SetActionLabel(string label)
    {
        if (_disposed || _ctx == null) return;
        _ctx.InvokeOnUi(() => _ctx.SetActionLabel(label));
    }

    public void SetThinking(bool immediate = false)
    {
        if (_disposed || _ctx == null) return;
        _ctx.InvokeOnUi(() => _ctx.SetThinking(immediate));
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
        private readonly System.Windows.Forms.Timer _thinkingDelayTimer;
        private readonly NativeMethods.LowLevelKeyboardProc _hookProc;
        private nint _hookHandle = nint.Zero;
        private Rectangle _lastTargetBounds;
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

            _idleTimer = new System.Windows.Forms.Timer { Interval = 25000 };
            _idleTimer.Tick += (_, _) => HideOverlay();

            _thinkingDelayTimer = new System.Windows.Forms.Timer { Interval = 400 };
            _thinkingDelayTimer.Tick += (_, _) =>
            {
                _thinkingDelayTimer.Stop();
                if (_visible) EnterThinkingState();
            };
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
            _lastTargetBounds = bounds;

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

        public void SetActionLabel(string label)
        {
            _thinkingDelayTimer.Stop();
            if (_visible)
            {
                _idleTimer.Stop();
                _idleTimer.Start();
            }

            var (fallbackX, fallbackY) = ResolveFallbackCursorPoint();
            _cursorForm.SetActiveLabel(label, ensureVisible: _visible, fallbackX, fallbackY);
        }

        public void SetThinking(bool immediate)
        {
            if (!_visible) return;

            _idleTimer.Stop();
            _idleTimer.Start();
            _thinkingDelayTimer.Stop();

            if (immediate)
            {
                EnterThinkingState();
            }
            else
            {
                _thinkingDelayTimer.Start();
            }
        }

        private void EnterThinkingState()
        {
            if (!_visible) return;
            var (fallbackX, fallbackY) = ResolveFallbackCursorPoint();
            _cursorForm.SetThinking(ActionLabelFormatter.ThinkingLabel, fallbackX, fallbackY);
        }

        private (int X, int Y) ResolveFallbackCursorPoint()
        {
            var pt = Cursor.Position;
            if (!_lastTargetBounds.IsEmpty && !_lastTargetBounds.Contains(pt))
            {
                return (_lastTargetBounds.Left + _lastTargetBounds.Width / 2,
                        _lastTargetBounds.Top + _lastTargetBounds.Height / 2);
            }
            return (pt.X, pt.Y);
        }

        public void HideOverlay()
        {
            _idleTimer.Stop();
            _thinkingDelayTimer.Stop();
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
            _thinkingDelayTimer.Dispose();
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
        private static readonly Color PillBg = Color.FromArgb(248, 245, 246, 248);       // #F5F6F8
        private static readonly Color PillBorder = Color.FromArgb(22, 0, 0, 0);          // rgba(0,0,0,0.08)
        private static readonly Color PillTextColor = Color.FromArgb(255, 85, 91, 100);  // #555B64
        private static readonly Color ArrowOutline = Color.FromArgb(245, 26, 26, 26);    // #1A1A1A
        private static readonly Color ArrowFill = Color.FromArgb(255, 255, 255, 255);    // #FFFFFF

        private readonly System.Windows.Forms.Timer _spinnerTimer;
        private int _spinnerFrame;
        private bool _isThinking;
        private string _label = ActionLabelFormatter.ThinkingLabel;
        private bool _isShown;
        private int _screenX;
        private int _screenY;
        private bool _hasPosition;

        // Cached active-mode bitmap so SmoothMoveMouse glides at 60fps with zero per-frame allocations
        private Bitmap? _cachedActiveBitmap;
        private string? _cachedLabel;
        private bool _cachedFlipped;
        private float _cachedScale;
        private int _cachedHotspotX;
        private int _cachedHotspotY;

        public bool IsShown => _isShown;

        public AgentCursorForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            Size = new Size(64, 64);

            _spinnerTimer = new System.Windows.Forms.Timer { Interval = 50 };
            _spinnerTimer.Tick += (_, _) =>
            {
                if (!_isShown || !_isThinking)
                {
                    _spinnerTimer.Stop();
                    return;
                }
                _spinnerFrame = (_spinnerFrame + 1) % 18;
                RenderAndPresent();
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

        public void SetActiveLabel(string label, bool ensureVisible, int fallbackX, int fallbackY)
        {
            _isThinking = false;
            _spinnerTimer.Stop();
            _label = string.IsNullOrWhiteSpace(label) ? string.Empty : label;

            if (!_hasPosition)
            {
                _screenX = fallbackX;
                _screenY = fallbackY;
                _hasPosition = true;
            }

            if (_isShown || ensureVisible)
            {
                EnsureShown();
                RenderAndPresent();
            }
        }

        public void SetThinking(string label, int fallbackX, int fallbackY)
        {
            _label = string.IsNullOrWhiteSpace(label) ? ActionLabelFormatter.ThinkingLabel : label;
            _isThinking = true;

            if (!_hasPosition)
            {
                _screenX = fallbackX;
                _screenY = fallbackY;
                _hasPosition = true;
            }

            EnsureShown();
            RenderAndPresent();
            if (!_spinnerTimer.Enabled)
            {
                _spinnerTimer.Start();
            }
        }

        public void MoveTo(int screenX, int screenY)
        {
            _screenX = screenX;
            _screenY = screenY;
            _hasPosition = true;

            EnsureShown();
            RenderAndPresent();
        }

        public void HideOverlay()
        {
            _spinnerTimer.Stop();
            _isThinking = false;
            if (!_isShown) return;
            NativeMethods.ShowWindow(Handle, NativeMethods.SW_HIDE);
            _isShown = false;
        }

        private void EnsureShown()
        {
            if (_isShown) return;
            NativeMethods.ShowWindow(Handle, NativeMethods.SW_SHOWNOACTIVATE);
            _isShown = true;
        }

        private float GetDpiScale()
        {
            float scale = DeviceDpi / 96f;
            return scale < 1f ? 1f : scale;
        }

        private void RenderAndPresent()
        {
            float scale = GetDpiScale();
            var screenBounds = Screen.FromPoint(new Point(_screenX, _screenY)).Bounds;

            int shadowPad = (int)Math.Ceiling(8 * scale);
            int iconW = (int)Math.Ceiling((_isThinking ? 16 : 16) * scale);
            int iconH = (int)Math.Ceiling((_isThinking ? 16 : 22) * scale);
            int gap = (int)Math.Ceiling(6 * scale);
            int pillH = (int)Math.Ceiling(24 * scale);
            int pillPadX = (int)Math.Ceiling(11 * scale);
            int maxPillW = (int)Math.Ceiling(260 * scale);

            bool hasLabel = !string.IsNullOrEmpty(_label);
            int pillW = 0;
            if (hasLabel)
            {
                pillW = MeasurePillWidth(_label, scale, pillPadX, maxPillW);
            }

            bool flipLeft = hasLabel && (_screenX + iconW + gap + pillW + shadowPad) > screenBounds.Right;

            if (_isThinking)
            {
                using var bmp = RenderCompositeBitmap(isThinking: true, _spinnerFrame, _label, flipLeft, scale,
                    shadowPad, iconW, iconH, gap, pillW, pillH, pillPadX, out int hotspotX, out int hotspotY);
                PresentClamped(bmp, hotspotX, hotspotY, screenBounds);
            }
            else
            {
                if (_cachedActiveBitmap == null
                    || _cachedLabel != _label
                    || _cachedFlipped != flipLeft
                    || Math.Abs(_cachedScale - scale) > 0.01f)
                {
                    _cachedActiveBitmap?.Dispose();
                    _cachedActiveBitmap = RenderCompositeBitmap(isThinking: false, 0, _label, flipLeft, scale,
                        shadowPad, iconW, iconH, gap, pillW, pillH, pillPadX, out _cachedHotspotX, out _cachedHotspotY);
                    _cachedLabel = _label;
                    _cachedFlipped = flipLeft;
                    _cachedScale = scale;
                }

                PresentClamped(_cachedActiveBitmap, _cachedHotspotX, _cachedHotspotY, screenBounds);
            }
        }

        private void PresentClamped(Bitmap bmp, int hotspotX, int hotspotY, Rectangle screenBounds)
        {
            int left = _screenX - hotspotX;
            int top = _screenY - hotspotY;

            int maxLeft = Math.Max(screenBounds.Left, screenBounds.Right - bmp.Width);
            int maxTop = Math.Max(screenBounds.Top, screenBounds.Bottom - bmp.Height);
            left = Math.Clamp(left, screenBounds.Left, maxLeft);
            top = Math.Clamp(top, screenBounds.Top, maxTop);

            ApplyPerPixelBitmap(Handle, bmp, left, top);
        }

        private static int MeasurePillWidth(string label, float scale, int pillPadX, int maxPillW)
        {
            using var measureBmp = new Bitmap(1, 1, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using var g = Graphics.FromImage(measureBmp);
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            using var font = new Font("Segoe UI", 12.25f * scale, FontStyle.Regular, GraphicsUnit.Pixel);
            var size = g.MeasureString(label, font, maxPillW, StringFormat.GenericTypographic);
            int w = (int)Math.Ceiling(size.Width) + pillPadX * 2 + (int)Math.Ceiling(2 * scale);
            return Math.Min(maxPillW, Math.Max((int)Math.Ceiling(40 * scale), w));
        }

        private static Bitmap RenderCompositeBitmap(
            bool isThinking,
            int spinnerFrame,
            string label,
            bool flipLeft,
            float scale,
            int shadowPad,
            int iconW,
            int iconH,
            int gap,
            int pillW,
            int pillH,
            int pillPadX,
            out int hotspotX,
            out int hotspotY)
        {
            bool hasLabel = !string.IsNullOrEmpty(label) && pillW > 0;
            int contentW = hasLabel ? (iconW + gap + pillW) : iconW;
            int contentH = Math.Max(iconH, hasLabel ? pillH : iconH);

            int bmpW = contentW + shadowPad * 2;
            int bmpH = contentH + shadowPad * 2;

            var bmp = new Bitmap(bmpW, bmpH, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using var g = Graphics.FromImage(bmp);
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.Transparent);

            float iconX = (hasLabel && flipLeft) ? (shadowPad + pillW + gap) : shadowPad;
            float iconY = shadowPad + (contentH - iconH) / 2f;

            if (isThinking)
            {
                DrawThinkingSpinner(g, iconX, iconY, iconW, iconH, spinnerFrame, scale);
                hotspotX = (int)Math.Round(iconX + iconW / 2f);
                hotspotY = (int)Math.Round(iconY + iconH / 2f);
            }
            else
            {
                DrawWhiteArrowCursor(g, iconX, iconY, scale);
                hotspotX = (int)Math.Round(iconX);
                hotspotY = (int)Math.Round(iconY);
            }

            if (hasLabel)
            {
                float pillX = flipLeft ? shadowPad : (shadowPad + iconW + gap);
                float pillY = shadowPad + (contentH - pillH) / 2f;
                DrawActionPill(g, pillX, pillY, pillW, pillH, pillPadX, label, scale);
            }

            return bmp;
        }

        private static void DrawWhiteArrowCursor(Graphics g, float ox, float oy, float scale)
        {
            // Compact /browser-style white-filled pointer arrow with crisp dark charcoal outline (~20px tall at 100%)
            PointF[] pts =
            {
                new(ox, oy),
                new(ox, oy + 17.5f * scale),
                new(ox + 4.4f * scale, oy + 13.6f * scale),
                new(ox + 7.6f * scale, oy + 20.0f * scale),
                new(ox + 10.1f * scale, oy + 18.7f * scale),
                new(ox + 6.9f * scale, oy + 12.3f * scale),
                new(ox + 12.6f * scale, oy + 12.0f * scale)
            };

            // Subtle soft drop shadow
            using (var shadowPath = new GraphicsPath())
            {
                var shadowPts = new PointF[pts.Length];
                for (int i = 0; i < pts.Length; i++)
                {
                    shadowPts[i] = new PointF(pts[i].X + 1.2f * scale, pts[i].Y + 2.0f * scale);
                }
                shadowPath.AddPolygon(shadowPts);
                using var shadowPen = new Pen(Color.FromArgb(55, 0, 0, 0), 2.4f * scale) { LineJoin = LineJoin.Round };
                using var shadowBrush = new SolidBrush(Color.FromArgb(45, 0, 0, 0));
                g.DrawPath(shadowPen, shadowPath);
                g.FillPath(shadowBrush, shadowPath);
            }

            using var path = new GraphicsPath();
            path.AddPolygon(pts);
            using var outlinePen = new Pen(ArrowOutline, 1.6f * scale) { LineJoin = LineJoin.Round };
            using var fillBrush = new SolidBrush(ArrowFill);
            g.DrawPath(outlinePen, path);
            g.FillPath(fillBrush, path);
        }

        private static void DrawThinkingSpinner(Graphics g, float ox, float oy, float boxW, float boxH, int frame, float scale)
        {
            // 2x2 pulsing circular dot grid matching /browser Thinking spinner
            float dotDia = 4.5f * scale;
            float dotGap = 3.5f * scale;
            float gridSize = dotDia * 2f + dotGap;
            float startX = ox + (boxW - gridSize) / 2f;
            float startY = oy + (boxH - gridSize) / 2f;

            // Clockwise order: top-left, top-right, bottom-right, bottom-left
            (float cx, float cy)[] centers =
            {
                (startX, startY),
                (startX + dotDia + dotGap, startY),
                (startX + dotDia + dotGap, startY + dotDia + dotGap),
                (startX, startY + dotDia + dotGap)
            };

            float theta = (frame / 18f) * MathF.PI * 2f;
            float haloPad = 0.85f * scale;

            using var haloBrush = new SolidBrush(Color.FromArgb(65, 0, 0, 0));
            for (int i = 0; i < 4; i++)
            {
                float wave = 0.5f + 0.5f * MathF.Cos(theta - i * (MathF.PI / 2f));
                float t = MathF.Pow(wave, 1.4f);

                // Interpolate between dim #3A3F47 (58, 63, 71) and bright #E8EAED (232, 234, 237)
                int r = (int)MathF.Round(58f + (232f - 58f) * t);
                int gr = (int)MathF.Round(63f + (234f - 63f) * t);
                int b = (int)MathF.Round(71f + (237f - 71f) * t);
                int a = (int)MathF.Round(215f + 40f * t);

                float x = centers[i].cx;
                float y = centers[i].cy;
                g.FillEllipse(haloBrush, x - haloPad, y - haloPad, dotDia + haloPad * 2f, dotDia + haloPad * 2f);
                using var dotBrush = new SolidBrush(Color.FromArgb(a, r, gr, b));
                g.FillEllipse(dotBrush, x, y, dotDia, dotDia);
            }
        }

        private static void DrawActionPill(Graphics g, float x, float y, float w, float h, int padX, string text, float scale)
        {
            float radius = h / 2f;

            // Multi-pass soft drop shadow
            (float dy, float inflate, int alpha)[] shadowPasses =
            {
                (3.0f * scale, 2.2f * scale, 10),
                (2.0f * scale, 1.2f * scale, 18),
                (1.0f * scale, 0.4f * scale, 24)
            };

            foreach (var (dy, inflate, alpha) in shadowPasses)
            {
                using var sp = CreateCapsulePath(x - inflate, y + dy - inflate * 0.5f, w + inflate * 2f, h + inflate, radius + inflate * 0.5f);
                using var sb = new SolidBrush(Color.FromArgb(alpha, 0, 0, 0));
                g.FillPath(sb, sp);
            }

            using var pillPath = CreateCapsulePath(x, y, w, h, radius);
            using var bgBrush = new SolidBrush(PillBg);
            using var borderPen = new Pen(PillBorder, 1f);
            g.FillPath(bgBrush, pillPath);
            g.DrawPath(borderPen, pillPath);

            using var font = new Font("Segoe UI", 12.25f * scale, FontStyle.Regular, GraphicsUnit.Pixel);
            using var textBrush = new SolidBrush(PillTextColor);
            using var sf = new StringFormat(StringFormat.GenericTypographic)
            {
                Trimming = StringTrimming.EllipsisCharacter,
                FormatFlags = StringFormatFlags.NoWrap,
                LineAlignment = StringAlignment.Center
            };

            var textRect = new RectangleF(x + padX, y, Math.Max(1f, w - padX * 2f), h);
            g.DrawString(text, font, textBrush, textRect, sf);
        }

        private static GraphicsPath CreateCapsulePath(float x, float y, float w, float h, float radius)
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

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _spinnerTimer.Stop();
                _spinnerTimer.Dispose();
                _cachedActiveBitmap?.Dispose();
                _cachedActiveBitmap = null;
            }
            base.Dispose(disposing);
        }
    }

    private sealed class ClickRippleForm : Form
    {
        private const int CanvasSize = 96;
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
            _totalFrames = 24; // ~384ms refined compact dual-ring intro ripple
            StartAt(screenX, screenY);
        }

        public void TriggerClickAt(int screenX, int screenY)
        {
            _isIntro = false;
            _totalFrames = 18; // ~288ms compact /browser-style dual-ring click ripple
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
            float scale = Math.Max(1f, DeviceDpi / 96f);

            using var bmp = new Bitmap(CanvasSize, CanvasSize, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.HighQuality;
                g.Clear(Color.Transparent);

                float cx = CanvasSize / 2f;
                float cy = CanvasSize / 2f;

                if (_isIntro)
                {
                    // Refined compact dual-ring intro ripple (~18px max logical radius, #4A89DC/#5B9BF8 + delicate white accent)
                    float outerR = (5f + eased * 13f) * scale;
                    int fillAlpha = (int)(40 * fade);
                    if (fillAlpha > 1)
                    {
                        using var fillBrush = new SolidBrush(Color.FromArgb(fillAlpha, 74, 137, 220));
                        g.FillEllipse(fillBrush, cx - outerR, cy - outerR, outerR * 2f, outerR * 2f);
                    }

                    int outerAlpha = (int)(140 * fade);
                    if (outerAlpha > 1)
                    {
                        using var outerPen = new Pen(Color.FromArgb(outerAlpha, 255, 255, 255), Math.Max(1.0f, (1.8f - 0.6f * p) * scale));
                        g.DrawEllipse(outerPen, cx - outerR, cy - outerR, outerR * 2f, outerR * 2f);
                    }

                    float innerR = (3f + eased * 9f) * scale;
                    int innerAlpha = (int)(185 * fade);
                    if (innerAlpha > 1)
                    {
                        using var innerPen = new Pen(Color.FromArgb(innerAlpha, 91, 155, 248), Math.Max(1.0f, (1.5f - 0.4f * p) * scale));
                        g.DrawEllipse(innerPen, cx - innerR, cy - innerR, innerR * 2f, innerR * 2f);
                    }
                }
                else
                {
                    // Compact /browser-style dual-ring soft blue click ripple (#4A89DC outer 5->14px, #5B9BF8 inner 3->8.5px)
                    float outerR = (5f + eased * 9f) * scale;
                    int fillAlpha = (int)(45 * fade);
                    if (fillAlpha > 1)
                    {
                        using var fillBrush = new SolidBrush(Color.FromArgb(fillAlpha, 74, 137, 220));
                        g.FillEllipse(fillBrush, cx - outerR, cy - outerR, outerR * 2f, outerR * 2f);
                    }

                    int outerAlpha = (int)(175 * fade);
                    if (outerAlpha > 1)
                    {
                        using var outerPen = new Pen(Color.FromArgb(outerAlpha, 74, 137, 220), Math.Max(1.0f, (1.8f - 0.6f * p) * scale));
                        g.DrawEllipse(outerPen, cx - outerR, cy - outerR, outerR * 2f, outerR * 2f);
                    }

                    float innerR = (3f + eased * 5.5f) * scale;
                    int innerAlpha = (int)(205 * fade);
                    if (innerAlpha > 1)
                    {
                        using var innerPen = new Pen(Color.FromArgb(innerAlpha, 91, 155, 248), Math.Max(0.9f, (1.5f - 0.5f * p) * scale));
                        g.DrawEllipse(innerPen, cx - innerR, cy - innerR, innerR * 2f, innerR * 2f);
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
