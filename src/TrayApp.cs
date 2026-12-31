// 托盘主控制器：系统消息入口、触发机制、上下文采集编排、设置应用与生命周期管理。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;
using Timer = System.Windows.Forms.Timer;

namespace Zhongyi
{
    internal sealed class TrayApp : ApplicationContext
    {
        // 全局单次触发与连按两次触发分别注册为两个 SysHotKey ID。
        private const int HotkeyId = 0x5A59;
        private const int DoubleTriggerHotkeyId = 0x5A5A;
        // 连按判定的时间窗：过短视为按键抖动，过长视为两次独立操作。
        private const double DoublePressMinMs = 80;
        private const double DoublePressMaxMs = 1000;
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValueName = "Zhongyi";

        // 隐藏的 STATIC 消息窗口：接收剪贴板变更、全局热键及应用自定义消息，无需可见窗体。
        private sealed class MessageWindow : NativeWindow, IDisposable
        {
            private readonly TrayApp _app;

            public MessageWindow(TrayApp app)
            {
                _app = app;
                CreateParams cp = new CreateParams();
                cp.ClassName = "STATIC";
                cp.Caption = "Zhongyi.MessageWindow";
                cp.Style = 0;
                cp.ExStyle = 0;
                CreateHandle(cp);
            }

            protected override void WndProc(ref Message m)
            {
                try
                {
                    if (m.Msg == Native.WM_CLIPBOARDUPDATE)
                    {
                        _app.OnClipboardUpdate();
                        return;
                    }
                    if (m.Msg == Native.WM_HOTKEY)
                    {
                        int id = m.WParam.ToInt32();
                        if (id == HotkeyId)
                        {
                            _app.OnHotkey();
                            return;
                        }
                        if (id == DoubleTriggerHotkeyId)
                        {
                            _app.OnDoubleTriggerHotkey();
                            return;
                        }
                    }
                    if (m.Msg == Native.WM_APP_ACTIVATE)
                    {
                        _app.OnExternalActivate();
                        return;
                    }
                    if (m.Msg == Native.WM_APP_THEME_CHANGED)
                    {
                        _app.OnSystemThemeChanged();
                        return;
                    }
                    if (m.Msg == Native.WM_APP_UPDATE_AVAILABLE)
                    {
                        _app.OnUpdateAvailable();
                        return;
                    }
                }
                catch (Exception ex)
                {
                    Diag.Exception("MessageWindow handler failed (msg=0x" + m.Msg.ToString("X") + ")", ex);
                }
                base.WndProc(ref m);
            }

            public void Dispose()
            {
                if (Handle != IntPtr.Zero) DestroyHandle();
            }
        }

        private readonly bool _openSettingsOnStartup;
        private readonly int _currentPid;
        private readonly MessageWindow _window;
        private readonly NotifyIcon _tray;
        private readonly Icon _appIcon;
        private readonly bool _ownsIcon;
        private readonly Timer _trayClickTimer;

