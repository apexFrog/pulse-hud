using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using OWHudVisualizer.Models;
using OWHudVisualizer.Services;

namespace OWHudVisualizer.Forms;

public class MainForm : Form
{
    private readonly WebView2 _webView = new();
    private readonly AudioCaptureService _audio = new();
    private readonly MediaSessionService _media = new();
    private readonly LocalServerService _server;
    private readonly OverlayForm _overlay;
    private readonly NotifyIcon _trayIcon;
    private readonly System.Windows.Forms.Timer _topMostTimer = new() { Interval = 1800 };
    private readonly CancellationTokenSource _loopCts = new();

    private HotkeyService? _hotkeys;
    private HudConfig _config;
    private bool _trackChangedPulse;
    private bool _exiting;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public MainForm()
    {
        _config = HudConfig.Load();

        Text = "HUD VISUALIZER // CONTROL DECK";
        Size = new Size(1060, 740);
        MinimumSize = new Size(880, 620);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(10, 14, 22);
        var appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application;
        Icon = appIcon;

        var wwwRoot = Path.Combine(AppContext.BaseDirectory, "www");
        _server = new LocalServerService(wwwRoot, _media)
        {
            GetConfig = () => _config,
            UpdateConfig = ApplyIncomingConfig,
            SetRequester = (name, label) =>
            {
                _config.RequesterName = name;
                if (!string.IsNullOrWhiteSpace(label)) _config.RequesterLabel = label;
                _config.ShowRequester = !string.IsNullOrWhiteSpace(name);
                _config.Save();
            },
            TriggerAction = HandleAction
        };
        _server.Start();

        _media.TrackChanged += _ => _trackChangedPulse = true;
        _media.Start();

        _audio.Sensitivity = (float)_config.Sensitivity;
        _audio.Smoothing = (float)_config.Smoothing;
        _audio.Start();

        _overlay = new OverlayForm(_server.OverlayUrl);
        _overlay.PositionChanged += (x, y) =>
        {
            _config.PosX = x;
            _config.PosY = y;
            _config.Save();
        };

        _webView.Dock = DockStyle.Fill;
        _webView.DefaultBackgroundColor = Color.FromArgb(10, 14, 22);
        Controls.Add(_webView);

        // System tray icon for clean background operation while gaming
        var menu = new ContextMenuStrip();
        menu.Items.Add("Открыть настройки", null, (_, _) => RestoreWindow());
        menu.Items.Add("Показать / скрыть оверлей (Ctrl+Alt+O)", null, (_, _) => HandleAction("toggle-overlay"));
        menu.Items.Add("Перемещать / зафиксировать (Ctrl+Alt+L)", null, (_, _) => HandleAction("toggle-lock"));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Выход", null, (_, _) => ExitApp());

        _trayIcon = new NotifyIcon
        {
            Text = "HUD Visualizer",
            Icon = appIcon,
            ContextMenuStrip = menu,
            Visible = true
        };
        _trayIcon.DoubleClick += (_, _) => RestoreWindow();

        _topMostTimer.Tick += (_, _) => _overlay.EnsureTopMost();
        _topMostTimer.Start();

        Load += async (_, _) =>
        {
            _hotkeys = new HotkeyService(Handle);
            ApplyOverlayWindowState();
            await InitWebViewAsync();
            _ = Task.Run(() => BroadcastLoopAsync(_loopCts.Token));
        };

        FormClosing += (_, e) =>
        {
            if (!_exiting)
            {
                e.Cancel = true;
                Hide();
                _trayIcon.ShowBalloonTip(1800, "HUD Visualizer", "Свёрнут в трей. Оверлей продолжает работать.", ToolTipIcon.Info);
            }
        };
    }

