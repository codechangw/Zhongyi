// 设置窗口：全部控件按逻辑像素手工布局，再通过 Dpi.S 换算，保证不同 DPI 下比例一致。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Zhongyi
{
    internal sealed class SettingsForm : ChromeForm
    {
        // 以下坐标/尺寸均为 96 DPI 下的逻辑像素；XLeft/XRight 界定内容左右边距，
        // Sec1Y/Sec2Y/Sec3Y 是三个分组标题的纵坐标，其余常量为各控件在内容区内的相对位置。
        private const int LogicalWidth = 540;
        private const int HeaderHLogical = 78;
        private const int FooterHLogical = 86;
        private const int ContentHLogical = 668;
        private const int XLeft = 28;
        private const int XRight = 512;
        private const int ContentWidth = 484;

        private const int Sec1Y = 8;
        private const int TestX = 420;
        private const int TestY = 2;
        private const int TestW = 92;
        private const int TestH = 30;
        private const int TestStatusX = 100;
        private const int TestStatusW = 312;
        private const int TestStatusY = 8;
        private const int ApiLabelY = 40;
        private const int ApiFieldY = 60;
        private const int ApiFieldH = 40;
        private const int ApiFieldW = 420;
        private const int ShowX = 456;
        private const int ShowY = 64;
        private const int ShowW = 56;
        private const int ShowH = 32;
        private const int UrlLabelY = 112;
        private const int UrlFieldY = 132;
        private const int UrlFieldH = 38;
        private const int UrlW = 300;
        private const int ModelX = 344;
        private const int ModelW = 168;
        private const int Sec2Y = 190;
        private const int ChipsY = 212;
        private const int ChipsH = 32;
        private const int ChipsX = 104;
        private const int DoubleCopyY = 260;
        private const int DoubleCopyW = 124;
        private const int TriggerX = 158;
        private const int TriggerY = 258;
        private const int TriggerW = 186;
        private const int TriggerH = 30;
        private const int FollowX = 350;
        private const int FollowW = 162;
        private const int ExplainY = 294;
        private const int ExplainW = 276;
        private const int ShowUsageX = 316;
        private const int ShowUsageW = 196;
        private const int HotkeyY = 336;
        private const int HotkeyH = 38;
        private const int HotkeyX = 112;
        private const int HotkeyW = 238;
        private const int HotkeyHintX = 358;
        private const int HotkeyHintY = 339;
        private const int HotkeyHintW = 154;
        private const int HotkeyHintH = 32;
        private const int Sec3Y = 394;
        private const int FontRow1Y = 420;
        private const int FontRow2Y = 462;
        private const int FontFamilyX = 104;
        private const int FontFamilyW = 250;
        private const int FontSizeLabelX = 366;
        private const int FontSizeX = 408;
        private const int FontSizeW = 104;
        private const int FontRowH = 32;
        private const int Sec4Y = 522;
        private const int ThemeY = 546;
        private const int AutoStartY = 594;
        private const int CheckUpdatesX = 246;
        private const int CheckUpdatesW = 150;
        private const int CheckUpdatesButtonX = 402;
        private const int CheckUpdatesButtonY = AutoStartY - 2;
        private const int CheckUpdatesButtonW = 110;
        private const int CheckUpdatesButtonH = 30;
        private const int UpdateHintDurationMs = 3000;
        private const int UpdateHintHeight = 20;
        private const int InfoY = 638;
        private const int InfoH = 18;

        private static readonly string[] ThemeCodes = new string[] { "system", "light", "dark" };
        private static readonly string[] ThemeLabels = new string[] { "跟随系统", "浅色", "深色" };

        private readonly Func<AppSettings, string> _applySettings;
        private readonly Func<SettingsForm, CancellationToken, Task> _checkUpdatesAction;
        private readonly AppSettings _initial;
        private readonly ToolTip _tips;
        private readonly BufferedPanel _contentPanel;
        private readonly System.Windows.Forms.Timer _updateHintTimer;
        private readonly ThemeButton _closeButton;
        private readonly ThemeButton _showKeyButton;
        private readonly ThemeButton _testButton;
        private readonly ThemeButton _saveButton;
        private readonly ThemeButton _cancelButton;
        private readonly InputField _apiKeyField;
        private readonly InputField _baseUrlField;
        private readonly InputField _modelField;
        private readonly ThemedCheckBox _doubleCopyCheck;
        private readonly HotkeyField _triggerField;
        private readonly ThemedCheckBox _followCheck;
        private readonly ThemedCheckBox _explainCheck;
        private readonly ThemedCheckBox _showUsageCheck;
        private readonly ThemedCheckBox _autoStartCheck;
        private readonly ThemedCheckBox _checkUpdatesCheck;
        private readonly ThemeButton _checkUpdatesButton;
        private readonly HotkeyField _hotkeyField;
        private readonly ThemeDropDown _sourceFontDropDown;
        private readonly ThemeDropDown _sourceSizeDropDown;
        private readonly ThemeDropDown _resultFontDropDown;
        private readonly ThemeDropDown _resultSizeDropDown;
        private readonly Dictionary<string, ThemeButton> _targetChips = new Dictionary<string, ThemeButton>();
        private readonly Dictionary<string, ThemeButton> _themeChips = new Dictionary<string, ThemeButton>();

        private readonly Font _sectionFont;
        private readonly Font _labelFont;
        private readonly Font _hintFont;
        private readonly Font _infoFont;
        private readonly Font _statusFont;
        private readonly Font _titleFont;
        private readonly Font _subtitleFont;
        private readonly Font _markFont;
        private readonly Font _buttonFont;
        private readonly Font _chipFont;
        private readonly Font _footerFont;
        private readonly Font _footerErrorFont;

        private string _target;
        private string _themeMode;
        private string _testStatus = string.Empty;
        private int _testStatusKind;
        private string _footerError = string.Empty;
        private bool _testing;
        private bool _closing;
        private bool _focusDone;
        private CancellationTokenSource _testCts;
        private CancellationTokenSource _updateCheckCts;
        private bool _checkUpdatesBusy;
        private string _updateHintText = string.Empty;
        private int _formWidth;
        private int _headerHeight;
        private int _footerHeight;
        private int _footerTop;

        public SettingsForm(AppSettings initial, Palette palette, Icon appIcon, Func<AppSettings, string> applySettings,
            Func<SettingsForm, CancellationToken, Task> checkUpdatesAction = null)
            : base(palette, 14, false)
        {
            _initial = initial == null ? AppSettings.CreateDefault() : initial.Clone();
            _applySettings = applySettings;
            _checkUpdatesAction = checkUpdatesAction;
            _target = Languages.Get(_initial.Target).Code;
            _themeMode = Themes.NormalizeMode(_initial.Theme);

            ShowInTaskbar = true;
            Text = "中意设置";
            AccessibleName = "中意设置";
            BackColor = palette.Window;
            Font = Ui.Body(13f);
            if (appIcon != null) Icon = appIcon;

            _sectionFont = Ui.Body(13f, FontStyle.Bold);
            _labelFont = Ui.Body(12.5f);
            _hintFont = Ui.Body(11f);
            _infoFont = Ui.Body(11.5f);
            _statusFont = Ui.Body(11.5f);
            _titleFont = Ui.Body(20f, FontStyle.Bold);
            _subtitleFont = Ui.Body(12f);
            _markFont = Ui.Body(14f, FontStyle.Bold);
            _buttonFont = Ui.Body(13f);
            _chipFont = Ui.Body(12.5f);
            _footerFont = Ui.Body(11.5f);
            _footerErrorFont = Ui.Body(12f);

            _tips = new ToolTip();
            _tips.InitialDelay = 350;
            _tips.ReshowDelay = 150;

            _updateHintTimer = new System.Windows.Forms.Timer();
            _updateHintTimer.Interval = UpdateHintDurationMs;
            _updateHintTimer.Tick += UpdateHintTimerTick;

            _formWidth = Dpi.S(LogicalWidth);
            _headerHeight = Dpi.S(HeaderHLogical);
            _footerHeight = Dpi.S(FooterHLogical);

            _contentPanel = new BufferedPanel();
            _contentPanel.BackColor = palette.Window;
            _contentPanel.TabStop = false;
            _contentPanel.Paint += ContentPanelPaint;
            Controls.Add(_contentPanel);

            _closeButton = new ThemeButton(palette, palette.Window, ButtonKind.Ghost);
            _closeButton.IconOnly = true;
            _closeButton.Glyph = Glyphs.Close;
            _closeButton.GlyphSize = 15f;
            _closeButton.CornerRadius = 9f;
            _closeButton.Text = "关闭";
            _closeButton.AccessibleName = "关闭";
            _closeButton.TabStop = false;
            _closeButton.Click += delegate { Close(); };
            Controls.Add(_closeButton);
            _tips.SetToolTip(_closeButton, "关闭");

            // --- Inputs -----------------------------------------------------
            _apiKeyField = new InputField(palette, palette.Window);
            _apiKeyField.SetAccessibleName("API Key");
            _apiKeyField.Placeholder = "sk-...";
            _apiKeyField.Password = true;
            _apiKeyField.Value = _initial.ApiKey;
            _apiKeyField.Bounds = ContentRect(XLeft, ApiFieldY, ApiFieldW, ApiFieldH);
            _contentPanel.Controls.Add(_apiKeyField);

            _showKeyButton = new ThemeButton(palette, palette.Window, ButtonKind.Ghost);
            _showKeyButton.Text = "显示";
            _showKeyButton.AccessibleName = "显示 API Key";
            _showKeyButton.Font = _chipFont;
            _showKeyButton.CornerRadius = 10f;
            _showKeyButton.Bounds = ContentRect(ShowX, ShowY, ShowW, ShowH);
            _showKeyButton.Click += ShowKeyClicked;
            _contentPanel.Controls.Add(_showKeyButton);

            _baseUrlField = new InputField(palette, palette.Window);
            _baseUrlField.SetAccessibleName("API 地址");
            _baseUrlField.Placeholder = "https://api.deepseek.com";
            _baseUrlField.Value = _initial.BaseUrl;
            _baseUrlField.Font = Ui.Body(13f);
            _baseUrlField.Bounds = ContentRect(XLeft, UrlFieldY, UrlW, UrlFieldH);
            _contentPanel.Controls.Add(_baseUrlField);

            _modelField = new InputField(palette, palette.Window);
            _modelField.SetAccessibleName("模型");
            _modelField.Placeholder = "deepseek-flash";
            _modelField.Value = _initial.Model;
            _modelField.Font = Ui.Body(13f);
            _modelField.Bounds = ContentRect(ModelX, UrlFieldY, ModelW, UrlFieldH);
            _contentPanel.Controls.Add(_modelField);
            _tips.SetToolTip(_modelField, "默认 deepseek-flash（DeepSeek-V4.1-Flash）；翻译时自动关闭思考模式");

            _testButton = new ThemeButton(palette, palette.Window, ButtonKind.Ghost);
            _testButton.Text = "测试连接";
            _testButton.AccessibleName = "测试连接";
            _testButton.Font = _chipFont;
            _testButton.CornerRadius = 10f;
            _testButton.Bounds = ContentRect(TestX, TestY, TestW, TestH);
            _testButton.Click += TestClicked;
            _contentPanel.Controls.Add(_testButton);
            _tips.SetToolTip(_testButton, "使用当前填写的 API Key 测试连接");

            // --- Translation options ---------------------------------------
            AddTargetChips();

            _doubleCopyCheck = new ThemedCheckBox(palette, palette.Window, "连按两次触发");
            _doubleCopyCheck.Checked = _initial.DoubleCopy;
            _doubleCopyCheck.Bounds = ContentRect(XLeft, DoubleCopyY, DoubleCopyW, 26);
            _contentPanel.Controls.Add(_doubleCopyCheck);
            _tips.SetToolTip(_doubleCopyCheck, "启用后，连按两次右侧快捷键即可翻译选中文字。");

            _triggerField = new HotkeyField(palette, palette.Window);
            _triggerField.AccessibleName = "连按两次触发的快捷键";
            _triggerField.Value = _initial.TriggerHotkey;
            _triggerField.Bounds = ContentRect(TriggerX, TriggerY, TriggerW, TriggerH);
            _contentPanel.Controls.Add(_triggerField);
            _tips.SetToolTip(_triggerField, "连按两次此快捷键触发翻译。默认 Ctrl+C 通过复制检测，不占用复制键；改成其他组合键后由中意独占，单次按下不会传给其他程序。");

            _followCheck = new ThemedCheckBox(palette, palette.Window, "跟随选中位置");
            _followCheck.Checked = _initial.FollowSelection;
            _followCheck.Bounds = ContentRect(FollowX, DoubleCopyY, FollowW, 26);
            _contentPanel.Controls.Add(_followCheck);
            _tips.SetToolTip(_followCheck, "关闭后，翻译新内容时窗口留在原位置；固定窗口时始终不跟随。");

            _explainCheck = new ThemedCheckBox(palette, palette.Window, "附带解释（说明选中内容的意思）");
            _explainCheck.Checked = _initial.ExplainSelection;
            _explainCheck.Bounds = ContentRect(XLeft, ExplainY, ExplainW, 26);
            _contentPanel.Controls.Add(_explainCheck);
            _tips.SetToolTip(_explainCheck, "开启后，译文下方会用简体中文解释选中内容在当前语境中的含义，尤其适合专业术语、缩写和行业黑话。默认开启。");

            _showUsageCheck = new ThemedCheckBox(palette, palette.Window, "显示模型与 token 用量");
            _showUsageCheck.Checked = _initial.ShowUsage;
            _showUsageCheck.Bounds = ContentRect(ShowUsageX, ExplainY, ShowUsageW, 26);
            _contentPanel.Controls.Add(_showUsageCheck);
            _tips.SetToolTip(_showUsageCheck, "开启后，在“译文与解释”右侧显示模型名称和 token 用量；加载、错误和“未生成解释”等提示不受影响。默认关闭。");

            _hotkeyField = new HotkeyField(palette, palette.Window);
            _hotkeyField.Value = _initial.Hotkey;
            _hotkeyField.Bounds = ContentRect(HotkeyX, HotkeyY, HotkeyW, HotkeyH);
            _contentPanel.Controls.Add(_hotkeyField);
            _tips.SetToolTip(_hotkeyField, "点击后按下组合键；Backspace 清除");

            // --- Source / result fonts -------------------------------------
            string sourceFamily = AppFonts.ResolveFamily(_initial.SourceFontFamily, AppFonts.DefaultFamily);
            string resultFamily = AppFonts.ResolveFamily(_initial.ResultFontFamily, AppFonts.DefaultFamily);
            float sourceSize = AppFonts.NormalizeSize(_initial.SourceFontSize, AppFonts.DefaultSourceSize);
            float resultSize = AppFonts.NormalizeSize(_initial.ResultFontSize, AppFonts.DefaultResultSize);
            string[] familyItems = AppFonts.WithCurrent(AppFonts.GetCommonFamilies(), sourceFamily);
            familyItems = AppFonts.WithCurrent(familyItems, resultFamily);
            _sourceFontDropDown = CreateDropDown("原文字体", familyItems, sourceFamily,
                FontFamilyX, FontRow1Y, FontFamilyW, FontRowH, "原文框使用的字体");
            _sourceSizeDropDown = CreateDropDown("原文字号", AppFonts.GetSizeChoices(sourceSize), AppFonts.FormatSize(sourceSize),
                FontSizeX, FontRow1Y, FontSizeW, FontRowH, "原文框使用的字号（逻辑像素，随系统 DPI 缩放）");
            _resultFontDropDown = CreateDropDown("译文字体", familyItems, resultFamily,
                FontFamilyX, FontRow2Y, FontFamilyW, FontRowH, "译文框使用的字体");
            _resultSizeDropDown = CreateDropDown("译文字号", AppFonts.GetSizeChoices(resultSize), AppFonts.FormatSize(resultSize),
                FontSizeX, FontRow2Y, FontSizeW, FontRowH, "译文框使用的字号（逻辑像素，随系统 DPI 缩放）");

            // --- Appearance & startup --------------------------------------
            AddThemeChips();

            _autoStartCheck = new ThemedCheckBox(palette, palette.Window, "开机自动启动");
            _autoStartCheck.Checked = _initial.AutoStart;
            _autoStartCheck.Bounds = ContentRect(XLeft, AutoStartY, CheckUpdatesX - XLeft - 8, 26);
            _contentPanel.Controls.Add(_autoStartCheck);

            _checkUpdatesCheck = new ThemedCheckBox(palette, palette.Window, "启动时检查更新");
            _checkUpdatesCheck.Checked = _initial.CheckUpdates;
            _checkUpdatesCheck.Bounds = ContentRect(CheckUpdatesX, AutoStartY, CheckUpdatesW, 26);
            _contentPanel.Controls.Add(_checkUpdatesCheck);
            _tips.SetToolTip(_checkUpdatesCheck, "开启后，每次启动时在后台检查 GitHub 最新版本；发现新版本会询问是否自动更新。关闭后不检查更新。");

            _checkUpdatesButton = new ThemeButton(palette, palette.Window, ButtonKind.Secondary);
            _checkUpdatesButton.Text = "检查更新";
            _checkUpdatesButton.AccessibleName = "检查更新";
            _checkUpdatesButton.Font = _chipFont;
            _checkUpdatesButton.Glyph = Glyphs.Refresh;
            _checkUpdatesButton.GlyphSize = 12.5f;
            _checkUpdatesButton.CornerRadius = 10f;
            _checkUpdatesButton.Bounds = ContentRect(CheckUpdatesButtonX, CheckUpdatesButtonY, CheckUpdatesButtonW, CheckUpdatesButtonH);
            _checkUpdatesButton.Click += CheckUpdatesClicked;
            _contentPanel.Controls.Add(_checkUpdatesButton);
            _tips.SetToolTip(_checkUpdatesButton, "立即检查 GitHub 是否有新版本");

            // --- Footer -----------------------------------------------------
            _saveButton = new ThemeButton(palette, palette.Window, ButtonKind.Primary);
            _saveButton.Text = "保存";
            _saveButton.AccessibleName = "保存";
            _saveButton.Font = Ui.Body(13.5f, FontStyle.Bold);
            _saveButton.CornerRadius = 10f;
            _saveButton.Click += SaveClicked;
            Controls.Add(_saveButton);

            _cancelButton = new ThemeButton(palette, palette.Window, ButtonKind.Secondary);
            _cancelButton.Text = "取消";
            _cancelButton.AccessibleName = "取消";
            _cancelButton.Font = _buttonFont;
            _cancelButton.CornerRadius = 10f;
            _cancelButton.Click += delegate { Close(); };
            Controls.Add(_cancelButton);

            AcceptButton = _saveButton;
            CancelButton = _cancelButton;
            _contentPanel.TabIndex = 0;
            _saveButton.TabIndex = 1;
            _cancelButton.TabIndex = 2;
            _closeButton.TabIndex = 3;

            // 事件订阅放在所有控件初始值赋完以后，避免初始化过程误触发「配置已修改」清理逻辑。
            _apiKeyField.ValueChanged += ConnectionFieldChanged;
            _baseUrlField.ValueChanged += ConnectionFieldChanged;
            _modelField.ValueChanged += ConnectionFieldChanged;
            _doubleCopyCheck.CheckedChanged += GeneralControlChanged;
            _triggerField.HotkeyChanged += HotkeyChanged;
            _followCheck.CheckedChanged += GeneralControlChanged;
            _explainCheck.CheckedChanged += GeneralControlChanged;
            _showUsageCheck.CheckedChanged += GeneralControlChanged;
            _autoStartCheck.CheckedChanged += GeneralControlChanged;
            _checkUpdatesCheck.CheckedChanged += GeneralControlChanged;
            _hotkeyField.HotkeyChanged += HotkeyChanged;

            AssignTabOrder();
            RefreshTargetChips();
            RefreshThemeChips();
            LayoutWindow();
            _contentPanel.AutoScroll = true;
            _contentPanel.AutoScrollMinSize = new Size(0, Dpi.S(ContentHLogical));
        }

        // 把内容区的逻辑坐标统一换算成物理像素矩形。
        private Rectangle ContentRect(int x, int y, int w, int h)
        {
            return new Rectangle(Dpi.S(x), Dpi.S(y), Dpi.S(w), Dpi.S(h));
        }

        private void AssignTabOrder()
        {
            int order = 0;
            _apiKeyField.TabIndex = order++;
            _showKeyButton.TabIndex = order++;
            _testButton.TabIndex = order++;
            _baseUrlField.TabIndex = order++;
            _modelField.TabIndex = order++;
            for (int i = 0; i < Languages.All.Length; i++)
            {
                ThemeButton button;
                if (_targetChips.TryGetValue(Languages.All[i].Code, out button)) button.TabIndex = order++;
            }
            _doubleCopyCheck.TabIndex = order++;
            _triggerField.TabIndex = order++;
            _followCheck.TabIndex = order++;
            _explainCheck.TabIndex = order++;
            _showUsageCheck.TabIndex = order++;
            _hotkeyField.TabIndex = order++;
            _sourceFontDropDown.TabIndex = order++;
            _sourceSizeDropDown.TabIndex = order++;
            _resultFontDropDown.TabIndex = order++;
            _resultSizeDropDown.TabIndex = order++;
            for (int i = 0; i < ThemeCodes.Length; i++)
            {
                ThemeButton button;
                if (_themeChips.TryGetValue(ThemeCodes[i], out button)) button.TabIndex = order++;
            }
            _autoStartCheck.TabIndex = order++;
            _checkUpdatesCheck.TabIndex = order++;
            _checkUpdatesButton.TabIndex = order++;
        }

        private int ChipWidth(string text)
        {
            Size size;
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
            {
                size = TextRenderer.MeasureText(g, text, _chipFont, new Size(int.MaxValue, int.MaxValue), Drawing.SingleLine);
            }
            return size.Width + Dpi.S(22);
        }

        private void AddTargetChips()
        {
            int x = Dpi.S(ChipsX);
            int y = Dpi.S(ChipsY);
            int height = Dpi.S(ChipsH);
            int gap = Dpi.S(6);
            for (int i = 0; i < Languages.All.Length; i++)
            {
                LanguageOption option = Languages.All[i];
                ThemeButton button = CreateChip(option.Chip, option.Name);
                button.Selected = option.Code == _target;
                string code = option.Code;
                button.Click += delegate
                {
                    _target = code;
                    RefreshTargetChips();
                    ClearFooterError();
                };
                button.Bounds = new Rectangle(x, y, ChipWidth(option.Chip), height);
                _contentPanel.Controls.Add(button);
                _targetChips[option.Code] = button;
                _tips.SetToolTip(button, option.Code == "auto" ? "中文 → English，其他语言 → 简体中文" : "始终翻译为" + option.Name);
                x += button.Width + gap;
            }
        }

        private void AddThemeChips()
        {
            int x = Dpi.S(ChipsX);
            int y = Dpi.S(ThemeY);
            int height = Dpi.S(ChipsH);
            int gap = Dpi.S(6);
            for (int i = 0; i < ThemeCodes.Length; i++)
            {
                string code = ThemeCodes[i];
                string label = ThemeLabels[i];
                ThemeButton button = CreateChip(label, label);
                button.Selected = code == _themeMode;
                button.Click += delegate
                {
                    _themeMode = code;
                    RefreshThemeChips();
                    ClearFooterError();
                };
                button.Bounds = new Rectangle(x, y, ChipWidth(label), height);
                _contentPanel.Controls.Add(button);
                _themeChips[code] = button;
                x += button.Width + gap;
            }
        }

        private ThemeButton CreateChip(string text, string accessibleName)
        {
            ThemeButton button = new ThemeButton(Palette, Palette.Window, ButtonKind.Ghost);
            button.Text = text;
            button.AccessibleName = accessibleName;
            button.Font = _chipFont;
            button.CornerRadius = 16f;
            button.TabStop = true;
            return button;
        }

        private ThemeDropDown CreateDropDown(string accessibleName, string[] items, string selected,
            int x, int y, int w, int h, string toolTip)
        {
            ThemeDropDown field = new ThemeDropDown(Palette, Palette.Window);
            field.AccessibleName = accessibleName;
            field.SetItems(items, selected);
            field.Bounds = ContentRect(x, y, w, h);
            field.SelectedIndexChanged += GeneralControlChanged;
            _contentPanel.Controls.Add(field);
            _tips.SetToolTip(field, toolTip);
            return field;
        }

        private void RefreshTargetChips()
        {
            for (int i = 0; i < Languages.All.Length; i++)
            {
                LanguageOption option = Languages.All[i];
                ThemeButton button;
                if (!_targetChips.TryGetValue(option.Code, out button)) continue;
                bool selected = option.Code == _target;
                button.Selected = selected;
                button.AccessibleName = option.Name + (selected ? "，已选中" : "");
            }
        }

        private void RefreshThemeChips()
        {
            for (int i = 0; i < ThemeCodes.Length; i++)
            {
                ThemeButton button;
                if (!_themeChips.TryGetValue(ThemeCodes[i], out button)) continue;
                bool selected = ThemeCodes[i] == _themeMode;
                button.Selected = selected;
                button.AccessibleName = ThemeLabels[i] + (selected ? "，已选中" : "");
            }
        }

        // 在光标所在显示器居中，窗口高度受工作区限制并由 _contentPanel 承担滚动。
        private void LayoutWindow()
        {
            int desiredHeight = _headerHeight + Dpi.S(ContentHLogical) + _footerHeight;
            Rectangle area = Screen.FromPoint(Cursor.Position).WorkingArea;
            int maxHeight = area.Height - Dpi.S(16);
            int minHeight = _headerHeight + _footerHeight + Dpi.S(120);
            if (maxHeight < minHeight) maxHeight = minHeight;
            int height = Math.Min(desiredHeight, maxHeight);
            _formWidth = Dpi.S(LogicalWidth);
            _footerHeight = Dpi.S(FooterHLogical);
            _headerHeight = Dpi.S(HeaderHLogical);
            _footerTop = height - _footerHeight;

            ClientSize = new Size(_formWidth, height);
            _contentPanel.SetBounds(Dpi.S(1), _headerHeight, _formWidth - Dpi.S(2), height - _headerHeight - _footerHeight);

            int closeSize = Dpi.S(32);
            _closeButton.SetBounds(_formWidth - Dpi.S(XLeft) - closeSize, Dpi.S(18), closeSize, closeSize);

            int saveW = Dpi.S(104);
            int cancelW = Dpi.S(80);
            int buttonH = Dpi.S(38);
            int buttonY = _footerTop + (_footerHeight - buttonH) / 2;
            _saveButton.SetBounds(_formWidth - Dpi.S(XLeft) - saveW, buttonY, saveW, buttonH);
            _cancelButton.SetBounds(_saveButton.Left - Dpi.S(10) - cancelW, buttonY, cancelW, buttonH);

            int x = area.Left + Math.Max(0, (area.Width - _formWidth) / 2);
            int y = area.Top + Math.Max(0, (area.Height - height) / 2);
            Location = new Point(x, y);
        }

        private void ContentPanelPaint(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Palette.Window);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int offsetX = _contentPanel.AutoScrollPosition.X;
            int offsetY = _contentPanel.AutoScrollPosition.Y;

            DrawSection(g, Dpi.S(Sec1Y) + offsetY, "AI 翻译", offsetX);
            DrawLabel(g, Dpi.S(XLeft) + offsetX, Dpi.S(ApiLabelY) + offsetY, "API Key", _labelFont, Palette.TextSecondary);
            DrawLabel(g, Dpi.S(XLeft) + offsetX, Dpi.S(UrlLabelY) + offsetY, "API 地址", _labelFont, Palette.TextSecondary);
            DrawLabel(g, Dpi.S(ModelX) + offsetX, Dpi.S(UrlLabelY) + offsetY, "模型", _labelFont, Palette.TextSecondary);

            if (!string.IsNullOrEmpty(_testStatus))
            {
                Rectangle statusRect = new Rectangle(Dpi.S(TestStatusX) + offsetX, Dpi.S(TestStatusY) + offsetY, Dpi.S(TestStatusW), Dpi.S(18));
                Color color = Palette.TextMuted;
                if (_testStatusKind == 2) color = Palette.Success;
                else if (_testStatusKind == 3) color = Palette.Danger;
                TextRenderer.DrawText(g, _testStatus, _statusFont, statusRect, color,
                    Drawing.SingleLine | TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            }

            DrawSection(g, Dpi.S(Sec2Y) + offsetY, "翻译", offsetX);
            DrawLabel(g, Dpi.S(XLeft) + offsetX, Dpi.S(ChipsY) + offsetY, "目标语言", _labelFont, Palette.TextSecondary, ChipsH);
            DrawLabel(g, Dpi.S(XLeft) + offsetX, Dpi.S(HotkeyY) + offsetY, "全局快捷键", _labelFont, Palette.TextSecondary, HotkeyH);
            Rectangle hintRect = new Rectangle(Dpi.S(HotkeyHintX) + offsetX, Dpi.S(HotkeyHintY) + offsetY, Dpi.S(HotkeyHintW), Dpi.S(HotkeyHintH));
            TextRenderer.DrawText(g, "点击后按下组合键\nBackspace 清除", _hintFont, hintRect, Palette.TextMuted,
                Drawing.Wrapped | TextFormatFlags.EndEllipsis);

            DrawSection(g, Dpi.S(Sec3Y) + offsetY, "字体", offsetX);
            DrawLabel(g, Dpi.S(XLeft) + offsetX, Dpi.S(FontRow1Y) + offsetY, "原文", _labelFont, Palette.TextSecondary, FontRowH);
            DrawLabel(g, Dpi.S(FontSizeLabelX) + offsetX, Dpi.S(FontRow1Y) + offsetY, "字号", _labelFont, Palette.TextSecondary, FontRowH);
            DrawLabel(g, Dpi.S(XLeft) + offsetX, Dpi.S(FontRow2Y) + offsetY, "译文", _labelFont, Palette.TextSecondary, FontRowH);
            DrawLabel(g, Dpi.S(FontSizeLabelX) + offsetX, Dpi.S(FontRow2Y) + offsetY, "字号", _labelFont, Palette.TextSecondary, FontRowH);

            DrawSection(g, Dpi.S(Sec4Y) + offsetY, "外观与启动", offsetX);
            DrawLabel(g, Dpi.S(XLeft) + offsetX, Dpi.S(ThemeY) + offsetY, "主题", _labelFont, Palette.TextSecondary, ChipsH);
            if (!string.IsNullOrEmpty(_updateHintText))
            {
                Size hintSize = Drawing.Measure(g, _updateHintText, _statusFont);
                int hintW = Math.Min(Dpi.S(CheckUpdatesButtonW), hintSize.Width + Dpi.S(16));
                int hintH = Dpi.S(UpdateHintHeight);
                int hintX = Dpi.S(CheckUpdatesButtonX) + (Dpi.S(CheckUpdatesButtonW) - hintW) / 2 + offsetX;
                int hintY = Dpi.S(CheckUpdatesButtonY - 22) + offsetY;
                RectangleF updateHintRect = new RectangleF(hintX, hintY, hintW, hintH);
                Drawing.FillRound(g, Palette.SuccessSoft, updateHintRect, Dpi.SF(10f));
                TextRenderer.DrawText(g, _updateHintText, _statusFont, Rectangle.Round(updateHintRect), Palette.Success,
                    Drawing.SingleLine | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }

            Rectangle infoRect = new Rectangle(Dpi.S(XLeft) + offsetX, Dpi.S(InfoY) + offsetY, Dpi.S(ContentWidth), Dpi.S(InfoH));
            TextRenderer.DrawText(g, "翻译由 DeepSeek 提供。API Key 仅在本机加密保存。", _infoFont, infoRect, Palette.TextMuted,
                Drawing.SingleLine | TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }

        private void DrawSection(Graphics g, int logicalTopPlusOffset, string text, int offsetX)
        {
            // 传入的纵坐标已换算为物理像素并叠加 AutoScrollPosition，此处只做水平缩放。
            int x = Dpi.S(XLeft) + offsetX;
            int barWidth = Dpi.S(3);
            int barHeight = Dpi.S(13);
            int barY = logicalTopPlusOffset + Dpi.S(2);
            Drawing.FillRound(g, Palette.AccentStart, new RectangleF(x, barY, barWidth, barHeight), Dpi.SF(1.5f));
            Rectangle textRect = new Rectangle(x + Dpi.S(11), logicalTopPlusOffset, Dpi.S(360), Dpi.S(18));
            TextRenderer.DrawText(g, text, _sectionFont, textRect, Palette.AccentInk,
                Drawing.SingleLine | TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
        }

        private void DrawLabel(Graphics g, int x, int y, string text, Font font, Color color)
        {
            Rectangle rect = new Rectangle(x, y, Dpi.S(300), font.Height);
            TextRenderer.DrawText(g, text, font, rect, color, Drawing.SingleLine | TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
        }

        private void DrawLabel(Graphics g, int x, int y, string text, Font font, Color color, int logicalHeight)
        {
            Rectangle rect = new Rectangle(x, y, Dpi.S(90), Dpi.S(logicalHeight));
            TextRenderer.DrawText(g, text, font, rect, color, Drawing.SingleLine | TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Palette.Window);

            // 顶部标题区
            int markSize = Dpi.S(28);
            int markX = Dpi.S(XLeft);
            int markY = Dpi.S(20);
            RectangleF markRect = new RectangleF(markX, markY, markSize, markSize);
            Drawing.FillRoundGradient(g, Palette.AccentStart, Palette.AccentEnd, markRect, Dpi.SF(8f));
            TextRenderer.DrawText(g, "译", _markFont, Rectangle.Round(markRect), Palette.AccentText,
                Drawing.SingleLine | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

            int textX = Dpi.S(XLeft + 38);
            Rectangle titleRect = new Rectangle(textX, Dpi.S(14), Dpi.S(380), Dpi.S(28));
            TextRenderer.DrawText(g, "中意设置", _titleFont, titleRect, Palette.Text,
                Drawing.SingleLine | TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
            Rectangle subtitleRect = new Rectangle(textX, Dpi.S(43), Dpi.S(420), Dpi.S(18));
            TextRenderer.DrawText(g, "选中文字，连按两次快捷键即可翻译", _subtitleFont, subtitleRect, Palette.TextMuted,
                Drawing.SingleLine | TextFormatFlags.Left | TextFormatFlags.VerticalCenter);

            // 底部操作区
            using (Pen linePen = new Pen(Palette.Border, Dpi.SF(1f)))
            {
                g.DrawLine(linePen, Dpi.S(1), _footerTop, _formWidth - Dpi.S(1), _footerTop);
            }
            int footerTextX = Dpi.S(XLeft);
            int footerTextRight = _cancelButton.Left - Dpi.S(12);
            if (footerTextRight > footerTextX)
            {
                Rectangle footerRect = new Rectangle(footerTextX, _footerTop, footerTextRight - footerTextX, _footerHeight);
                if (!string.IsNullOrEmpty(_footerError))
                {
                    TextRenderer.DrawText(g, _footerError, _footerErrorFont, footerRect, Palette.Danger,
                        Drawing.SingleLine | TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                }
                else
                {
                    TextRenderer.DrawText(g, "中意 " + Ui.Version, _footerFont, footerRect, Palette.TextMuted,
                        Drawing.SingleLine | TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                }
            }

            // 边框画在背景之上、子控件之下，使窗口侧边与底边的圆角边框始终可见。
            RectangleF borderRect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            Drawing.DrawRound(g, Palette.Border, borderRect, Dpi.SF(14f), Dpi.SF(1f));
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && e.Y < _headerHeight)
            {
                Chrome.BeginDrag(this);
                return;
            }
            base.OnMouseDown(e);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (_focusDone) return;
            _focusDone = true;
            if (_apiKeyField.Value.Length == 0)
            {
                _apiKeyField.FocusInput();
            }
            else
            {
                _apiKeyField.InnerTextBox.Focus();
                _apiKeyField.InnerTextBox.SelectionStart = _apiKeyField.Value.Length;
            }
        }

        private void ShowKeyClicked(object sender, EventArgs e)
        {
            _apiKeyField.Password = !_apiKeyField.Password;
            _showKeyButton.Text = _apiKeyField.Password ? "显示" : "隐藏";
            _showKeyButton.AccessibleName = _apiKeyField.Password ? "显示 API Key" : "隐藏 API Key";
        }

        private async void CheckUpdatesClicked(object sender, EventArgs e)
        {
            if (_checkUpdatesBusy || _closing || _checkUpdatesAction == null) return;
            _checkUpdatesBusy = true;
            ClearUpdateHint();
            CancellationTokenSource cts = new CancellationTokenSource();
            _updateCheckCts = cts;
            SetUpdateCheckBusy(true);
            try
            {
                await _checkUpdatesAction(this, cts.Token);
            }
            catch (Exception ex)
            {
                Diag.Warn("Manual update check callback failed: " + ex.Message);
            }
            finally
            {
                if (ReferenceEquals(_updateCheckCts, cts)) _updateCheckCts = null;
                try { cts.Dispose(); } catch { }
                _checkUpdatesBusy = false;
                if (!_closing && !IsDisposed) SetUpdateCheckBusy(false);
            }
        }

        private void SetUpdateCheckBusy(bool busy)
        {
            if (_checkUpdatesButton == null) return;
            _checkUpdatesButton.Enabled = !busy;
            _checkUpdatesButton.Text = busy ? "检查中…" : "检查更新";
            _checkUpdatesButton.AccessibleName = busy ? "正在检查更新" : "检查更新";
            _tips.SetToolTip(_checkUpdatesButton, busy ? "正在检查 GitHub 是否有新版本…" : "立即检查 GitHub 是否有新版本");
        }

        private void CancelUpdateCheck()
        {
            if (_updateCheckCts == null) return;
            try { _updateCheckCts.Cancel(); } catch { }
        }

        /// <summary>手动检查确认已是最新版时，在按钮上方显示绿色提示，3 秒后自动消失。</summary>
        internal void ShowUpToDateHint()
        {
            if (IsDisposed || _closing) return;
            _updateHintText = "已是最新版";
            if (_contentPanel != null) _contentPanel.Invalidate();
            _updateHintTimer.Stop();
            _updateHintTimer.Start();
        }

        private void ClearUpdateHint()
        {
            if (_updateHintTimer != null) _updateHintTimer.Stop();
            if (_updateHintText.Length == 0) return;
            _updateHintText = string.Empty;
            if (_contentPanel != null) _contentPanel.Invalidate();
        }

        private void UpdateHintTimerTick(object sender, EventArgs e)
        {
            ClearUpdateHint();
        }

        private void ConnectionFieldChanged(object sender, EventArgs e)
        {
            if (_testing) CancelTest();
            ClearTestStatus();
            ClearFooterError();
        }

        private void GeneralControlChanged(object sender, EventArgs e)
        {
            ClearFooterError();
            if (_testing) CancelTest();
        }

        private void HotkeyChanged(object sender, EventArgs e)
        {
            ClearFooterError();
            if (_testing) CancelTest();
        }

        private void ClearFooterError()
        {
            if (_footerError.Length == 0) return;
            _footerError = string.Empty;
            if (_saveButton != null) _tips.SetToolTip(_saveButton, string.Empty);
            Invalidate();
        }

        private void SetFooterError(string message)
        {
            _footerError = message ?? "操作失败。";
            _tips.SetToolTip(_saveButton, _footerError);
            Invalidate();
        }

        private void SetTestStatus(string text, int kind)
        {
            _testStatus = text ?? string.Empty;
            _testStatusKind = kind;
            if (_contentPanel != null) _contentPanel.Invalidate();
        }

        private void ClearTestStatus()
        {
            if (_testStatus.Length == 0 && _testStatusKind == 0) return;
            _testStatus = string.Empty;
            _testStatusKind = 0;
            _tips.SetToolTip(_testButton, "使用当前填写的 API Key 测试连接");
            if (_contentPanel != null) _contentPanel.Invalidate();
        }

        private void CancelTest()
        {
            if (_testCts != null)
            {
                try { _testCts.Cancel(); } catch { }
                _testCts = null;
            }
            if (_testing)
            {
                _testing = false;
                _testButton.Enabled = true;
                _testButton.Text = "测试连接";
                _testButton.AccessibleName = "测试连接";
            }
        }

        // 用当前填写的 Key/地址/模型发一次最小请求；修改任一连接字段都会取消进行中的测试。
        private async void TestClicked(object sender, EventArgs e)
        {
            if (_testing) return;
            string key = _apiKeyField.Value.Trim();
            string baseUrl = _baseUrlField.Value.Trim();
            string model = _modelField.Value.Trim();
            if (key.Length == 0)
            {
                SetTestStatus("请先填写 API Key", 3);
                _apiKeyField.FocusInput();
                return;
            }
            try
            {
                DeepSeekClient.NormalizeBaseUrl(baseUrl);
            }
            catch (TranslationException ex)
            {
                SetTestStatus("连接失败：" + ex.Message, 3);
                _tips.SetToolTip(_testButton, ex.Message);
                _baseUrlField.FocusInput();
                return;
            }
            if (model.Length == 0)
            {
                SetTestStatus("请先填写模型名称", 3);
                _modelField.FocusInput();
                return;
            }

            AppSettings testSettings = _initial.Clone();
            testSettings.ApiKey = key;
            testSettings.BaseUrl = baseUrl;
            testSettings.Model = model;
            DeepSeekClient client = new DeepSeekClient(testSettings);

            if (_testCts != null)
            {
                try { _testCts.Cancel(); } catch { }
                _testCts = null;
            }
            CancellationTokenSource cts = new CancellationTokenSource();
            _testCts = cts;
            _testing = true;
            _testButton.Enabled = false;
            _testButton.Text = "测试中…";
            _testButton.AccessibleName = "测试连接中";
            _tips.SetToolTip(_testButton, "正在测试连接…");
            SetTestStatus("正在连接…", 1);

            bool success = false;
            string error = null;
            try
            {
                await client.TestConnectionAsync(cts.Token);
                success = true;
            }
            catch (OperationCanceledException)
            {
                error = null;
            }
            catch (TranslationException ex)
            {
                error = ex.Message;
            }
            catch (Exception ex)
            {
                error = "测试失败：" + ex.Message;
            }

            if (_closing || IsDisposed) return;
            if (!ReferenceEquals(cts, _testCts)) return;
            _testCts = null;
            _testing = false;
            _testButton.Enabled = true;
            _testButton.Text = "测试连接";
            _testButton.AccessibleName = "测试连接";
            if (success)
            {
                SetTestStatus("连接正常", 2);
                _tips.SetToolTip(_testButton, "连接正常");
            }
            else if (error != null)
            {
                SetTestStatus("连接失败：" + error, 3);
                _tips.SetToolTip(_testButton, "连接失败：" + error);
            }
            else
            {
                SetTestStatus(string.Empty, 0);
                _tips.SetToolTip(_testButton, "测试已取消");
            }
        }

        // 校验所有输入后交由 TrayApp.ApplySettings 原子应用；失败时留在窗内并显示页脚错误。
        private void SaveClicked(object sender, EventArgs e)
        {
            if (_closing) return;
            ClearFooterError();
            string key = _apiKeyField.Value.Trim();
            if (key.Length == 0)
            {
                SetFooterError("请填写 API Key");
                _apiKeyField.FocusInput();
                return;
            }
            string baseUrl = _baseUrlField.Value.Trim();
            try
            {
                DeepSeekClient.NormalizeBaseUrl(baseUrl);
            }
            catch (TranslationException)
            {
                SetFooterError("API 地址格式不正确");
                _baseUrlField.FocusInput();
                return;
            }
            string model = _modelField.Value.Trim();
            if (model.Length == 0)
            {
                SetFooterError("请填写模型名称");
                _modelField.FocusInput();
                return;
            }
            string hotkey = _hotkeyField.Value;
            HotkeySpec globalSpec = null;
            if (hotkey.Length > 0)
            {
                if (!HotkeySpec.TryParse(hotkey, out globalSpec))
                {
                    SetFooterError("快捷键格式不正确");
                    _hotkeyField.Focus();
                    return;
                }
            }
            string trigger = _triggerField.Value;
            if (trigger.Length == 0)
            {
                if (_doubleCopyCheck.Checked)
                {
                    SetFooterError("请设置连按两次触发的快捷键");
                    _triggerField.Focus();
                    return;
                }
                trigger = "Ctrl+C";
            }
            HotkeySpec triggerSpec;
            if (!HotkeySpec.TryParse(trigger, out triggerSpec))
            {
                SetFooterError("连按两次触发的快捷键格式不正确");
                _triggerField.Focus();
                return;
            }
            if (_doubleCopyCheck.Checked && globalSpec != null &&
                string.Equals(globalSpec.Text, triggerSpec.Text, StringComparison.OrdinalIgnoreCase))
            {
                SetFooterError("连按两次的快捷键不能与全局快捷键相同");
                _triggerField.Focus();
                return;
            }

            if (_testing) CancelTest();
            AppSettings next = _initial.Clone();
            next.ApiKey = key;
            next.BaseUrl = baseUrl;
            next.Model = model;
            next.Target = _target;
            next.DoubleCopy = _doubleCopyCheck.Checked;
            next.TriggerHotkey = triggerSpec.Text;
            next.FollowSelection = _followCheck.Checked;
            next.ExplainSelection = _explainCheck.Checked;
            next.ShowUsage = _showUsageCheck.Checked;
            next.Hotkey = hotkey;
            next.AutoStart = _autoStartCheck.Checked;
            next.CheckUpdates = _checkUpdatesCheck.Checked;
            next.Theme = _themeMode;
            next.SourceFontFamily = _sourceFontDropDown.SelectedItem;
            next.SourceFontSize = AppFonts.ParseSize(_sourceSizeDropDown.SelectedItem, AppFonts.DefaultSourceSize);
            next.ResultFontFamily = _resultFontDropDown.SelectedItem;
            next.ResultFontSize = AppFonts.ParseSize(_resultSizeDropDown.SelectedItem, AppFonts.DefaultResultSize);
            next.Normalize();

            string error = null;
            if (_applySettings != null)
            {
                try
                {
                    error = _applySettings(next);
                }
                catch (Exception ex)
                {
                    error = "保存失败：" + ex.Message;
                }
            }
            if (!string.IsNullOrEmpty(error))
            {
                SetFooterError(error);
                return;
            }
            Close();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            _closing = true;
            CancelTest();
            CancelUpdateCheck();
            if (_updateHintTimer != null) _updateHintTimer.Stop();
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                CancelTest();
                CancelUpdateCheck();
                if (_updateHintTimer != null)
                {
                    _updateHintTimer.Stop();
                    _updateHintTimer.Dispose();
                }
                try { _tips.Dispose(); } catch { }
            }
            base.Dispose(disposing);
        }
    }
}
