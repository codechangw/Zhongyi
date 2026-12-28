// 就近弹出的翻译浮窗：不抢焦点、流式显示译文与解释、可固定/调整尺寸、点击窗外自动收起。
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
        // 浮窗生命周期状态：决定结果区显示加载动画、流式文本、最终结果还是错误卡片。
        private enum PopupState
        {
            Idle,
            Loading,
            Streaming,
            Done,
            Error
        }

        // 自绘边缘拖拽缩放命中的边或角，组合位标志。
        [Flags]
        private enum ResizeEdges
        {
            None = 0,
            Left = 1,
            Right = 2,
            Top = 4,
            Bottom = 8
        }

        // 文本框底部的纵向拖拽手柄：分别调整原文输入框和译文框的高度。
        private enum BoxDragKind
        {
            None,
            Source,
            Result
        }

        // 所有布局常量均为 96 DPI 下的逻辑像素，由 ApplyLayout 统一换算并排布。
        private const int LogicalWidth = 480;
        private const int MinWindowWidthLogical = 400;
        private const int MinWindowHeightLogical = 300;
        private const int ResizeEdgeLogical = 6;
        private const int ResizeCornerLogical = 14;
        private const int PadXLogical = 12;
        private const int HeaderTopLogical = 10;
        private const int HeaderHLogical = 30;
        private const int SourceTopLogical = 46;
        private const int AutoSourceLinesLogical = 2;
        private const int ManualSourceLinesLogical = 4;
        private const int SourceTopPadLogical = 7;
        private const int SourceBottomPadLogical = 7;
        private const int SourceCaptionGapLogical = 4;
        private const int SourceSidePadLogical = 10;
        private const int SourceCopyButtonLogical = 26;
        private const int EditRightMarginLogical = 10;
        private const int DividerGapLogical = 8;
        private const int CaptionGapTopLogical = 8;
        private const int CaptionControlHLogical = 26;
        private const int CaptionTextGapLogical = 8;
        private const int CaptionControlGapLogical = 8;
        private const int TranslateButtonWLogical = 54;
        private const int CaptionGapBottomLogical = 6;
        private const int LoadingResultHLogical = 82;
        private const int MinResultHLogical = 42;
        private const int MaxResultHLogical = 320;
        private const int MaxErrorHLogical = 180;
        private const int BottomPadLogical = 18;
        private const int BoxHandleWLogical = 30;
        private const int BoxHandleHLogical = 4;
        private const int SourceHandleHalfWLogical = 64;
        private const int ResultHandleHalfWLogical = 72;
        private const string ExplanationHeading = "【解释】";

        private readonly Action _openSettings;
        private readonly Action _clipboardWritten;
        private readonly Action _openManualInput;
        private readonly Action<int, int, int, int> _popupGeometryChanged;
        private readonly TranslationCache _translationCache;
        private readonly ToolTip _tips;
        private readonly System.Windows.Forms.Timer _dotsTimer;
        private readonly System.Windows.Forms.Timer _copyFeedbackTimer;
        private readonly ThemeButton _pinButton;
        private readonly ThemeButton _manualButton;
        private readonly ThemeButton _settingsButton;
        private readonly ThemeButton _closeButton;
        private readonly ThemeButton _translateButton;
        private readonly ThemeButton _copyButton;
        private readonly ThemeButton _copySourceButton;
        private readonly ResultBox _sourceBox;
        private readonly Label _sourcePlaceholder;
        private readonly ScrollOverlay _sourceScrollOverlay;
        private readonly ResultBox _resultBox;
        private readonly ScrollOverlay _scrollOverlay;

        private readonly Font _titleFont;
        private readonly Font _targetFont;
        private readonly Font _captionFont;
        private readonly Font _sourceFont;
        private readonly Font _statusFont;
        private readonly Font _loadingFont;
        private readonly Font _errorFont;
        private readonly Font _markFont;
        private readonly Font _alertFont;

        private AppSettings _settings = AppSettings.CreateDefault();
        private PopupState _state = PopupState.Idle;
        // _sourceText 是实际送去翻译的文本（可能已按 4,000 字截断）。
        private string _sourceText = string.Empty;
        // 可见原文未改动时「复制原文」返回 _baseCopyText；
        // 仅当原始输入超长、界面里只显示预览时，它才与 _baseInput 不同。
        private string _baseCopyText = string.Empty;
        private string _baseInput = string.Empty;
        // 采集上下文时的原文快照，用户编辑原文后即作废对应上下文。
        private string _contextInput;
        private bool _manualMode;
        private bool _suppressSourceEvents;
        private bool _inputTruncated;
        private SelectionContext _context;
        private bool _contextUsed;
        private string _translation = string.Empty;
        private string _explanation = string.Empty;
        private bool _explainRequested;
        private bool _explanationHeaderAppended;
        private string _errorMessage = string.Empty;
        private string _statusText = string.Empty;
        private bool _statusIsUsage;
        private Color _statusColor;
        private CancellationTokenSource _cts;
        private bool _pinned;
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
        private int _sourceLineHeight;
        private int _customWidthPx;
        private int _customHeightPx;
        private int _sourceBoxHeightOverridePx;
        private int _resultBoxHeightOverridePx;
        private ResizeEdges _resizeEdges;
        private Point _resizeStartScreen;
        private Rectangle _resizeStartBounds;
        private Rectangle _resizeWorkingArea;
        private BoxDragKind _boxDrag;
        private BoxDragKind _hoverBoxDrag;
        private bool _boxDragChanged;
        private Point _boxDragStartScreen;
        private int _boxDragStartWindowWidth;
        private int _boxDragStartSourceHeight;
        private int _boxDragStartResultHeight;
        private int _boxDragStartResultTop;
        private int _boxDragMinSourceHeight;
        private int _boxDragMaxSourceHeight;
        private int _boxDragMinResultHeight;
        private int _boxDragMaxResultHeight;

        private Point _anchorCursor;
        private DateTime _shownAt;
        private Rectangle _sourceCardRect;
        private Rectangle _resultRect;
        private int _dividerY;
        private int _captionTop;
        private int _width;
        private int _headerDragHeight;
        private int _contentLeft;
        private int _contentRight;
        private int _headerTop;
        private int _headerH;

        private Native.HookProc _mouseHookProc;
        private IntPtr _mouseHook = IntPtr.Zero;

        // 给结果/原文文本框留出右边距，避免文字贴着自绘滚动条。
        private void ApplyEditRightMargin(RichTextBox box)
        {
            if (box == null || !box.IsHandleCreated) return;
            int margin = Dpi.S(EditRightMarginLogical);
            if (margin <= 0) return;
            Native.SendMessage(box.Handle, Native.EM_SETMARGINS, (IntPtr)Native.EC_RIGHTMARGIN, (IntPtr)(margin << 16));
        }

        public PopupForm(Palette palette, Icon appIcon, Action openSettings, Action clipboardWritten, Action openManualInput = null,
            Action<int, int, int, int> popupGeometryChanged = null, int savedWidthLogical = 0, int savedHeightLogical = 0,
            TranslationCache translationCache = null, int savedSourceHeightLogical = 0, int savedResultHeightLogical = 0)
            : base(palette, 14, true)
        {
            _openSettings = openSettings;
            _clipboardWritten = clipboardWritten;
            _openManualInput = openManualInput;
            _popupGeometryChanged = popupGeometryChanged;
            _translationCache = translationCache ?? new TranslationCache();
            if (savedWidthLogical > 0 && savedHeightLogical > 0)
            {
                _customWidthPx = Dpi.S(savedWidthLogical);
                _customHeightPx = Dpi.S(savedHeightLogical);
            }
            if (savedSourceHeightLogical > 0) _sourceBoxHeightOverridePx = Dpi.S(savedSourceHeightLogical);
            if (savedResultHeightLogical > 0) _resultBoxHeightOverridePx = Dpi.S(savedResultHeightLogical);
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

            _manualButton = new ThemeButton(palette, palette.Surface, ButtonKind.Ghost);
            _manualButton.IconOnly = true;
            _manualButton.Glyph = Glyphs.Add;
            _manualButton.GlyphSize = 15f;
            _manualButton.CornerRadius = 9f;
            _manualButton.Text = "手动输入翻译";
            _manualButton.AccessibleName = "手动输入翻译";
            _manualButton.TabStop = false;
            _manualButton.Click += ManualInputClicked;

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

            _translateButton = new ThemeButton(palette, palette.Surface, ButtonKind.Secondary);
            _translateButton.CornerRadius = 8f;
            _translateButton.Text = "翻译";
            _translateButton.AccessibleName = "翻译";
            _translateButton.Font = Ui.Body(12f, FontStyle.Bold);
            _translateButton.Click += TranslateClicked;

            _copyButton = new ThemeButton(palette, palette.SurfaceAlt, ButtonKind.Subtle);
            _copyButton.IconOnly = true;
            _copyButton.Glyph = Glyphs.Copy;
            _copyButton.GlyphSize = 13f;
            _copyButton.CornerRadius = 8f;
            _copyButton.Text = "复制译文";
            _copyButton.AccessibleName = "复制译文";
            _copyButton.Click += CopyClicked;

            _copySourceButton = new ThemeButton(palette, palette.SurfaceAlt, ButtonKind.Subtle);
            _copySourceButton.IconOnly = true;
            _copySourceButton.Glyph = Glyphs.Copy;
            _copySourceButton.GlyphSize = 13f;
            _copySourceButton.CornerRadius = 8f;
            _copySourceButton.Text = "复制原文";
            _copySourceButton.AccessibleName = "复制原文";
            _copySourceButton.Click += CopySourceClicked;

            _sourceBox = new ResultBox();
            _sourceBox.BorderStyle = BorderStyle.None;
            _sourceBox.BackColor = palette.SurfaceAlt;
            _sourceBox.ForeColor = palette.Text;
            _sourceBox.Font = _sourceFont;
            _sourceBox.ReadOnly = false;
            _sourceBox.DetectUrls = false;
            _sourceBox.WordWrap = true;
            _sourceBox.ScrollBars = RichTextBoxScrollBars.Vertical;
            _sourceBox.TabStop = true;
            _sourceBox.AccessibleName = "原文输入框";
            _sourceBox.Visible = false;
            _sourceBox.Cursor = Cursors.IBeam;
            _sourceBox.ShortcutsEnabled = true;
            _sourceBox.Scrolled += SourceBoxScrolled;
            _sourceBox.TextChanged += SourceBoxTextChanged;
            _sourceBox.Enter += SourceBoxFocusChanged;
            _sourceBox.Leave += SourceBoxFocusChanged;
            _sourceBox.HandleCreated += delegate { ApplyEditRightMargin(_sourceBox); };

            _sourcePlaceholder = new Label();
            _sourcePlaceholder.AutoSize = false;
            _sourcePlaceholder.BackColor = palette.SurfaceAlt;
            _sourcePlaceholder.ForeColor = palette.TextMuted;
            _sourcePlaceholder.Font = _sourceFont;
            _sourcePlaceholder.TextAlign = ContentAlignment.TopLeft;
            _sourcePlaceholder.Text = "输入或粘贴要翻译的文字…";
            _sourcePlaceholder.UseMnemonic = false;
            _sourcePlaceholder.TabStop = false;
            _sourcePlaceholder.Cursor = Cursors.IBeam;
            _sourcePlaceholder.Visible = false;
            _sourcePlaceholder.Click += SourcePlaceholderClicked;

            _sourceScrollOverlay = new ScrollOverlay(_sourceBox, palette, palette.SurfaceAlt, palette.Border);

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
            _resultBox.Cursor = Cursors.IBeam;
            _resultBox.ShortcutsEnabled = true;
            _resultBox.Scrolled += ResultBoxScrolled;
            _resultBox.HandleCreated += delegate { ApplyEditRightMargin(_resultBox); };

            _scrollOverlay = new ScrollOverlay(_resultBox, palette);

            Controls.Add(_sourceBox);
            Controls.Add(_sourcePlaceholder);
            Controls.Add(_sourceScrollOverlay);
            Controls.Add(_resultBox);
            Controls.Add(_scrollOverlay);
            Controls.Add(_pinButton);
            Controls.Add(_manualButton);
            Controls.Add(_settingsButton);
            Controls.Add(_closeButton);
            Controls.Add(_translateButton);
            Controls.Add(_copyButton);
            Controls.Add(_copySourceButton);
            _sourceScrollOverlay.BringToFront();
            _scrollOverlay.BringToFront();
            _copySourceButton.BringToFront();

            _tips.SetToolTip(_pinButton, "固定窗口（新内容不移动）");
            _tips.SetToolTip(_manualButton, "手动输入翻译");
            _tips.SetToolTip(_settingsButton, "设置");
            _tips.SetToolTip(_closeButton, "关闭");
            _tips.SetToolTip(_translateButton, "翻译（Ctrl+Enter）");
            _tips.SetToolTip(_copyButton, "复制译文");
            _tips.SetToolTip(_copySourceButton, "复制原文");
            _tips.SetToolTip(_sourceBox, "可直接编辑；Ctrl+Enter 翻译");

            _dotsTimer = new System.Windows.Forms.Timer();
            _dotsTimer.Interval = 420;
            _dotsTimer.Tick += DotsTick;

            _copyFeedbackTimer = new System.Windows.Forms.Timer();
            _copyFeedbackTimer.Interval = 1500;
            _copyFeedbackTimer.Tick += CopyFeedbackTick;

            // 低级鼠标钩子只在浮窗可见时安装，用于感知点击窗外并自动收起。
            _mouseHookProc = new Native.HookProc(MouseHookProc);
            _statusColor = palette.TextMuted;
        }

        /// <summary>展示并翻译已有文本（例如连按两次 Ctrl+C 或快捷键取到的选区）。</summary>
        public void Present(string text, AppSettings settings, bool activate, SelectionContext context)
        {
            if (IsDisposed) return;
            CancelCurrentRequest();
            StopTransientTimers();
            ResetCopyButtons();
            BeginPresent(settings, activate);
            ReleaseSourceFocus();

            string full = (text ?? string.Empty).Trim();
            string display = full;
            bool truncated = false;
            // 截断时避开代理对高位，防止把 emoji 等补充字符切成乱码。
            if (display.Length > DeepSeekClient.MaxInputChars)
            {
                int cut = DeepSeekClient.MaxInputChars;
                if (char.IsHighSurrogate(display[cut - 1])) cut--;
                display = display.Substring(0, cut);
                truncated = true;
            }
            _inputTruncated = truncated;
            if (display.Length == 0)
            {
                ShowPreparedError("没有可翻译的文本。");
                return;
            }
            _sourceText = display;
            _baseInput = display;
            _baseCopyText = full;
            _context = context;
            _contextUsed = context != null && context.HasAny;
            _contextInput = display;
            SetSourceTextSilently(display);

            if (string.IsNullOrEmpty(_settings.ApiKey))
            {
                _state = PopupState.Error;
                _errorMessage = "尚未配置 DeepSeek API Key。\n点击右上角的设置按钮，填入 API Key 后即可开始翻译。";
                _statusText = "等待配置";
                _statusColor = Palette.Danger;
                _translation = string.Empty;
                _resultBox.Visible = false;
                UpdateActionButtons();
                PrepareLayoutForState();
                ShowPrepared(activate);
                return;
            }

            // 命中缓存立即显示，不再消耗 API 请求；主动点「翻译」时不走缓存。
            bool explainRequested = _settings.ExplainSelection;
            TranslationResult cached;
            if (_translationCache.TryGet(CreateCacheKey(explainRequested), _baseCopyText, out cached))
            {
                _explainRequested = explainRequested;
                ApplyTranslationResult(cached, true);
                ShowPrepared(activate);
                _resultBox.Select(0, 0);
                _resultBox.ScrollToCaret();
                UpdateScrollOverlay();
                ClampToScreen();
                Invalidate();
                Diag.Info("Translation cache hit: chars=" + _sourceText.Length.ToString() +
                          ", explain=" + explainRequested.ToString() +
                          ", context=" + (_context != null && _context.HasAny ? "yes" : "no") +
                          ", target=" + _settings.Target);
                return;
            }

            _state = PopupState.Loading;
            _translation = string.Empty;
            _errorMessage = string.Empty;
            _statusText = "正在连接…";
            _statusColor = Palette.TextMuted;
            _resultBox.Text = string.Empty;
            _resultBox.Visible = false;
            UpdateActionButtons();
            PrepareLayoutForState();
            ShowPrepared(activate);
            StartRequest();
        }

        /// <summary>从内存记录恢复最近一次完成的翻译，不读剪贴板也不请求 API。</summary>
        public void PresentRecord(TranslationRecord record, AppSettings settings, bool activate)
        {
            if (IsDisposed || record == null || record.Key == null || record.Result == null) return;
            CancelCurrentRequest();
            StopTransientTimers();
            ResetCopyButtons();
            BeginPresent(settings, activate);
            ReleaseSourceFocus();

            string full = (record.OriginalText ?? record.Key.Source ?? string.Empty).Trim();
            if (full.Length == 0) full = (record.Key.Source ?? string.Empty).Trim();
            string display = full;
            bool truncated = false;
            if (display.Length > DeepSeekClient.MaxInputChars)
            {
                int cut = DeepSeekClient.MaxInputChars;
                if (char.IsHighSurrogate(display[cut - 1])) cut--;
                display = display.Substring(0, cut);
                truncated = true;
            }
            _inputTruncated = truncated;
            if (display.Length == 0)
            {
                ShowPreparedError("没有可显示的上次翻译。");
                return;
            }
            _sourceText = display;
            _baseInput = display;
            _baseCopyText = full;
            _context = null;
            _contextUsed = false;
            _contextInput = display;
            SetSourceTextSilently(display);
            _explainRequested = record.Key.Explain;
            ApplyTranslationResult(record.Result, false, true);
            ShowPrepared(activate);
            _resultBox.Select(0, 0);
            _resultBox.ScrollToCaret();
            UpdateScrollOverlay();
            ClampToScreen();
            Invalidate();
            Diag.Info("Last translation record opened: chars=" + _sourceText.Length.ToString() +
                      ", explain=" + _explainRequested.ToString() +
                      ", target=" + record.Key.Target);
        }

        // 手动输入模式：清空原文、强制固定窗口，等待用户输入并点「翻译」或按 Ctrl+Enter。
        public void PresentManual(AppSettings settings, bool activate)
        {
            if (IsDisposed) return;
            CancelCurrentRequest();
            StopTransientTimers();
            ResetCopyButtons();
            BeginPresent(settings, activate);
            _manualMode = true;
            if (_sourceBox != null) _sourceBox.TabStop = true;
            _state = PopupState.Idle;
            _explainRequested = _settings.ExplainSelection;
            _sourceText = string.Empty;
            _baseInput = string.Empty;
            _baseCopyText = string.Empty;
            _contextInput = null;
            _inputTruncated = false;
            _errorMessage = string.Empty;
            _translation = string.Empty;
            _explanation = string.Empty;
            _resultBox.Visible = false;
            _scrollOverlay.Visible = false;
            SetSourceTextSilently(string.Empty);
            UpdateSourcePlaceholder();
            UpdateActionButtons();
            PrepareLayoutForState();
            ShowPrepared(activate);
            _pinned = true;
            UpdatePinUi();
            if (_sourceBox != null && _sourceBox.CanFocus)
            {
                _sourceBox.Focus();
                _sourceBox.Select(0, 0);
            }
            Diag.Info("Manual input opened");
        }

        public void PresentError(string message, AppSettings settings, bool activate)
        {
            if (IsDisposed) return;
            CancelCurrentRequest();
            StopTransientTimers();
            ResetCopyButtons();
            BeginPresent(settings, activate);
            ReleaseSourceFocus();
            _sourceText = string.Empty;
            _baseInput = string.Empty;
            _baseCopyText = string.Empty;
            _contextInput = null;
            _inputTruncated = false;
            ShowPreparedError(message);
        }

        private void ReleaseSourceFocus()
        {
            if (_sourceBox == null) return;
            if (ReferenceEquals(ActiveControl, _sourceBox) || _sourceBox.Focused)
            {
                ActiveControl = null;
            }
        }

        private void BeginPresent(AppSettings settings, bool activate)
        {
            _settings = settings == null ? AppSettings.CreateDefault() : settings.Clone();
            _activateOnShow = activate;
            _anchorCursor = Cursor.Position;
            _presenting = true;
            _manualMode = false;
            _sourceText = string.Empty;
            _baseInput = string.Empty;
            _baseCopyText = string.Empty;
            _contextInput = null;
            _inputTruncated = false;
            _context = null;
            _contextUsed = false;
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
            _statusIsUsage = false;
            _statusColor = Palette.TextMuted;
            if (_sourceBox != null) _sourceBox.TabStop = false;
            SetSourceTextSilently(string.Empty);
        }

        private void ShowPreparedError(string message)
        {
            _state = PopupState.Error;
            _errorMessage = message ?? "翻译失败。";
            _translation = string.Empty;
            _resultBox.Visible = false;
            _statusText = "请求失败";
            _statusColor = Palette.Danger;
            _statusIsUsage = false;
            UpdateActionButtons();
            PrepareLayoutForState();
            ShowPrepared(_activateOnShow);
        }

        // 统一处理定位与显示：跟随光标还是保留上次位置由 FollowSelection 与固定状态决定。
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
            ApplyEditRightMargin(_resultBox);
            ApplyEditRightMargin(_sourceBox);
            if (!_manualMode && !_activateOnShow)
            {
                ReleaseSourceFocus();
            }
            if (_sourceBox != null) _sourceBox.TabStop = true;
            UpdateSourcePlaceholder();
            UpdateSourceScrollOverlay();
            UpdateScrollOverlay();
        }

        // 缓存键包含原文、目标语言、模型、地址、上下文和是否附带解释，避免串用结果。
        private TranslationCacheKey CreateCacheKey(bool explainRequested)
        {
            bool hasContext = _context != null && _context.HasAny;
            return new TranslationCacheKey(
                _sourceText,
                _settings.Target,
                _settings.Model,
                _settings.BaseUrl,
                hasContext ? _context.Before : string.Empty,
                hasContext ? _context.After : string.Empty,
                explainRequested);
        }

        // 发起一次流式翻译；用 CancellationTokenSource 标识本次请求，旧请求结果会被丢弃。
        private void StartRequest()
        {
            if (string.IsNullOrEmpty(_settings.ApiKey))
            {
                Diag.Warn("Translation skipped: API key is not configured");
                ShowPreparedError("尚未配置 DeepSeek API Key。\n点击右上角的设置按钮，填入 API Key 后即可开始翻译。");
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
            _totalTokens = 0;
            _outputTruncated = false;
            _statusText = "正在连接…";
            _statusColor = Palette.TextMuted;
            _statusIsUsage = false;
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
            TranslationCacheKey cacheKey = CreateCacheKey(_explainRequested);
            string originalText = _baseCopyText;
            Task task = RunTranslationAsync(client, cts, source, target, cacheKey, originalText);
        }

        // 收到首个流式分片时，从「连接中」动画切换到结果区实时追加文本。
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

        // 结果区展示文本：译文与解释之间用【解释】分隔，供用户自行选中复制解释。
        private string BuildResultDisplayText()
        {
            if (string.IsNullOrEmpty(_explanation)) return _translation;
            if (string.IsNullOrEmpty(_translation)) return ExplanationHeading + "\n" + _explanation;
            return _translation + "\n\n" + ExplanationHeading + "\n" + _explanation;
        }

        // 译文/解释两个回调分别把增量追加到结果区；仅在 cts 仍是当前请求时更新界面。
        private async Task RunTranslationAsync(DeepSeekClient client, CancellationTokenSource cts, string source, string target,
            TranslationCacheKey cacheKey, string originalText)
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
                    // 解释首次到达时补上【解释】标题，并把状态栏切换为「正在生成解释…」。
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
                _translationCache.Store(cacheKey, result, originalText);
                ApplyTranslationResult(result, false);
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
                    ShowPreparedError("翻译已取消。");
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
                _resultBox.Visible = false;
                _statusText = "请求失败";
                _statusColor = Palette.Danger;
                _statusIsUsage = false;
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
                _resultBox.Visible = false;
                _statusText = "请求失败";
                _statusColor = Palette.Danger;
                _statusIsUsage = false;
                UpdateActionButtons();
                PrepareLayoutForState();
                ClampToScreen();
                Invalidate();
            }
        }

        // 把成功结果写入界面并按来源（实时/缓存/上次记录）和 token 用量更新状态栏。
        private void ApplyTranslationResult(TranslationResult result, bool fromCache, bool fromHistory = false)
        {
            _state = PopupState.Done;
            _translation = result.Text ?? string.Empty;
            _explanation = result.Explanation ?? string.Empty;
            _modelUsed = result.Model ?? string.Empty;
            _totalTokens = result.TotalTokens;
            _outputTruncated = result.Truncated;
            _resultBox.Text = BuildResultDisplayText();
            _resultBox.Visible = true;
            _statusColor = Palette.TextMuted;
            _statusIsUsage = false;
            string originNote = fromHistory ? "上次翻译记录" : (fromCache ? "本次会话缓存" : string.Empty);
            string cacheNote = originNote.Length > 0 ? " · " + originNote : string.Empty;
            if (_outputTruncated)
            {
                _statusText = "输出达到长度上限" + cacheNote;
                _statusColor = Palette.Warning;
            }
            else if (_explainRequested && _explanation.Length == 0)
            {
                _statusText = "未生成解释" + cacheNote;
                _statusColor = Palette.Warning;
            }
            else if (_totalTokens > 0)
            {
                _statusText = (originNote.Length > 0 ? originNote + " · DeepSeek · " : "DeepSeek · ") +
                              _totalTokens.ToString() + " tokens";
                _statusIsUsage = true;
            }
            else
            {
                _statusText = originNote.Length > 0 ? originNote : (_explainRequested ? "翻译与解释完成" : "翻译完成");
                _statusIsUsage = true;
            }
            UpdateActionButtons();
            PrepareLayoutForState();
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
            if (ReferenceEquals(ActiveControl, _sourceBox)) ActiveControl = null;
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

        /// <summary>隐藏并取消进行中的请求，但保留窗口对象以便下次复用。</summary>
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

        private void TranslateClicked(object sender, EventArgs e)
        {
            TranslateFromInput();
        }

        private void ManualInputClicked(object sender, EventArgs e)
        {
            if (_openManualInput != null)
            {
                _openManualInput();
                return;
            }
            PresentManual(_settings, true);
        }

        // 主动重新翻译：绕过缓存；若原文相对采集上下文时已变化，则丢弃旧上下文。
        private void TranslateFromInput()
        {
            if (_state == PopupState.Loading || _state == PopupState.Streaming) return;
            string full = CurrentInputText();
            if (full.Length == 0) return;

            bool unchanged = string.Equals(full, _baseInput, StringComparison.Ordinal);
            if (unchanged)
            {
                if (_context != null && !string.Equals(full, _contextInput, StringComparison.Ordinal))
                {
                    _context = null;
                }
            }
            else
            {
                _baseInput = full;
                _baseCopyText = full;
                _inputTruncated = full.Length > DeepSeekClient.MaxInputChars;
                if (_context != null && !string.Equals(full, _contextInput, StringComparison.Ordinal))
                {
                    _context = null;
                }
            }
            _contextUsed = _context != null && _context.HasAny;

            string accepted = full;
            if (accepted.Length > DeepSeekClient.MaxInputChars)
            {
                int cut = DeepSeekClient.MaxInputChars;
                if (char.IsHighSurrogate(accepted[cut - 1])) cut--;
                accepted = accepted.Substring(0, cut);
                _inputTruncated = true;
            }
            _sourceText = accepted;

            StopTransientTimers();
            ResetCopyButtons();
            _outputTruncated = false;
            _totalTokens = 0;
            _errorMessage = string.Empty;
            _translation = string.Empty;
            _explanation = string.Empty;
            _resultBox.Text = string.Empty;
            _resultBox.Visible = false;
            _scrollOverlay.Visible = false;
            _state = PopupState.Loading;
            UpdateActionButtons();
            StartRequest();
            PrepareLayoutForState();
            ClampToScreen();
        }

        private string CurrentInputText()
        {
            if (_sourceBox == null) return string.Empty;
            return (_sourceBox.Text ?? string.Empty).Trim();
        }

        private string CurrentSourceCopyText()
        {
            string current = CurrentInputText();
            if (string.Equals(current, _baseInput, StringComparison.Ordinal)) return _baseCopyText ?? string.Empty;
            return current;
        }

        private bool SourceEdited()
        {
            return !string.Equals(CurrentInputText(), _baseInput, StringComparison.Ordinal);
        }

        private void SetSourceTextSilently(string text)
        {
            if (_sourceBox == null) return;
            _suppressSourceEvents = true;
            try
            {
                _sourceBox.Text = text ?? string.Empty;
                _sourceBox.Select(0, 0);
            }
            finally
            {
                _suppressSourceEvents = false;
            }
            UpdateSourcePlaceholder();
            UpdateSourceScrollOverlay();
        }

        private void SourceBoxTextChanged(object sender, EventArgs e)
        {
            if (_suppressSourceEvents) return;
            // 复制原文按需从当前输入推导，不在此缓存：
            // 改动后撤销回原始文本时，仍应能取回完整的 _baseCopyText。
            UpdateSourcePlaceholder();
            UpdateActionButtons();
            UpdateSourceScrollOverlay();
            Invalidate();
        }

        private void SourceBoxFocusChanged(object sender, EventArgs e)
        {
            UpdateSourcePlaceholder();
            Invalidate();
        }

        private void SourceBoxScrolled(object sender, EventArgs e)
        {
            UpdateSourceScrollOverlay();
        }

        private void SourcePlaceholderClicked(object sender, EventArgs e)
        {
            if (_sourceBox == null) return;
            _sourceBox.Focus();
            _sourceBox.Select(0, 0);
        }

        private void UpdateSourcePlaceholder()
        {
            if (_sourcePlaceholder == null || _sourceBox == null) return;
            bool show = ShowSourceInput() && _sourceBox.TextLength == 0 && !_sourceBox.Focused;
            if (_sourcePlaceholder.Visible != show) _sourcePlaceholder.Visible = show;
            if (!show) return;
            Rectangle bounds = new Rectangle(
                _sourceBox.Left + Dpi.S(2),
                _sourceBox.Top + Dpi.S(1),
                Math.Max(1, _sourceBox.Width - Dpi.S(20)),
                Math.Max(1, _sourceBox.Height - Dpi.S(2)));
            if (_sourcePlaceholder.Bounds != bounds) _sourcePlaceholder.Bounds = bounds;
            _sourcePlaceholder.BringToFront();
        }

        private void CopyClicked(object sender, EventArgs e)
        {
            CopyTranslation();
        }

        private void CopySourceClicked(object sender, EventArgs e)
        {
            CopySource();
        }

        // 只复制译文正文（不含【解释】），并通知托盘忽略这次自写剪贴板。
        private void CopyTranslation()
        {
            if (_state != PopupState.Done || string.IsNullOrEmpty(_translation)) return;
            if (_clipboardWritten != null) _clipboardWritten();
            bool ok = ClipboardHelper.SetText(_translation);
            ResetSourceCopyButton();
            _copyFeedback = true;
            string feedback = ok ? "已复制" : "复制失败";
            _copyButton.Text = feedback;
            _copyButton.Glyph = ok ? Glyphs.Check : Glyphs.Error;
            _copyButton.AccessibleName = feedback;
            _tips.SetToolTip(_copyButton, feedback);
            _copyFeedbackTimer.Stop();
            _copyFeedbackTimer.Start();
        }

        // 复制完整原文，不受 4,000 字翻译输入上限影响。
        private void CopySource()
        {
            string copyText = CurrentSourceCopyText();
            if (string.IsNullOrEmpty(copyText)) return;
            if (_clipboardWritten != null) _clipboardWritten();
            bool ok = ClipboardHelper.SetText(copyText);
            ResetTranslationCopyButton();
            _sourceCopyFeedback = true;
            string feedback = ok ? "已复制原文" : "复制原文失败";
            _copySourceButton.Text = feedback;
            _copySourceButton.Glyph = ok ? Glyphs.Check : Glyphs.Error;
            _copySourceButton.AccessibleName = feedback;
            _tips.SetToolTip(_copySourceButton, feedback);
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
            _tips.SetToolTip(_copyButton, "复制译文");
        }

        private void ResetSourceCopyButton()
        {
            _sourceCopyFeedback = false;
            if (_copySourceButton == null) return;
            _copySourceButton.Text = "复制原文";
            _copySourceButton.Glyph = Glyphs.Copy;
            _copySourceButton.AccessibleName = "复制原文";
            _tips.SetToolTip(_copySourceButton, "复制原文");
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
            bool busy = _state == PopupState.Loading || _state == PopupState.Streaming;
            if (_copyButton != null)
            {
                _copyButton.Enabled = _state == PopupState.Done && !string.IsNullOrEmpty(_translation);
            }
            if (_copySourceButton != null)
            {
                _copySourceButton.Enabled = !string.IsNullOrEmpty(CurrentSourceCopyText());
            }
            if (_translateButton != null)
            {
                _translateButton.Enabled = !busy && !string.IsNullOrEmpty(CurrentInputText());
            }
        }

        private void PrepareLayoutForState()
        {
            int width = CurrentLayoutWidth();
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

        private bool ShowSourceInput()
        {
            return _manualMode || !string.IsNullOrEmpty(_sourceText);
        }

        private int SourceLineHeight()
        {
            if (_sourceLineHeight > 0) return _sourceLineHeight;
            try
            {
                using (RichTextBox probe = new RichTextBox())
                {
                    probe.BorderStyle = BorderStyle.None;
                    probe.Font = _sourceFont;
                    probe.WordWrap = false;
                    probe.Text = "A\nA\nA";
                    IntPtr handle = probe.Handle;
                    int secondLine = probe.Text.IndexOf('\n') + 1;
                    int y0 = probe.GetPositionFromCharIndex(0).Y;
                    int y1 = probe.GetPositionFromCharIndex(secondLine).Y;
                    _sourceLineHeight = Math.Max(1, y1 - y0);
                }
            }
            catch
            {
                _sourceLineHeight = Math.Max(_sourceFont.Height, (int)Math.Ceiling(_sourceFont.GetHeight() * 1.5f));
            }
            return _sourceLineHeight;
        }

        private int SourceBoxHeight()
        {
            if (_sourceBoxHeightOverridePx > 0) return _sourceBoxHeightOverridePx;
            int lines = _manualMode ? ManualSourceLinesLogical : AutoSourceLinesLogical;
            return lines * SourceLineHeight() + Dpi.S(6);
        }

        private int SourceMinBoxHeightPx()
        {
            return SourceLineHeight() + Dpi.S(6);
        }

        private int SourceFixedAboveBoxPx()
        {
            // 从窗体顶部到原文框下边缘（不含原文框自身高度）的固定高度；
            // resultTop = SourceFixedAboveBoxPx() + 原文框高度。
            return Dpi.S(SourceTopLogical) + Dpi.S(SourceTopPadLogical) + SourceHeaderHeight() +
                   Dpi.S(SourceCaptionGapLogical) + Dpi.S(SourceBottomPadLogical) +
                   Dpi.S(DividerGapLogical) + Dpi.S(1) + Dpi.S(CaptionGapTopLogical) +
                   CaptionRowHeight() + Dpi.S(CaptionGapBottomLogical);
        }

        private int SnapSourceBoxHeight(int rawPx, int maxPx)
        {
            int pad = Dpi.S(6);
            int line = Math.Max(1, SourceLineHeight());
            int maxLines = Math.Max(1, (maxPx - pad) / line);
            int lines = (int)Math.Round((rawPx - pad) / (double)line);
            if (lines < 1) lines = 1;
            if (lines > maxLines) lines = maxLines;
            return lines * line + pad;
        }

        private int MaxWindowHeightPx()
        {
            int max = GetLayoutWorkingArea().Height - Dpi.S(16);
            if (max < Dpi.S(180)) max = Dpi.S(180);
            return max;
        }

        private int MeasureSourceHeight()
        {
            if (!ShowSourceInput()) return 0;
            return Dpi.S(SourceTopPadLogical) + SourceHeaderHeight() + Dpi.S(SourceCaptionGapLogical) +
                   SourceBoxHeight() + Dpi.S(SourceBottomPadLogical);
        }

        private int SourceHeaderHeight()
        {
            // 原文卡片内的「原文」标题与复制小按钮共用同一行高度。
            return Math.Max(_captionFont.Height, Dpi.S(SourceCopyButtonLogical));
        }

        private int CaptionRowHeight()
        {
            return Math.Max(_captionFont.Height, Dpi.S(CaptionControlHLogical));
        }

        private int CaptionTextWidthPx()
        {
            Size size = TextRenderer.MeasureText(ResultCaption(), _captionFont, new Size(int.MaxValue, int.MaxValue), Drawing.SingleLine);
            return Math.Max(1, size.Width);
        }

        private bool HasCustomWindowSize
        {
            get { return _customWidthPx > 0 && _customHeightPx > 0; }
        }

        private int CurrentLayoutWidth()
        {
            int min = Dpi.S(MinWindowWidthLogical);
            if (_customWidthPx > 0) return Math.Max(min, _customWidthPx);
            return Math.Max(min, Dpi.S(LogicalWidth));
        }

        private int MinimumWindowHeightPx()
        {
            int sourceTop = Dpi.S(SourceTopLogical);
            int sourceHeight = MeasureSourceHeight();
            int captionTop;
            if (sourceHeight > 0)
            {
                captionTop = sourceTop + sourceHeight + Dpi.S(DividerGapLogical) + Dpi.S(1) + Dpi.S(CaptionGapTopLogical);
            }
            else
            {
                captionTop = Dpi.S(HeaderTopLogical) + Dpi.S(HeaderHLogical) + Dpi.S(12);
            }
            int resultTop = captionTop + CaptionRowHeight() + Dpi.S(CaptionGapBottomLogical);
            int minimumResult = Dpi.S(LoadingResultHLogical);
            if (_state == PopupState.Error)
            {
                int errorHeight = MeasureErrorHeight(CurrentLayoutWidth(), _errorMessage);
                if (errorHeight > minimumResult) minimumResult = errorHeight;
            }
            int required = resultTop + minimumResult + Dpi.S(BottomPadLogical);
            return Math.Max(required, Dpi.S(MinWindowHeightLogical));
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

        // 通过临时撑高结果框并测量末尾字符坐标，算出贴合译文+解释内容的自适应高度。
        private int MeasureDoneHeight(int width)
        {
            if (!_resultBox.IsHandleCreated)
            {
                IntPtr handle = _resultBox.Handle;
                if (handle == IntPtr.Zero) return Dpi.S(MinResultHLogical);
            }
            ApplyEditRightMargin(_resultBox);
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

        // 按当前状态、是否自定义尺寸以及屏幕工作区，统一计算并应用所有子控件的位置与大小。
        private void ApplyLayout(int desiredResultHeight)
        {
            Rectangle workingArea = GetLayoutWorkingArea();
            int minWidth = Dpi.S(MinWindowWidthLogical);
            int width = CurrentLayoutWidth();
            int availableWidth = workingArea.Width - Dpi.S(16);
            if (availableWidth < minWidth) availableWidth = minWidth;
            if (width > availableWidth) width = availableWidth;
            if (width < minWidth) width = minWidth;
            _width = width;
            if (HasCustomWindowSize) _customWidthPx = width;

            int padX = Dpi.S(PadXLogical);
            _contentLeft = padX;
            _contentRight = _width - padX;
            _headerTop = Dpi.S(HeaderTopLogical);
            _headerH = Dpi.S(HeaderHLogical);
            _headerDragHeight = _headerTop + _headerH + Dpi.S(4);

            int sourceTop = Dpi.S(SourceTopLogical);
            int cardWidth = _width - padX * 2;
            int maxFormHeight = MaxWindowHeightPx();
            int sourceHeight = MeasureSourceHeight();
            if (sourceHeight > 0 && _sourceBoxHeightOverridePx > 0)
            {
                int minResultForClamp = Dpi.S(LoadingResultHLogical);
                if (_state == PopupState.Error)
                {
                    int errorHeight = MeasureErrorHeight(width, _errorMessage);
                    if (errorHeight > minResultForClamp) minResultForClamp = errorHeight;
                }
                int maxSource = maxFormHeight - Dpi.S(BottomPadLogical) - SourceFixedAboveBoxPx() - minResultForClamp;
                int minSource = SourceMinBoxHeightPx();
                if (maxSource < minSource) maxSource = minSource;
                if (_sourceBoxHeightOverridePx > maxSource)
                {
                    _sourceBoxHeightOverridePx = maxSource;
                    sourceHeight = MeasureSourceHeight();
                }
            }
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

            int captionRowHeight = CaptionRowHeight();
            int resultTop = _captionTop + captionRowHeight + Dpi.S(CaptionGapBottomLogical);
            int bottomPad = Dpi.S(BottomPadLogical);
            int minimumResult = Dpi.S(MinResultHLogical);
            int minHeight = MinimumWindowHeightPx();
            if (maxFormHeight < minHeight) maxFormHeight = minHeight;

            int resultHeight;
            int totalHeight;
            if (HasCustomWindowSize)
            {
                if (_resultBoxHeightOverridePx > 0)
                {
                    int minimumForWindow = Math.Max(minimumResult, minHeight - resultTop - bottomPad);
                    int maxResult = Math.Max(minimumForWindow, maxFormHeight - resultTop - bottomPad);
                    int preferred = _resultBoxHeightOverridePx;
                    if (preferred < minimumForWindow) preferred = minimumForWindow;
                    if (preferred > maxResult) preferred = maxResult;
                    resultHeight = preferred;
                    totalHeight = resultTop + resultHeight + bottomPad;
                    _customHeightPx = totalHeight;
                    _resultBoxHeightOverridePx = resultHeight;
                }
                else
                {
                    int targetHeight = Math.Max(_customHeightPx, minHeight);
                    if (targetHeight > maxFormHeight) targetHeight = maxFormHeight;
                    resultHeight = targetHeight - resultTop - bottomPad;
                    if (resultHeight < minimumResult)
                    {
                        resultHeight = minimumResult;
                        targetHeight = resultTop + resultHeight + bottomPad;
                    }
                    _customHeightPx = targetHeight;
                    totalHeight = targetHeight;
                }
            }
            else
            {
                resultHeight = desiredResultHeight;
                totalHeight = resultTop + resultHeight + bottomPad;
                if (totalHeight < minHeight)
                {
                    resultHeight += minHeight - totalHeight;
                    totalHeight = minHeight;
                }
                if (totalHeight > maxFormHeight)
                {
                    int newResult = resultHeight - (totalHeight - maxFormHeight);
                    if (newResult < minimumResult) newResult = minimumResult;
                    resultHeight = newResult;
                    totalHeight = resultTop + resultHeight + bottomPad;
                }
            }

            _resultRect = new Rectangle(padX, resultTop, _width - padX * 2, resultHeight);
            ClientSize = new Size(_width, totalHeight);

            int headerButton = Dpi.S(30);
            int headerButtonY = _headerTop;
            int gap = Dpi.S(4);
            _closeButton.SetBounds(_width - padX - headerButton, headerButtonY, headerButton, headerButton);
            _settingsButton.SetBounds(_closeButton.Left - gap - headerButton, headerButtonY, headerButton, headerButton);
            _manualButton.SetBounds(_settingsButton.Left - gap - headerButton, headerButtonY, headerButton, headerButton);
            _pinButton.SetBounds(_manualButton.Left - gap - headerButton, headerButtonY, headerButton, headerButton);

            int captionControlH = Dpi.S(CaptionControlHLogical);
            int captionControlY = _captionTop + (captionRowHeight - captionControlH) / 2;
            bool showTranslate = ShowSourceInput();
            _translateButton.Visible = showTranslate;
            if (showTranslate)
            {
                _translateButton.SetBounds(
                    _contentLeft + CaptionTextWidthPx() + Dpi.S(CaptionTextGapLogical),
                    captionControlY,
                    Dpi.S(TranslateButtonWLogical),
                    captionControlH);
            }
            bool showCopy = _state == PopupState.Done;
            _copyButton.Visible = showCopy;
            if (showCopy)
            {
                _copyButton.SetBounds(
                    _width - padX - Dpi.S(SourceSidePadLogical) - captionControlH,
                    captionControlY,
                    captionControlH,
                    captionControlH);
            }

            if (ShowSourceInput())
            {
                int sourceHeaderTop = _sourceCardRect.Y + Dpi.S(SourceTopPadLogical);
                int sourceHeaderHeight = SourceHeaderHeight();
                int sourceCopyButton = Dpi.S(SourceCopyButtonLogical);
                _copySourceButton.SetBounds(
                    _sourceCardRect.Right - Dpi.S(SourceSidePadLogical) - sourceCopyButton,
                    sourceHeaderTop + (sourceHeaderHeight - sourceCopyButton) / 2,
                    sourceCopyButton,
                    sourceCopyButton);
                _copySourceButton.Visible = true;
                int sourceBoxTop = sourceHeaderTop + sourceHeaderHeight + Dpi.S(SourceCaptionGapLogical);
                Rectangle sourceBounds = new Rectangle(
                    _sourceCardRect.X + Dpi.S(SourceSidePadLogical),
                    sourceBoxTop,
                    Math.Max(1, _sourceCardRect.Width - Dpi.S(SourceSidePadLogical * 2)),
                    SourceBoxHeight());
                if (_sourceBox.Bounds != sourceBounds) _sourceBox.Bounds = sourceBounds;
                _sourceBox.Visible = true;
            }
            else
            {
                _sourceBox.Visible = false;
                _copySourceButton.Visible = false;
            }
            UpdateSourcePlaceholder();

            _resultBox.Bounds = _resultRect;
            _resultBox.Visible = _state == PopupState.Done || _state == PopupState.Streaming;
            UpdateScrollOverlay();
            UpdateSourceScrollOverlay();
            Invalidate();
        }

        private void ResultBoxScrolled(object sender, EventArgs e)
        {
            UpdateScrollOverlay();
        }

        private void UpdateScrollOverlay()
        {
            UpdateOverlayScroll(_scrollOverlay, _resultBox, _resultRect);
        }

        private void UpdateSourceScrollOverlay()
        {
            if (_sourceBox == null) return;
            UpdateOverlayScroll(_sourceScrollOverlay, _sourceBox, _sourceBox.Bounds);
        }

        // 仅在原生滚动条实际溢出自绘滚动条覆盖层，位置对齐系统滚动条宽度。
        private void UpdateOverlayScroll(ScrollOverlay overlay, RichTextBox target, Rectangle rect)
        {
            if (overlay == null || target == null) return;
            if (!target.Visible || rect.Width <= 0 || rect.Height <= 0 || !target.IsHandleCreated)
            {
                if (overlay.Visible) overlay.Visible = false;
                return;
            }
            Native.SCROLLINFO info = new Native.SCROLLINFO();
            info.cbSize = (uint)Marshal.SizeOf(typeof(Native.SCROLLINFO));
            info.fMask = (uint)Native.SIF_ALL;
            bool overflow = false;
            if (Native.GetScrollInfo(target.Handle, Native.SB_VERT, ref info))
            {
                long total = (long)info.nMax - info.nMin + 1;
                overflow = info.nPage > 0 && total > info.nPage;
            }
            if (!overflow)
            {
                if (overlay.Visible) overlay.Visible = false;
                return;
            }
            int scrollbarWidth = Native.GetSystemMetrics(Native.SM_CXVSCROLL);
            if (scrollbarWidth <= 0) scrollbarWidth = Dpi.S(17);
            bool wasVisible = overlay.Visible;
            Rectangle bounds = new Rectangle(rect.Right - scrollbarWidth, rect.Top, scrollbarWidth, rect.Height);
            if (overlay.Bounds != bounds) overlay.Bounds = bounds;
            overlay.Visible = true;
            if (!wasVisible) overlay.BringToFront();
            overlay.Invalidate();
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

        // 在光标右下方就近弹出，空间不足时翻到左/上方，并夹紧到显示器工作区内。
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

        // 四角优先于四边判定，角区域比边区域更宽以便抓取。
        private ResizeEdges HitTestResize(Point point)
        {
            int w = ClientSize.Width;
            int h = ClientSize.Height;
            if (w <= 0 || h <= 0) return ResizeEdges.None;
            int edge = Dpi.S(ResizeEdgeLogical);
            int corner = Dpi.S(ResizeCornerLogical);
            bool left = point.X <= edge;
            bool right = point.X >= w - edge - 1;
            bool top = point.Y <= edge;
            bool bottom = point.Y >= h - edge - 1;
            bool cornerLeft = point.X <= corner;
            bool cornerRight = point.X >= w - corner - 1;
            bool cornerTop = point.Y <= corner;
            bool cornerBottom = point.Y >= h - corner - 1;

            if (cornerLeft && cornerTop) return ResizeEdges.Left | ResizeEdges.Top;
            if (cornerRight && cornerTop) return ResizeEdges.Right | ResizeEdges.Top;
            if (cornerLeft && cornerBottom) return ResizeEdges.Left | ResizeEdges.Bottom;
            if (cornerRight && cornerBottom) return ResizeEdges.Right | ResizeEdges.Bottom;
            if (left) return ResizeEdges.Left;
            if (right) return ResizeEdges.Right;
            if (top) return ResizeEdges.Top;
            if (bottom) return ResizeEdges.Bottom;
            return ResizeEdges.None;
        }

        private static Cursor CursorForResize(ResizeEdges edges)
        {
            bool left = (edges & ResizeEdges.Left) != 0;
            bool right = (edges & ResizeEdges.Right) != 0;
            bool top = (edges & ResizeEdges.Top) != 0;
            bool bottom = (edges & ResizeEdges.Bottom) != 0;
            if ((left && top) || (right && bottom)) return Cursors.SizeNWSE;
            if ((right && top) || (left && bottom)) return Cursors.SizeNESW;
            if (left || right) return Cursors.SizeWE;
            if (top || bottom) return Cursors.SizeNS;
            return Cursors.Default;
        }

        private void BeginResize(ResizeEdges edges, Point screenPoint)
        {
            if (edges == ResizeEdges.None) return;
            _resizeEdges = edges;
            _resizeStartScreen = screenPoint;
            _resizeStartBounds = Bounds;
            _resizeWorkingArea = Screen.FromRectangle(Bounds).WorkingArea;
            Cursor = CursorForResize(edges);
            Capture = true;
        }

        private void UpdateResize(Point screenPoint)
        {
            if (_resizeEdges == ResizeEdges.None) return;
            Rectangle start = _resizeStartBounds;
            Rectangle area = _resizeWorkingArea;
            int dx = screenPoint.X - _resizeStartScreen.X;
            int dy = screenPoint.Y - _resizeStartScreen.Y;
            int minWidth = Dpi.S(MinWindowWidthLogical);
            int minHeight = MinimumWindowHeightPx();
            if (minWidth > area.Width) minWidth = area.Width;
            if (minHeight > area.Height) minHeight = area.Height;

            int newLeft = start.Left;
            int newTop = start.Top;
            int newWidth = start.Width;
            int newHeight = start.Height;

            if ((_resizeEdges & ResizeEdges.Left) != 0)
            {
                newLeft = Math.Min(start.Right - minWidth, Math.Max(area.Left, start.Left + dx));
                newLeft = Math.Min(newLeft, start.Right - minWidth);
                newWidth = start.Right - newLeft;
            }
            else if ((_resizeEdges & ResizeEdges.Right) != 0)
            {
                int newRight = Math.Min(area.Right, start.Left + Math.Max(minWidth, start.Width + dx));
                newLeft = start.Left;
                newWidth = Math.Max(minWidth, newRight - newLeft);
            }

            if ((_resizeEdges & ResizeEdges.Top) != 0)
            {
                newTop = Math.Min(start.Bottom - minHeight, Math.Max(area.Top, start.Top + dy));
                newTop = Math.Min(newTop, start.Bottom - minHeight);
                newHeight = start.Bottom - newTop;
            }
            else if ((_resizeEdges & ResizeEdges.Bottom) != 0)
            {
                int newBottom = Math.Min(area.Bottom, start.Top + Math.Max(minHeight, start.Height + dy));
                newTop = start.Top;
                newHeight = Math.Max(minHeight, newBottom - newTop);
            }

            if (newWidth > area.Width) newWidth = area.Width;
            if (newHeight > area.Height) newHeight = area.Height;
            if (newWidth < minWidth) newWidth = minWidth;
            if (newHeight < minHeight) newHeight = minHeight;
            if (newLeft + newWidth > area.Right) newLeft = Math.Max(area.Left, area.Right - newWidth);
            if (newTop + newHeight > area.Bottom) newTop = Math.Max(area.Top, area.Bottom - newHeight);
            if (newLeft < area.Left) newLeft = area.Left;
            if (newTop < area.Top) newTop = area.Top;

            if (newWidth == _customWidthPx && newHeight == _customHeightPx &&
                newLeft == Left && newTop == Top) return;

            _customWidthPx = newWidth;
            _customHeightPx = newHeight;
            // 整体窗口拖拽期间以窗口高度为准；松开后再把实际译文框高度记为显式偏好。
            _resultBoxHeightOverridePx = 0;
            if (Location.X != newLeft || Location.Y != newTop) Location = new Point(newLeft, newTop);
            ApplyLayout(0);
        }

        private void EndResize()
        {
            if (_resizeEdges == ResizeEdges.None) return;
            _resizeEdges = ResizeEdges.None;
            if (Capture) Capture = false;
            Cursor = Cursors.Default;
            if (!HasCustomWindowSize) return;
            ApplyLayout(0);
            ClampToScreen();
            _resultBoxHeightOverridePx = _resultRect.Height;
            NotifyGeometryChanged();
            Diag.Info("Popup resized: " + _customWidthPx.ToString() + "x" + _customHeightPx.ToString() +
                      " px (" + ToLogical(_customWidthPx).ToString() + "x" + ToLogical(_customHeightPx).ToString() + " logical)");
        }

        private void NotifyGeometryChanged()
        {
            if (_popupGeometryChanged == null) return;
            bool custom = HasCustomWindowSize;
            int width = custom ? ToLogical(_customWidthPx) : 0;
            int height = custom ? ToLogical(_customHeightPx) : 0;
            int sourceHeight = _sourceBoxHeightOverridePx > 0 ? ToLogical(_sourceBoxHeightOverridePx) : 0;
            int resultHeight = custom && _resultRect.Height > 0 ? ToLogical(_resultRect.Height) : 0;
            _popupGeometryChanged(width, height, sourceHeight, resultHeight);
        }

        private static int ToLogical(int pixels)
        {
            if (pixels <= 0) return 0;
            if (Dpi.Factor <= 0f) return pixels;
            return (int)Math.Round(pixels / Dpi.Factor);
        }

        private bool IsDraggingGeometry
        {
            get { return _resizeEdges != ResizeEdges.None || _boxDrag != BoxDragKind.None; }
        }

        // 原文框/译文框底部中点的纵向手柄命中区；避开四边、四角与底部窗口缩放带。
        private BoxDragKind HitTestBoxDrag(Point point)
        {
            if (_width <= 0) return BoxDragKind.None;
            if (ShowSourceInput() && _sourceCardRect.Width > 0)
            {
                int cx = _width / 2;
                int half = Dpi.S(SourceHandleHalfWLogical);
                int top = _sourceCardRect.Bottom - Dpi.S(SourceBottomPadLogical);
                int bottom = _dividerY >= 0 ? _dividerY : _sourceCardRect.Bottom;
                if (point.X >= cx - half && point.X <= cx + half && point.Y >= top && point.Y <= bottom)
                {
                    return BoxDragKind.Source;
                }
            }
            if (_resultBox != null && _resultBox.Visible && _resultRect.Width > 0)
            {
                int cx = _width / 2;
                int half = Dpi.S(ResultHandleHalfWLogical);
                int top = _resultRect.Bottom;
                int bottom = ClientSize.Height - Dpi.S(7);
                if (point.X >= cx - half && point.X <= cx + half && point.Y >= top && point.Y <= bottom)
                {
                    return BoxDragKind.Result;
                }
            }
            return BoxDragKind.None;
        }

        private void SetBoxHover(BoxDragKind kind)
        {
            if (_hoverBoxDrag == kind) return;
            _hoverBoxDrag = kind;
            Invalidate();
        }

        private void BeginBoxDrag(BoxDragKind kind, Point screenPoint)
        {
            if (kind == BoxDragKind.None) return;
            int maxForm = MaxWindowHeightPx();
            int bottomPad = Dpi.S(BottomPadLogical);
            _boxDrag = kind;
            _boxDragStartScreen = screenPoint;
            _boxDragStartWindowWidth = ClientSize.Width;
            _boxDragStartSourceHeight = SourceBoxHeight();
            _boxDragStartResultHeight = _resultRect.Height;
            _boxDragStartResultTop = _resultRect.Top;
            _boxDragChanged = false;
            _boxDragMinSourceHeight = SourceMinBoxHeightPx();
            _boxDragMaxSourceHeight = _boxDragStartSourceHeight;
            _boxDragMinResultHeight = _boxDragStartResultHeight;
            _boxDragMaxResultHeight = _boxDragStartResultHeight;
            if (kind == BoxDragKind.Source)
            {
                int maxSource = maxForm - bottomPad - SourceFixedAboveBoxPx() - _boxDragStartResultHeight;
                if (maxSource < _boxDragMinSourceHeight) maxSource = _boxDragMinSourceHeight;
                if (maxSource < _boxDragStartSourceHeight) maxSource = _boxDragStartSourceHeight;
                if (_boxDragMinSourceHeight > _boxDragStartSourceHeight) _boxDragMinSourceHeight = _boxDragStartSourceHeight;
                _boxDragMaxSourceHeight = maxSource;
            }
            else
            {
                int minWindow = MinimumWindowHeightPx();
                int minResult = Math.Max(Dpi.S(MinResultHLogical), minWindow - _boxDragStartResultTop - bottomPad);
                int maxResult = maxForm - _boxDragStartResultTop - bottomPad;
                if (maxResult < minResult) maxResult = minResult;
                if (minResult > _boxDragStartResultHeight) minResult = _boxDragStartResultHeight;
                if (maxResult < _boxDragStartResultHeight) maxResult = _boxDragStartResultHeight;
                _boxDragMinResultHeight = minResult;
                _boxDragMaxResultHeight = maxResult;
            }
            _hoverBoxDrag = BoxDragKind.None;
            Cursor = Cursors.SizeNS;
            Capture = true;
            Invalidate();
        }

        private void UpdateBoxDrag(Point screenPoint)
        {
            if (_boxDrag == BoxDragKind.None) return;
            int dy = screenPoint.Y - _boxDragStartScreen.Y;
            if (_boxDrag == BoxDragKind.Source)
            {
                int maxSource = Math.Max(_boxDragMaxSourceHeight, _boxDragStartSourceHeight);
                int newSource = SnapSourceBoxHeight(_boxDragStartSourceHeight + dy, maxSource);
                if (newSource < _boxDragMinSourceHeight) newSource = _boxDragMinSourceHeight;
                if (newSource > maxSource) newSource = maxSource;
                if (newSource == _sourceBoxHeightOverridePx && _resultBoxHeightOverridePx == _boxDragStartResultHeight &&
                    _customWidthPx == _boxDragStartWindowWidth) return;
                int newResultTop = SourceFixedAboveBoxPx() + newSource;
                int newHeight = newResultTop + _boxDragStartResultHeight + Dpi.S(BottomPadLogical);
                _customWidthPx = _boxDragStartWindowWidth;
                _sourceBoxHeightOverridePx = newSource;
                _resultBoxHeightOverridePx = _boxDragStartResultHeight;
                _customHeightPx = newHeight;
                _boxDragChanged = true;
                ApplyLayout(0);
                return;
            }
            if (_boxDrag == BoxDragKind.Result)
            {
                int newResult = _boxDragStartResultHeight + dy;
                if (newResult < _boxDragMinResultHeight) newResult = _boxDragMinResultHeight;
                if (newResult > _boxDragMaxResultHeight) newResult = _boxDragMaxResultHeight;
                if (newResult == _resultBoxHeightOverridePx && _customWidthPx == _boxDragStartWindowWidth &&
                    _customHeightPx == _boxDragStartResultTop + newResult + Dpi.S(BottomPadLogical)) return;
                _customWidthPx = _boxDragStartWindowWidth;
                _resultBoxHeightOverridePx = newResult;
                _customHeightPx = _boxDragStartResultTop + newResult + Dpi.S(BottomPadLogical);
                _boxDragChanged = true;
                ApplyLayout(0);
            }
        }

        private void EndBoxDrag()
        {
            if (_boxDrag == BoxDragKind.None) return;
            BoxDragKind kind = _boxDrag;
            _boxDrag = BoxDragKind.None;
            if (Capture) Capture = false;
            Cursor = Cursors.Default;
            _hoverBoxDrag = BoxDragKind.None;
            if (!_boxDragChanged)
            {
                Invalidate();
                return;
            }
            ApplyLayout(0);
            ClampToScreen();
            _resultBoxHeightOverridePx = _resultRect.Height;
            NotifyGeometryChanged();
            if (kind == BoxDragKind.Source)
            {
                Diag.Info("Source box resized: " + _sourceBoxHeightOverridePx.ToString() + " px (" +
                          ToLogical(_sourceBoxHeightOverridePx).ToString() + " logical), window=" +
                          _customWidthPx.ToString() + "x" + _customHeightPx.ToString());
            }
            else
            {
                Diag.Info("Result box resized: " + _resultRect.Height.ToString() + " px (" +
                          ToLogical(_resultRect.Height).ToString() + " logical), window=" +
                          _customWidthPx.ToString() + "x" + _customHeightPx.ToString());
            }
            Invalidate();
        }

        private void ResetWindowSize()
        {
            _resizeEdges = ResizeEdges.None;
            _boxDrag = BoxDragKind.None;
            if (Capture) Capture = false;
            _customWidthPx = 0;
            _customHeightPx = 0;
            _sourceBoxHeightOverridePx = 0;
            _resultBoxHeightOverridePx = 0;
            _hoverBoxDrag = BoxDragKind.None;
            Cursor = Cursors.Default;
            PrepareLayoutForState();
            ClampToScreen();
            if (_popupGeometryChanged != null) _popupGeometryChanged(0, 0, 0, 0);
            Diag.Info("Popup size reset to auto");
        }

        // 默认不激活窗口，避免打断用户当前输入；仅手动输入等场景主动激活。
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

        // 失焦且未固定时自动收起；显示后 300ms 内忽略失焦，规避刚弹出时的激活抖动。
        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if (!Visible || _pinned || _closingForExit || IsDraggingGeometry) return;
            if ((DateTime.UtcNow - _shownAt).TotalMilliseconds < 300) return;
            HidePopup();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                ResizeEdges hit = HitTestResize(e.Location);
                if (hit != ResizeEdges.None)
                {
                    if (e.Clicks >= 2 && hit == (ResizeEdges.Right | ResizeEdges.Bottom))
                    {
                        ResetWindowSize();
                        return;
                    }
                    BeginResize(hit, Cursor.Position);
                    return;
                }
                BoxDragKind box = HitTestBoxDrag(e.Location);
                if (box != BoxDragKind.None)
                {
                    BeginBoxDrag(box, Cursor.Position);
                    return;
                }
                if (e.Y <= _headerDragHeight)
                {
                    Chrome.BeginDrag(this);
                    return;
                }
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (_boxDrag != BoxDragKind.None)
            {
                Cursor = Cursors.SizeNS;
                UpdateBoxDrag(Cursor.Position);
                base.OnMouseMove(e);
                return;
            }
            if (_resizeEdges != ResizeEdges.None)
            {
                Cursor = CursorForResize(_resizeEdges);
                UpdateResize(Cursor.Position);
                base.OnMouseMove(e);
                return;
            }
            ResizeEdges hover = HitTestResize(e.Location);
            if (hover != ResizeEdges.None)
            {
                SetBoxHover(BoxDragKind.None);
                Cursor = CursorForResize(hover);
            }
            else
            {
                BoxDragKind boxHover = HitTestBoxDrag(e.Location);
                SetBoxHover(boxHover);
                Cursor = boxHover != BoxDragKind.None ? Cursors.SizeNS : Cursors.Default;
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (_boxDrag != BoxDragKind.None && e.Button == MouseButtons.Left)
            {
                EndBoxDrag();
                return;
            }
            if (_resizeEdges != ResizeEdges.None && e.Button == MouseButtons.Left)
            {
                EndResize();
                return;
            }
            base.OnMouseUp(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (!IsDraggingGeometry)
            {
                Cursor = Cursors.Default;
                SetBoxHover(BoxDragKind.None);
            }
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (_boxDrag != BoxDragKind.None)
            {
                if (Capture) return;
                _boxDrag = BoxDragKind.None;
                Cursor = Cursors.Default;
                _hoverBoxDrag = BoxDragKind.None;
                if (_boxDragChanged)
                {
                    _resultBoxHeightOverridePx = _resultRect.Height;
                    NotifyGeometryChanged();
                    Diag.Info("Box resize capture lost");
                }
                Invalidate();
                return;
            }
            if (_resizeEdges == ResizeEdges.None || Capture) return;
            _resizeEdges = ResizeEdges.None;
            Cursor = Cursors.Default;
            if (HasCustomWindowSize)
            {
                _resultBoxHeightOverridePx = _resultRect.Height;
                NotifyGeometryChanged();
                Diag.Info("Popup resize capture lost");
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_APP_OUTSIDE_CLICK)
            {
                if (Visible && !_pinned && !IsDraggingGeometry) HidePopup();
                return;
            }
            base.WndProc(ref m);
        }

        // Esc 关闭，Ctrl+Enter 重新翻译，Ctrl+C 在未选中文本时复制完整译文。
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                HidePopup();
                return true;
            }
            if (keyData == (Keys.Control | Keys.Enter))
            {
                TranslateFromInput();
                return true;
            }
            if (keyData == (Keys.Control | Keys.C))
            {
                bool sourceFocused = _sourceBox != null && _sourceBox.Focused;
                bool sourceSelection = sourceFocused && _sourceBox.SelectionLength > 0;
                bool resultSelection = _resultBox.Focused && _resultBox.SelectionLength > 0;
                if (_state == PopupState.Done && !sourceFocused && !sourceSelection && !resultSelection)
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
            else if (_state == PopupState.Idle && _manualMode)
            {
                DrawIdleHint(g);
            }

            DrawResizeGrip(g);
            DrawBoxResizeHandles(g);
        }

        private void DrawResizeGrip(Graphics g)
        {
            int right = Width - Dpi.S(6);
            int bottom = Height - Dpi.S(6);
            using (Pen pen = new Pen(Palette.BorderStrong, Dpi.SF(1f)))
            {
                for (int i = 0; i < 3; i++)
                {
                    int offset = Dpi.S(5 + i * 3);
                    g.DrawLine(pen, right - offset, bottom, right, bottom - offset);
                }
            }
        }

        private void DrawBoxResizeHandles(Graphics g)
        {
            if (ShowSourceInput() && _sourceCardRect.Width > 0)
            {
                int cy = _sourceCardRect.Bottom - Dpi.S(SourceBottomPadLogical) / 2;
                DrawBoxHandle(g, _width / 2, cy,
                    _boxDrag == BoxDragKind.Source || _hoverBoxDrag == BoxDragKind.Source);
            }
            if (_resultBox != null && _resultBox.Visible && _resultRect.Width > 0)
            {
                int cy = ClientSize.Height - Dpi.S(10);
                DrawBoxHandle(g, _width / 2, cy,
                    _boxDrag == BoxDragKind.Result || _hoverBoxDrag == BoxDragKind.Result);
            }
        }

        private void DrawBoxHandle(Graphics g, int centerX, int centerY, bool active)
        {
            int w = Dpi.S(BoxHandleWLogical);
            int h = Dpi.S(BoxHandleHLogical);
            Color color = active ? Palette.AccentInk : Palette.TextMuted;
            Drawing.FillRound(g, color,
                new RectangleF(centerX - w / 2f, centerY - h / 2f, w, h),
                Dpi.SF(BoxHandleHLogical / 2f));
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
            if (_sourceCardRect.Width <= 0 || !ShowSourceInput()) return;
            float radius = Dpi.SF(12f);
            Drawing.FillRound(g, Palette.SurfaceAlt, _sourceCardRect, radius);
            Color borderColor = _sourceBox != null && _sourceBox.Focused ? Palette.AccentBorder : Palette.Border;
            Drawing.DrawRound(g, borderColor, new RectangleF(_sourceCardRect.X + 0.5f, _sourceCardRect.Y + 0.5f, _sourceCardRect.Width - 1f, _sourceCardRect.Height - 1f), radius, Dpi.SF(1f));

            int left = _sourceCardRect.X + Dpi.S(SourceSidePadLogical);
            int top = _sourceCardRect.Y + Dpi.S(SourceTopPadLogical) + (SourceHeaderHeight() - _captionFont.Height) / 2;
            int right = _sourceCardRect.Right - Dpi.S(SourceSidePadLogical);
            if (_copySourceButton != null && _copySourceButton.Visible)
            {
                right = _copySourceButton.Left - Dpi.S(8);
            }
            Rectangle captionRect = new Rectangle(left, top, right - left, _captionFont.Height);
            TextRenderer.DrawText(g, "原文", _captionFont, captionRect, Palette.TextMuted,
                Drawing.SingleLine | TextFormatFlags.Left | TextFormatFlags.VerticalCenter);

            string note = string.Empty;
            if (SourceEdited()) note = "原文已修改";
            else if (_contextUsed && _inputTruncated) note = "已参考上下文 · 已截取前 4,000 字";
            else if (_contextUsed) note = "已参考上下文";
            else if (_inputTruncated) note = "已截取前 4,000 字";
            if (note.Length > 0)
            {
                Size noteSize = Drawing.Measure(g, note, _statusFont);
                Rectangle noteRect = new Rectangle(right - noteSize.Width - Dpi.S(2), top, noteSize.Width + Dpi.S(2), _captionFont.Height);
                TextRenderer.DrawText(g, note, _statusFont, noteRect, Palette.TextMuted,
                    Drawing.SingleLine | TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            }
        }

        private string ResultCaption()
        {
            if (_state == PopupState.Error && _sourceText.Length == 0 && !_manualMode) return "提示";
            if (_manualMode && _state == PopupState.Idle) return "译文";
            if (_sourceText.Length == 0) return "提示";
            if (_state == PopupState.Error) return "译文";
            if (_explainRequested && (_explanation.Length > 0 || _state == PopupState.Loading || _state == PopupState.Streaming))
            {
                return "译文与解释";
            }
            return "译文";
        }

        private bool ShouldShowStatus()
        {
            if (string.IsNullOrEmpty(_statusText)) return false;
            if (_statusIsUsage && (_settings == null || !_settings.ShowUsage)) return false;
            return true;
        }

        private void DrawCaption(Graphics g)
        {
            string caption = ResultCaption();
            int rowH = CaptionRowHeight();
            int captionY = _captionTop + (rowH - _captionFont.Height) / 2;
            int captionWidth = CaptionTextWidthPx();
            Rectangle captionRect = new Rectangle(_contentLeft, captionY, captionWidth + Dpi.S(2), _captionFont.Height);
            TextRenderer.DrawText(g, caption, _captionFont, captionRect, Palette.TextMuted,
                Drawing.SingleLine | TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
            if (!ShouldShowStatus()) return;
            int right = _copyButton.Visible ? _copyButton.Left - Dpi.S(CaptionControlGapLogical) : _width - Dpi.S(PadXLogical);
            int leftBound = _translateButton.Visible ? _translateButton.Right + Dpi.S(CaptionControlGapLogical) : captionRect.Right + Dpi.S(CaptionControlGapLogical);
            int available = right - leftBound;
            if (available < Dpi.S(24)) return;
            Size statusSize = Drawing.Measure(g, _statusText, _statusFont);
            int statusWidth = Math.Min(statusSize.Width + Dpi.S(2), available);
            Rectangle statusRect = new Rectangle(right - statusWidth, _captionTop, statusWidth, rowH);
            TextRenderer.DrawText(g, _statusText, _statusFont, statusRect, _statusColor,
                Drawing.SingleLine | TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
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

        private void DrawIdleHint(Graphics g)
        {
            if (_resultRect.Width <= 0) return;
            float radius = Dpi.SF(12f);
            Drawing.FillRound(g, Palette.SurfaceAlt, _resultRect, radius);
            int inset = Dpi.S(14);
            Rectangle textRect = new Rectangle(
                _resultRect.X + inset,
                _resultRect.Y + Dpi.S(10),
                Math.Max(1, _resultRect.Width - inset * 2),
                Math.Max(1, _resultRect.Height - Dpi.S(20)));
            string hint = string.IsNullOrEmpty(CurrentInputText())
                ? "在上方输入或粘贴要翻译的文字，然后点击“翻译”或按 Ctrl+Enter。"
                : "原文已就绪，点击“翻译”或按 Ctrl+Enter 开始翻译。";
            TextRenderer.DrawText(g, hint, _loadingFont, textRect, Palette.TextMuted,
                Drawing.Wrapped | TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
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

        // 安装全局低级鼠标钩子（WH_MOUSE_LL），检测浮窗之外的点击。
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

        // 不在固定/缩放/退出状态时，若点击落在浮窗矩形之外则投递 WM_APP_OUTSIDE_CLICK。
        private IntPtr MouseHookProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (nCode >= 0 && Visible && !_pinned && !_closingForExit && !IsDraggingGeometry)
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
