using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Zhongyi
{
    internal sealed class PopupForm : ChromeForm
    {
        private enum PopupState
        {
            Idle,
            Loading,
            Streaming,
            Done,
            Error
        }

        private const int LogicalWidth = 480;
        private const int PadXLogical = 18;
        private const int HeaderTopLogical = 14;
        private const int HeaderHLogical = 30;
        private const int SourceTopLogical = 54;
        private const int DividerGapLogical = 12;
        private const int CaptionGapTopLogical = 11;
        private const int CaptionGapBottomLogical = 7;
        private const int LoadingResultHLogical = 82;
        private const int MinResultHLogical = 42;
        private const int MaxResultHLogical = 320;
        private const int MaxErrorHLogical = 180;
        private const int FooterGapLogical = 12;
        private const int FooterHLogical = 36;
        private const int BottomPadLogical = 14;
        private const string ExplanationHeading = "【解释】";

        private readonly Action _openSettings;
        private readonly Action _clipboardWritten;
        private readonly ToolTip _tips;
        private readonly System.Windows.Forms.Timer _dotsTimer;
        private readonly System.Windows.Forms.Timer _copyFeedbackTimer;
        private readonly ThemeButton _pinButton;
        private readonly ThemeButton _settingsButton;
        private readonly ThemeButton _closeButton;
        private readonly ThemeButton _retryButton;
        private readonly ThemeButton _copyButton;
        private readonly ThemeButton _copySourceButton;
        private readonly ResultBox _resultBox;
        private readonly ScrollOverlay _scrollOverlay;

        private readonly Font _titleFont;
        private readonly Font _targetFont;
        private readonly Font _captionFont;
        private readonly Font _sourceFont;
        private readonly Font _statusFont;
        private readonly Font _loadingFont;
        private readonly Font _errorFont;
        private readonly Font _footerFont;
        private readonly Font _markFont;
        private readonly Font _alertFont;

        private AppSettings _settings = AppSettings.CreateDefault();
        private PopupState _state = PopupState.Idle;
        private string _sourceText = string.Empty;
        private string _sourceCopyText = string.Empty;
        private string _sourcePreview = string.Empty;
        private bool _inputTruncated;
        private SelectionContext _context;
        private bool _contextUsed;
        private string _translation = string.Empty;
        private string _explanation = string.Empty;
        private bool _explainRequested;
        private bool _explanationHeaderAppended;
        private string _errorMessage = string.Empty;
        private string _statusText = string.Empty;
        private Color _statusColor;
        private CancellationTokenSource _cts;
        private bool _pinned;
        private bool _retryAllowed;
        private bool _outputTruncated;
        private bool _closingForExit;
        private bool _activateOnShow;
        private bool _presenting;
        private bool _hasLastLocation;
        private bool _copyFeedback;
        private bool _sourceCopyFeedback;
        private int _dotPhase;
        private int _totalTokens;
        private string _modelUsed = string.Empty;
        private int _sourceLines = 1;

        private Point _anchorCursor;
        private DateTime _shownAt;
        private Rectangle _sourceCardRect;
        private Rectangle _resultRect;
        private int _dividerY;
        private int _captionTop;
        private int _footerTop;
        private int _width;
        private int _headerDragHeight;
        private int _contentLeft;
        private int _contentRight;
        private int _headerTop;
        private int _headerH;

        private Native.HookProc _mouseHookProc;
        private IntPtr _mouseHook = IntPtr.Zero;

        public PopupForm(Palette palette, Icon appIcon, Action openSettings, Action clipboardWritten)
            : base(palette, 14, true)
        {
            _openSettings = openSettings;
            _clipboardWritten = clipboardWritten;
            if (appIcon != null) Icon = appIcon;

            Text = "中译";
            AccessibleName = "中译翻译窗口";
            ShowInTaskbar = false;
            TopMost = true;
            KeyPreview = true;
            BackColor = palette.Surface;
            Font = Ui.Body(13f);

            _titleFont = Ui.Body(15.5f, FontStyle.Bold);
            _targetFont = Ui.Body(12.5f);
            _captionFont = Ui.Body(11.5f, FontStyle.Bold);
            _sourceFont = Ui.Body(13f);
            _statusFont = Ui.Body(11.5f);
            _loadingFont = Ui.Body(13f);
            _errorFont = Ui.Body(12.5f);
            _footerFont = Ui.Body(11f);
            _markFont = Ui.Body(12.5f, FontStyle.Bold);
            _alertFont = Ui.Sans(12f, FontStyle.Bold);
            _statusColor = palette.TextMuted;

            _tips = new ToolTip();
            _tips.InitialDelay = 350;
            _tips.ReshowDelay = 150;

            _pinButton = new ThemeButton(palette, palette.Surface, ButtonKind.Ghost);
            _pinButton.IconOnly = true;
            _pinButton.Glyph = Glyphs.Pin;
            _pinButton.GlyphSize = 15f;
            _pinButton.CornerRadius = 9f;
            _pinButton.Text = "固定窗口（新内容不移动）";
            _pinButton.AccessibleName = "固定窗口（新内容不移动）";
            _pinButton.TabStop = false;
            _pinButton.Click += PinClicked;

            _settingsButton = new ThemeButton(palette, palette.Surface, ButtonKind.Ghost);
            _settingsButton.IconOnly = true;
            _settingsButton.Glyph = Glyphs.Settings;
            _settingsButton.GlyphSize = 15f;
            _settingsButton.CornerRadius = 9f;
            _settingsButton.Text = "设置";
            _settingsButton.AccessibleName = "设置";
            _settingsButton.TabStop = false;
            _settingsButton.Click += SettingsClicked;

            _closeButton = new ThemeButton(palette, palette.Surface, ButtonKind.Ghost);
            _closeButton.IconOnly = true;
            _closeButton.Glyph = Glyphs.Close;
            _closeButton.GlyphSize = 14f;
            _closeButton.CornerRadius = 9f;
            _closeButton.Text = "关闭";
            _closeButton.AccessibleName = "关闭";
            _closeButton.TabStop = false;
            _closeButton.Click += CloseClicked;

            _retryButton = new ThemeButton(palette, palette.Surface, ButtonKind.Ghost);
            _retryButton.IconOnly = true;
            _retryButton.Glyph = Glyphs.Refresh;
            _retryButton.GlyphSize = 15f;
            _retryButton.CornerRadius = 10f;
            _retryButton.Text = "重新翻译";
            _retryButton.AccessibleName = "重新翻译";
            _retryButton.Click += RetryClicked;

            _copyButton = new ThemeButton(palette, palette.Surface, ButtonKind.Primary);
            _copyButton.Glyph = Glyphs.Copy;
            _copyButton.GlyphSize = 14f;
            _copyButton.CornerRadius = 10f;
            _copyButton.Text = "复制译文";
            _copyButton.AccessibleName = "复制译文";
            _copyButton.Font = Ui.Body(13f, FontStyle.Bold);
            _copyButton.Click += CopyClicked;

            _copySourceButton = new ThemeButton(palette, palette.Surface, ButtonKind.Secondary);
            _copySourceButton.Glyph = Glyphs.Copy;
            _copySourceButton.GlyphSize = 13f;
            _copySourceButton.CornerRadius = 10f;
            _copySourceButton.Text = "复制原文";
            _copySourceButton.AccessibleName = "复制原文";
            _copySourceButton.Click += CopySourceClicked;

            _resultBox = new ResultBox();
            _resultBox.BorderStyle = BorderStyle.None;
            _resultBox.BackColor = palette.Surface;
            _resultBox.ForeColor = palette.Text;
            _resultBox.Font = Ui.Body(15.5f);
            _resultBox.ReadOnly = true;
            _resultBox.DetectUrls = false;
            _resultBox.HideSelection = false;
            _resultBox.WordWrap = true;
            _resultBox.ScrollBars = RichTextBoxScrollBars.Vertical;
            _resultBox.TabStop = true;
            _resultBox.AccessibleName = "译文";
            _resultBox.Visible = false;
            _resultBox.ShortcutsEnabled = true;
            _resultBox.Scrolled += ResultBoxScrolled;

            _scrollOverlay = new ScrollOverlay(_resultBox, palette);

            Controls.Add(_resultBox);
            Controls.Add(_scrollOverlay);
            Controls.Add(_pinButton);
            Controls.Add(_settingsButton);
            Controls.Add(_closeButton);
            Controls.Add(_retryButton);
            Controls.Add(_copyButton);
            Controls.Add(_copySourceButton);
            _scrollOverlay.BringToFront();

            _tips.SetToolTip(_pinButton, "固定窗口（新内容不移动）");
            _tips.SetToolTip(_settingsButton, "设置");
            _tips.SetToolTip(_closeButton, "关闭");
            _tips.SetToolTip(_retryButton, "重新翻译");
            _tips.SetToolTip(_copyButton, "复制译文");
            _tips.SetToolTip(_copySourceButton, "复制完整原文");

            _dotsTimer = new System.Windows.Forms.Timer();
            _dotsTimer.Interval = 420;
            _dotsTimer.Tick += DotsTick;

            _copyFeedbackTimer = new System.Windows.Forms.Timer();
            _copyFeedbackTimer.Interval = 1500;
            _copyFeedbackTimer.Tick += CopyFeedbackTick;

            _mouseHookProc = new Native.HookProc(MouseHookProc);
            _statusColor = palette.TextMuted;
        }

        /// <summary>Translate text that is already available (for example from a double Ctrl+C).</summary>
        public void Present(string text, AppSettings settings, bool activate, SelectionContext context)
        {
            if (IsDisposed) return;
            CancelCurrentRequest();
            StopTransientTimers();
            ResetCopyButtons();
            BeginPresent(settings, activate);
            _context = context;
            _contextUsed = context != null && context.HasAny;

            string raw = text ?? string.Empty;
            raw = raw.Trim();
            _sourceCopyText = raw;
            _inputTruncated = false;
            if (raw.Length > DeepSeekClient.MaxInputChars)
            {
                int cut = DeepSeekClient.MaxInputChars;
                if (char.IsHighSurrogate(raw[cut - 1])) cut--;
                raw = raw.Substring(0, cut);
                _inputTruncated = true;
            }
            if (raw.Length == 0)
            {
                ShowPreparedError("没有可翻译的文本。", false);
                return;
            }
            _sourceText = raw;
            _sourcePreview = FlattenPreview(raw);

            if (string.IsNullOrEmpty(_settings.ApiKey))
            {
                _state = PopupState.Error;
                _errorMessage = "尚未配置 DeepSeek API Key。\n点击右上角的设置按钮，填入 API Key 后即可开始翻译。";
                _retryAllowed = false;
                _statusText = "等待配置";
                _statusColor = Palette.Danger;
                _translation = string.Empty;
                _resultBox.Visible = false;
                UpdateActionButtons();
                PrepareLayoutForState();
                ShowPrepared(activate);
                return;
            }

            _state = PopupState.Loading;
            _translation = string.Empty;
            _errorMessage = string.Empty;
            _retryAllowed = true;
            _statusText = "正在连接…";
            _statusColor = Palette.TextMuted;
            _resultBox.Text = string.Empty;
            _resultBox.Visible = false;
            UpdateActionButtons();
            PrepareLayoutForState();
            ShowPrepared(activate);
            StartRequest();
        }

        public void PresentError(string message, AppSettings settings, bool activate)
        {
            if (IsDisposed) return;
            CancelCurrentRequest();
            StopTransientTimers();
            ResetCopyButtons();
            BeginPresent(settings, activate);
            _sourceText = string.Empty;
            _sourceCopyText = string.Empty;
            _sourcePreview = string.Empty;
            _inputTruncated = false;
            _sourceLines = 1;
            ShowPreparedError(message, false);
        }

        private void BeginPresent(AppSettings settings, bool activate)
        {
            _settings = settings == null ? AppSettings.CreateDefault() : settings.Clone();
            _activateOnShow = activate;
            _anchorCursor = Cursor.Position;
            _presenting = true;
            _sourceText = string.Empty;
            _sourceCopyText = string.Empty;
            _sourcePreview = string.Empty;
            _inputTruncated = false;
            _context = null;
            _contextUsed = false;
            _sourceLines = 1;
            _outputTruncated = false;
            _totalTokens = 0;
            _modelUsed = string.Empty;
            _dotPhase = 0;
            _translation = string.Empty;
            _explanation = string.Empty;
            _explainRequested = false;
            _explanationHeaderAppended = false;
            _errorMessage = string.Empty;
            _statusText = string.Empty;
            _statusColor = Palette.TextMuted;
            _retryAllowed = false;
        }

        private void ShowPreparedError(string message, bool retryAllowed)
        {
            _state = PopupState.Error;
            _errorMessage = message ?? "翻译失败。";
            _retryAllowed = retryAllowed;
            _translation = string.Empty;
            _resultBox.Visible = false;
            _statusText = "请求失败";
            _statusColor = Palette.Danger;
            UpdateActionButtons();
            PrepareLayoutForState();
            ShowPrepared(_activateOnShow);
        }

        private void ShowPrepared(bool activate)
        {
            bool wasVisible = Visible;
            if (!wasVisible)
            {
                _pinned = false;
                UpdatePinUi();
            }

            bool follow = _settings == null || _settings.FollowSelection;
            if (!wasVisible)
            {
                if (follow || !_hasLastLocation)
                {
                    PositionNearCursor();
                }
                else
                {
                    ClampLocationForShow();
                }
                _hasLastLocation = true;
            }
            else
            {
                if (follow && !_pinned)
                {
                    PositionNearCursor();
                }
                else
                {
                    ClampToScreen();
                }
            }

            if (!wasVisible)
            {
                _activateOnShow = activate;
                Show();
                if (activate) Activate();
            }
            else
            {
                BringToFront();
                if (activate) Activate();
            }

            _shownAt = DateTime.UtcNow;
            _presenting = false;
        }

        private void StartRequest()
        {
            if (string.IsNullOrEmpty(_settings.ApiKey))
            {
                Diag.Warn("Translation skipped: API key is not configured");
                ShowPreparedError("尚未配置 DeepSeek API Key。\n点击右上角的设置按钮，填入 API Key 后即可开始翻译。", false);
                return;
            }
            if (_cts != null)
            {
                try { _cts.Cancel(); } catch { }
            }
            _cts = new CancellationTokenSource();
            CancellationTokenSource cts = _cts;
            _state = PopupState.Loading;
            _explainRequested = _settings.ExplainSelection;
            _translation = string.Empty;
            _explanation = string.Empty;
            _explanationHeaderAppended = false;
            _errorMessage = string.Empty;
            _retryAllowed = true;
            _totalTokens = 0;
            _outputTruncated = false;
            _statusText = "正在连接…";
            _statusColor = Palette.TextMuted;
            _resultBox.Visible = false;
            _scrollOverlay.Visible = false;
            _resultBox.Text = string.Empty;
            _dotPhase = 0;
            _dotsTimer.Start();
            UpdateActionButtons();
            Invalidate();
            Diag.Info("Translation start: chars=" + _sourceText.Length.ToString() +
                      ", explain=" + _explainRequested.ToString() +
                      ", context=" + (_context != null && _context.HasAny ? "yes" : "no") +
                      ", target=" + _settings.Target);

            DeepSeekClient client = new DeepSeekClient(_settings);
            string source = _sourceText;
            string target = _settings.Target;
            Task task = RunTranslationAsync(client, cts, source, target);
        }

        private void EnsureStreamingVisible()
        {
            if (_state != PopupState.Loading) return;
            _state = PopupState.Streaming;
            _dotsTimer.Stop();
            _resultBox.Visible = true;
            _resultBox.Text = string.Empty;
            _statusText = "正在翻译…";
            _statusColor = Palette.TextMuted;
            UpdateActionButtons();
            Invalidate();
        }

        private string BuildResultDisplayText()
        {
            if (string.IsNullOrEmpty(_explanation)) return _translation;
            if (string.IsNullOrEmpty(_translation)) return ExplanationHeading + "\n" + _explanation;
            return _translation + "\n\n" + ExplanationHeading + "\n" + _explanation;
        }

        private async Task RunTranslationAsync(DeepSeekClient client, CancellationTokenSource cts, string source, string target)
        {
            try
            {
                TranslationResult result = await client.TranslateAsync(source, target, _context, _explainRequested,
                    delegate(string delta)
                    {
                        if (!ReferenceEquals(cts, _cts)) return;
                        EnsureStreamingVisible();
                        if (!string.IsNullOrEmpty(delta))
                        {
                            _resultBox.AppendText(delta);
                            UpdateScrollOverlay();
                        }
                    },
                    delegate(string delta)
                    {
                        if (!ReferenceEquals(cts, _cts)) return;
                        EnsureStreamingVisible();
                        if (string.IsNullOrEmpty(delta)) return;
                        if (!_explanationHeaderAppended)
                        {
                            if (_resultBox.TextLength > 0) _resultBox.AppendText("\n\n");
                            _resultBox.AppendText(ExplanationHeading + "\n");
                            _explanationHeaderAppended = true;
                            _explanation = string.Empty;
                            _statusText = "正在生成解释…";
                            _statusColor = Palette.TextMuted;
                            Invalidate();
                        }
                        _resultBox.AppendText(delta);
                        _explanation += delta;
                        UpdateScrollOverlay();
                    },
                    delegate(int total)
                    {
                        if (!ReferenceEquals(cts, _cts)) return;
                        _totalTokens = total;
                    },
                    cts.Token);

                if (!ReferenceEquals(cts, _cts)) return;
                _cts = null;
                _dotsTimer.Stop();
                _state = PopupState.Done;
                _translation = result.Text ?? string.Empty;
                _explanation = result.Explanation ?? string.Empty;
                _modelUsed = result.Model ?? string.Empty;
                _totalTokens = result.TotalTokens;
                _outputTruncated = result.Truncated;
                _resultBox.Text = BuildResultDisplayText();
                _resultBox.Visible = true;
                _statusColor = Palette.TextMuted;
                if (_outputTruncated)
                {
                    _statusText = "输出达到长度上限";
                    _statusColor = Palette.Warning;
                }
                else if (_explainRequested && _explanation.Length == 0)
                {
                    _statusText = "未生成解释";
                    _statusColor = Palette.Warning;
                }
                else if (_totalTokens > 0)
                {
                    _statusText = "DeepSeek · " + _totalTokens.ToString() + " tokens";
                }
                else
                {
                    _statusText = _explainRequested ? "翻译与解释完成" : "翻译完成";
                }
                UpdateActionButtons();
                PrepareLayoutForState();
                _resultBox.Select(0, 0);
                _resultBox.ScrollToCaret();
                UpdateScrollOverlay();
                ClampToScreen();
                Invalidate();
                Diag.Info("Translation done: translationChars=" + _translation.Length.ToString() +
                          ", explanationChars=" + _explanation.Length.ToString() +
                          ", tokens=" + _totalTokens.ToString() +
                          ", truncated=" + _outputTruncated.ToString() +
                          ", finish=" + (result.FinishReason ?? string.Empty));
            }
            catch (OperationCanceledException)
            {
                if (ReferenceEquals(cts, _cts))
                {
                    _cts = null;
                    _dotsTimer.Stop();
                    Diag.Info("Translation canceled");
                    ShowPreparedError("翻译已取消。", true);
                }
            }
            catch (TranslationException ex)
            {
                if (!ReferenceEquals(cts, _cts)) return;
                _cts = null;
                _dotsTimer.Stop();
                Diag.Warn("Translation error shown: " + ex.Message);
                _state = PopupState.Error;
                _errorMessage = ex.Message;
                _retryAllowed = true;
                _resultBox.Visible = false;
                _statusText = "请求失败";
                _statusColor = Palette.Danger;
                UpdateActionButtons();
                PrepareLayoutForState();
                ClampToScreen();
                Invalidate();
            }
            catch (Exception ex)
            {
                if (!ReferenceEquals(cts, _cts)) return;
                _cts = null;
                _dotsTimer.Stop();
                Diag.Exception("Unexpected popup error", ex);
                _state = PopupState.Error;
                _errorMessage = "翻译失败：" + ex.Message;
                _retryAllowed = true;
                _resultBox.Visible = false;
                _statusText = "请求失败";
                _statusColor = Palette.Danger;
                UpdateActionButtons();
                PrepareLayoutForState();
                ClampToScreen();
                Invalidate();
            }
        }

        private void CancelCurrentRequest()
        {
            if (_cts != null)
            {
                try { _cts.Cancel(); } catch { }
                _cts = null;
            }
        }

        private void StopTransientTimers()
        {
            _dotsTimer.Stop();
            _copyFeedbackTimer.Stop();
        }

        private void HidePopup()
        {
            if (IsDisposed) return;
            CancelCurrentRequest();
            StopTransientTimers();
            ResetCopyButtons();
            _dotPhase = 0;
            _resultBox.Visible = false;
            _scrollOverlay.Visible = false;
            _state = PopupState.Idle;
            _pinned = false;
            UpdatePinUi();
            UninstallMouseHook();
            if (Visible) Hide();
            _presenting = false;
        }

        /// <summary>Hide and cancel any in-flight request, keeping the window ready for reuse.</summary>
        public void Dismiss()
        {
            HidePopup();
        }

        public void CloseForExit()
        {
            _closingForExit = true;
            CancelCurrentRequest();
            StopTransientTimers();
            UninstallMouseHook();
            Close();
        }

        private void PinClicked(object sender, EventArgs e)
        {
            _pinned = !_pinned;
            UpdatePinUi();
        }

        private void UpdatePinUi()
        {
            if (_pinButton == null) return;
            _pinButton.Selected = _pinned;
            _pinButton.Glyph = _pinned ? Glyphs.PinActive : Glyphs.Pin;
            string label = _pinned ? "取消固定" : "固定窗口（新内容不移动）";
            _pinButton.Text = label;
            _pinButton.AccessibleName = label;
            _tips.SetToolTip(_pinButton, label);
        }

        private void SettingsClicked(object sender, EventArgs e)
        {
            HidePopup();
            if (_openSettings != null) _openSettings();
        }

        private void CloseClicked(object sender, EventArgs e)
        {
            HidePopup();
        }

        private void RetryClicked(object sender, EventArgs e)
        {
            if (string.IsNullOrEmpty(_sourceText)) return;
            if (_state == PopupState.Loading || _state == PopupState.Streaming) return;
            StopTransientTimers();
            ResetCopyButtons();
            _outputTruncated = false;
            _totalTokens = 0;
            _errorMessage = string.Empty;
            _translation = string.Empty;
            _resultBox.Text = string.Empty;
            _resultBox.Visible = false;
            _state = PopupState.Loading;
            _resultBox.Visible = false;
            UpdateActionButtons();
            StartRequest();
            PrepareLayoutForState();
            ClampToScreen();
        }

        private void CopyClicked(object sender, EventArgs e)
        {
            CopyTranslation();
        }

        private void CopySourceClicked(object sender, EventArgs e)
        {
            CopySource();
        }

        private void CopyTranslation()
        {
            if (_state != PopupState.Done || string.IsNullOrEmpty(_translation)) return;
            if (_clipboardWritten != null) _clipboardWritten();
            bool ok = ClipboardHelper.SetText(_translation);
            ResetSourceCopyButton();
            _copyFeedback = true;
            _copyButton.Text = ok ? "已复制" : "复制失败";
            _copyButton.Glyph = ok ? Glyphs.Check : Glyphs.Copy;
            _copyButton.AccessibleName = _copyButton.Text;
            _copyFeedbackTimer.Stop();
            _copyFeedbackTimer.Start();
        }

        private void CopySource()
        {
            if (string.IsNullOrEmpty(_sourceCopyText)) return;
            if (_clipboardWritten != null) _clipboardWritten();
            bool ok = ClipboardHelper.SetText(_sourceCopyText);
            ResetTranslationCopyButton();
            _sourceCopyFeedback = true;
            _copySourceButton.Text = ok ? "已复制" : "复制失败";
            _copySourceButton.Glyph = ok ? Glyphs.Check : Glyphs.Copy;
            _copySourceButton.AccessibleName = _copySourceButton.Text;
            _copyFeedbackTimer.Stop();
            _copyFeedbackTimer.Start();
        }

        private void ResetTranslationCopyButton()
        {
            _copyFeedback = false;
            if (_copyButton == null) return;
            _copyButton.Text = "复制译文";
            _copyButton.Glyph = Glyphs.Copy;
            _copyButton.AccessibleName = "复制译文";
        }

        private void ResetSourceCopyButton()
        {
            _sourceCopyFeedback = false;
            if (_copySourceButton == null) return;
            _copySourceButton.Text = "复制原文";
            _copySourceButton.Glyph = Glyphs.Copy;
            _copySourceButton.AccessibleName = "复制原文";
        }

        private void ResetCopyButtons()
        {
            ResetTranslationCopyButton();
            ResetSourceCopyButton();
        }

        private void CopyFeedbackTick(object sender, EventArgs e)
        {
            _copyFeedbackTimer.Stop();
            if (!_copyFeedback && !_sourceCopyFeedback) return;
            ResetCopyButtons();
            UpdateActionButtons();
        }

        private void DotsTick(object sender, EventArgs e)
        {
            _dotPhase++;
            if (_dotPhase > 3) _dotPhase = 1;
            if (_state == PopupState.Loading && _resultRect.Width > 0)
            {
                Invalidate(_resultRect);
            }
        }

        private void UpdateActionButtons()
        {
            if (_copyButton != null)
            {
                _copyButton.Enabled = _state == PopupState.Done && !string.IsNullOrEmpty(_translation);
            }
            if (_copySourceButton != null)
            {
                _copySourceButton.Enabled = !string.IsNullOrEmpty(_sourceCopyText);
            }
            if (_retryButton != null)
            {
                _retryButton.Enabled = _state == PopupState.Done || (_state == PopupState.Error && _retryAllowed);
            }
        }

        private void PrepareLayoutForState()
        {
            int width = Dpi.S(LogicalWidth);
            int desired;
            if (_state == PopupState.Error)
            {
                desired = MeasureErrorHeight(width, _errorMessage);
            }
            else if (_state == PopupState.Done)
            {
                desired = MeasureDoneHeight(width);
            }
            else if (_state == PopupState.Streaming)
            {
                desired = _resultRect.Height > 0 ? _resultRect.Height : Dpi.S(LoadingResultHLogical);
            }
            else
            {
                desired = Dpi.S(LoadingResultHLogical);
            }
            ApplyLayout(desired);
        }

        private int MeasureSourceHeight(int cardWidth)
        {
            if (string.IsNullOrEmpty(_sourceText)) return 0;
            int innerWidth = Math.Max(1, cardWidth - Dpi.S(24));
            using (Graphics g = CreateGraphics())
            {
                Size size = TextRenderer.MeasureText(g, _sourcePreview, _sourceFont, new Size(innerWidth, int.MaxValue), Drawing.Wrapped);
                int lines = (int)Math.Ceiling(size.Height / (double)Math.Max(1, _sourceFont.Height));
                if (lines < 1) lines = 1;
                if (lines > 2) lines = 2;
                _sourceLines = lines;
            }
            return Dpi.S(9) + _captionFont.Height + Dpi.S(4) + _sourceLines * _sourceFont.Height + Dpi.S(10);
        }

        private int MeasureErrorHeight(int width, string message)
        {
            int padX = Dpi.S(PadXLogical);
            int innerWidth = width - padX * 2 - Dpi.S(24) - Dpi.S(20) - Dpi.S(10);
            if (innerWidth < 1) innerWidth = 1;
            int textHeight;
            using (Graphics g = CreateGraphics())
            {
                Size size = TextRenderer.MeasureText(g, message ?? string.Empty, _errorFont, new Size(innerWidth, int.MaxValue), Drawing.Wrapped);
                textHeight = size.Height;
            }
            int height = Math.Max(Dpi.S(58), textHeight + Dpi.S(26));
            int max = Dpi.S(MaxErrorHLogical);
            if (height > max) height = max;
            return height;
        }

        private int MeasureDoneHeight(int width)
        {
            int padX = Dpi.S(PadXLogical);
            int resultWidth = Math.Max(1, width - padX * 2);
            if (_resultBox.Width != resultWidth) _resultBox.Width = resultWidth;
            _resultBox.Height = Dpi.S(MaxResultHLogical);
            _resultBox.Text = BuildResultDisplayText();
            _resultBox.Select(0, 0);
            Point position = _resultBox.GetPositionFromCharIndex(_resultBox.TextLength);
            int height = position.Y + _resultBox.Font.Height + Dpi.S(14);
            if (height < Dpi.S(MinResultHLogical)) height = Dpi.S(MinResultHLogical);
            if (height > Dpi.S(MaxResultHLogical)) height = Dpi.S(MaxResultHLogical);
            return height;
        }

        private void ApplyLayout(int desiredResultHeight)
        {
            _width = Dpi.S(LogicalWidth);
            int padX = Dpi.S(PadXLogical);
            _contentLeft = padX;
            _contentRight = _width - padX;
            _headerTop = Dpi.S(HeaderTopLogical);
            _headerH = Dpi.S(HeaderHLogical);
            _headerDragHeight = Dpi.S(48);

            int sourceTop = Dpi.S(SourceTopLogical);
            int cardWidth = _width - padX * 2;
            int sourceHeight = MeasureSourceHeight(cardWidth);
            if (sourceHeight > 0)
            {
                _sourceCardRect = new Rectangle(padX, sourceTop, cardWidth, sourceHeight);
                _dividerY = sourceTop + sourceHeight + Dpi.S(DividerGapLogical);
                _captionTop = _dividerY + Dpi.S(1) + Dpi.S(CaptionGapTopLogical);
            }
            else
            {
                _sourceCardRect = Rectangle.Empty;
                _dividerY = -1;
                _captionTop = _headerTop + _headerH + Dpi.S(12);
            }

            int captionHeight = _captionFont.Height;
            int resultTop = _captionTop + captionHeight + Dpi.S(CaptionGapBottomLogical);
            int footerTop = resultTop + desiredResultHeight + Dpi.S(FooterGapLogical);
            int footerH = Dpi.S(FooterHLogical);
            int bottomPad = Dpi.S(BottomPadLogical);
            int totalHeight = footerTop + footerH + bottomPad;

            int maxFormHeight = GetLayoutWorkingArea().Height - Dpi.S(16);
            if (maxFormHeight < Dpi.S(180)) maxFormHeight = Dpi.S(180);
            if (totalHeight > maxFormHeight)
            {
                int minimumResult = Dpi.S(MinResultHLogical);
                int reduce = totalHeight - maxFormHeight;
                int newResult = desiredResultHeight - reduce;
                if (newResult < minimumResult) newResult = minimumResult;
                desiredResultHeight = newResult;
                footerTop = resultTop + desiredResultHeight + Dpi.S(FooterGapLogical);
                totalHeight = footerTop + footerH + bottomPad;
            }

            _resultRect = new Rectangle(padX, resultTop, _width - padX * 2, desiredResultHeight);
            _footerTop = footerTop;
            ClientSize = new Size(_width, totalHeight);

            int headerButton = Dpi.S(30);
            int headerButtonY = Dpi.S(12);
            int gap = Dpi.S(4);
            _closeButton.SetBounds(_width - padX - headerButton, headerButtonY, headerButton, headerButton);
            _settingsButton.SetBounds(_closeButton.Left - gap - headerButton, headerButtonY, headerButton, headerButton);
            _pinButton.SetBounds(_settingsButton.Left - gap - headerButton, headerButtonY, headerButton, headerButton);

            int copyWidth = Dpi.S(106);
            int retryWidth = Dpi.S(34);
            int copySourceWidth = Dpi.S(104);
            int footerButtonH = Dpi.S(FooterHLogical);
            _copyButton.SetBounds(_width - padX - copyWidth, footerTop, copyWidth, footerButtonH);
            _retryButton.SetBounds(_copyButton.Left - Dpi.S(6) - retryWidth, footerTop, retryWidth, footerButtonH);
            _copySourceButton.SetBounds(_retryButton.Left - Dpi.S(6) - copySourceWidth, footerTop, copySourceWidth, footerButtonH);

            _resultBox.Bounds = _resultRect;
            _resultBox.Visible = _state == PopupState.Done || _state == PopupState.Streaming;
            UpdateScrollOverlay();
            Invalidate();
        }

        private void ResultBoxScrolled(object sender, EventArgs e)
        {
            UpdateScrollOverlay();
        }

        private void UpdateScrollOverlay()
        {
            if (_scrollOverlay == null || _resultBox == null) return;
            if (!_resultBox.Visible || _resultRect.Width <= 0 || !_resultBox.IsHandleCreated)
            {
                if (_scrollOverlay.Visible) _scrollOverlay.Visible = false;
                return;
            }
            Native.SCROLLINFO info = new Native.SCROLLINFO();
            info.cbSize = (uint)Marshal.SizeOf(typeof(Native.SCROLLINFO));
            info.fMask = (uint)Native.SIF_ALL;
            bool overflow = false;
            if (Native.GetScrollInfo(_resultBox.Handle, Native.SB_VERT, ref info))
            {
                long total = (long)info.nMax - info.nMin + 1;
                overflow = info.nPage > 0 && total > info.nPage;
            }
            if (!overflow)
            {
                if (_scrollOverlay.Visible) _scrollOverlay.Visible = false;
                return;
            }
            int scrollbarWidth = Native.GetSystemMetrics(Native.SM_CXVSCROLL);
            if (scrollbarWidth <= 0) scrollbarWidth = Dpi.S(17);
            bool wasVisible = _scrollOverlay.Visible;
            Rectangle bounds = new Rectangle(_resultRect.Right - scrollbarWidth, _resultRect.Top, scrollbarWidth, _resultRect.Height);
            if (_scrollOverlay.Bounds != bounds) _scrollOverlay.Bounds = bounds;
            _scrollOverlay.Visible = true;
            if (!wasVisible) _scrollOverlay.BringToFront();
            _scrollOverlay.Invalidate();
        }

        private Rectangle GetLayoutWorkingArea()
        {
            if (_presenting)
            {
                if (!Visible && _hasLastLocation && _settings != null && !_settings.FollowSelection)
                {
                    return Screen.FromRectangle(new Rectangle(Location, Size)).WorkingArea;
                }
                return Screen.FromPoint(_anchorCursor).WorkingArea;
            }
            if (IsHandleCreated && Visible) return Screen.FromControl(this).WorkingArea;
            return Screen.FromPoint(Cursor.Position).WorkingArea;
        }

        private void PositionNearCursor()
        {
            if (!IsHandleCreated) return;
            Rectangle area = Screen.FromPoint(_anchorCursor).WorkingArea;
            int offsetX = Dpi.S(14);
            int offsetY = Dpi.S(20);
            int margin = Dpi.S(8);
            int x = _anchorCursor.X + offsetX;
            int y = _anchorCursor.Y + offsetY;
            if (x + Width > area.Right - margin) x = _anchorCursor.X - Width - offsetX;
            if (y + Height > area.Bottom - margin) y = _anchorCursor.Y - Height - Dpi.S(18);
            x = Clamp(x, area.Left + margin, Math.Max(area.Left + margin, area.Right - Width - margin));
            y = Clamp(y, area.Top + margin, Math.Max(area.Top + margin, area.Bottom - Height - margin));
            Location = new Point(x, y);
        }

        private void ClampLocationForShow()
        {
            if (!IsHandleCreated) return;
            Rectangle area = Screen.FromRectangle(new Rectangle(Location, Size)).WorkingArea;
            int margin = Dpi.S(8);
            int x = Location.X;
            int y = Location.Y;
            if (Width > area.Width - margin * 2) x = area.Left + margin;
            else if (x + Width > area.Right - margin) x = area.Right - Width - margin;
            if (x < area.Left + margin) x = area.Left + margin;
            if (Height > area.Height - margin * 2) y = area.Top + margin;
            else if (y + Height > area.Bottom - margin) y = area.Bottom - Height - margin;
            if (y < area.Top + margin) y = area.Top + margin;
            if (Location.X != x || Location.Y != y) Location = new Point(x, y);
        }

        private void ClampToScreen()
        {
            if (!IsHandleCreated || !Visible) return;
            Rectangle area = Screen.FromControl(this).WorkingArea;
            int margin = Dpi.S(8);
            int x = Left;
            int y = Top;
            if (Width > area.Width - margin * 2) x = area.Left + margin;
            else if (x + Width > area.Right - margin) x = area.Right - Width - margin;
            if (x < area.Left + margin) x = area.Left + margin;
            if (Height > area.Height - margin * 2) y = area.Top + margin;
            else if (y + Height > area.Bottom - margin) y = area.Bottom - Height - margin;
            if (y < area.Top + margin) y = area.Top + margin;
            if (x != Left || y != Top) Location = new Point(x, y);
        }

        private static int Clamp(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        private static string FlattenPreview(string text)
        {
            StringBuilder sb = new StringBuilder();
            bool pendingSpace = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (char.IsWhiteSpace(c))
                {
                    pendingSpace = sb.Length > 0;
                }
                else
                {
                    if (pendingSpace)
                    {
                        sb.Append(' ');
                        pendingSpace = false;
                    }
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }

        protected override bool ShowWithoutActivation
        {
            get { return !_activateOnShow; }
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (Visible) InstallMouseHook();
            else UninstallMouseHook();
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if (!Visible || _pinned || _closingForExit) return;
            if ((DateTime.UtcNow - _shownAt).TotalMilliseconds < 300) return;
            HidePopup();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && e.Y <= _headerDragHeight)
            {
                Chrome.BeginDrag(this);
                return;
            }
            base.OnMouseDown(e);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_APP_OUTSIDE_CLICK)
            {
                if (Visible && !_pinned) HidePopup();
                return;
            }
            base.WndProc(ref m);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                HidePopup();
                return true;
            }
            if (keyData == (Keys.Control | Keys.C))
            {
                bool hasSelection = _resultBox.Focused && _resultBox.SelectionLength > 0;
                if (_state == PopupState.Done && !hasSelection)
                {
                    CopyTranslation();
                    return true;
                }
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_closingForExit)
            {
                e.Cancel = true;
                HidePopup();
                return;
            }
            base.OnFormClosing(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Palette.Surface);

            RectangleF borderRect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            Drawing.DrawRound(g, Palette.Border, borderRect, Dpi.SF(14f), Dpi.SF(1f));

            DrawHeader(g);
            DrawSourceCard(g);
            if (_dividerY >= 0)
            {
                using (Pen pen = new Pen(Palette.Border, Dpi.SF(1f)))
                {
                    g.DrawLine(pen, _contentLeft, _dividerY, _contentRight, _dividerY);
                }
            }
            DrawCaption(g);

            if (_state == PopupState.Loading)
            {
                DrawLoading(g);
            }
            else if (_state == PopupState.Error)
            {
                DrawError(g);
            }

            DrawFooter(g);
        }

        private void DrawHeader(Graphics g)
        {
            int padX = Dpi.S(PadXLogical);
            int markSize = Dpi.S(24);
            int markY = _headerTop + (_headerH - markSize) / 2;
            RectangleF markRect = new RectangleF(padX, markY, markSize, markSize);
            Drawing.FillRoundGradient(g, Palette.AccentStart, Palette.AccentEnd, markRect, Dpi.SF(7f));
            TextRenderer.DrawText(g, "译", _markFont, Rectangle.Round(markRect), Palette.AccentText,
                Drawing.SingleLine | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

            int titleX = padX + markSize + Dpi.S(8);
            Size titleSize = Drawing.Measure(g, "中译", _titleFont);
            Rectangle titleRect = new Rectangle(titleX, _headerTop, Math.Max(1, _pinButton.Left - titleX), _headerH);
            TextRenderer.DrawText(g, "中译", _titleFont, titleRect, Palette.Text,
                Drawing.SingleLine | TextFormatFlags.Left | TextFormatFlags.VerticalCenter);

            int targetX = titleX + titleSize.Width + Dpi.S(8);
            int targetRight = _pinButton.Left - Dpi.S(8);
            if (targetRight > targetX)
            {
                string targetName = Languages.Get(_settings.Target).Name;
                Rectangle targetRect = new Rectangle(targetX, _headerTop, targetRight - targetX, _headerH);
                TextRenderer.DrawText(g, "→ " + targetName, _targetFont, targetRect, Palette.TextMuted,
                    Drawing.SingleLine | TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            }
        }

        private void DrawSourceCard(Graphics g)
        {
            if (_sourceCardRect.Width <= 0 || _sourceText.Length == 0) return;
            float radius = Dpi.SF(12f);
            Drawing.FillRound(g, Palette.SurfaceAlt, _sourceCardRect, radius);
            Drawing.DrawRound(g, Palette.Border, new RectangleF(_sourceCardRect.X + 0.5f, _sourceCardRect.Y + 0.5f, _sourceCardRect.Width - 1f, _sourceCardRect.Height - 1f), radius, Dpi.SF(1f));

            int left = _sourceCardRect.X + Dpi.S(12);
            int top = _sourceCardRect.Y + Dpi.S(9);
            int right = _sourceCardRect.Right - Dpi.S(12);
            Rectangle captionRect = new Rectangle(left, top, right - left, _captionFont.Height);
            TextRenderer.DrawText(g, "原文", _captionFont, captionRect, Palette.TextMuted,
                Drawing.SingleLine | TextFormatFlags.Left | TextFormatFlags.VerticalCenter);

            string note = string.Empty;
            if (_contextUsed && _inputTruncated) note = "已参考上下文 · 已截取前 4,000 字";
            else if (_contextUsed) note = "已参考上下文";
            else if (_inputTruncated) note = "已截取前 4,000 字";
            if (note.Length > 0)
            {
                Size noteSize = Drawing.Measure(g, note, _statusFont);
                Rectangle noteRect = new Rectangle(right - noteSize.Width - Dpi.S(2), top, noteSize.Width + Dpi.S(2), _captionFont.Height);
                TextRenderer.DrawText(g, note, _statusFont, noteRect, Palette.TextMuted,
                    Drawing.SingleLine | TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            }

            int textTop = top + _captionFont.Height + Dpi.S(4);
            int textHeight = _sourceLines * _sourceFont.Height + Dpi.S(1);
            Rectangle textRect = new Rectangle(left, textTop, Math.Max(1, right - left), Math.Max(1, textHeight));
            TextRenderer.DrawText(g, _sourcePreview, _sourceFont, textRect, Palette.TextSecondary,
                Drawing.Wrapped | TextFormatFlags.EndEllipsis);
        }

        private string ResultCaption()
        {
            if (_sourceText.Length == 0) return "提示";
            if (_state == PopupState.Error) return "译文";
            if (_explainRequested && (_explanation.Length > 0 || _state == PopupState.Loading || _state == PopupState.Streaming))
            {
                return "译文与解释";
            }
            return "译文";
        }

        private void DrawCaption(Graphics g)
        {
            string caption = ResultCaption();
            int left = Dpi.S(PadXLogical);
            int right = _width - Dpi.S(PadXLogical);
            Rectangle captionRect = new Rectangle(left, _captionTop, right - left, _captionFont.Height);
            if (_statusText.Length > 0)
            {
                Size statusSize = Drawing.Measure(g, _statusText, _statusFont);
                int statusWidth = Math.Min(statusSize.Width + Dpi.S(2), Math.Max(0, right - left - Dpi.S(92)));
                Rectangle statusRect = new Rectangle(right - statusWidth, _captionTop, statusWidth, _captionFont.Height);
                TextRenderer.DrawText(g, _statusText, _statusFont, statusRect, _statusColor,
                    Drawing.SingleLine | TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                int captionWidth = Math.Max(1, statusRect.Left - Dpi.S(8) - left);
                captionRect.Width = captionWidth;
            }
            TextRenderer.DrawText(g, caption, _captionFont, captionRect, Palette.TextMuted,
                Drawing.SingleLine | TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
        }

        private void DrawLoading(Graphics g)
        {
            if (_resultRect.Width <= 0) return;
            string dots = new string('.', Math.Max(1, _dotPhase));
            Rectangle textRect = new Rectangle(_resultRect.X, _resultRect.Y + Dpi.S(1), _resultRect.Width, _loadingFont.Height + Dpi.S(2));
            TextRenderer.DrawText(g, "正在翻译" + dots, _loadingFont, textRect, Palette.TextSecondary,
                Drawing.SingleLine | TextFormatFlags.Left | TextFormatFlags.VerticalCenter);

            int barX = _resultRect.X + Dpi.S(1);
            int barHeight = Dpi.S(7);
            int gap = Dpi.S(11);
            int firstY = textRect.Bottom + Dpi.S(9);
            float[] portions = new float[] { 0.92f, 0.76f, 0.55f };
            for (int i = 0; i < portions.Length; i++)
            {
                int y = firstY + i * (barHeight + gap);
                if (y + barHeight > _resultRect.Bottom) break;
                int barWidth = (int)(_resultRect.Width * portions[i]);
                Drawing.FillRound(g, Palette.SurfaceAlt, new RectangleF(barX, y, Math.Max(1, barWidth), barHeight), Dpi.SF(4f));
            }
        }

        private void DrawError(Graphics g)
        {
            if (_resultRect.Width <= 0) return;
            float radius = Dpi.SF(12f);
            Drawing.FillRound(g, Palette.DangerSoft, _resultRect, radius);

            int inset = Dpi.S(12);
            int iconSize = Dpi.S(20);
            int iconX = _resultRect.X + inset;
            int iconY = _resultRect.Y + inset;
            using (SolidBrush brush = new SolidBrush(Palette.Danger))
            {
                g.FillEllipse(brush, iconX, iconY, iconSize, iconSize);
            }
            Rectangle iconRect = new Rectangle(iconX, iconY, iconSize, iconSize);
            TextRenderer.DrawText(g, "!", _alertFont, iconRect, Palette.DangerSoft,
                Drawing.SingleLine | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

            int textX = iconX + iconSize + Dpi.S(10);
            int textY = _resultRect.Y + inset - Dpi.S(1);
            int textWidth = _resultRect.Right - inset - textX;
            int textHeight = _resultRect.Height - inset * 2 + Dpi.S(2);
            Rectangle messageRect = new Rectangle(textX, textY, Math.Max(1, textWidth), Math.Max(1, textHeight));
            TextRenderer.DrawText(g, _errorMessage, _errorFont, messageRect, Palette.Danger,
                Drawing.Wrapped | TextFormatFlags.EndEllipsis);
        }

        private void DrawFooter(Graphics g)
        {
            int left = Dpi.S(PadXLogical);
            int right = _copySourceButton.Left - Dpi.S(10);
            if (right <= left) return;
            Rectangle hintRect = new Rectangle(left, _footerTop, right - left, Dpi.S(FooterHLogical));
            TextRenderer.DrawText(g, "AI 生成内容仅供参考", _footerFont, hintRect, Palette.TextMuted,
                Drawing.SingleLine | TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }

        private void InstallMouseHook()
        {
            if (_mouseHook != IntPtr.Zero) return;
            try
            {
                IntPtr module = Native.GetModuleHandle(null);
                _mouseHook = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, _mouseHookProc, module, 0);
                if (_mouseHook == IntPtr.Zero)
                {
                    Diag.Debug("Unable to install the outside-click mouse hook.");
                }
            }
            catch (Exception ex)
            {
                Diag.Debug("Mouse hook error: " + ex.Message);
                _mouseHook = IntPtr.Zero;
            }
        }

        private void UninstallMouseHook()
        {
            if (_mouseHook == IntPtr.Zero) return;
            try { Native.UnhookWindowsHookEx(_mouseHook); } catch { }
            _mouseHook = IntPtr.Zero;
        }

        private IntPtr MouseHookProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (nCode >= 0 && Visible && !_pinned && !_closingForExit)
                {
                    int message = wParam.ToInt32();
                    if (message == Native.WM_LBUTTONDOWN || message == Native.WM_RBUTTONDOWN ||
                        message == Native.WM_MBUTTONDOWN || message == Native.WM_XBUTTONDOWN)
                    {
                        Native.MSLLHOOKSTRUCT info = (Native.MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.MSLLHOOKSTRUCT));
                        Native.RECT rect;
                        if (Native.GetWindowRect(Handle, out rect))
                        {
                            bool inside = info.pt.X >= rect.Left && info.pt.X <= rect.Right &&
                                          info.pt.Y >= rect.Top && info.pt.Y <= rect.Bottom;
                            if (!inside)
                            {
                                Native.PostMessage(Handle, Native.WM_APP_OUTSIDE_CLICK, IntPtr.Zero, IntPtr.Zero);
                            }
                        }
                    }
                }
            }
            catch
            {
            }
            return Native.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                CancelCurrentRequest();
                try { _dotsTimer.Dispose(); } catch { }
                try { _copyFeedbackTimer.Dispose(); } catch { }
                try { _tips.Dispose(); } catch { }
                UninstallMouseHook();
            }
            base.Dispose(disposing);
        }
    }
}