    private async Task InitWebViewAsync()
    {
        try
        {
            var env = await CoreWebView2Environment.CreateAsync(
                userDataFolder: Path.Combine(HudConfig.ConfigDir, "WebView2Main"));
            await _webView.EnsureCoreWebView2Async(env);
            _webView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
            _webView.CoreWebView2.Navigate(_server.BaseUrl + "/?v=" + DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Ошибка запуска WebView2: {ex.Message}", "HUD Visualizer", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ApplyIncomingConfig(HudConfig next)
    {
        if (InvokeRequired) { BeginInvoke(() => ApplyIncomingConfig(next)); return; }

        _config = next;
        _config.Save();

        _audio.Sensitivity = (float)_config.Sensitivity;
        _audio.Smoothing = (float)_config.Smoothing;

        ApplyOverlayWindowState();
    }

    private void ApplyOverlayWindowState()
    {
        if (InvokeRequired) { BeginInvoke(ApplyOverlayWindowState); return; }

        if (_config.OverlayEnabled)
        {
            if (!_overlay.Visible) _overlay.Show();
            _overlay.ApplyLayout(_config);
        }
        else
        {
            if (_overlay.Visible) _overlay.Hide();
        }
    }

    private void HandleAction(string action)
    {
        if (InvokeRequired) { BeginInvoke(() => HandleAction(action)); return; }

        switch (action)
        {
            case "toggle-overlay":
                _config.OverlayEnabled = !_config.OverlayEnabled;
                _config.Save();
                ApplyOverlayWindowState();
                break;
            case "toggle-lock":
                _config.ClickThrough = !_config.ClickThrough;
                _config.Save();
                ApplyOverlayWindowState();
                break;
            case "reset-pos":
                _config.PosX = -118;
                _config.PosY = 867;
                _config.Save();
                ApplyOverlayWindowState();
                break;
        }
    }

    private async Task BroadcastLoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(16)); // ~60 FPS
        while (await timer.WaitForNextTickAsync(ct))
        {
            try
            {
                var bars = _audio.SampleSpectrum();
                var media = _media.GetState();
                bool trackChanged = _trackChangedPulse;
                _trackChangedPulse = false;

                var payload = new
                {
                    bars,
                    energy = Math.Round(_audio.EnergyLevel, 3),
                    audioActive = _audio.IsReceivingAudio,
                    media = new
                    {
                        title = media.Title,
                        artist = media.Artist,
                        album = media.Album,
                        sourceApp = media.SourceApp,
                        isPlaying = media.IsPlaying,
                        positionSec = Math.Round(media.PositionSec, 2),
                        durationSec = Math.Round(media.DurationSec, 2),
                        hasCover = media.HasCover,
                        coverUrl = media.HasCover ? $"/api/cover?v={media.CoverVersion}" : "",
                        hasLyrics = media.HasLyrics,
                        lyricsVersion = media.LyricsVersion
                    },
                    trackChanged,
                    config = _config
                };

                _server.BroadcastFrame(JsonSerializer.Serialize(payload, JsonOpts));
            }
            catch { }
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == HotkeyService.WM_HOTKEY)
        {
            int id = m.WParam.ToInt32();
            switch (id)
            {
                case HotkeyService.HK_TOGGLE_OVERLAY:
                    HandleAction("toggle-overlay");
                    break;
                case HotkeyService.HK_TOGGLE_LOCK:
                    HandleAction("toggle-lock");
                    break;
                case HotkeyService.HK_PLAY_PAUSE:
                    _ = _media.SendMediaCommandAsync("playpause");
                    break;
                case HotkeyService.HK_NEXT:
                    _ = _media.SendMediaCommandAsync("next");
                    break;
                case HotkeyService.HK_PREV:
                    _ = _media.SendMediaCommandAsync("prev");
                    break;
            }
        }
        base.WndProc(ref m);
    }

    private void RestoreWindow()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    private void ExitApp()
    {
        _exiting = true;
        _loopCts.Cancel();
        _topMostTimer.Stop();
        _hotkeys?.Dispose();
        _audio.Dispose();
        _media.Dispose();
        _server.Dispose();
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        try { _overlay.Close(); _overlay.Dispose(); } catch { }
        Application.Exit();
    }
}
