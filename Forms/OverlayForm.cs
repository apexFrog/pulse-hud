using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using OWHudVisualizer.Models;

namespace OWHudVisualizer.Forms;

public class OverlayForm : Form
{
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hWnd, int Msg, int wParam, int lParam);

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_LAYERED = 0x80000;
    private const int WS_EX_TRANSPARENT = 0x20;
    private const int WS_EX_TOOLWINDOW = 0x80;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int WM_NCLBUTTONDOWN = 0xA1;
    private const int HTCAPTION = 0x2;
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_FRAMECHANGED = 0x0020;

    private static readonly Color KeyColor = Color.FromArgb(1, 1, 1);

    private readonly WebView2 _webView = new();
    private readonly string _overlayUrl;
    private readonly Form _dragProxy;

    private bool _clickThrough = true;
    private bool _initialized;
    private bool _updatingBounds;
    private bool _dragging;
    private Point _dragCursorStart;
    private Point _dragOverlayStart;

    public event Action<int, int>? PositionChanged;

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
            if (_clickThrough) cp.ExStyle |= WS_EX_TRANSPARENT;
            return cp;
        }
    }

    public OverlayForm(string overlayUrl)
    {
        _overlayUrl = overlayUrl;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        Size = new Size(560, 260);
        BackColor = KeyColor;
        TransparencyKey = KeyColor;
        Cursor = Cursors.SizeAll;

        _webView.Dock = DockStyle.Fill;
        _webView.DefaultBackgroundColor = Color.Transparent;
        Controls.Add(_webView);

        // Invisible 1%-opacity topmost drag surface used ONLY in Move Mode:
        // guarantees 100% reliable Win32 mouse capture with ZERO dark rectangle!
        _dragProxy = new Form
        {
            FormBorderStyle = FormBorderStyle.None,
            StartPosition = FormStartPosition.Manual,
            ShowInTaskbar = false,
            TopMost = true,
            BackColor = Color.Black,
            Opacity = 0.01,
            Cursor = Cursors.SizeAll
        };
        _dragProxy.MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Left || _clickThrough) return;
            _dragging = true;
            _dragCursorStart = Cursor.Position;
            _dragOverlayStart = Location;
        };
        _dragProxy.MouseMove += (_, _) =>
        {
            if (!_dragging || _clickThrough) return;
            var cur = Cursor.Position;
            int nx = _dragOverlayStart.X + (cur.X - _dragCursorStart.X);
            int ny = _dragOverlayStart.Y + (cur.Y - _dragCursorStart.Y);
            _updatingBounds = true;
            try
            {
                Location = new Point(nx, ny);
                _dragProxy.Location = new Point(nx, ny);
            }
            finally
            {
                _updatingBounds = false;
            }
        };
        _dragProxy.MouseUp += (_, e) =>
        {
            if (!_dragging || e.Button != MouseButtons.Left) return;
            _dragging = false;
            PositionChanged?.Invoke(Left, Top);
        };

        Load += async (_, _) => await InitWebViewAsync();
        VisibleChanged += (_, _) =>
        {
            if (!Visible && _dragProxy.Visible) _dragProxy.Hide();
        };
        FormClosed += (_, _) =>
        {
            try { _dragProxy.Close(); _dragProxy.Dispose(); } catch { }
        };
    }

    private async Task InitWebViewAsync()
    {
        if (_initialized) return;
        _initialized = true;
        try
        {
            var env = await CoreWebView2Environment.CreateAsync(
                userDataFolder: Path.Combine(HudConfig.ConfigDir, "WebView2Overlay"));
            await _webView.EnsureCoreWebView2Async(env);
            _webView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
            _webView.CoreWebView2.Settings.AreDevToolsEnabled = false;
            _webView.CoreWebView2.ProcessFailed += (_, _) =>
            {
                try { BeginInvoke(() => _webView.CoreWebView2?.Reload()); } catch { }
            };
            _webView.CoreWebView2.Navigate(_overlayUrl + "?v=" + DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        }
        catch { }
    }

    public void SetHostVisibility(bool visible)
    {
        if (InvokeRequired) { BeginInvoke(() => SetHostVisibility(visible)); return; }
        try
        {
            if (_webView.CoreWebView2 != null)
            {
                _ = _webView.CoreWebView2.ExecuteScriptAsync(
                    $"window.__setHostVisible && window.__setHostVisible({(visible ? "true" : "false")});");
            }
        }
        catch { }
    }

    public void ApplyLayout(HudConfig cfg)
    {
        if (InvokeRequired) { BeginInvoke(() => ApplyLayout(cfg)); return; }

        double scale = Math.Clamp(cfg.Scale, 0.5, 2.0);
        bool isEva = string.Equals(cfg.HudStyle, "eva", StringComparison.OrdinalIgnoreCase);
        bool sideLyrics = cfg.ShowLyrics && (cfg.LyricsPosition is "left" or "right");
        bool verticalLyrics = cfg.ShowLyrics && !sideLyrics;
        bool sideClock = cfg.ClockPosition is "left" or "right";
        bool verticalClock = cfg.ClockPosition is "above" or "below";

        // Exact unscaled widget dimensions
        int baseW = (cfg.ShowCover ? (isEva ? 426 : 406) : (isEva ? 334 : 318)) + (sideLyrics ? 278 : 0) + (sideClock ? (isEva ? 142 : 116) : 0);
        int lyricsExtraH = verticalLyrics ? ((isEva ? 54 : 40) + (cfg.LyricsShowPrev ? 16 : 0) + (cfg.LyricsShowNext ? 16 : 0)) : 0;
        int clockExtraH = verticalClock ? (isEva ? 56 : 38) : 0;
        int baseH = (isEva ? 106 : 84) + lyricsExtraH + clockExtraH + (cfg.ShowRequester ? 46 : 0);

        int scaledW = (int)Math.Ceiling(baseW * scale);
        int scaledH = (int)Math.Ceiling(baseH * scale);

        // Generous padding around scaled widget so 3D rotateY / rotateZ / skewX never clip
        int padX = (int)Math.Ceiling(130 * Math.Max(1.0, scale));
        int padY = (int)Math.Ceiling(100 * Math.Max(1.0, scale));

        int winW = Math.Max(560, scaledW + padX);
        int winH = Math.Max(260, scaledH + padY);

        _updatingBounds = true;
        try
        {
            if (Width != winW || Height != winH)
                Size = new Size(winW, winH);
            if (Location.X != cfg.PosX || Location.Y != cfg.PosY)
                Location = new Point(cfg.PosX, cfg.PosY);

            if (_dragProxy.Width != winW || _dragProxy.Height != winH)
                _dragProxy.Size = new Size(winW, winH);
            if (_dragProxy.Location.X != cfg.PosX || _dragProxy.Location.Y != cfg.PosY)
                _dragProxy.Location = new Point(cfg.PosX, cfg.PosY);
        }
        finally
        {
            _updatingBounds = false;
        }

        SetClickThrough(cfg.ClickThrough);
        EnsureTopMost();
    }

    public void SetClickThrough(bool enabled)
    {
        if (InvokeRequired) { BeginInvoke(() => SetClickThrough(enabled)); return; }
        _clickThrough = enabled;
        _dragging = false;

        // OverlayForm ALWAYS stays 100% transparent & click-through (ZERO dark rectangle!).
        // In Move Mode, the invisible 1%-opacity _dragProxy sits directly above it and drags both smoothly.
        _webView.Enabled = true;
        Opacity = 1.0;
        BackColor = KeyColor;
        TransparencyKey = KeyColor;

        if (!enabled && Visible)
        {
            _dragProxy.Bounds = Bounds;
            if (!_dragProxy.Visible) _dragProxy.Show();
            _dragProxy.BringToFront();
        }
        else
        {
            if (_dragProxy.Visible) _dragProxy.Hide();
        }

        if (!IsHandleCreated) return;
        int ex = GetWindowLong(Handle, GWL_EXSTYLE);
        ex |= WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE;
        SetWindowLong(Handle, GWL_EXSTYLE, ex);
        SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_FRAMECHANGED);
    }

    public void EnsureTopMost()
    {
        if (!IsHandleCreated || !Visible) return;
        SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        if (!_clickThrough && _dragProxy.Visible && _dragProxy.IsHandleCreated)
            SetWindowPos(_dragProxy.Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }
}
