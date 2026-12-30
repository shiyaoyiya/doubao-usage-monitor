using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;

namespace DoubaoUsageMonitor;

public sealed class MainController
{
    private Mutex? _mutex;
    private CancellationTokenSource _cts = new();
    private DispatcherTimer _uiTimer = new();
    private DispatcherTimer _trayTimer = new();

    // shared state (background watcher -> UI thread)
    private volatile IntPtr _hwnd = IntPtr.Zero;
    private volatile uint _pid;
    private volatile string _title = "";
    private volatile AnchorInfo _anchor = new();
    private volatile bool _workMode;
    private volatile UsageData? _data;
    private volatile bool _stale;
    private volatile bool _collecting;
    private volatile bool _paused;
    private volatile bool _panelOpen;
    private volatile string? _errorNote;
    private volatile bool _autoRefresh;
    private volatile bool _needRefresh;
    private volatile bool _pendingRefresh;
    private volatile bool _busySeen;
    private readonly object _stateLock = new();
    private readonly Dictionary<string, CachedUsage> _cache = new(StringComparer.Ordinal);
    private sealed class CachedUsage { public UsageData Data = null!; public bool Stale; }
    private DateTime _lastCollectAttempt = DateTime.MinValue;

    // silent CDP mode
    private volatile bool _cdpMode;
    private volatile bool _needSilentRead;
    private volatile bool _restartingDoubao;
    private DateTime _lastCdpCheck = DateTime.MinValue;
    private DateTime _lastCdpRead = DateTime.MinValue;
    private string _activeConvId = "";
    private int _cdpFailStreak;
    private DateTime _cdpFailSince = DateTime.MinValue;
    private WinForms.ToolStripMenuItem? _miSilent;
    private WinForms.ToolStripMenuItem? _miAutoSilent;
    private WinForms.ToolStripMenuItem? _miAutoRef;

    // persisted settings
    private volatile bool _autoSilent;
    private volatile bool _soundEnabled = true;
    private volatile bool _autoTakeoverBlocked;
    private DateTime _lastAutoTakeoverAttempt = DateTime.MinValue;
    private static readonly string SettingsDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DoubaoUsageMonitor");
    private static readonly string SettingsPath = Path.Combine(SettingsDir, "settings.json");
    private sealed class MonitorSettings
    {
        public bool AutoSilent { get; set; }
        public bool SoundEnabled { get; set; } = true;
    }

    private static MonitorSettings LoadSettings()
    {
        try
        {
            if (!File.Exists(SettingsPath)) return new MonitorSettings();
            var s = JsonSerializer.Deserialize<MonitorSettings>(File.ReadAllText(SettingsPath));
            return s ?? new MonitorSettings();
        }
        catch { return new MonitorSettings(); }
    }

