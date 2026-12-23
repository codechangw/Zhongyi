using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Zhongyi
{
    internal sealed class TrayApp : ApplicationContext
    {
        private const int HotkeyId = 0x5A59;
        private const int DoubleTriggerHotkeyId = 0x5A5A;
        private const double DoublePressMinMs = 80;
        private const double DoublePressMaxMs = 1000;
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValueName = "Zhongyi";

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
                base.WndProc(ref m);
            }

            public void Dispose()
            {
                if (Handle != IntPtr.Zero) DestroyHandle();
            }
        }

        private sealed class ThemeColorTable : ProfessionalColorTable
        {
            private readonly Palette _p;

            public ThemeColorTable(Palette palette)
            {
                _p = palette;
                UseSystemColors = false;
            }

            public override Color ToolStripDropDownBackground { get { return _p.Surface; } }
            public override Color MenuBorder { get { return _p.BorderStrong; } }
            public override Color MenuItemBorder { get { return _p.AccentSoft; } }
            public override Color MenuItemSelected { get { return _p.AccentSoft; } }
            public override Color MenuItemSelectedGradientBegin { get { return _p.AccentSoft; } }
            public override Color MenuItemSelectedGradientEnd { get { return _p.AccentSoft; } }
            public override Color MenuItemPressedGradientBegin { get { return _p.SurfaceHover; } }
            public override Color MenuItemPressedGradientMiddle { get { return _p.SurfaceHover; } }
            public override Color MenuItemPressedGradientEnd { get { return _p.SurfaceHover; } }
            public override Color ImageMarginGradientBegin { get { return _p.Surface; } }
            public override Color ImageMarginGradientMiddle { get { return _p.Surface; } }
            public override Color ImageMarginGradientEnd { get { return _p.Surface; } }
            public override Color ImageMarginRevealedGradientBegin { get { return _p.Surface; } }
            public override Color ImageMarginRevealedGradientMiddle { get { return _p.Surface; } }
            public override Color ImageMarginRevealedGradientEnd { get { return _p.Surface; } }
            public override Color SeparatorDark { get { return _p.Border; } }
            public override Color SeparatorLight { get { return _p.Border; } }
            public override Color CheckBackground { get { return _p.AccentSoft; } }
            public override Color CheckPressedBackground { get { return _p.AccentSoft; } }
            public override Color CheckSelectedBackground { get { return _p.AccentSoft; } }
        }

        private readonly bool _openSettingsOnStartup;
        private readonly int _currentPid;
        private readonly MessageWindow _window;
        private readonly NotifyIcon _tray;
        private readonly Icon _appIcon;
        private readonly bool _ownsIcon;

        private AppSettings _settings;
        private Palette _palette;
        private ContextMenuStrip _menu;
        private ToolStripMenuItem _doubleCopyItem;
        private ToolStripMenuItem _autoStartItem;
        private PopupForm _popup;
        private SettingsForm _settingsForm;
        private Timer _startupTimer;
        private bool _hotkeyRegistered;
        private string _registeredHotkey = string.Empty;
        private bool _triggerHotkeyRegistered;
        private string _registeredTriggerHotkey = string.Empty;
        private DateTime _lastTriggerHotkeyAt = DateTime.MinValue;
        private bool _exiting;
        private bool _systemEventsHooked;
        private string _lastClipText;
        private DateTime _lastClipAt = DateTime.MinValue;
        private DateTime _ignoreClipboardUntil = DateTime.MinValue;
        private int _selectionRequestId;
        private bool _keyboardContextBusy;
        private static readonly HashSet<string> BrowsersAndShells = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "msedge", "chrome", "firefox", "brave", "opera", "vivaldi",
            "explorer", "shellexperiencehost", "searchhost", "startmenuexperiencehost",
            "windowsterminal", "wt", "cmd", "powershell", "pwsh", "conhost"
        };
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
            _tray.DoubleClick += delegate { OpenSettings(); };

            _window = new MessageWindow(this);
            bool clipboardOk = Native.AddClipboardFormatListener(_window.Handle);
            if (!clipboardOk)
            {
                Diag.Error("AddClipboardFormatListener failed: " + Marshal.GetLastWin32Error().ToString());
            }

            string startupHotkeyError = null;
            if (!string.IsNullOrEmpty(_settings.Hotkey))
            {
                string error;
                if (!TryRegisterHotkey(_settings.Hotkey, out error))
                {
                    startupHotkeyError = error;
                    Diag.Error("Unable to register hotkey at startup: " + error);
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
                text = "中译 · 选中文字后连按两次 " + TriggerName + " 翻译";
            }
            else if (!string.IsNullOrEmpty(_settings.Hotkey))
            {
                text = "中译 · 选中文字后按 " + _settings.Hotkey + " 翻译";
            }
            else
            {
                text = "中译 · 点击托盘菜单翻译剪贴板";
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

            ToolStripMenuItem translate = MenuItem("翻译剪贴板");
            translate.Click += delegate { TranslateClipboardClicked(); };

            _doubleCopyItem = MenuItem("连按两次 " + TriggerName + " 触发翻译");
            _doubleCopyItem.Click += ToggleDoubleCopyClicked;

            _autoStartItem = MenuItem("开机自动启动");
            _autoStartItem.Click += ToggleAutoStartClicked;

            ToolStripMenuItem settings = MenuItem("设置…");
            settings.Click += delegate { OpenSettings(); };

            ToolStripMenuItem exit = MenuItem("退出中译");
            exit.Click += delegate { BeginExit(); };

            menu.Items.Add(translate);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(_doubleCopyItem);
            menu.Items.Add(_autoStartItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(settings);
            menu.Items.Add(exit);

            ContextMenuStrip old = _tray.ContextMenuStrip;
            _tray.ContextMenuStrip = menu;
            _menu = menu;
            if (old != null) DisposeMenuLater(old);
            UpdateToggleLabels();
        }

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
                _systemEventsHooked = true;
            }
            catch (Exception ex)
            {
                Diag.Error("Unable to listen for system theme changes: " + ex.Message);
            }
        }

        private void UnhookSystemEvents()
        {
            if (!_systemEventsHooked) return;
            try { SystemEvents.UserPreferenceChanged -= SystemPreferenceChanged; } catch { }
            _systemEventsHooked = false;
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

        /// <summary>Applies a complete settings object. Returns null on success or a user-facing error.</summary>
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
            if (paletteChanged)
            {
                _palette = resolved;
                DisposePopup();
                RebuildTrayMenu();
            }
            else
            {
                UpdateToggleLabels();
            }
            UpdateTrayText();

            if (string.IsNullOrEmpty(previous.ApiKey) && !string.IsNullOrEmpty(_settings.ApiKey))
            {
                string readyText;
                if (_settings.DoubleCopy) readyText = "选中文字后连按两次 " + TriggerName + " 即可翻译。";
                else if (!string.IsNullOrEmpty(_settings.Hotkey)) readyText = "选中文字后按 " + _settings.Hotkey + " 即可翻译。";
                else readyText = "点击托盘菜单中的“翻译剪贴板”即可开始。";
                Notify("中译已就绪", readyText, ToolTipIcon.Info);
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
            return error;
        }

        private void ToggleDoubleCopyClicked(object sender, EventArgs e)
        {
            AppSettings next = _settings.Clone();
            next.DoubleCopy = !next.DoubleCopy;
            string error = ApplySettings(next);
            if (error != null) Notify("设置未保存", error, ToolTipIcon.Warning);
        }

        private void ToggleAutoStartClicked(object sender, EventArgs e)
        {
            AppSettings next = _settings.Clone();
            next.AutoStart = !next.AutoStart;
            string error = ApplySettings(next);
            if (error != null) Notify("设置未保存", error, ToolTipIcon.Warning);
        }

        private void OpenSettings()
        {
            if (_exiting) return;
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
            SettingsForm form = new SettingsForm(_settings.Clone(), _palette, _appIcon, ApplySettingsFromDialog);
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
                _popup = new PopupForm(_palette, _appIcon, OpenSettings, OnClipboardWritten);
            }
            return _popup;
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

        private void OnClipboardUpdate()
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
                    Diag.Debug("Double-copy trigger.");
                    int requestId = ++_selectionRequestId;
                    ShowSelectionWithContextAsync(text, false, requestId);
                    return;
                }
            }
            _lastClipText = text;
            _lastClipAt = now;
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
            int requestId = ++_selectionRequestId;
            TranslateSelectionViaHotkeyAsync(requestId, true);
        }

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
                    Diag.Debug("Double-trigger hotkey.");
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
            _ignoreClipboardUntil = DateTime.UtcNow.AddSeconds(4);
            _lastClipText = null;
            _lastClipAt = DateTime.MinValue;

            IDataObject backup = ClipboardHelper.CloneClipboardData();
            string text = null;
            string error = null;
            try
            {
                bool released = await ClipboardHelper.WaitForModifiersReleasedAsync(1300);
                if (!released)
                {
                    error = "请松开快捷键后重试。";
                }
                else
                {
                    text = await ClipboardHelper.CopySelectedTextAsync(1600);
                    if (string.IsNullOrWhiteSpace(text))
                    {
                        text = null;
                        error = "未检测到选中的文本。\n请先在其他应用中选中文字，再按快捷键。";
                    }
                }
            }
            catch (Exception ex)
            {
                Diag.Error("Unable to read the selection by hotkey: " + ex.Message);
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
                }
                _ignoreClipboardUntil = DateTime.UtcNow.AddMilliseconds(450);
                _lastClipText = null;
                _lastClipAt = DateTime.MinValue;
            }

            if (_exiting || requestId != _selectionRequestId) return;
            if (text != null)
            {
                ShowSelectionWithContextAsync(text, activate, requestId);
            }
            else
            {
                ShowPopupError(error ?? "未检测到选中的文本。", activate);
            }
        }

        private void TranslateClipboardClicked()
        {
            if (_exiting) return;
            _selectionRequestId++;
            string text = ClipboardHelper.GetText();
            if (string.IsNullOrWhiteSpace(text))
            {
                ShowPopupError("剪贴板里没有文字。", true);
                return;
            }
            ShowPopup(text, true, null);
        }

        private async void ShowSelectionWithContextAsync(string text, bool activate, int requestId)
        {
            try
            {
                if (_exiting || requestId != _selectionRequestId) return;
                IntPtr foreground = Native.GetForegroundWindow();
                uint foregroundPid;
                Native.GetWindowThreadProcessId(foreground, out foregroundPid);
                bool wantsContext = !string.IsNullOrWhiteSpace(_settings.ApiKey) &&
                                    SelectionContextProvider.IsShortSelection(text) &&
                                    foreground != IntPtr.Zero && foregroundPid != (uint)_currentPid;
                SelectionContext context = null;

                if (wantsContext)
                {
                    Task<UiaSelectionResult> uiaTask = StartUiaTask(text);
                    Task completed = await Task.WhenAny(uiaTask, Task.Delay(SelectionContextProvider.UiaTimeoutMs));
                    if (_exiting || requestId != _selectionRequestId) return;

                    UiaSelectionResult uia = null;
                    if (ReferenceEquals(completed, uiaTask))
                    {
                        try { uia = await uiaTask; }
                        catch { uia = null; }
                    }
                    if (uia != null && uia.Completed)
                    {
                        if (uia.Context != null)
                        {
                            context = uia.Context;
                            Diag.Debug("Context captured: source=uia, before=" + context.Before.Length.ToString() +
                                       ", after=" + context.After.Length.ToString());
                        }
                        else if (!uia.SelectionMatched && !_keyboardContextBusy &&
                                 Native.GetForegroundWindow() == foreground &&
                                 CanUseKeyboardContext(foreground, uia))
                        {
                            _keyboardContextBusy = true;
                            _ignoreClipboardUntil = DateTime.UtcNow.AddSeconds(8);
                            _lastClipText = null;
                            _lastClipAt = DateTime.MinValue;
                            try
                            {
                                SelectionContext keyboard = await SelectionContextProvider.CaptureKeyboardAsync(text, foreground);
                                if (keyboard != null && keyboard.HasAny)
                                {
                                    context = keyboard;
                                    Diag.Debug("Context captured: source=keyboard, before=" + keyboard.Before.Length.ToString() +
                                               ", after=" + keyboard.After.Length.ToString());
                                }
                            }
                            catch (Exception ex)
                            {
                                Diag.Debug("Keyboard context capture failed: " + ex.Message);
                            }
                            finally
                            {
                                _ignoreClipboardUntil = DateTime.UtcNow.AddMilliseconds(450);
                                _lastClipText = null;
                                _lastClipAt = DateTime.MinValue;
                                _keyboardContextBusy = false;
                            }
                            if (_exiting || requestId != _selectionRequestId) return;
                        }
                    }
                }

                if (_exiting || requestId != _selectionRequestId) return;
                ShowPopup(text, activate, context);
            }
            catch (Exception ex)
            {
                Diag.Error("Selection context flow failed: " + ex.Message);
                if (!_exiting && requestId == _selectionRequestId)
                {
                    try { ShowPopup(text, activate, null); }
                    catch { }
                }
            }
        }

        private Task<UiaSelectionResult> StartUiaTask(string text)
        {
            TaskCompletionSource<UiaSelectionResult> completion = new TaskCompletionSource<UiaSelectionResult>();
            System.Threading.Thread thread = new System.Threading.Thread(delegate()
            {
                UiaSelectionResult result = null;
                try
                {
                    result = SelectionContextProvider.TryUia(text);
                }
                catch (Exception ex)
                {
                    Diag.Debug("UIA worker error: " + ex.Message);
                }
                completion.TrySetResult(result);
            });
            thread.IsBackground = true;
            thread.Name = "Zhongyi.UiaContext";
            try { thread.SetApartmentState(System.Threading.ApartmentState.STA); } catch { }
            thread.Start();
            return completion.Task;
        }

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
            catch
            {
                return false;
            }
            if (BrowsersAndShells.Contains(processName)) return false;
            if (KeyboardContextEditors.Contains(processName)) return true;
            return uia != null && uia.TextControlFocused;
        }

        private void ShowPopup(string text, bool activate, SelectionContext context)
        {
            if (_exiting) return;
            if (_settingsForm != null && _settingsForm.Visible) return;
            GetPopup().Present(text, _settings, activate, context);
        }

        private void ShowPopupError(string message, bool activate)
        {
            if (_exiting) return;
            GetPopup().PresentError(message, _settings, activate);
        }

        private void BeginExit()
        {
            if (_exiting) return;
            Timer timer = new Timer();
            timer.Interval = 30;
            timer.Tick += delegate
            {
                timer.Stop();
                timer.Dispose();
                ExitApp();
            };
            timer.Start();
        }

        private void ExitApp()
        {
            if (_exiting) return;
            _exiting = true;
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