        // 当前生效的设置与色板；浮窗按需复用，译文缓存贯穿整个进程生命周期。
        private AppSettings _settings;
        private Palette _palette;
        private ContextMenuStrip _menu;
        private ToolStripMenuItem _doubleCopyItem;
        private ToolStripMenuItem _autoStartItem;
        private PopupForm _popup;
        private readonly TranslationCache _translationCache = new TranslationCache();
        private SettingsForm _settingsForm;
        private Timer _startupTimer;
        private UpdateInfo _pendingUpdate;
        private CancellationTokenSource _updateCts;
        private bool _updateInProgress;
        private Timer _exitTimer;
        private bool _hotkeyRegistered;
        private string _registeredHotkey = string.Empty;
        private bool _triggerHotkeyRegistered;
        private string _registeredTriggerHotkey = string.Empty;
        // 上次按下连按触发键的时刻，用于 80~1000ms 双击判定。
        private DateTime _lastTriggerHotkeyAt = DateTime.MinValue;
        private bool _exiting;
        private bool _traySingleClickPending;
        private bool _systemEventsHooked;
        // 剪贴板连续两次相同内容的时间窗用于识别「连按两次 Ctrl+C」。
        private string _lastClipText;
        private DateTime _lastClipAt = DateTime.MinValue;
        // 程序自己写剪贴板或模拟复制期间的时间窗，避免把自身操作误判为用户触发。
        private DateTime _ignoreClipboardUntil = DateTime.MinValue;
        // 每次新触发自增，异步流程据此丢弃已过期的旧请求结果。
        private int _selectionRequestId;
        private bool _keyboardContextBusy;
        // 键盘方式取上下文的风险名单：浏览器/终端/外壳一律不做，避免误改用户选区或触发快捷键。
        private static readonly HashSet<string> BrowsersAndShells = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "msedge", "chrome", "firefox", "brave", "opera", "vivaldi",
            "explorer", "shellexperiencehost", "searchhost", "startmenuexperiencehost",
            "windowsterminal", "wt", "cmd", "powershell", "pwsh", "conhost"
        };
        // 已知无 UIA 文本提供程序、但允许键盘回退取上下文的编辑器白名单。
        private static readonly HashSet<string> KeyboardContextEditors = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "wps", "kwps", "winword", "wpp", "et", "soffice", "soffice.bin",
            "code", "obsidian", "notepad", "notepad++", "typora", "marktext",
            "sublime_text", "idea64", "pycharm64", "devenv", "eclipse", "notion"
        };

        public bool IsExiting { get { return _exiting; } }

        public TrayApp(bool openSettingsOnStartup)
        {
            _openSettingsOnStartup = openSettingsOnStartup;
            _currentPid = Process.GetCurrentProcess().Id;
            _settings = SettingsStore.Load();
            _palette = Themes.Resolve(_settings.Theme);

            _appIcon = LoadAppIcon(out _ownsIcon);
            _tray = new NotifyIcon();
            _tray.Icon = _appIcon;
            _tray.Text = BuildTrayText();
            _tray.Visible = true;
            _trayClickTimer = new Timer();
            _trayClickTimer.Interval = Math.Max(300, SystemInformation.DoubleClickTime + 40);
            _trayClickTimer.Tick += delegate
            {
                _trayClickTimer.Stop();
                if (!_traySingleClickPending || _exiting) return;
                _traySingleClickPending = false;
                ShowLastTranslationClicked();
            };
            _tray.MouseClick += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left) return;
                if (e.Clicks > 1)
                {
                    _traySingleClickPending = false;
                    _trayClickTimer.Stop();
                    return;
                }
                _traySingleClickPending = true;
                _trayClickTimer.Stop();
                _trayClickTimer.Start();
            };
            _tray.DoubleClick += delegate
            {
                _traySingleClickPending = false;
                _trayClickTimer.Stop();
                OpenSettings();
            };

            _window = new MessageWindow(this);
            bool clipboardOk = Native.AddClipboardFormatListener(_window.Handle);
            if (!clipboardOk)
            {
                Diag.Error("AddClipboardFormatListener failed: " + Marshal.GetLastWin32Error().ToString());
            }
            Diag.Info("TrayApp init: clipboardListener=" + clipboardOk.ToString() +
                      ", doubleTriggerMode=" + (IsCustomTriggerEnabled(_settings) ? _settings.TriggerHotkey : (IsClipboardDoubleCopyEnabled(_settings) ? "clipboard:" + TriggerName : "off")) +
                      ", globalHotkey=" + (string.IsNullOrEmpty(_settings.Hotkey) ? "(none)" : _settings.Hotkey) +
                      ", explain=" + _settings.ExplainSelection.ToString());

            string startupHotkeyError = null;
            if (!string.IsNullOrEmpty(_settings.Hotkey))
            {
                string error;
                if (!TryRegisterHotkey(_settings.Hotkey, out error))
                {
                    startupHotkeyError = error;
                    Diag.Error("Unable to register hotkey at startup: " + error);
                }
                else
                {
                    Diag.Info("Global hotkey registered at startup: " + _registeredHotkey);
                }
            }
            string startupTriggerError = null;
            if (IsCustomTriggerEnabled(_settings))
            {
                string error;
                if (!TryRegisterTriggerHotkey(_settings.TriggerHotkey, out error))
                {
                    startupTriggerError = error;
                    Diag.Error("Unable to register double-trigger hotkey at startup: " + error);
                }
                else
                {
                    Diag.Info("Double-trigger hotkey registered at startup: " + _registeredTriggerHotkey);
                }
            }

            RebuildTrayMenu();
            HookSystemEvents();

            if (_openSettingsOnStartup || string.IsNullOrWhiteSpace(_settings.ApiKey))
            {
                _startupTimer = new Timer();
                _startupTimer.Interval = 220;
                _startupTimer.Tick += StartupTimerTick;
                _startupTimer.Start();
            }

            if (startupHotkeyError != null)
            {
                Notify("全局快捷键未启用", startupHotkeyError, ToolTipIcon.Warning);
            }
            if (startupTriggerError != null)
            {
                Notify("连按两次快捷键未启用", startupTriggerError, ToolTipIcon.Warning);
            }
            if (Diagnostics.PreviousSessionAbnormal)
            {
                Notify("上次运行未正常退出", "如需排查自动退出，请右键托盘图标 →“导出诊断日志…”，把生成的文件发给开发者。", ToolTipIcon.Warning);
            }
            if (_settings.CheckUpdates)
            {
                CheckForUpdatesAtStartup();
            }
        }

        // 启动时后台检查 GitHub 最新 Release，不阻塞托盘初始化；关闭开关时不调用。
        private async void CheckForUpdatesAtStartup()
        {
            try
            {
                await Task.Delay(1500);
                if (_exiting || _settings == null || !_settings.CheckUpdates) return;
                Diag.Info("Update check started");
                UpdateInfo info = await UpdateService.CheckForUpdateAsync(UpdateService.CurrentVersion, CancellationToken.None);
                if (info == null)
                {
                    Diag.Info("Update check completed: up to date");
                    return;
                }
                if (_exiting || _settings == null || !_settings.CheckUpdates) return;
                _pendingUpdate = info;
                Diag.Info("Update available: latest=" + info.TagName + ", current=" + UpdateService.FormatVersion(UpdateService.CurrentVersion));
                if (_window != null && _window.Handle != IntPtr.Zero)
                {
                    Native.PostMessage(_window.Handle, Native.WM_APP_UPDATE_AVAILABLE, IntPtr.Zero, IntPtr.Zero);
                }
            }
            catch (Exception ex)
            {
                // 启动检查失败保持静默，只写诊断日志，不打扰正常翻译。
                Diag.Warn("Update check failed: " + ex.Message);
            }
        }

        private static string BuildUpdatePrompt(UpdateInfo info)
        {
            string current = UpdateService.FormatVersion(UpdateService.CurrentVersion);
            return "发现新版本 " + info.TagName + "（当前版本 v" + current + "）。\n\n是否立即更新？\n点击“是”后将自动下载并替换当前程序，完成后自动重启。";
        }

        // 在 UI 线程弹出启动检查的更新确认框；确认后进入下载与自动更新流程。
        private async void OnUpdateAvailable()
        {
            UpdateInfo info = _pendingUpdate;
            if (info == null || _exiting || _updateInProgress) return;
            DialogResult answer = MessageBox.Show(BuildUpdatePrompt(info), "中意 · 检查更新", MessageBoxButtons.YesNo, MessageBoxIcon.Information, MessageBoxDefaultButton.Button1);
            if (answer != DialogResult.Yes)
            {
                Diag.Info("Update declined: latest=" + info.TagName);
                return;
            }
            await StartUpdateDownloadAsync(info);
        }

        // 设置页“检查更新”按钮：主动查询最新 Release，给出明确的新版本/已是最新/失败提示。
        private async Task CheckForUpdatesManuallyAsync(SettingsForm owner, CancellationToken cancellationToken)
        {
            if (_exiting) return;
            if (_updateInProgress)
            {
                try { MessageBox.Show(owner, "更新正在进行中，请稍候…", "中意 · 检查更新", MessageBoxButtons.OK, MessageBoxIcon.Information); } catch { }
                return;
            }
            try
            {
                Diag.Info("Manual update check requested");
                UpdateInfo info = await UpdateService.CheckForUpdateAsync(UpdateService.CurrentVersion, cancellationToken);
                if (_exiting || owner == null || owner.IsDisposed) return;
                if (info == null)
                {
                    Diag.Info("Manual update check completed: up to date");
                    owner.ShowUpToDateHint();
                    return;
                }
                Diag.Info("Manual update check found: latest=" + info.TagName);
                DialogResult answer = MessageBox.Show(owner, BuildUpdatePrompt(info), "中意 · 检查更新",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Information, MessageBoxDefaultButton.Button1);
                if (answer != DialogResult.Yes)
                {
                    Diag.Info("Manual update declined: latest=" + info.TagName);
                    return;
                }
                Diag.Info("Manual update accepted: latest=" + info.TagName);
                if (_exiting || owner.IsDisposed) return;
                await StartUpdateDownloadAsync(info);
            }
            catch (OperationCanceledException)
            {
                Diag.Info("Manual update check canceled");
            }
            catch (Exception ex)
            {
                Diag.Warn("Manual update check failed: " + ex.Message);
                if (_exiting || owner == null || owner.IsDisposed) return;
                try
                {
                    string detail = ex is UpdateException ? ex.Message : "检查更新失败：" + ex.Message;
                    MessageBox.Show(owner, detail, "中意 · 检查更新", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                catch
                {
                }
            }
        }

        // 下载到程序同目录的 .new 文件并校验，然后启动独立脚本等待本进程退出后替换并重启。
        private async Task StartUpdateDownloadAsync(UpdateInfo info)
        {
            if (_updateInProgress || _exiting) return;
            _updateInProgress = true;
            string targetPath = Application.ExecutablePath;
            string newPath = targetPath + ".new";
            CancellationTokenSource cts = new CancellationTokenSource();
            _updateCts = cts;
            try
            {
                Diag.Info("Update download started: latest=" + info.TagName + ", bytes=" + info.AssetSize.ToString());
                Notify("中意正在更新", "正在下载 " + info.TagName + "…", ToolTipIcon.Info);
                try
                {
                    if (File.Exists(newPath)) File.Delete(newPath);
                }
                catch
                {
                }
                await UpdateService.DownloadUpdateAsync(info, newPath, null, cts.Token);
                if (_exiting)
                {
                    try { if (File.Exists(newPath)) File.Delete(newPath); } catch { }
                    return;
                }
                UpdateService.ValidateDownloadedExecutable(newPath, info);
                Diag.Info("Update downloaded and validated: bytes=" + new FileInfo(newPath).Length.ToString());
                UpdateService.StartUpdater(newPath, targetPath, Process.GetCurrentProcess().Id);
                Diag.Info("Update handoff: restarting into " + info.TagName);
                BeginExit();
            }
            catch (Exception ex)
            {
                _updateInProgress = false;
                Diag.Warn("Update failed: " + ex.Message);
                if (_exiting) return;
                try { if (File.Exists(newPath)) File.Delete(newPath); } catch { }
                try
                {
                    string detail = ex is UnauthorizedAccessException
                        ? "程序所在目录没有写入权限。请把 Zhongyi.exe 移到可写目录，或从 GitHub Releases 手动下载最新版本。"
                        : ex.Message;
                    MessageBox.Show("自动更新失败：" + detail + "\n\n请稍后重试，或从 GitHub Releases 手动下载最新版本。",
                        "中意 · 更新失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                catch
                {
                }
            }
            finally
            {
                if (ReferenceEquals(_updateCts, cts)) _updateCts = null;
                try { cts.Dispose(); } catch { }
            }
        }

        private static Icon LoadAppIcon(out bool ownsIcon)
        {
            ownsIcon = false;
            try
            {
                Icon icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (icon != null)
                {
                    ownsIcon = true;
                    return icon;
                }
            }
            catch
            {
            }
            return SystemIcons.Application;
        }

        private void StartupTimerTick(object sender, EventArgs e)
        {
            if (_startupTimer != null)
            {
                _startupTimer.Stop();
                _startupTimer.Dispose();
                _startupTimer = null;
            }
            if (_exiting) return;
            if (_openSettingsOnStartup || string.IsNullOrWhiteSpace(_settings.ApiKey))
            {
                OpenSettings();
            }
        }

        private string TriggerName
        {
            get { return string.IsNullOrEmpty(_settings.TriggerHotkey) ? "Ctrl+C" : _settings.TriggerHotkey; }
        }

        private static bool IsCustomTriggerEnabled(AppSettings settings)
        {
            return settings != null && settings.DoubleCopy &&
                   !string.Equals(settings.TriggerHotkey ?? string.Empty, "Ctrl+C", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsClipboardDoubleCopyEnabled(AppSettings settings)
        {
            return settings != null && settings.DoubleCopy &&
                   string.Equals(settings.TriggerHotkey ?? string.Empty, "Ctrl+C", StringComparison.OrdinalIgnoreCase);
        }

        private static bool SameHotkey(string first, string second)
        {
            HotkeySpec firstSpec;
            HotkeySpec secondSpec;
            return HotkeySpec.TryParse(first ?? string.Empty, out firstSpec) &&
                   HotkeySpec.TryParse(second ?? string.Empty, out secondSpec) &&
                   string.Equals(firstSpec.Text, secondSpec.Text, StringComparison.OrdinalIgnoreCase);
        }

        private string BuildTrayText()
        {
            string text;
            if (_settings.DoubleCopy)
            {
                text = "中意 · 选中文字后连按两次 " + TriggerName + " 翻译";
            }
            else if (!string.IsNullOrEmpty(_settings.Hotkey))
            {
                text = "中意 · 选中文字后按 " + _settings.Hotkey + " 翻译";
            }
            else
            {
                text = "中意 · 点击托盘菜单翻译剪贴板";
            }
            if (text.Length > 62) text = text.Substring(0, 62);
            return text;
        }

        private void UpdateTrayText()
        {
            _tray.Text = BuildTrayText();
        }

        private ToolStripMenuItem MenuItem(string text)
        {
            ToolStripMenuItem item = new ToolStripMenuItem(text);
            item.ForeColor = _palette.Text;
            item.Font = Ui.Body(13f);
            return item;
        }

        private void RebuildTrayMenu()
        {
            ContextMenuStrip menu = new ContextMenuStrip();
            ToolStripProfessionalRenderer renderer = new ToolStripProfessionalRenderer(new ThemeColorTable(_palette));
            renderer.RoundedEdges = false;
            menu.Renderer = renderer;
            menu.ShowImageMargin = false;
            menu.ShowCheckMargin = false;
            menu.Font = Ui.Body(13f);
            menu.BackColor = _palette.Surface;
            menu.ForeColor = _palette.Text;

            // 「打开上次翻译」与剪贴板动作刻意分开：内存中的上一条记录与当前剪贴板内容无关。
            ToolStripMenuItem lastRecord = MenuItem("打开上次翻译");
            lastRecord.Click += delegate { ShowLastTranslationClicked(); };
            menu.Opening += delegate
            {
                bool hasRecord = _translationCache.Count > 0;
                lastRecord.Enabled = hasRecord;
                lastRecord.Text = hasRecord ? "打开上次翻译" : "打开上次翻译（暂无记录）";
            };

            ToolStripMenuItem translate = MenuItem("翻译剪贴板");
            translate.Click += delegate { TranslateClipboardClicked(); };

            ToolStripMenuItem manual = MenuItem("手动输入翻译…");
            manual.Click += delegate { OpenManualInput(); };

            _doubleCopyItem = MenuItem("连按两次 " + TriggerName + " 触发翻译");
            _doubleCopyItem.Click += ToggleDoubleCopyClicked;

            _autoStartItem = MenuItem("开机自动启动");
            _autoStartItem.Click += ToggleAutoStartClicked;

            ToolStripMenuItem exportLogs = MenuItem("导出诊断日志…");
            exportLogs.Click += delegate { ExportDiagnosticsClicked(); };

            ToolStripMenuItem settings = MenuItem("设置…");
            settings.Click += delegate { OpenSettings(); };

            ToolStripMenuItem exit = MenuItem("退出中意");
            exit.Click += delegate { BeginExit(); };

            menu.Items.Add(lastRecord);
            menu.Items.Add(translate);
            menu.Items.Add(manual);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(_doubleCopyItem);
            menu.Items.Add(_autoStartItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(exportLogs);
            menu.Items.Add(settings);
            menu.Items.Add(exit);

            ContextMenuStrip old = _tray.ContextMenuStrip;
            _tray.ContextMenuStrip = menu;
            _menu = menu;
            if (old != null) DisposeMenuLater(old);
            UpdateToggleLabels();
        }

        // 延迟释放旧菜单，避开 WinForms 仍在显示旧 ContextMenuStrip 时直接 Dispose 引发异常。
        private void DisposeMenuLater(ContextMenuStrip menu)
        {
            Timer timer = new Timer();
            timer.Interval = 1000;
            timer.Tick += delegate
            {
                timer.Stop();
                timer.Dispose();
                try { menu.Dispose(); } catch { }
            };
            timer.Start();
        }

        private void UpdateToggleLabels()
        {
            if (_doubleCopyItem != null)
            {
                _doubleCopyItem.Text = (_settings.DoubleCopy ? "✓  " : "　　") + "连按两次 " + TriggerName + " 触发翻译";
            }
            if (_autoStartItem != null)
            {
                _autoStartItem.Text = (_settings.AutoStart ? "✓  " : "　　") + "开机自动启动";
            }
        }

        private void HookSystemEvents()
        {
            try
            {
                SystemEvents.UserPreferenceChanged += SystemPreferenceChanged;
                SystemEvents.SessionEnding += SystemSessionEnding;
                _systemEventsHooked = true;
            }
            catch (Exception ex)
            {
                Diag.Exception("Unable to listen for system events", ex);
            }
        }

        private void UnhookSystemEvents()
        {
            if (!_systemEventsHooked) return;
            try { SystemEvents.UserPreferenceChanged -= SystemPreferenceChanged; } catch { }
            try { SystemEvents.SessionEnding -= SystemSessionEnding; } catch { }
            _systemEventsHooked = false;
        }

        private void SystemSessionEnding(object sender, SessionEndingEventArgs e)
        {
            Diag.Info("Windows session ending: " + e.Reason.ToString());
            Diagnostics.EndSession();
        }

        private void SystemPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (_exiting || _window == null || _window.Handle == IntPtr.Zero) return;
            try
            {
                Native.PostMessage(_window.Handle, Native.WM_APP_THEME_CHANGED, IntPtr.Zero, IntPtr.Zero);
            }
            catch
            {
            }
        }

        private void OnSystemThemeChanged()
        {
            if (_exiting) return;
            if (Themes.NormalizeMode(_settings.Theme) != "system") return;
            Palette resolved = Themes.Resolve("system");
            if (ReferenceEquals(resolved, _palette)) return;
            _palette = resolved;
            DisposePopup();
            RebuildTrayMenu();
            UpdateTrayText();
        }

        private void Notify(string title, string text, ToolTipIcon icon)
        {
            try
            {
                _tray.BalloonTipTitle = title;
                _tray.BalloonTipText = text;
                _tray.BalloonTipIcon = icon;
                _tray.ShowBalloonTip(3600);
            }
            catch
            {
            }
        }

        // 注册全局热键时加 MOD_NOREPEAT，避免长按产生连续触发；错误码 1409 表示已被其他程序占用。
        private bool TryRegisterHotkeyCore(int id, HotkeySpec hotkey, string label, out string error)
        {
            error = null;
            if (_window == null || _window.Handle == IntPtr.Zero)
            {
                error = "窗口尚未就绪。";
                return false;
            }
            if (!Native.RegisterHotKey(_window.Handle, id, hotkey.Modifiers | Native.MOD_NOREPEAT, hotkey.VirtualKey))
            {
                int code = Marshal.GetLastWin32Error();
                if (code == 1409) error = label + "已被其他程序占用。";
                else error = "无法注册" + label + "（错误代码 " + code.ToString() + "）。";
                Diag.Debug("RegisterHotKey failed for " + label + ": " + code.ToString());
                return false;
            }
            return true;
        }

        private bool TryRegisterHotkey(string spec, out string error)
        {
            error = null;
            _hotkeyRegistered = false;
            _registeredHotkey = string.Empty;
            if (string.IsNullOrEmpty(spec)) return true;
            HotkeySpec hotkey;
            if (!HotkeySpec.TryParse(spec, out hotkey))
            {
                error = "快捷键格式不正确。";
                return false;
            }
            if (!TryRegisterHotkeyCore(HotkeyId, hotkey, "全局快捷键", out error)) return false;
            _hotkeyRegistered = true;
            _registeredHotkey = hotkey.Text;
            return true;
        }

        private bool TryRegisterTriggerHotkey(string spec, out string error)
        {
            error = null;
            _triggerHotkeyRegistered = false;
            _registeredTriggerHotkey = string.Empty;
            if (string.IsNullOrEmpty(spec)) return true;
            HotkeySpec hotkey;
            if (!HotkeySpec.TryParse(spec, out hotkey))
            {
                error = "连按两次的快捷键格式不正确。";
                return false;
            }
            if (!TryRegisterHotkeyCore(DoubleTriggerHotkeyId, hotkey, "连按两次快捷键", out error)) return false;
            _triggerHotkeyRegistered = true;
            _registeredTriggerHotkey = hotkey.Text;
            return true;
        }

        private void UnregisterCurrentHotkey()
        {
            if (_hotkeyRegistered && _window != null && _window.Handle != IntPtr.Zero)
            {
                try { Native.UnregisterHotKey(_window.Handle, HotkeyId); } catch { }
            }
            _hotkeyRegistered = false;
            _registeredHotkey = string.Empty;
        }

        private void UnregisterCurrentTriggerHotkey()
        {
            if (_triggerHotkeyRegistered && _window != null && _window.Handle != IntPtr.Zero)
            {
                try { Native.UnregisterHotKey(_window.Handle, DoubleTriggerHotkeyId); } catch { }
            }
            _triggerHotkeyRegistered = false;
            _registeredTriggerHotkey = string.Empty;
            _lastTriggerHotkeyAt = DateTime.MinValue;
        }

        private void RestoreHotkeys(bool oldWasRegistered, string oldHotkey, bool oldTriggerWasRegistered, string oldTriggerHotkey)
        {
            UnregisterCurrentHotkey();
            UnregisterCurrentTriggerHotkey();
            if (oldWasRegistered && !string.IsNullOrEmpty(oldHotkey))
            {
                string ignored;
                if (!TryRegisterHotkey(oldHotkey, out ignored))
                {
                    Diag.Error("Unable to restore the previous hotkey.");
                }
            }
            if (oldTriggerWasRegistered && !string.IsNullOrEmpty(oldTriggerHotkey))
            {
                string ignored;
                if (!TryRegisterTriggerHotkey(oldTriggerHotkey, out ignored))
                {
                    Diag.Error("Unable to restore the previous double-trigger hotkey.");
                }
            }
        }

        private static void SetAutoStart(bool enabled)
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
            {
                if (key == null) throw new InvalidOperationException("无法访问开机启动设置。");
                if (enabled)
                {
                    key.SetValue(RunValueName, "\"" + Application.ExecutablePath + "\"");
                }
                else
                {
                    key.DeleteValue(RunValueName, false);
                }
            }
        }

        /// <summary>整体应用一份新设置，成功返回 null；任一步失败都会回滚已改的热键和开机启动项。</summary>
        private string ApplySettings(AppSettings next)
        {
            if (next == null) return "无效的设置。";
            next.Normalize();

            string oldHotkey = _registeredHotkey;
            bool oldWasRegistered = _hotkeyRegistered;
            string oldTriggerHotkey = _registeredTriggerHotkey;
            bool oldTriggerWasRegistered = _triggerHotkeyRegistered;
            string newHotkey = next.Hotkey ?? string.Empty;
            string newTriggerHotkey = IsCustomTriggerEnabled(next) ? (next.TriggerHotkey ?? string.Empty) : string.Empty;

            if (next.DoubleCopy && newHotkey.Length > 0 && SameHotkey(newHotkey, next.TriggerHotkey))
            {
                return "连按两次的快捷键不能与全局快捷键相同。";
            }

            bool hotkeyChanged = !string.Equals(oldHotkey, newHotkey, StringComparison.OrdinalIgnoreCase) ||
                                 (newHotkey.Length > 0 && !oldWasRegistered) ||
                                 (newHotkey.Length == 0 && oldWasRegistered);
            bool triggerHotkeyChanged = !string.Equals(oldTriggerHotkey, newTriggerHotkey, StringComparison.OrdinalIgnoreCase) ||
                                        (newTriggerHotkey.Length > 0 && !oldTriggerWasRegistered) ||
                                        (newTriggerHotkey.Length == 0 && oldTriggerWasRegistered);
            bool registrationsChanged = hotkeyChanged || triggerHotkeyChanged;

            if (registrationsChanged)
            {
                UnregisterCurrentHotkey();
                UnregisterCurrentTriggerHotkey();
                if (newHotkey.Length > 0)
                {
                    string hotkeyError;
                    if (!TryRegisterHotkey(newHotkey, out hotkeyError))
                    {
                        RestoreHotkeys(oldWasRegistered, oldHotkey, oldTriggerWasRegistered, oldTriggerHotkey);
                        return hotkeyError;
                    }
                }
                if (newTriggerHotkey.Length > 0)
                {
                    string triggerError;
                    if (!TryRegisterTriggerHotkey(newTriggerHotkey, out triggerError))
                    {
                        RestoreHotkeys(oldWasRegistered, oldHotkey, oldTriggerWasRegistered, oldTriggerHotkey);
                        return triggerError;
                    }
                }
            }

            bool autoStartChanged = next.AutoStart != _settings.AutoStart;
            if (autoStartChanged)
            {
                try
                {
                    SetAutoStart(next.AutoStart);
                }
                catch (Exception ex)
                {
                    if (registrationsChanged) RestoreHotkeys(oldWasRegistered, oldHotkey, oldTriggerWasRegistered, oldTriggerHotkey);
                    return "无法设置开机自动启动：" + ex.Message;
                }
            }

            try
            {
                SettingsStore.Save(next);
            }
            catch (Exception ex)
            {
                if (autoStartChanged)
                {
                    try { SetAutoStart(_settings.AutoStart); } catch { }
                }
                if (registrationsChanged) RestoreHotkeys(oldWasRegistered, oldHotkey, oldTriggerWasRegistered, oldTriggerHotkey);
                return "无法保存设置：" + ex.Message;
            }

            AppSettings previous = _settings;
            _settings = next;
            _lastClipText = null;
            _lastClipAt = DateTime.MinValue;
            _lastTriggerHotkeyAt = DateTime.MinValue;

            Palette resolved = Themes.Resolve(_settings.Theme);
            bool paletteChanged = !ReferenceEquals(resolved, _palette);
            bool fontChanged = !string.Equals(previous.SourceFontFamily, _settings.SourceFontFamily, StringComparison.Ordinal) ||
                               previous.SourceFontSize != _settings.SourceFontSize ||
                               !string.Equals(previous.ResultFontFamily, _settings.ResultFontFamily, StringComparison.Ordinal) ||
                               previous.ResultFontSize != _settings.ResultFontSize;
            if (paletteChanged)
            {
                _palette = resolved;
                DisposePopup();
                RebuildTrayMenu();
            }
            else if (fontChanged)
            {
                DisposePopup();
            }
            else
            {
                UpdateToggleLabels();
            }
            UpdateTrayText();
            Diag.Info("Settings applied: model=" + _settings.Model +
                      ", target=" + _settings.Target +
                      ", explain=" + _settings.ExplainSelection.ToString() +
                      ", checkUpdates=" + _settings.CheckUpdates.ToString() +
                      ", doubleCopy=" + _settings.DoubleCopy.ToString() +
                      ", trigger=" + _settings.TriggerHotkey +
                      ", follow=" + _settings.FollowSelection.ToString() +
                      ", showUsage=" + _settings.ShowUsage.ToString() +
                      ", hotkey=" + (string.IsNullOrEmpty(_settings.Hotkey) ? "(none)" : _settings.Hotkey) +
                      ", autoStart=" + _settings.AutoStart.ToString() +
                      ", theme=" + _settings.Theme +
                      ", sourceFont=" + _settings.SourceFontFamily + "/" + AppFonts.FormatSize(_settings.SourceFontSize) +
                      ", resultFont=" + _settings.ResultFontFamily + "/" + AppFonts.FormatSize(_settings.ResultFontSize) +
                      ", hasKey=" + (!string.IsNullOrEmpty(_settings.ApiKey)).ToString());

            if (string.IsNullOrEmpty(previous.ApiKey) && !string.IsNullOrEmpty(_settings.ApiKey))
            {
                string readyText;
                if (_settings.DoubleCopy) readyText = "选中文字后连按两次 " + TriggerName + " 即可翻译。";
                else if (!string.IsNullOrEmpty(_settings.Hotkey)) readyText = "选中文字后按 " + _settings.Hotkey + " 即可翻译。";
                else readyText = "点击托盘菜单中的“翻译剪贴板”即可开始。";
                Notify("中意已就绪", readyText, ToolTipIcon.Info);
            }
            return null;
        }

        private string ApplySettingsFromDialog(AppSettings next)
        {
            string error = ApplySettings(next);
            if (error == null)
            {
                if (_popup != null) _popup.Dismiss();
            }
            else
            {
                Diag.Warn("Settings apply failed: " + error);
            }
            return error;
        }

        private void ToggleDoubleCopyClicked(object sender, EventArgs e)
        {
            AppSettings next = _settings.Clone();
            next.DoubleCopy = !next.DoubleCopy;
            string error = ApplySettings(next);
            if (error != null)
            {
                Diag.Warn("Double-trigger toggle failed: " + error);
                Notify("设置未保存", error, ToolTipIcon.Warning);
            }
        }

        private void ToggleAutoStartClicked(object sender, EventArgs e)
        {
            AppSettings next = _settings.Clone();
            next.AutoStart = !next.AutoStart;
            string error = ApplySettings(next);
            if (error != null)
            {
                Diag.Warn("Auto-start toggle failed: " + error);
                Notify("设置未保存", error, ToolTipIcon.Warning);
            }
        }

        private void ExportDiagnosticsClicked()
        {
            try
            {
                Diag.Info("Diagnostics export requested");
                string targetPath = null;
                using (SaveFileDialog dialog = new SaveFileDialog())
                {
                    dialog.Title = "导出诊断日志";
                    dialog.Filter = "文本文件 (*.txt)|*.txt";
                    dialog.DefaultExt = "txt";
                    dialog.AddExtension = true;
                    dialog.OverwritePrompt = true;
                    dialog.FileName = "Zhongyi-diagnostics-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt";
                    string folder = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                    if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
                    {
                        folder = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                    }
                    if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder)) dialog.InitialDirectory = folder;
                    if (dialog.ShowDialog() != DialogResult.OK) return;
                    targetPath = dialog.FileName;
                }
                string report = Diagnostics.BuildReport(_settings);
                File.WriteAllText(targetPath, report, new UTF8Encoding(false));
                Diag.Info("Diagnostics exported: bytes=" + new FileInfo(targetPath).Length.ToString());
                MessageBox.Show("诊断日志已保存：\n" + targetPath + "\n\n请把这个文件发给开发者。",
                    "中意", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                Diag.Exception("Diagnostics export failed", ex);
                try
                {
                    MessageBox.Show("导出诊断日志失败：\n" + ex.Message, "中意", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                catch
                {
                }
            }
        }

        private void OpenSettings()
        {
            if (_exiting) return;
            Diag.Info("Open settings requested");
            _selectionRequestId++;
            if (_popup != null) _popup.Dismiss();
            if (_settingsForm != null && !_settingsForm.IsDisposed)
            {
                if (_settingsForm.WindowState == FormWindowState.Minimized) _settingsForm.WindowState = FormWindowState.Normal;
                _settingsForm.Show();
                _settingsForm.BringToFront();
                _settingsForm.Activate();
                return;
            }
            SettingsForm form = new SettingsForm(_settings.Clone(), _palette, _appIcon, ApplySettingsFromDialog, CheckForUpdatesManuallyAsync);
            _settingsForm = form;
            form.FormClosed += delegate
            {
                if (ReferenceEquals(_settingsForm, form)) _settingsForm = null;
            };
            form.Show();
            form.Activate();
        }

        private PopupForm GetPopup()
        {
            if (_popup == null || _popup.IsDisposed)
            {
                _popup = new PopupForm(_palette, _appIcon, OpenSettings, OnClipboardWritten,
                    OnPopupGeometryChanged, _settings.PopupWidth, _settings.PopupHeight, _translationCache,
                    _settings.SourceBoxHeight, _settings.ResultBoxHeight,
                    _settings.SourceFontFamily, _settings.SourceFontSize,
                    _settings.ResultFontFamily, _settings.ResultFontSize);
            }
            return _popup;
        }

        private void OnPopupGeometryChanged(int widthLogical, int heightLogical, int sourceBoxLogical, int resultBoxLogical)
        {
            if (_settings == null) return;
            int width = Math.Max(0, widthLogical);
            int height = Math.Max(0, heightLogical);
            int sourceBox = Math.Max(0, sourceBoxLogical);
            int resultBox = Math.Max(0, resultBoxLogical);
            if (_settings.PopupWidth == width && _settings.PopupHeight == height &&
                _settings.SourceBoxHeight == sourceBox && _settings.ResultBoxHeight == resultBox) return;
            _settings.PopupWidth = width;
            _settings.PopupHeight = height;
            _settings.SourceBoxHeight = sourceBox;
            _settings.ResultBoxHeight = resultBox;
            try
            {
                SettingsStore.Save(_settings);
                Diag.Info("Popup geometry saved: " + width.ToString() + "x" + height.ToString() +
                          ", sourceBox=" + sourceBox.ToString() + ", resultBox=" + resultBox.ToString());
            }
            catch (Exception ex)
            {
                Diag.WarnException("Unable to save popup geometry", ex);
            }
        }

        private void OpenManualInput()
        {
            if (_exiting) return;
            if (_settingsForm != null && _settingsForm.Visible) return;
            _selectionRequestId++;
            Diag.Info("Manual input requested");
            GetPopup().PresentManual(_settings, true);
        }

        private void DisposePopup()
        {
            if (_popup == null) return;
            PopupForm popup = _popup;
            _popup = null;
            try { popup.CloseForExit(); } catch { }
            try { popup.Dispose(); } catch { }
        }

        public void SignalActivate()
        {
            if (_exiting) return;
            if (_window == null || _window.Handle == IntPtr.Zero) return;
            try { Native.PostMessage(_window.Handle, Native.WM_APP_ACTIVATE, IntPtr.Zero, IntPtr.Zero); } catch { }
        }

        private void OnExternalActivate()
        {
            OpenSettings();
        }

        private void OnClipboardWritten()
        {
            _ignoreClipboardUntil = DateTime.UtcNow.AddMilliseconds(700);
            _lastClipText = null;
            _lastClipAt = DateTime.MinValue;
        }

        private static string ForegroundProcessLabel()
        {
            IntPtr foreground = Native.GetForegroundWindow();
            if (foreground == IntPtr.Zero) return "none";
            uint pid;
            Native.GetWindowThreadProcessId(foreground, out pid);
            if (pid == 0) return "pid=0";
            try
            {
                using (Process process = Process.GetProcessById((int)pid))
                {
                    return (process.ProcessName ?? "?").ToLowerInvariant() + "(pid=" + pid.ToString() + ")";
                }
            }
            catch
            {
                return "pid=" + pid.ToString();
            }
        }

        // 默认触发方式：800ms 内两次复制相同文本即认定连按两次 Ctrl+C，通常不占用复制键。
        private void OnClipboardUpdate()
        {
            try
            {
                if (_exiting) return;
                if (DateTime.UtcNow < _ignoreClipboardUntil)
                {
                    _lastClipText = null;
                    _lastClipAt = DateTime.MinValue;
                    return;
                }
                if (!IsClipboardDoubleCopyEnabled(_settings))
                {
                    _lastClipText = null;
                    return;
                }
                string text = ClipboardHelper.GetText();
                if (string.IsNullOrWhiteSpace(text))
                {
                    _lastClipText = null;
                    return;
                }
                DateTime now = DateTime.UtcNow;
                if (_lastClipText != null && string.Equals(_lastClipText, text, StringComparison.Ordinal))
                {
                    double elapsed = (now - _lastClipAt).TotalMilliseconds;
                    if (elapsed >= 80 && elapsed <= 800)
                    {
                        _lastClipText = null;
                        _lastClipAt = DateTime.MinValue;
                        if (IsForegroundOurs()) return;
                        if (_settingsForm != null && _settingsForm.Visible) return;
                        Diag.Info("Trigger double-copy: chars=" + text.Length.ToString() +
                                  ", elapsedMs=" + ((int)elapsed).ToString() +
                                  ", fg=" + ForegroundProcessLabel());
                        int requestId = ++_selectionRequestId;
                        ShowSelectionWithContextAsync(text, false, requestId);
                        return;
                    }
                }
                _lastClipText = text;
                _lastClipAt = now;
            }
            catch (Exception ex)
            {
                _lastClipText = null;
                _lastClipAt = DateTime.MinValue;
                Diag.Exception("Clipboard update handling failed", ex);
            }
        }

        private bool CanStartSelectionTrigger()
        {
            if (_exiting) return false;
            if (_keyboardContextBusy) return false;
            if (IsForegroundOurs()) return false;
            if (_settingsForm != null && _settingsForm.Visible) return false;
            return true;
        }

        private void OnHotkey()
        {
            if (!CanStartSelectionTrigger()) return;
            Diag.Info("Trigger hotkey: spec=" + _settings.Hotkey + ", fg=" + ForegroundProcessLabel());
            int requestId = ++_selectionRequestId;
            TranslateSelectionViaHotkeyAsync(requestId, true);
        }

        // 自定义触发键模式：由 RegisterHotKey 独占，80~1000ms 内收到两次 WM_HOTKEY 才触发。
        private void OnDoubleTriggerHotkey()
        {
            if (!CanStartSelectionTrigger())
            {
                _lastTriggerHotkeyAt = DateTime.MinValue;
                return;
            }
            DateTime now = DateTime.UtcNow;
            if (_lastTriggerHotkeyAt != DateTime.MinValue)
            {
                double elapsed = (now - _lastTriggerHotkeyAt).TotalMilliseconds;
                if (elapsed >= DoublePressMinMs && elapsed <= DoublePressMaxMs)
                {
                    _lastTriggerHotkeyAt = DateTime.MinValue;
                    Diag.Info("Trigger double-hotkey: spec=" + _settings.TriggerHotkey +
                              ", elapsedMs=" + ((int)elapsed).ToString() +
                              ", fg=" + ForegroundProcessLabel());
                    int requestId = ++_selectionRequestId;
                    TranslateSelectionViaHotkeyAsync(requestId, false);
                    return;
                }
            }
            _lastTriggerHotkeyAt = now;
        }

        private bool IsForegroundOurs()
        {
            IntPtr foreground = Native.GetForegroundWindow();
            if (foreground == IntPtr.Zero) return false;
            uint pid;
            Native.GetWindowThreadProcessId(foreground, out pid);
            return pid == _currentPid;
        }

        private async void TranslateSelectionViaHotkeyAsync(int requestId, bool activate)
        {
            try
            {
                await TranslateSelectionViaHotkeyCoreAsync(requestId, activate);
            }
            catch (Exception ex)
            {
                Diag.Exception("Selection extraction flow failed", ex);
                if (!_exiting && requestId == _selectionRequestId)
                {
                    try
                    {
                        ShowPopupError("取词翻译时出错，请重试。", activate);
                    }
                    catch (Exception inner)
                    {
                        Diag.Exception("Showing extraction error failed", inner);
                    }
                }
            }
        }

        // 先完整备份剪贴板，再模拟 Ctrl+C 取选区，最后无论成败都还原剪贴板并屏蔽自触发。
        private async Task TranslateSelectionViaHotkeyCoreAsync(int requestId, bool activate)
        {
            Stopwatch watch = Stopwatch.StartNew();
            string mode = activate ? "hotkey" : "double-trigger";
            Diag.Info("Selection extraction start: mode=" + mode + ", fg=" + ForegroundProcessLabel());
            _ignoreClipboardUntil = DateTime.UtcNow.AddSeconds(4);
            _lastClipText = null;
            _lastClipAt = DateTime.MinValue;

            IDataObject backup = ClipboardHelper.CloneClipboardData();
            string text = null;
            string error = null;
            try
            {
                bool released = await ClipboardHelper.WaitForModifiersReleasedAsync(1300);
                Diag.Info("Selection extraction: modifiersReleased=" + released.ToString() + ", elapsedMs=" + watch.ElapsedMilliseconds.ToString());
                if (!released)
                {
                    error = "请松开快捷键后重试。";
                }
                else
                {
                    text = await ClipboardHelper.CopySelectedTextAsync(1600);
                    Diag.Info("Selection extraction: copiedChars=" + (text == null ? 0 : text.Length).ToString() + ", elapsedMs=" + watch.ElapsedMilliseconds.ToString());
                    if (string.IsNullOrWhiteSpace(text))
                    {
                        text = null;
                        error = "未检测到选中的文本。\n请先在其他应用中选中文字，再按快捷键。";
                    }
                }
            }
            catch (Exception ex)
            {
                Diag.Exception("Unable to read the selection by hotkey", ex);
                error = "读取选中文本失败，请重试。";
            }
            finally
            {
                if (backup != null)
                {
                    if (!ClipboardHelper.SetDataObject(backup))
                    {
                        Diag.Error("Unable to restore the clipboard after a hotkey translation.");
                    }
                    else
                    {
                        Diag.Info("Clipboard restored after selection extraction");
                    }
                }
                _ignoreClipboardUntil = DateTime.UtcNow.AddMilliseconds(450);
                _lastClipText = null;
                _lastClipAt = DateTime.MinValue;
            }

            if (_exiting || requestId != _selectionRequestId)
            {
                Diag.Info("Selection extraction dropped (stale request): mode=" + mode + ", elapsedMs=" + watch.ElapsedMilliseconds.ToString());
                return;
            }
            if (text != null)
            {
                Diag.Info("Selection extraction complete: mode=" + mode + ", chars=" + text.Length.ToString() + ", elapsedMs=" + watch.ElapsedMilliseconds.ToString());
                ShowSelectionWithContextAsync(text, activate, requestId);
            }
            else
            {
                Diag.Warn("Selection extraction found no text: mode=" + mode + ", elapsedMs=" + watch.ElapsedMilliseconds.ToString() +
                          ", detail=" + (error ?? string.Empty).Replace("\n", " "));
                ShowPopupError(error ?? "未检测到选中的文本。", activate);
            }
        }

        private void ShowLastTranslationClicked()
        {
            if (_exiting) return;
            TranslationRecord record;
            if (!_translationCache.TryGetMostRecent(out record))
            {
                Diag.Info("Tray: open last translation skipped: no record");
                Notify("中意", "还没有可恢复的翻译记录，请先翻译一段文字。", ToolTipIcon.Info);
                return;
            }
            if (_settingsForm != null && _settingsForm.Visible) return;
            _selectionRequestId++;
            Diag.Info("Trigger tray: open last translation, chars=" + record.OriginalText.Length.ToString());
            GetPopup().PresentRecord(record, _settings, true);
        }

        private void TranslateClipboardClicked()
        {
            try
            {
                if (_exiting) return;
                _selectionRequestId++;
                string text = ClipboardHelper.GetText();
                if (string.IsNullOrWhiteSpace(text))
                {
                    ShowPopupError("剪贴板里没有文字。", true);
                    return;
                }
                Diag.Info("Trigger tray: translate clipboard, chars=" + text.Length.ToString());
                ShowPopup(text, true, null);
            }
            catch (Exception ex)
            {
                Diag.Exception("Clipboard translation failed", ex);
            }
        }

        // 编排上下文采集：只对短选区启动 UIA 子进程，超时则强杀；UIA 无结果时按需回退键盘方式。
        private async void ShowSelectionWithContextAsync(string text, bool activate, int requestId)
        {
            string safeText = text ?? string.Empty;
            Stopwatch flowWatch = Stopwatch.StartNew();
            try
            {
                if (_exiting || requestId != _selectionRequestId) return;
                IntPtr foreground = Native.GetForegroundWindow();
                uint foregroundPid;
                Native.GetWindowThreadProcessId(foreground, out foregroundPid);
                bool keyReady = !string.IsNullOrWhiteSpace(_settings.ApiKey);
                bool shortSelection = keyReady && SelectionContextProvider.IsShortSelection(safeText);
                bool foregroundOurs = foreground == IntPtr.Zero || foregroundPid == (uint)_currentPid;
                bool wantsContext = keyReady && shortSelection && !foregroundOurs;
                Diag.Info("Selection flow: chars=" + safeText.Length.ToString() +
                          ", short=" + shortSelection.ToString() +
                          ", key=" + keyReady.ToString() +
                          ", explain=" + _settings.ExplainSelection.ToString() +
                          ", fg=" + ForegroundProcessLabel() +
                          ", context=" + (wantsContext ? "try" : "skip"));
                SelectionContext context = null;

                if (wantsContext)
                {
                    Stopwatch uiaWatch = Stopwatch.StartNew();
                    UiaCaptureJob helperJob = null;
                    UiaSelectionResult uia = null;
                    bool timedOut = false;
                    try
                    {
                        Diag.Info("UIA helper start requested: timeoutMs=" + SelectionContextProvider.UiaTimeoutMs.ToString() +
                                  ", fg=" + ForegroundProcessLabel());
                        helperJob = UiaCaptureJob.Start(safeText, foreground);
                    }
                    catch (Exception ex)
                    {
                        Diag.Exception("Unable to start UIA helper", ex);
                    }

                    if (helperJob != null)
                    {
                        Task<UiaSelectionResult> helperTask = helperJob.Completion;
                        try
                        {
                            Task completed = await Task.WhenAny(helperTask, Task.Delay(SelectionContextProvider.UiaTimeoutMs));
                            if (!ReferenceEquals(completed, helperTask))
                            {
                                timedOut = true;
                                helperJob.Kill(true);
                            }
                            else
                            {
                                uia = await helperTask;
                            }
                        }
                        catch (Exception ex)
                        {
                            Diag.Exception("Awaiting UIA helper failed", ex);
                            uia = null;
                        }
                    }
                    uiaWatch.Stop();
                    if (_exiting || requestId != _selectionRequestId)
                    {
                        if (helperJob != null) helperJob.Kill(false);
                        return;
                    }

                    bool uiaCompleted = uia != null && uia.Completed;
                    bool uiaTextControl = uia != null && uia.TextControlFocused;
                    bool uiaHasContext = uia != null && uia.Context != null && uia.Context.HasAny;
                    Diag.Info("UIA result: completed=" + uiaCompleted.ToString() +
                              ", matched=" + (uia != null && uia.SelectionMatched).ToString() +
                              ", textControl=" + uiaTextControl.ToString() +
                              ", context=" + uiaHasContext.ToString() +
                              ", timedOut=" + timedOut.ToString() +
                              ", elapsedMs=" + uiaWatch.ElapsedMilliseconds.ToString());
                    if (uiaCompleted)
                    {
                        if (uia.Context != null)
                        {
                            context = uia.Context;
                            Diag.Info("Context captured: source=uia, before=" + context.Before.Length.ToString() +
                                      ", after=" + context.After.Length.ToString());
                        }
                        else
                        {
                            bool foregroundSame = Native.GetForegroundWindow() == foreground;
                            bool fallbackAllowed = !uia.SelectionMatched && !_keyboardContextBusy && foregroundSame &&
                                                   CanUseKeyboardContext(foreground, uia);
                            Diag.Info("Keyboard fallback check: allowed=" + fallbackAllowed.ToString() +
                                      ", matched=" + uia.SelectionMatched.ToString() +
                                      ", busy=" + _keyboardContextBusy.ToString() +
                                      ", fgSame=" + foregroundSame.ToString());
                            if (fallbackAllowed)
                            {
                                _keyboardContextBusy = true;
                                _ignoreClipboardUntil = DateTime.UtcNow.AddSeconds(8);
                                _lastClipText = null;
                                _lastClipAt = DateTime.MinValue;
                                Stopwatch keyWatch = Stopwatch.StartNew();
                                Diag.Info("Keyboard fallback start: chars=" + safeText.Length.ToString());
                                try
                                {
                                    SelectionContext keyboard = await SelectionContextProvider.CaptureKeyboardAsync(safeText, foreground);
                                    if (keyboard != null && keyboard.HasAny)
                                    {
                                        context = keyboard;
                                        Diag.Info("Context captured: source=keyboard, before=" + keyboard.Before.Length.ToString() +
                                                  ", after=" + keyboard.After.Length.ToString());
                                    }
                                    else
                                    {
                                        Diag.Info("Keyboard fallback returned no context");
                                    }
                                }
                                catch (Exception ex)
                                {
                                    Diag.Exception("Keyboard context capture failed", ex);
                                }
                                finally
                                {
                                    _ignoreClipboardUntil = DateTime.UtcNow.AddMilliseconds(450);
                                    _lastClipText = null;
                                    _lastClipAt = DateTime.MinValue;
                                    _keyboardContextBusy = false;
                                }
                                Diag.Info("Keyboard fallback end: elapsedMs=" + keyWatch.ElapsedMilliseconds.ToString());
                                if (_exiting || requestId != _selectionRequestId) return;
                            }
                        }
                    }
                }

                if (_exiting || requestId != _selectionRequestId) return;
                Diag.Info("Selection flow ready for popup: elapsedMs=" + flowWatch.ElapsedMilliseconds.ToString() +
                          ", context=" + (context != null && context.HasAny ? "yes" : "no"));
                ShowPopup(safeText, activate, context);
            }
            catch (Exception ex)
            {
                Diag.Exception("Selection context flow failed", ex);
                if (!_exiting && requestId == _selectionRequestId)
                {
                    try
                    {
                        ShowPopup(safeText, activate, null);
                    }
                    catch (Exception inner)
                    {
                        Diag.Exception("Fallback popup failed", inner);
                    }
                }
            }
        }

        // 键盘回退准入：排除浏览器/终端，放行已知编辑器，或 UIA 报告焦点在文本控件内。
        private bool CanUseKeyboardContext(IntPtr foreground, UiaSelectionResult uia)
        {
            if (foreground == IntPtr.Zero || Native.GetForegroundWindow() != foreground) return false;
            uint pid;
            Native.GetWindowThreadProcessId(foreground, out pid);
            if (pid == 0 || pid == (uint)_currentPid) return false;
            string processName;
            try
            {
                using (Process process = Process.GetProcessById((int)pid))
                {
                    processName = (process.ProcessName ?? string.Empty).ToLowerInvariant();
                }
            }
            catch (Exception ex)
            {
                Diag.Warn("Keyboard fallback: unable to resolve foreground process: " + ex.Message);
                return false;
            }
            if (BrowsersAndShells.Contains(processName))
            {
                Diag.Info("Keyboard fallback skipped: browser/shell process " + processName);
                return false;
            }
            if (KeyboardContextEditors.Contains(processName))
            {
                Diag.Info("Keyboard fallback allowed: editor " + processName);
                return true;
            }
            bool textControl = uia != null && uia.TextControlFocused;
            if (textControl) Diag.Info("Keyboard fallback allowed: UIA text control in " + processName);
            return textControl;
        }

        private void ShowPopup(string text, bool activate, SelectionContext context)
        {
            try
            {
                if (_exiting) return;
                if (_settingsForm != null && _settingsForm.Visible) return;
                bool hasContext = context != null && context.HasAny;
                Diag.Info("Popup present: chars=" + (text == null ? 0 : text.Length).ToString() +
                          ", context=" + (hasContext ? "yes" : "no") +
                          ", explain=" + _settings.ExplainSelection.ToString());
                GetPopup().Present(text, _settings, activate, context);
            }
            catch (Exception ex)
            {
                Diag.Exception("Show popup failed", ex);
                try { Notify("显示翻译窗口失败", ex.Message, ToolTipIcon.Warning); } catch { }
            }
        }

        private void ShowPopupError(string message, bool activate)
        {
            try
            {
                if (_exiting) return;
                GetPopup().PresentError(message, _settings, activate);
            }
            catch (Exception ex)
            {
                Diag.Exception("Show popup error failed", ex);
                try { Notify("显示错误信息失败", ex.Message, ToolTipIcon.Warning); } catch { }
            }
        }

        // 延迟 30ms 退出，让托盘菜单的点击事件先返回，避免在菜单回调中销毁自身。
        private void BeginExit()
        {
            if (_exiting || _exitTimer != null) return;
            _exitTimer = new Timer();
            _exitTimer.Interval = 30;
            _exitTimer.Tick += delegate
            {
                Timer timer = _exitTimer;
                _exitTimer = null;
                if (timer != null)
                {
                    timer.Stop();
                    timer.Dispose();
                }
                ExitApp();
            };
            _exitTimer.Start();
        }

        private void ExitApp()
        {
            if (_exiting) return;
            _exiting = true;
            Diag.Info("Exit requested");
            if (_updateCts != null)
            {
                try { _updateCts.Cancel(); } catch { }
            }
            UiaWorkerProcess.KillAll();
            UnhookSystemEvents();
            try
            {
                if (_window != null && _window.Handle != IntPtr.Zero)
                {
                    Native.RemoveClipboardFormatListener(_window.Handle);
                }
            }
            catch
            {
            }
            UnregisterCurrentHotkey();
            UnregisterCurrentTriggerHotkey();
            if (_startupTimer != null)
            {
                try { _startupTimer.Stop(); _startupTimer.Dispose(); } catch { }
                _startupTimer = null;
            }
            try { _trayClickTimer.Stop(); _trayClickTimer.Dispose(); } catch { }
            if (_settingsForm != null)
            {
                SettingsForm form = _settingsForm;
                _settingsForm = null;
                try { form.Close(); } catch { }
                try { form.Dispose(); } catch { }
            }
            DisposePopup();
            try
            {
                if (_menu != null)
                {
                    _tray.ContextMenuStrip = null;
                    _menu.Dispose();
                    _menu = null;
                }
            }
            catch
            {
            }
            try { _tray.Visible = false; _tray.Dispose(); } catch { }
            try { if (_window != null) _window.Dispose(); } catch { }
            if (_ownsIcon)
            {
                try { _appIcon.Dispose(); } catch { }
            }
            ExitThread();
        }
    }
}