    private void SaveSettings()
    {
        try
        {
            Directory.CreateDirectory(SettingsDir);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(new MonitorSettings
            {
                AutoSilent = _autoSilent,
                SoundEnabled = _soundEnabled
            }));
        }
        catch { }
    }

    // answer-completion sound (CDP turn state)
    private WinForms.ToolStripMenuItem? _miSound;
    private DateTime _lastTurnCheck = DateTime.MinValue;
    private string _turnConv = "";
    private string _turnMsgId = "";
    private bool _turnGenerating;
    private bool _turnAwaitSound;
    private bool _turnFinishedSuccess;
    private DateTime _turnFinishedAt = DateTime.MinValue;
    private bool _domEnded;
    private DateTime _domEndedAt = DateTime.MinValue;
    private DateTime _lastSoundAt = DateTime.MinValue;

    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "DoubaoUsageMonitor";

    private static bool IsAutoStartEnabled()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKeyPath, false);
            return key?.GetValue(RunValueName) is string s && !string.IsNullOrWhiteSpace(s);
        }
        catch { return false; }
    }

    private static void SetAutoStart(bool enabled)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKeyPath, true);
            if (key == null) return;
            if (enabled)
            {
                string? exe = Environment.ProcessPath;
                if (string.IsNullOrEmpty(exe)) return;
                key.SetValue(RunValueName, "\"" + exe + "\" --autostart");
            }
            else
            {
                if (key.GetValue(RunValueName) != null) key.DeleteValue(RunValueName, false);
            }
        }
        catch { }
    }

    // UI thread state
    private PillWindow? _pill;
    private DetailWindow? _panel;
    private IntPtr _pillHwnd = IntPtr.Zero;
    private IntPtr _panelHwnd = IntPtr.Zero;
    private bool _pillVisible;
    private bool _panelVisible;
    private bool _prevLeftDown;
    private bool _dark = true;
    private DateTime _lastThemeCheck = DateTime.MinValue;
    private WinForms.NotifyIcon? _tray;
    private WinForms.ToolStripMenuItem? _miPause;
    private string _lastTrayText = "";
    private int _lastPillX, _lastPillY, _lastPillW, _lastPillH;
    private bool _debug;
    private string _lastLayoutLog = "";

    private static void Log(string msg)
    {
        try
        {
            if (!Environment.GetCommandLineArgs().AsSpan().Contains("--debug")) return;
            File.AppendAllText(Path.Combine(Path.GetTempPath(), "DoubaoUsageMonitor.log"),
                $"{DateTime.Now:HH:mm:ss.fff} {msg}\r\n");
        }
        catch { }
    }

    public void Start()
    {
        _debug = Array.IndexOf(Environment.GetCommandLineArgs(), "--debug") >= 0;
        var settings = LoadSettings();
        _autoSilent = settings.AutoSilent;
        _soundEnabled = settings.SoundEnabled;
        if (_soundEnabled) AnswerSound.Preload();
        _mutex = new Mutex(true, @"Local\DoubaoUsageMonitor_SingleInstance", out bool createdNew);
        if (!createdNew)
        {
            System.Windows.Application.Current.Shutdown(0);
            return;
        }

        CreateWindowsAndTray();

        _uiTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(33)
        };
        _uiTimer.Tick += (_, _) => OnUiTick();
        _uiTimer.Start();

        Task.Run(() => BackgroundLoop());
        Task.Run(() => AnswerSoundLoop());
    }

    private async Task AnswerSoundLoop()
    {
        while (!_cts.IsCancellationRequested)
        {
            int delay = 120;
            try
            {
                if (_paused || !_soundEnabled || !_cdpMode || _restartingDoubao || _hwnd == IntPtr.Zero)
                {
                    delay = 250;
                }
                else
                {
                    long t0 = Environment.TickCount64;
                    await CheckAnswerSoundAsync();
                    int cost = (int)(Environment.TickCount64 - t0);
                    delay = Math.Max(25, 70 - cost);
                }
            }
            catch (Exception ex)
            {
                Log("turn check EX: " + ex.Message);
                delay = 300;
            }
            try { await Task.Delay(delay, _cts.Token); } catch { break; }
        }
    }

    private void CreateWindowsAndTray()
    {
        _pill = new PillWindow();
        _pill.Clicked += OnPillClicked;

        _panel = new DetailWindow();
        _panel.RefreshClicked += () => TriggerManualRefresh();
        _panel.CloseClicked += ClosePanel;

        _tray = new WinForms.NotifyIcon();
        try
        {
            var exe = Environment.ProcessPath;
            var icon = !string.IsNullOrEmpty(exe) ? Drawing.Icon.ExtractAssociatedIcon(exe) : null;
            _tray.Icon = icon ?? Drawing.SystemIcons.Application;
        }
        catch { _tray.Icon = Drawing.SystemIcons.Application; }
        _tray.Text = "豆包用量悬浮条";

        var menu = new WinForms.ContextMenuStrip();
        var miRefresh = new WinForms.ToolStripMenuItem("立即刷新");
        miRefresh.Click += (_, _) => System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(TriggerManualRefresh));
        var miSilent = new WinForms.ToolStripMenuItem("启用静默读取（重启豆包一次）");
        miSilent.Click += (_, _) => System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(EnableSilentMode));
        _miSilent = miSilent;
        var miAutoSilent = new WinForms.ToolStripMenuItem("自动保持静默（豆包正常打开时自动接管）") { CheckOnClick = true, Checked = _autoSilent };
        miAutoSilent.CheckedChanged += (_, _) =>
        {
            _autoSilent = miAutoSilent.Checked;
            SaveSettings();
            Log("autoSilent setting=" + _autoSilent);
            if (_autoSilent)
            {
                _autoTakeoverBlocked = false;
                _lastAutoTakeoverAttempt = DateTime.MinValue;
            }
        };
        _miAutoSilent = miAutoSilent;
        var miStartup = new WinForms.ToolStripMenuItem("开机自启") { CheckOnClick = true, Checked = IsAutoStartEnabled() };
        miStartup.CheckedChanged += (_, _) => SetAutoStart(miStartup.Checked);
        var miSound = new WinForms.ToolStripMenuItem("回答完成提示音") { CheckOnClick = true, Checked = _soundEnabled };
        miSound.CheckedChanged += (_, _) =>
        {
            _soundEnabled = miSound.Checked;
            if (_soundEnabled) AnswerSound.Preload();
            SaveSettings();
            Log("sound setting=" + _soundEnabled);
        };
        _miSound = miSound;
        var miSoundTest = new WinForms.ToolStripMenuItem("试听提示音");
        miSoundTest.Click += (_, _) => AnswerSound.Play();
        var miAuto = new WinForms.ToolStripMenuItem("自动读取（旧方式，会短暂弹出官方窗）") { CheckOnClick = true };
        miAuto.CheckedChanged += (_, _) =>
        {
            _autoRefresh = miAuto.Checked;
            if (_autoRefresh) _needRefresh = true;
            else { _needRefresh = false; _pendingRefresh = false; }
        };
        _miAutoRef = miAuto;
        var miPause = new WinForms.ToolStripMenuItem("暂停跟随") { CheckOnClick = true };
        miPause.CheckedChanged += (_, _) =>
        {
            _paused = miPause.Checked;
            if (_paused)
            {
                _turnConv = "";
                _turnMsgId = "";
                _turnGenerating = false;
                _turnAwaitSound = false;
            }
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_paused) { HidePill(); ClosePanel(); }
            }));
        };
        _miPause = miPause;
        var miExit = new WinForms.ToolStripMenuItem("退出");
        miExit.Click += (_, _) => System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(ExitApp));
        menu.Items.Add(miRefresh);
        menu.Items.Add(miSilent);
        menu.Items.Add(miAutoSilent);
        menu.Items.Add(miStartup);
        menu.Items.Add(miSound);
        menu.Items.Add(miSoundTest);
        menu.Items.Add(miAuto);
        menu.Items.Add(miPause);
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add(miExit);
        _tray.ContextMenuStrip = menu;
        _tray.DoubleClick += (_, _) => System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(TriggerManualRefresh));
        _tray.Visible = true;

        _trayTimer.Interval = TimeSpan.FromSeconds(1);
        _trayTimer.Tick += (_, _) => UpdateTrayText();
        _trayTimer.Start();
    }

    private void ExitApp()
    {
        try { _cts.Cancel(); } catch { }
        try { _uiTimer.Stop(); _trayTimer.Stop(); } catch { }
        try { if (_tray != null) { _tray.Visible = false; _tray.Dispose(); } } catch { }
        try { _mutex?.ReleaseMutex(); } catch { }
        try { System.Windows.Application.Current.Shutdown(0); } catch { }
    }

    private void EnableSilentMode()
    {
        RestartForSilent(autoMode: false, "manual");
    }

    private void StartAutoTakeover(string reason)
    {
        RestartForSilent(autoMode: true, reason);
    }

    private void RestartForSilent(bool autoMode, string reason)
    {
        if (_restartingDoubao) return;
        _restartingDoubao = true;
        _lastAutoTakeoverAttempt = DateTime.Now;
        Log((autoMode ? "auto takeover start: " : "manual silent restart: ") + reason);
        Task.Run(() =>
        {
            bool ok = false;
            string log = "";
            try { ok = SilentLauncher.RestartDoubaoWithDebugPort(out log); }
            catch (Exception ex) { log = "EX " + ex.Message; }
            Log((autoMode ? "auto takeover result: " : "manual silent result: ") + log);
            _hwnd = IntPtr.Zero;
            _lastCdpCheck = DateTime.MinValue;
            _lastCdpRead = DateTime.MinValue;
            _turnConv = "";
            _turnMsgId = "";
            _turnGenerating = false;
            _turnAwaitSound = false;
            _lastTurnCheck = DateTime.MinValue;
            _cdpFailStreak = 0;
            _cdpFailSince = DateTime.MinValue;
            _cdpMode = ok;
            _needSilentRead = true;
            _activeConvId = "";
            if (autoMode)
            {
                if (!ok) _autoTakeoverBlocked = true;
            }
            else if (ok)
            {
                _autoTakeoverBlocked = false;
            }
            _restartingDoubao = false;
            try
            {
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        string msg;
                        if (ok)
                        {
                            msg = autoMode ? "已自动重启豆包并启用静默读取" : "已重启豆包并启用静默读取";
                        }
                        else
                        {
                            msg = autoMode ? "自动接管失败，已停止自动重试，可在托盘手动启用静默读取" : "重启豆包失败，请查看 %TEMP%\\DoubaoUsageMonitor.log";
                        }
                        ToastWindow.ShowNotification(msg, ok);
                    }
                    catch { }
                }));
            }
            catch { }
        });
    }

    private async Task BackgroundLoop()
    {
        while (!_cts.IsCancellationRequested)
        {
            int sleep = 350;
            try
            {
                sleep = await PollOnce();
            }
            catch (Exception ex)
            {
                Log("poll EX: " + ex.Message);
                sleep = 500;
            }
            try { await Task.Delay(sleep, _cts.Token); } catch { break; }
        }
    }

    private async Task<int> PollOnce()
    {
        if (_paused) return 300;

        // 探测调试端口：窗口是否在前台都检测，豆包重启后能自动接管
        if ((DateTime.Now - _lastCdpCheck).TotalMilliseconds >= 2500)
        {
            _lastCdpCheck = DateTime.Now;
            bool avail = false;
            try { avail = await CdpReader.IsAvailableAsync(_cts.Token); } catch { }
            if (avail != _cdpMode)
            {
                _cdpMode = avail;
                Log("cdp mode=" + avail);
                if (avail)
                {
                    _cdpFailStreak = 0;
                    _cdpFailSince = DateTime.MinValue;
                    _needSilentRead = true;
                    _lastCdpRead = DateTime.MinValue;
                }
            }
        }

        if (_hwnd == IntPtr.Zero || !Native.IsWindow(_hwnd))
        {
            _hwnd = DoubaoFinder.FindMainWindow(out uint pid);
            _pid = pid;
            if (_hwnd == IntPtr.Zero)
            {
                _workMode = false;
                _title = "";
                return 600;
            }
            OnSessionMaybeChanged(DoubaoFinder.GetTitle(_hwnd), force: true);
        }

        // 自动接管：正常打开的豆包没有调试端口时，按需重启一次带上端口（只在用户勾选选项后生效）
        if (_autoSilent && !_cdpMode && !_restartingDoubao && !_autoTakeoverBlocked && !_paused
            && (DateTime.Now - _lastAutoTakeoverAttempt).TotalSeconds >= 6)
        {
            _lastAutoTakeoverAttempt = DateTime.Now;
            Log("auto takeover triggered: doubao running without debug port");
            StartAutoTakeover("detected-normal-launch");
            return 400;
        }

        string title = DoubaoFinder.GetTitle(_hwnd);
        if (title != _title)
        {
            OnSessionMaybeChanged(title, force: false);
        }

        // 回答完成提示音由独立的高频循环检测（见 AnswerSoundLoop），不受窗口跟随轮询间隔影响
        if (!Native.IsWindowVisible(_hwnd) || Native.IsIconic(_hwnd))
        {
            return 200;
        }

        if (!DoubaoFinder.IsForegroundOrOurs(_hwnd))
        {
            return 220;
        }

        if (_collecting) return 160;

        bool anchorOk = UiaReader.TryGetAnchor(_hwnd, out var a);
        if (anchorOk)
        {
            _anchor = a;
            _workMode = true;
        }
        else
        {
            _workMode = false;
            return 280;
        }

        bool busy = UiaReader.IsBusy(_hwnd);
        if (busy)
        {
            if (!_busySeen) Log("busy detected");
            _busySeen = true;
        }
        else if (_busySeen)
        {
            _busySeen = false;
            if (_cdpMode)
            {
                _needSilentRead = true;
                Log("busy finished -> silent refresh");
            }
            else
            {
                MarkCurrentStale();
                if (_autoRefresh) _pendingRefresh = true;
                if (_soundEnabled) TryPlayAnswerSound("uia-fallback");
                Log("busy finished -> mark stale");
            }
        }

        if (_cdpMode)
        {
            if (!busy && !_collecting)
            {
                bool due = (DateTime.Now - _lastCdpRead).TotalMilliseconds >= 1100;
                if (_needSilentRead || due)
                {
                    _needSilentRead = false;
                    StartCdpPoll();
                }
            }
            return busy ? 420 : 280;
        }

        if (_autoRefresh && _needRefresh)
        {
            _needRefresh = false;
            _pendingRefresh = true;
            Log("needRefresh -> pending");
        }

        bool inputEmpty = false;
        if (_pendingRefresh && !busy && !_panelOpen)
        {
            inputEmpty = UiaReader.InputIsEmpty(_hwnd);
            bool idle = Native.IdleMilliseconds() > 450;
            bool cooldown = (DateTime.Now - _lastCollectAttempt).TotalMilliseconds > 900;
            if (inputEmpty && idle && cooldown)
            {
                _pendingRefresh = false;
                _lastCollectAttempt = DateTime.Now;
                Log($"auto collect start title={_title}");
                StartCollect(_hwnd, _pid, _title);
            }
        }
        return busy ? 480 : (inputEmpty ? 320 : 500);
    }

    private void TryPlayAnswerSound(string source)
    {
        if (!_soundEnabled || _paused) return;
        if ((DateTime.Now - _lastSoundAt).TotalSeconds < 1.2) return;
        _lastSoundAt = DateTime.Now;
        Log("answer sound played (" + source + ")");
        AnswerSound.Play();
    }

    private async Task CheckAnswerSoundAsync()
    {
        var ts = await CdpReader.ReadTurnStateAsync("", _cts.Token);
        if (!ts.Ok) return;

        if (ts.Conv != _turnConv)
        {
            _turnConv = ts.Conv;
            _turnMsgId = ts.MessageId;
            _turnGenerating = ts.HasAssistant && (ts.Generating || ts.DomBusy);
            _domEnded = false;
            Log($"turn baseline conv={ts.Conv} msg={ts.MessageId} gen={_turnGenerating} dom={ts.DomBusy}");
            return;
        }

        // 输入框「停止生成」按钮在回答结束时最先消失（和官方完成状态同步），作为快速信号；
        // 但消息 store 的最终状态可能稍晚才写入，所以 DOM 结束后最多再等一小段让 store 落定。
        if (ts.DomBusy)
        {
            if (!_turnGenerating) Log($"answer generating: msg={ts.MessageId} dom={ts.DomBusy} store={ts.Generating}");
            _turnGenerating = true;
            _turnMsgId = ts.MessageId;
            _domEnded = false;
            return;
        }

        if (!_turnGenerating) return;

        if (ts.StopRecent)
        {
            _turnGenerating = false;
            _domEnded = false;
            Log("answer stopped by user -> no sound");
            return;
        }

        if (!ts.Generating)
        {
            _turnGenerating = false;
            _domEnded = false;
            if (ts.Success)
            {
                Log($"answer finished reason={ts.Reason} success={ts.Success} msg={ts.MessageId}");
                TryPlayAnswerSound("cdp:" + _turnConv);
            }
            else
            {
                Log($"answer finished without sound reason={ts.Reason} success={ts.Success} msg={ts.MessageId}");
            }
            return;
        }

        // DOM 已结束但 store 仍显示生成中：短等待 store 落定；超时则以 DOM 结束为准立即响铃
        if (!_domEnded)
        {
            _domEnded = true;
            _domEndedAt = DateTime.Now;
            Log("dom ended, waiting store settle");
        }
        else if ((DateTime.Now - _domEndedAt).TotalMilliseconds >= 120)
        {
            _turnGenerating = false;
            _domEnded = false;
            Log("answer finished (dom-only)");
            TryPlayAnswerSound("cdp-dom:" + _turnConv);
        }
    }

    private void OnSessionMaybeChanged(string newTitle, bool force)
    {
        lock (_stateLock)
        {
            string old = _title;
            if (!force && old == newTitle) return;
            if (_busySeen) MarkSessionStaleLocked(old);
            _title = newTitle;
            Log($"session changed: '{old}' -> '{newTitle}'");
            if (_cache.TryGetValue(newTitle, out var cached))
            {
                _data = cached.Data;
                _stale = cached.Stale;
            }
            else
            {
                _data = null;
                _stale = false;
            }
            _errorNote = null;
            _busySeen = false;
            _needRefresh = _autoRefresh;
            _pendingRefresh = false;
            _activeConvId = "";
            _needSilentRead = true;
        }
    }

    private void MarkSessionStaleLocked(string title)
    {
        if (_cache.TryGetValue(title, out var c))
        {
            c.Stale = true;
        }
        else if (title == _title && _data != null)
        {
            _cache[title] = new CachedUsage { Data = _data, Stale = true };
        }
    }

    private void MarkCurrentStale()
    {
        lock (_stateLock)
        {
            if (_data == null) return;
            _stale = true;
            MarkSessionStaleLocked(_title);
        }
    }

    private void StartCollect(IntPtr hwnd, uint pid, string sessionTitle)
    {
        if (_collecting) return;
        _collecting = true;
        Task.Run(() =>
        {
            CollectResult r;
            try { r = UiaReader.Collect(hwnd, pid); }
            catch (Exception ex) { r = new CollectResult { Log = "EX " + ex.Message }; }
            finally { _collecting = false; }
            Log($"collect done: ok={r.Ok} log={r.Log}");
            string? note = null;
            lock (_stateLock)
            {
                if (r.Ok && r.Data != null)
                {
                    r.Data.SessionKey = sessionTitle;
                    r.Data.UpdatedAt = DateTime.Now;
                    _cache[sessionTitle] = new CachedUsage { Data = r.Data, Stale = false };
                    if (sessionTitle == _title)
                    {
                        _data = r.Data;
                        _stale = false;
                        _errorNote = null;
                    }
                }
                else
                {
                    if (sessionTitle == _title)
                    {
                        if (_data != null) { _stale = true; MarkSessionStaleLocked(sessionTitle); }
                        _errorNote = "取不到官方用量，点击“立即刷新”重试";
                    }
                    else
                    {
                        note = $"ignore failed result for {sessionTitle}";
                    }
                }
            }
            if (note != null) Log(note);
        });
    }

    private void StartCdpPoll()
    {
        if (_collecting) return;
        _collecting = true;
        _lastCdpRead = DateTime.Now;
        IntPtr hwnd = _hwnd;
        string sessionTitle = _title;
        Task.Run(async () =>
        {
            string convId = "";
            try { if (hwnd != IntPtr.Zero && Native.IsWindow(hwnd)) UiaReader.TryGetActiveConversationId(hwnd, out convId); }
            catch { }
            CollectResult r;
            try { r = await CdpReader.ReadAsync(convId); }
            catch (Exception ex) { r = new CollectResult { Log = "cdp-ex:" + ex.Message }; }
            finally { _collecting = false; }
            ApplyCdpResult(sessionTitle, convId, r);
        });
    }

    private static bool SameUsage(UsageData a, UsageData b)
    {
        return a.Used == b.Used && a.Total == b.Total
            && Math.Abs(a.Percent - b.Percent) < 0.0005
            && Math.Abs(a.SysPct - b.SysPct) < 0.0005
            && Math.Abs(a.MsgPct - b.MsgPct) < 0.0005
            && Math.Abs(a.SkillPct - b.SkillPct) < 0.0005
            && Math.Abs(a.ToolPct - b.ToolPct) < 0.0005;
    }

    private void ApplyCdpResult(string sessionTitle, string convId, CollectResult r)
    {
        Log($"cdp done: ok={r.Ok} conv={convId} log={r.Log}");
        bool showBalloonFail = false;
        lock (_stateLock)
        {
            if (sessionTitle != _title) return;
            if (!_cdpMode) return;
            if (r.Ok && r.Data != null)
            {
                _cdpFailStreak = 0;
                _cdpFailSince = DateTime.MinValue;
                _activeConvId = convId;
                var old = _data;
                if (old != null && old.SessionKey == sessionTitle && SameUsage(old, r.Data))
                {
                    _stale = false;
                    _errorNote = null;
                    _cache[sessionTitle] = new CachedUsage { Data = old, Stale = false };
                    return;
                }
                if (old != null && old.SessionKey == sessionTitle)
                {
                    if (string.IsNullOrEmpty(r.Data.Quota) && !string.IsNullOrEmpty(old.Quota)) r.Data.Quota = old.Quota;
                    if (string.IsNullOrEmpty(r.Data.GiftText) && !string.IsNullOrEmpty(old.GiftText))
                    {
                        r.Data.GiftText = old.GiftText;
                        r.Data.GiftUsed = old.GiftUsed;
                        r.Data.GiftTotal = old.GiftTotal;
                    }
                }
                r.Data.SessionKey = sessionTitle;
                r.Data.UpdatedAt = DateTime.Now;
                _cache[sessionTitle] = new CachedUsage { Data = r.Data, Stale = false };
                _data = r.Data;
                _stale = false;
                _errorNote = null;
            }
            else if (r.Log.Contains("no-usage") || r.Log.Contains("no-conv"))
            {
                // 新会话还没有助手回复 / 页面还没选中会话：静默模式下显示“上下文 —”
                _cdpFailStreak = 0;
                _cdpFailSince = DateTime.MinValue;
                _activeConvId = convId;
                if (r.Log.Contains("no-conv"))
                {
                    _data = null;
                    _stale = false;
                    _cache.Remove(sessionTitle);
                }
                else if (_data != null && _data.SessionKey != sessionTitle)
                {
                    _data = null;
                    _stale = false;
                }
                _errorNote = null;
            }
            else
            {
                _cdpFailStreak++;
                if (_cdpFailSince == DateTime.MinValue) _cdpFailSince = DateTime.Now;
                // 页面刚启动时 store/chunk 可能还没就绪，给足 12 秒再判定失败，避免启动瞬间就降级
                if (_cdpFailStreak >= 4 && (DateTime.Now - _cdpFailSince).TotalSeconds >= 12)
                {
                    _cdpMode = false;
                    _errorNote = "静默读取失败，已切回按需读取";
                    showBalloonFail = true;
                    Log("cdp failed -> fallback to on-demand UIA: " + r.Log);
                }
            }
        }
        if (showBalloonFail)
        {
            try
            {
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
                {
                    try { _tray?.ShowBalloonTip(2600, "豆包用量", "静默读取失败，已切回按需读取（点胶囊或托盘可重试）", WinForms.ToolTipIcon.Warning); } catch { }
                }));
            }
            catch { }
        }
    }

    private void TriggerManualRefresh()
    {
        if (_collecting) return;
        if (_cdpMode)
        {
            _lastCdpRead = DateTime.MinValue;
            _needSilentRead = true;
            StartCdpPoll();
            return;
        }
        IntPtr hwnd = _hwnd;
        if (hwnd == IntPtr.Zero || !Native.IsWindow(hwnd) || !_workMode) return;
        _pendingRefresh = false;
        _lastCollectAttempt = DateTime.Now;
        Log("manual collect start");
        StartCollect(hwnd, _pid, _title);
    }

    private void EnsurePillShown()
    {
        if (_pill == null) return;
        if (_pillHwnd == IntPtr.Zero)
        {
            _pill.ShowActivated = false;
            _pill.Show();
            _pillHwnd = new System.Windows.Interop.WindowInteropHelper(_pill).Handle;
            Native.MakeOverlayWindow(_pillHwnd);
        }
        if (!_pillVisible)
        {
            _pillVisible = true;
        }
    }

    private void ShowPillAt(int x, int y, int w, int h)
    {
        EnsurePillShown();
        if (_pill == null) return;
        double scale = Math.Max(1.0, Native.GetDpiForWindow(_pillHwnd == IntPtr.Zero ? _hwnd : _pillHwnd) / 96.0);
        if (Math.Abs(_pill.Width - w / scale) > 0.2) _pill.Width = w / scale;
        if (Math.Abs(_pill.Height - h / scale) > 0.2) _pill.Height = h / scale;
        if (x != _lastPillX || y != _lastPillY || w != _lastPillW || h != _lastPillH)
        {
            Native.SetTopmostNoActivate(_pillHwnd, x, y, w, h);
            _lastPillX = x; _lastPillY = y; _lastPillW = w; _lastPillH = h;
        }
        else
        {
            Native.SetWindowPos(_pillHwnd, Native.HWND_TOPMOST, 0, 0, 0, 0,
                Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW | Native.SWP_NOOWNERZORDER);
        }
    }

    private void HidePill()
    {
        if (_pillHwnd != IntPtr.Zero && _pillVisible)
        {
            Native.ShowWindow(_pillHwnd, Native.SW_HIDE);
        }
        _pillVisible = false;
        _lastPillW = 0;
    }

    private void OpenPanel()
    {
        if (_panel == null || _pillHwnd == IntPtr.Zero || _panelOpen) return;
        _panelOpen = true;
        _panel.SetState(_data, _stale, _dark, _errorNote, _collecting);
        _panel.Width = 348;
        if (!_panelVisible)
        {
            _panel.Show();
            _panelHwnd = new System.Windows.Interop.WindowInteropHelper(_panel).Handle;
            Native.MakeOverlayWindow(_panelHwnd);
            _panelVisible = true;
        }
        _panel.UpdateLayout();
        PositionPanel();
        Native.ShowWindow(_panelHwnd, Native.SW_SHOWNOACTIVATE);
        Log("panel opened");
    }

    private void ClosePanel()
    {
        if (!_panelOpen) return;
        _panelOpen = false;
        if (_panelHwnd != IntPtr.Zero) Native.ShowWindow(_panelHwnd, Native.SW_HIDE);
        Log("panel closed");
    }

    private void PositionPanel()
    {
        if (_panel == null || _panelHwnd == IntPtr.Zero || _pillHwnd == IntPtr.Zero) return;
        double scale = Math.Max(1.0, Native.GetDpiForWindow(_panelHwnd) / 96.0);
        int pw = (int)Math.Ceiling((_panel.ActualWidth > 0 ? _panel.ActualWidth : 348) * scale);
        int ph = (int)Math.Ceiling((_panel.ActualHeight > 0 ? _panel.ActualHeight : 300) * scale);
        int screenW = 2560, screenH = 1440;
        try
        {
            screenW = WinForms.Screen.PrimaryScreen?.Bounds.Width ?? 2560;
            screenH = WinForms.Screen.PrimaryScreen?.Bounds.Height ?? 1440;
        }
        catch { }
        int px = _lastPillX + (_lastPillW - pw) / 2;
        int py = _lastPillY - ph - (int)(8 * scale);
        if (py < (int)(4 * scale)) py = _lastPillY + _lastPillH + (int)(8 * scale);
        if (px < 4) px = 4;
        if (px + pw > screenW - 4) px = screenW - pw - 4;
        Native.SetWindowPos(_panelHwnd, Native.HWND_TOPMOST, px, py, pw, ph,
            Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW | Native.SWP_NOOWNERZORDER);
        _panel.Width = pw / scale;
    }

    private void OnPillClicked()
    {
        if (_panelOpen) { ClosePanel(); return; }
        OpenPanel();
        // 用户主动点开胶囊时才读取最新官方用量；没有数据或数据已过期时自动读取一次。
        // 如果输入框里正有草稿（可能在打字/用输入法），不要抢焦点弹菜单，留给面板里的“读取用量/立即刷新”。
        if (!_collecting && _workMode && (_data == null || _stale))
        {
            if (_cdpMode)
            {
                TriggerManualRefresh();
            }
            else
            {
                IntPtr hwnd = _hwnd;
                if (hwnd != IntPtr.Zero && Native.IsWindow(hwnd) && UiaReader.InputIsEmpty(hwnd))
                {
                    Log("panel open -> manual collect");
                    TriggerManualRefresh();
                }
            }
        }
    }

    private bool SampleDark(IntPtr hwnd)
    {
        if ((DateTime.Now - _lastThemeCheck).TotalMilliseconds < 1500) return _dark;
        _lastThemeCheck = DateTime.Now;
        try
        {
            if (!Native.GetWindowRect(hwnd, out var wr)) return _dark;
            var a = _anchor;
            int sx = wr.Left + a.InputRight - 70;
            int sy = wr.Top + a.InputTop + 20;
            if (sx < 0 || sy < 0) return _dark;
            IntPtr dc = Native.GetDC(IntPtr.Zero);
            if (dc == IntPtr.Zero) return _dark;
            uint c = Native.GetPixel(dc, sx, sy);
            Native.ReleaseDC(IntPtr.Zero, dc);
            if (c == 0xFFFFFFFF) return _dark;
            int r = (int)(c & 0xFF), g = (int)((c >> 8) & 0xFF), b = (int)((c >> 16) & 0xFF);
            double lum = 0.299 * r + 0.587 * g + 0.114 * b;
            bool dark = lum < 128;
            if (dark != _dark) Log($"theme changed -> {(dark ? "dark" : "light")} (rgb {r},{g},{b})");
            _dark = dark;
        }
        catch { }
        return _dark;
    }

    private void OnUiTick()
    {
        IntPtr hwnd = _hwnd;
        bool canShow = hwnd != IntPtr.Zero && Native.IsWindow(hwnd) && !_paused && _workMode && _anchor.Valid
                       && DoubaoFinder.IsForegroundOrOurs(hwnd) && !Native.IsIconic(hwnd);

        bool leftDown = Native.IsLeftButtonDown();
        bool pressEdge = leftDown && !_prevLeftDown;
        _prevLeftDown = leftDown;

        if (!canShow)
        {
            if (_pillVisible) HidePill();
            if (_panelOpen) ClosePanel();
            return;
        }

        if (!Native.GetWindowRect(hwnd, out var wr)) return;
        double scale = Math.Max(1.0, Native.GetDpiForWindow(hwnd) / 96.0);
        var a = _anchor;
        bool dark = SampleDark(hwnd);
        UsageData? data = _data;
        bool stale = _stale;
        bool collecting = _collecting;
        string? errorNote = _errorNote;

        // choose text variant by measuring; always keep the pill inside the gap (never jump outside the input box)
        const int LFull = PillWindow.LevelFull, LCompact = PillWindow.LevelCompact, LTiny = PillWindow.LevelTiny;
        string fullText = PillWindow.BuildText(data, stale, LFull);
        string compText = PillWindow.BuildText(data, stale, LCompact);
        string tinyText = PillWindow.BuildText(data, stale, LTiny);
        bool hasData = data != null;
        int gapW = a.GapWidth;
        int gapAvailPx = gapW - (int)Math.Round(10 * scale);
        double fullDip = _pill!.MeasureTextWidth(fullText, LFull, hasData);
        double compDip = _pill.MeasureTextWidth(compText, LCompact, hasData);
        double tinyDip = _pill.MeasureTextWidth(tinyText, LTiny, hasData);
        int fullPx = (int)Math.Ceiling(fullDip * scale);
        int compPx = (int)Math.Ceiling(compDip * scale);
        int tinyPx = (int)Math.Ceiling(tinyDip * scale);
        int level;
        int widthPx;
        if (fullPx <= gapAvailPx) { level = LFull; widthPx = fullPx; }
        else if (compPx <= gapAvailPx) { level = LCompact; widthPx = compPx; }
        else { level = LTiny; widthPx = Math.Max(24, Math.Min(tinyPx, gapAvailPx)); }

        string? tip = data == null
            ? (errorNote ?? "尚无数据，点击读取")
            : (stale ? (errorNote ?? $"上次 {data.UpdatedAt:HH:mm} 的数据，可能已更新，点击读取") : null);
        _pill.SetState(data, stale, dark, level, tip);
        string layoutKey = $"{level}";
        if (layoutKey != _lastLayoutLog)
        {
            _lastLayoutLog = layoutKey;
            Log($"layout: level={level} fullPx={fullPx} compPx={compPx} tinyPx={tinyPx} gapAvail={gapAvailPx} chosen={widthPx}");
        }

        int pillH = (int)Math.Round(32 * scale);
        int gapLeft = wr.Left + a.GapLeft;
        int gapRight = wr.Left + a.GapRight;
        int x = gapLeft + (gapRight - gapLeft - widthPx) / 2;
        int centerY = wr.Top + a.RowTop + a.RowHeight / 2;
        int y = centerY - pillH / 2;
        ShowPillAt(x, y, widthPx, pillH);

        if (_panelOpen)
        {
            bool panelChanged = _panel!.SetState(data, stale, dark, errorNote, collecting);
            if (panelChanged) _panel.UpdateLayout();
            PositionPanel();
        }

        if (pressEdge && _panelOpen && _panelHwnd != IntPtr.Zero)
        {
            Native.GetCursorPos(out var pt);
            Native.GetWindowRect(_panelHwnd, out var pr);
            Native.GetWindowRect(_pillHwnd, out var plr);
            bool inPanel = pt.X >= pr.Left && pt.X < pr.Right && pt.Y >= pr.Top && pt.Y < pr.Bottom;
            bool inPill = pt.X >= plr.Left && pt.X < plr.Right && pt.Y >= plr.Top && pt.Y < plr.Bottom;
            if (!inPanel && !inPill) ClosePanel();
        }
    }

    private void UpdateTrayText()
    {
        if (_tray == null) return;
        string text;
        string prefix = _cdpMode ? "豆包用量(静默)：" : "豆包用量：";
        if (_paused) text = "豆包用量：已暂停跟随";
        else if (_hwnd == IntPtr.Zero || !Native.IsWindow(_hwnd)) text = prefix + "等待豆包启动";
        else if (!_workMode) text = "豆包用量：普通对话中（已隐藏）";
        else
        {
            var d = _data;
            if (d == null) text = _collecting ? prefix + "正在读取…" : (_cdpMode ? prefix + "等待会话数据" : prefix + "点击胶囊读取");
            else text = $"{prefix}{(_stale ? "上次 " : "")}{d.Percent:0.0}% · {d.Used}/{d.Total}";
        }
        if (text.Length > 60) text = text[..60];
        if (text != _lastTrayText)
        {
            _lastTrayText = text;
            try { _tray.Text = text; } catch { }
        }
        if (_miSilent != null)
        {
            string st = _cdpMode ? "静默读取：已启用" : (_restartingDoubao ? "正在重启豆包…" : "启用静默读取（重启豆包一次）");
            if (_miSilent.Text != st) _miSilent.Text = st;
            bool en = !_cdpMode && !_restartingDoubao;
            if (_miSilent.Enabled != en) _miSilent.Enabled = en;
        }
        if (_miAutoRef != null && _miAutoRef.Enabled == _cdpMode) _miAutoRef.Enabled = !_cdpMode;
    }
}
