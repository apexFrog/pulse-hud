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
    private readonly SemaphoreSlim _broadcastWake = new(0, 1);

    private HotkeyService? _hotkeys;
    private HudConfig _config;
    private long _configVersion = 1;
    private bool _trackChangedPulse;
    private bool _exiting;
    private bool _controlDeckVisible = true;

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
            BuildInitialStateJson = BuildFullSnapshotJson,
            UpdateConfig = ApplyIncomingConfig,
            SetRequester = (name, label) =>
            {
                _config.RequesterName = name;
                if (!string.IsNullOrWhiteSpace(label)) _config.RequesterLabel = label;
                _config.ShowRequester = !string.IsNullOrWhiteSpace(name);
                _config.Save();
                BumpConfigVersion();
            },
            TriggerAction = HandleAction
        };
        _server.Start();

        _media.ShouldFetchLyrics = () => _config.ShowLyrics;
        _media.ShouldFetchCover = () => _config.ShowCover;
        _media.TrackChanged += _ =>
        {
            _trackChangedPulse = true;
            WakeBroadcast();
        };
        _media.StateUpdated += WakeBroadcast;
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
            BumpConfigVersion();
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

        Resize += (_, _) =>
        {
            bool visibleNow = Visible && WindowState != FormWindowState.Minimized;
            if (visibleNow != _controlDeckVisible)
            {
                _controlDeckVisible = visibleNow;
                NotifyControlDeckVisibility(visibleNow);
            }
        };

        FormClosing += (_, e) =>
        {
            if (!_exiting)
            {
                e.Cancel = true;
                _controlDeckVisible = false;
                NotifyControlDeckVisibility(false);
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

    private void BumpConfigVersion()
    {
        Interlocked.Increment(ref _configVersion);
        WakeBroadcast();
    }

    private void WakeBroadcast()
    {
        try
        {
            if (_broadcastWake.CurrentCount == 0)
                _broadcastWake.Release();
        }
        catch { }
    }

    private void NotifyControlDeckVisibility(bool visible)
    {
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

    private void ApplyIncomingConfig(HudConfig next)
    {
        if (InvokeRequired) { BeginInvoke(() => ApplyIncomingConfig(next)); return; }

        bool lyricsTurnedOn = !_config.ShowLyrics && next.ShowLyrics;
        bool coverTurnedOn = !_config.ShowCover && next.ShowCover;

        _config = next;
        _config.Save();

        _audio.Sensitivity = (float)_config.Sensitivity;
        _audio.Smoothing = (float)_config.Smoothing;

        BumpConfigVersion();
        ApplyOverlayWindowState();

        if (lyricsTurnedOn || coverTurnedOn)
            _media.RefreshOptionalLookups();
    }

    private void ApplyOverlayWindowState()
    {
        if (InvokeRequired) { BeginInvoke(ApplyOverlayWindowState); return; }

        if (_config.OverlayEnabled)
        {
            if (!_overlay.Visible) _overlay.Show();
            _overlay.SetHostVisibility(true);
            _overlay.ApplyLayout(_config);
        }
        else
        {
            _overlay.SetHostVisibility(false);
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
                BumpConfigVersion();
                ApplyOverlayWindowState();
                break;
            case "toggle-lock":
                _config.ClickThrough = !_config.ClickThrough;
                _config.Save();
                BumpConfigVersion();
                ApplyOverlayWindowState();
                break;
            case "reset-pos":
                _config.PosX = -118;
                _config.PosY = 867;
                _config.Save();
                BumpConfigVersion();
                ApplyOverlayWindowState();
                break;
        }
    }

    private object BuildMediaDto(MediaTrackState media) => new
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
    };

    private string BuildFullSnapshotJson()
    {
        var bars = _audio.SampleSpectrum();
        var media = _media.GetState();
        var payload = new
        {
            bars,
            energy = Math.Round(_audio.EnergyLevel, 3),
            audioActive = _audio.IsReceivingAudio,
            media = BuildMediaDto(media),
            trackChanged = false,
            config = _config
        };
        return JsonSerializer.Serialize(payload, JsonOpts);
    }

    private async Task BroadcastLoopAsync(CancellationToken ct)
    {
        long lastConfigVer = -1;
        long lastMediaVer = -1;
        long lastMediaSyncTick = 0;

        while (!ct.IsCancellationRequested)
        {
            try
            {
                // Skip FFT & JSON completely if no WS client is connected (e.g. overlay hidden + Control Deck in tray)
                if (_server.ClientCount == 0)
                {
                    try { await _broadcastWake.WaitAsync(250, ct); } catch { break; }
                    continue;
                }

                long cfgVer = Interlocked.Read(ref _configVersion);
                long mediaVer = _media.StateVersion;
                bool trackChanged = _trackChangedPulse;
                _trackChangedPulse = false;

                var bars = _audio.SampleSpectrum();
                bool audioActive = _audio.IsReceivingAudio;
                var media = _media.GetState();
                long nowTick = Environment.TickCount64;

                bool includeConfig = cfgVer != lastConfigVer;
                bool includeMedia = mediaVer != lastMediaVer || trackChanged || (media.IsPlaying && (nowTick - lastMediaSyncTick) >= 1200);

                if (includeConfig) lastConfigVer = cfgVer;
                if (includeMedia)
                {
                    lastMediaVer = mediaVer;
                    lastMediaSyncTick = nowTick;
                }

                // Delta payload: ~10x smaller on regular 60 FPS frames when config/media are unchanged
                string json;
                if (includeConfig && includeMedia)
                {
                    json = JsonSerializer.Serialize(new
                    {
                        bars,
                        energy = Math.Round(_audio.EnergyLevel, 3),
                        audioActive,
                        media = BuildMediaDto(media),
                        trackChanged,
                        config = _config
                    }, JsonOpts);
                }
                else if (includeConfig)
                {
                    json = JsonSerializer.Serialize(new
                    {
                        bars,
                        energy = Math.Round(_audio.EnergyLevel, 3),
                        audioActive,
                        trackChanged,
                        config = _config
                    }, JsonOpts);
                }
                else if (includeMedia)
                {
                    json = JsonSerializer.Serialize(new
                    {
                        bars,
                        energy = Math.Round(_audio.EnergyLevel, 3),
                        audioActive,
                        media = BuildMediaDto(media),
                        trackChanged
                    }, JsonOpts);
                }
                else
                {
                    json = JsonSerializer.Serialize(new
                    {
                        bars,
                        energy = Math.Round(_audio.EnergyLevel, 3),
                        audioActive
                    }, JsonOpts);
                }

                _server.BroadcastFrame(json);

                // Adaptive frame pacing:
                // - Idle & silent: 250ms (4 FPS), wakes instantly on track/config change
                // - LowPowerMode: 33ms (~30 FPS)
                // - Normal active: 16ms (~60 FPS)
                int delayMs = (!audioActive && !media.IsPlaying && !includeConfig && !includeMedia)
                    ? 220
                    : (_config.LowPowerMode ? 33 : 16);

                try { await _broadcastWake.WaitAsync(delayMs, ct); } catch { break; }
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
        _controlDeckVisible = true;
        NotifyControlDeckVisibility(true);
    }

    private void ExitApp()
    {
        _exiting = true;
        _loopCts.Cancel();
        _broadcastWake.Dispose();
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
