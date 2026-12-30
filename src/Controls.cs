// 无第三方依赖的自绘控件集：按钮、复选框、输入框、快捷键录入框与结果滚动条覆盖层。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Zhongyi
{
    /// <summary>Segoe MDL2 / Fluent Icons 的图标码点，避免依赖外部图片资源。</summary>
    internal static class Glyphs
    {
        public const string Settings = "\uE713";
        public const string Close = "\uE8BB";
        public const string Pin = "\uE718";
        public const string PinActive = "\uE77A";
        public const string Copy = "\uE8C8";
        public const string Check = "\uE73E";
        public const string Refresh = "\uE72C";
        public const string Error = "\uE783";
        public const string Info = "\uE946";
        public const string Globe = "\uE774";
        public const string Edit = "\uE70F";
    }

    internal enum ButtonKind
    {
        Primary,
        Secondary,
        Ghost,
        Subtle
    }

    internal sealed class BufferedPanel : Panel
    {
        public BufferedPanel()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
        }
    }

    /// <summary>自绘按钮：保留原生 Button 的键盘、点击与无障碍语义，只替换外观与悬停/按下反馈。</summary>
    internal sealed class ThemeButton : Button
    {
        private Palette _palette;
        private ButtonKind _kind = ButtonKind.Ghost;
        private string _glyph = string.Empty;
        private float _glyphSize = 14f;
        private bool _iconOnly;
        private bool _selected;
        private float _cornerRadius = 10f;
        private bool _hover;
        private bool _pressed;

        public ThemeButton(Palette palette, Color backdrop, ButtonKind kind)
        {
            _palette = palette;
            _kind = kind;
            BackColor = backdrop;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            UseVisualStyleBackColor = false;
            UseMnemonic = false;
            AutoSize = false;
            Cursor = Cursors.Hand;
            TabStop = true;
            Font = Ui.Body(13f);
            BackColor = backdrop;
        }

        public ButtonKind Kind
        {
            get { return _kind; }
            set { _kind = value; Invalidate(); }
        }

        public string Glyph
        {
            get { return _glyph; }
            set { _glyph = value ?? string.Empty; Invalidate(); }
        }

        public float GlyphSize
        {
            get { return _glyphSize; }
            set { _glyphSize = value; Invalidate(); }
        }

        public bool IconOnly
        {
            get { return _iconOnly; }
            set { _iconOnly = value; Invalidate(); }
        }

        public bool Selected
        {
            get { return _selected; }
            set
            {
                if (_selected != value)
                {
                    _selected = value;
                    Invalidate();
                }
            }
        }

        public float CornerRadius
        {
            get { return _cornerRadius; }
            set { _cornerRadius = value; Invalidate(); }
        }

        public void ApplyPalette(Palette palette, Color backdrop)
        {
            _palette = palette;
            BackColor = backdrop;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);

            float radius = _cornerRadius <= 0f ? Height / 2f : Dpi.SF(_cornerRadius);
            if (radius > Height / 2f) radius = Height / 2f;
            RectangleF rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            Color textColor = _palette.TextSecondary;
            bool fillGradient = false;
            bool fillSolid = false;
            Color fill = Color.Empty;
            Color border = Color.Empty;
            bool drawBorder = false;

            if (_kind == ButtonKind.Primary)
            {
                if (!Enabled)
                {
                    fill = _palette.SurfaceAlt;
                    fillSolid = true;
                    textColor = _palette.TextMuted;
                    border = _palette.Border;
                    drawBorder = true;
                }
                else
                {
                    fillGradient = true;
                    textColor = _palette.AccentText;
                    float amount = _pressed ? -0.10f : (_hover ? 0.12f : 0f);
                    fill = Color.Empty;
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    using (GraphicsPath path = Drawing.RoundRect(rect, radius))
                    using (LinearGradientBrush brush = new LinearGradientBrush(rect,
                        ShiftColor(_palette.AccentStart, amount), ShiftColor(_palette.AccentEnd, amount), LinearGradientMode.Horizontal))
                    {
                        g.FillPath(brush, path);
                    }
                }
            }
            else if (_kind == ButtonKind.Secondary)
            {
                if (!Enabled)
                {
                    fill = _palette.SurfaceAlt;
                    textColor = _palette.TextMuted;
                    border = _palette.Border;
                }
                else
                {
                    fill = _pressed ? _palette.SurfaceHover : (_hover ? Drawing.Blend(_palette.SurfaceAlt, _palette.SurfaceHover, 0.75f) : _palette.SurfaceAlt);
                    textColor = _palette.Text;
                    border = _hover ? _palette.BorderStrong : _palette.Border;
                }
                fillSolid = true;
                drawBorder = true;
            }
            else if (_kind == ButtonKind.Subtle)
            {
                // 低调的次级操作按钮（例如原文卡片上的「复制原文」小图标）。
                if (!Enabled)
                {
                    fill = _palette.SurfaceAlt;
                    textColor = _palette.TextMuted;
                    border = _palette.Border;
                }
                else
                {
                    fill = _pressed
                        ? Drawing.Blend(_palette.SurfaceHover, _palette.BorderStrong, 0.55f)
                        : (_hover ? Drawing.Blend(_palette.SurfaceHover, _palette.BorderStrong, 0.35f) : _palette.SurfaceHover);
                    textColor = _hover || _pressed ? _palette.Text : _palette.TextSecondary;
                    border = _hover || _pressed ? _palette.BorderStrong : _palette.Border;
                }
                fillSolid = true;
                drawBorder = true;
            }
            else
            {
                if (!Enabled)
                {
                    textColor = _palette.TextMuted;
                }
                else if (_selected)
                {
                    fill = _pressed ? Drawing.Blend(_palette.AccentSoft, _palette.AccentBorder, 0.20f) : _palette.AccentSoft;
                    fillSolid = true;
                    border = _palette.AccentBorder;
                    drawBorder = true;
                    textColor = _palette.AccentInk;
                }
                else if (_pressed)
                {
                    fill = Drawing.Blend(_palette.SurfaceHover, _palette.BorderStrong, 0.25f);
                    fillSolid = true;
                    textColor = _palette.Text;
                }
                else if (_hover)
                {
                    fill = _palette.SurfaceHover;
                    fillSolid = true;
                    textColor = _palette.Text;
                }
                else
                {
                    textColor = _palette.TextSecondary;
                }
            }

            if (fillGradient)
            {
                // 渐变背景已在上方绘制完毕
            }
            else if (fillSolid)
            {
                Drawing.FillRound(g, fill, rect, radius);
            }
            if (drawBorder)
            {
                Drawing.DrawRound(g, border, rect, radius, Dpi.SF(1f));
            }

            DrawContent(g, textColor);

            if (Focused && ShowFocusCues)
            {
                Color focusColor = _kind == ButtonKind.Primary && Enabled
                    ? Color.FromArgb(175, Color.White)
                    : _palette.AccentInk;
                RectangleF focusRect = new RectangleF(2.5f, 2.5f, Width - 5f, Height - 5f);
                float focusRadius = Math.Max(2f, radius - 2f);
                Drawing.DrawRound(g, focusColor, focusRect, focusRadius, Dpi.SF(1f));
            }
        }

        private static Color ShiftColor(Color color, float amount)
        {
            if (amount > 0f) return Drawing.Blend(color, Color.White, amount);
            if (amount < 0f) return Drawing.Blend(color, Color.Black, -amount);
            return color;
        }

        private void DrawContent(Graphics g, Color color)
        {
            Font textFont = Font;
            Font glyphFont = Ui.Icon(_glyphSize);
            int gap = Dpi.S(6);
            bool hasGlyph = !string.IsNullOrEmpty(_glyph);

            if (hasGlyph && _iconOnly)
            {
                TextRenderer.DrawText(g, _glyph, glyphFont, ClientRectangle, color,
                    Drawing.SingleLine | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                return;
            }

            if (!hasGlyph)
            {
                TextRenderer.DrawText(g, Text, textFont, ClientRectangle, color,
                    Drawing.SingleLine | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                return;
            }

            Size glyphSize = Drawing.Measure(g, _glyph, glyphFont);
            Size textSize = Drawing.Measure(g, Text, textFont);
            int totalWidth = glyphSize.Width + (string.IsNullOrEmpty(Text) ? 0 : gap + textSize.Width);
            int x = (Width - totalWidth) / 2;
            Rectangle glyphRect = new Rectangle(x, 0, glyphSize.Width, Height);
            TextRenderer.DrawText(g, _glyph, glyphFont, glyphRect, color,
                Drawing.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
            if (!string.IsNullOrEmpty(Text))
            {
                Rectangle textRect = new Rectangle(x + glyphSize.Width + gap, 0, textSize.Width, Height);
                TextRenderer.DrawText(g, Text, textFont, textRect, color,
                    Drawing.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
            }
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            _hover = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hover = false;
            _pressed = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs mevent)
        {
            if (mevent.Button == MouseButtons.Left)
            {
                _pressed = true;
                Invalidate();
            }
            base.OnMouseDown(mevent);
        }

        protected override void OnMouseUp(MouseEventArgs mevent)
        {
            _pressed = false;
            Invalidate();
            base.OnMouseUp(mevent);
        }

        protected override void OnKeyDown(KeyEventArgs kevent)
        {
            if (kevent.KeyCode == Keys.Space)
            {
                _pressed = true;
                Invalidate();
            }
            base.OnKeyDown(kevent);
        }

        protected override void OnKeyUp(KeyEventArgs kevent)
        {
            if (kevent.KeyCode == Keys.Space)
            {
                _pressed = false;
                Invalidate();
            }
            base.OnKeyUp(kevent);
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            _hover = false;
            _pressed = false;
            Invalidate();
            base.OnEnabledChanged(e);
        }

        protected override void OnGotFocus(EventArgs e)
        {
            Invalidate();
            base.OnGotFocus(e);
        }

        protected override void OnLostFocus(EventArgs e)
        {
            Invalidate();
            base.OnLostFocus(e);
        }
    }

    internal sealed class ThemedCheckBox : CheckBox
    {
        private Palette _palette;
        private bool _hover;

        public ThemedCheckBox(Palette palette, Color backdrop, string text)
        {
            _palette = palette;
            Text = text;
            BackColor = backdrop;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            AutoSize = false;
            UseMnemonic = false;
            Cursor = Cursors.Hand;
            Font = Ui.Body(13f);
            TabStop = true;
        }

        public void ApplyPalette(Palette palette, Color backdrop)
        {
            _palette = palette;
            BackColor = backdrop;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs pevent)
        {
            Graphics g = pevent.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);

            int box = Dpi.S(18);
            int y = (Height - box) / 2;
            RectangleF boxRect = new RectangleF(0.5f, y + 0.5f, box - 1f, box - 1f);
            float radius = Dpi.SF(5f);
            Color border;
            Color fill;
            if (!Enabled)
            {
                fill = _palette.SurfaceAlt;
                border = _palette.Border;
            }
            else if (Checked)
            {
                fill = _palette.AccentStart;
                border = _palette.AccentStart;
            }
            else
            {
                fill = _palette.SurfaceAlt;
                border = (Focused || _hover) ? _palette.AccentInk : _palette.BorderStrong;
            }
            Drawing.FillRound(g, fill, boxRect, radius);
            Drawing.DrawRound(g, border, boxRect, radius, Dpi.SF(1.2f));

            if (Checked)
            {
                Color checkColor = Enabled ? _palette.AccentText : _palette.TextMuted;
                float left = boxRect.X;
                float top = boxRect.Y;
                float width = boxRect.Width;
                float height = boxRect.Height;
                PointF[] points = new PointF[]
                {
                    new PointF(left + width * 0.23f, top + height * 0.52f),
                    new PointF(left + width * 0.43f, top + height * 0.71f),
                    new PointF(left + width * 0.78f, top + height * 0.31f)
                };
                using (Pen pen = new Pen(checkColor, Dpi.SF(2.1f)))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    pen.LineJoin = LineJoin.Round;
                    g.DrawLines(pen, points);
                }
            }

            if (!string.IsNullOrEmpty(Text))
            {
                int textX = box + Dpi.S(9);
                Rectangle textRect = new Rectangle(textX, 0, Math.Max(0, Width - textX), Height);
                Color textColor = Enabled ? _palette.Text : _palette.TextMuted;
                TextRenderer.DrawText(g, Text, Font, textRect, textColor,
                    Drawing.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
            }
        }

        protected override void OnCheckedChanged(EventArgs e)
        {
            Invalidate();
            base.OnCheckedChanged(e);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            _hover = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hover = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnGotFocus(EventArgs e)
        {
            Invalidate();
            base.OnGotFocus(e);
        }

        protected override void OnLostFocus(EventArgs e)
        {
            Invalidate();
            base.OnLostFocus(e);
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            Invalidate();
            base.OnEnabledChanged(e);
        }
    }

    /// <summary>圆角输入框：外框自绘，内部嵌一个无边框原生 TextBox 以保留输入法与编辑能力。</summary>
    internal sealed class InputField : Control
    {
        private const int EM_SETCUEBANNER = 0x1501;
        private Palette _palette;
        private readonly TextBox _box;
        private bool _hover;
        private bool _focused;
        private bool _password;
        private string _placeholder = string.Empty;

        public event EventHandler ValueChanged;

        public InputField(Palette palette, Color backdrop)
        {
            _palette = palette;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = backdrop;
            TabStop = false;
            Font = Ui.Body(14f);
            Cursor = Cursors.IBeam;

            _box = new TextBox();
            _box.BorderStyle = BorderStyle.None;
            _box.AutoSize = false;
            _box.Font = Font;
            _box.BackColor = palette.SurfaceAlt;
            _box.ForeColor = palette.Text;
            _box.TabStop = true;
            _box.ShortcutsEnabled = true;
            _box.TextChanged += BoxTextChanged;
            _box.Enter += BoxEnter;
            _box.Leave += BoxLeave;
            _box.MouseEnter += BoxMouseEnter;
            _box.MouseLeave += BoxMouseLeave;
            _box.HandleCreated += BoxHandleCreated;
            Controls.Add(_box);
        }

        public string Value
        {
            get { return _box.Text; }
            set { _box.Text = value ?? string.Empty; }
        }

        public string Placeholder
        {
            get { return _placeholder; }
            set
            {
                _placeholder = value ?? string.Empty;
                UpdateCue();
            }
        }

        public bool Password
        {
            get { return _password; }
            set
            {
                _password = value;
                _box.UseSystemPasswordChar = false;
                _box.PasswordChar = value ? '\u25CF' : '\0';
            }
        }

        public TextBox InnerTextBox { get { return _box; } }

        public void SetAccessibleName(string name)
        {
            AccessibleName = name;
            _box.AccessibleName = name;
        }

        public void FocusInput()
        {
            _box.Focus();
            _box.SelectAll();
        }

        public void SelectAll()
        {
            _box.SelectAll();
        }

        public void ApplyPalette(Palette palette)
        {
            _palette = palette;
            _box.BackColor = palette.SurfaceAlt;
            _box.ForeColor = palette.Text;
            Invalidate();
        }

        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            if (_box != null)
            {
                _box.Font = Font;
                LayoutBox();
            }
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            if (_box != null) _box.Enabled = Enabled;
            Invalidate();
            base.OnEnabledChanged(e);
        }

        protected override void OnLayout(LayoutEventArgs levent)
        {
            base.OnLayout(levent);
            LayoutBox();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            LayoutBox();
        }

        private void LayoutBox()
        {
            if (_box == null) return;
            int padX = Dpi.S(12);
            int boxHeight = Math.Min(Dpi.S(26), Math.Max(1, Height - Dpi.S(10)));
            int y = (Height - boxHeight) / 2;
            int width = Math.Max(1, Width - padX * 2);
            if (_box.Bounds != new Rectangle(padX, y, width, boxHeight))
            {
                _box.SetBounds(padX, y, width, boxHeight);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);
            float radius = Dpi.SF(10f);
            RectangleF rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            Color fill = _palette.SurfaceAlt;
            if (!Enabled) fill = _palette.Window;
            Drawing.FillRound(g, fill, rect, radius);
            Color border = _palette.Border;
            if (!Enabled) border = _palette.Border;
            else if (_focused) border = _palette.AccentInk;
            else if (_hover) border = _palette.BorderStrong;
            Drawing.DrawRound(g, border, rect, radius, _focused ? Dpi.SF(1.5f) : Dpi.SF(1f));
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            _box.Focus();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            _hover = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            UpdateHover();
            base.OnMouseLeave(e);
        }

        private void BoxMouseEnter(object sender, EventArgs e)
        {
            _hover = true;
            Invalidate();
        }

        private void BoxMouseLeave(object sender, EventArgs e)
        {
            UpdateHover();
        }

        private void UpdateHover()
        {
            Point cursor = PointToClient(Cursor.Position);
            _hover = ClientRectangle.Contains(cursor);
            Invalidate();
        }

        private void BoxEnter(object sender, EventArgs e)
        {
            _focused = true;
            Invalidate();
        }

        private void BoxLeave(object sender, EventArgs e)
        {
            _focused = false;
            Invalidate();
        }

        private void BoxTextChanged(object sender, EventArgs e)
        {
            if (ValueChanged != null) ValueChanged(this, EventArgs.Empty);
        }

        private void BoxHandleCreated(object sender, EventArgs e)
        {
            UpdateCue();
        }

        // 用 EM_SETCUEBANNER 设置系统占位提示文字，wParam=1 表示即使失焦也保持显示。
        private void UpdateCue()
        {
            if (_box == null || !_box.IsHandleCreated) return;
            Native.SendMessage(_box.Handle, EM_SETCUEBANNER, (IntPtr)1, _placeholder);
        }
    }

    /// <summary>快捷键录入框：聚焦后直接截获按键组合，Backspace/Delete 清空。</summary>
    internal sealed class HotkeyField : Control
    {
        private Palette _palette;
        private string _value = string.Empty;
        private bool _hover;
        private bool _focused;

        public event EventHandler HotkeyChanged;

        public HotkeyField(Palette palette, Color backdrop)
        {
            _palette = palette;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor | ControlStyles.Selectable, true);
            BackColor = backdrop;
            TabStop = true;
            Font = Ui.Body(13f);
            Cursor = Cursors.Hand;
            ImeMode = ImeMode.Disable;
            AccessibleName = "全局快捷键";
        }

        public string Value
        {
            get { return _value; }
            set
            {
                string normalized = string.Empty;
                if (!string.IsNullOrEmpty(value))
                {
                    HotkeySpec spec;
                    if (HotkeySpec.TryParse(value, out spec)) normalized = spec.Text;
                }
                if (_value != normalized)
                {
                    _value = normalized;
                    Text = normalized;
                    AccessibleDescription = normalized.Length == 0 ? "未设置" : normalized;
                    Invalidate();
                    if (HotkeyChanged != null) HotkeyChanged(this, EventArgs.Empty);
                }
            }
        }

        public void ApplyPalette(Palette palette, Color backdrop)
        {
            _palette = palette;
            BackColor = backdrop;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);
            RectangleF rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            float radius = Dpi.SF(10f);
            Drawing.FillRound(g, _palette.SurfaceAlt, rect, radius);
            Color border = _palette.Border;
            if (_focused) border = _palette.AccentInk;
            else if (_hover) border = _palette.BorderStrong;
            Drawing.DrawRound(g, border, rect, radius, _focused ? Dpi.SF(1.5f) : Dpi.SF(1f));

            string display;
            Color color;
            if (_value.Length > 0)
            {
                display = _value;
                color = _palette.Text;
            }
            else
            {
                display = _focused ? "请按下组合键…" : "未设置";
                color = _palette.TextMuted;
            }
            Rectangle textRect = new Rectangle(Dpi.S(12), 0, Math.Max(0, Width - Dpi.S(24)), Height);
            TextRenderer.DrawText(g, display, Font, textRect, color,
                Drawing.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        }

        // 同时结合 keyData 与 Control.ModifierKeys，避免某些组合键被系统菜单吞掉修饰键状态。
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            Keys code = keyData & Keys.KeyCode;
            Keys mods = keyData & (Keys.Control | Keys.Alt | Keys.Shift);
            mods |= (Control.ModifierKeys & (Keys.Control | Keys.Alt | Keys.Shift));

            if (code == Keys.Back || code == Keys.Delete)
            {
                Value = string.Empty;
                return true;
            }

            if (HotkeySpec.IsSupportedKey(code))
            {
                if (mods != Keys.None)
                {
                    HotkeySpec spec = HotkeySpec.FromKeys(mods, code);
                    if (spec != null) Value = spec.Text;
                }
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            base.OnMouseDown(e);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            _hover = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hover = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnGotFocus(EventArgs e)
        {
            _focused = true;
            Invalidate();
            base.OnGotFocus(e);
        }

        protected override void OnLostFocus(EventArgs e)
        {
            _focused = false;
            Invalidate();
            base.OnLostFocus(e);
        }
    }

    /// <summary>
    /// 自绘下拉选择框：外观与 InputField 一致，点击或按 Enter/空格打开跟随主题的菜单。
    /// 用于设置页的字体和字号选择。
    /// </summary>
    internal sealed class ThemeDropDown : Control
    {
        private Palette _palette;
        private readonly List<string> _items = new List<string>();
        private int _selectedIndex = -1;
        private bool _hover;
        private bool _opened;
        private ContextMenuStrip _menu;

        public event EventHandler SelectedIndexChanged;

        public ThemeDropDown(Palette palette, Color backdrop)
        {
            _palette = palette;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor | ControlStyles.Selectable, true);
            BackColor = backdrop;
            TabStop = true;
            Font = Ui.Body(12.5f);
            Cursor = Cursors.Hand;
            AccessibleRole = AccessibleRole.ComboBox;
            AccessibleDefaultActionDescription = "打开选项";
        }

        public string[] Items
        {
            get { return _items.ToArray(); }
        }

        public string SelectedItem
        {
            get { return _selectedIndex >= 0 && _selectedIndex < _items.Count ? _items[_selectedIndex] : string.Empty; }
        }

        public int SelectedIndex
        {
            get { return _selectedIndex; }
            set { SetSelectedIndex(value, true); }
        }

        public void SetItems(string[] items, string selected)
        {
            _items.Clear();
            if (items != null)
            {
                for (int i = 0; i < items.Length; i++)
                {
                    if (items[i] != null) _items.Add(items[i]);
                }
            }
            int index = -1;
            if (!string.IsNullOrEmpty(selected))
            {
                for (int i = 0; i < _items.Count; i++)
                {
                    if (string.Equals(_items[i], selected, StringComparison.OrdinalIgnoreCase)) { index = i; break; }
                }
            }
            if (index < 0 && _items.Count > 0) index = 0;
            _selectedIndex = index;
            UpdateAccessibleValue();
            Invalidate();
        }

        private void SetSelectedIndex(int index, bool notify)
        {
            if (index < 0 || index >= _items.Count) return;
            if (_selectedIndex == index)
            {
                UpdateAccessibleValue();
                return;
            }
            _selectedIndex = index;
            UpdateAccessibleValue();
            Invalidate();
            if (notify && SelectedIndexChanged != null) SelectedIndexChanged(this, EventArgs.Empty);
        }

        private void UpdateAccessibleValue()
        {
            string value = SelectedItem;
            AccessibleDescription = value;
            Text = value;
        }

        public void ApplyPalette(Palette palette, Color backdrop)
        {
            _palette = palette;
            BackColor = backdrop;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);
            RectangleF rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            float radius = Dpi.SF(10f);
            Color fill = Enabled ? _palette.SurfaceAlt : _palette.Window;
            Drawing.FillRound(g, fill, rect, radius);
            Color border = _palette.Border;
            bool active = Enabled && (Focused || _opened);
            if (active) border = _palette.AccentInk;
            else if (Enabled && _hover) border = _palette.BorderStrong;
            Drawing.DrawRound(g, border, rect, radius, active ? Dpi.SF(1.5f) : Dpi.SF(1f));

            int textLeft = Dpi.S(12);
            int textRight = Math.Max(textLeft, Width - Dpi.S(30));
            Rectangle textRect = new Rectangle(textLeft, 0, textRight - textLeft, Height);
            Color textColor = Enabled ? _palette.Text : _palette.TextMuted;
            TextRenderer.DrawText(g, SelectedItem, Font, textRect, textColor,
                Drawing.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);

            // 手绘向下的小箭头，避免依赖特定图标字体是否安装。
            float cx = Width - Dpi.S(16);
            float cy = Height / 2f;
            float spread = Dpi.SF(3.5f);
            float drop = Dpi.SF(2f);
            using (Pen pen = new Pen(active ? _palette.AccentInk : _palette.TextMuted, Dpi.SF(1.5f)))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawLines(pen, new PointF[]
                {
                    new PointF(cx - spread, cy - drop),
                    new PointF(cx, cy + drop),
                    new PointF(cx + spread, cy - drop)
                });
            }
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            _hover = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hover = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && Enabled)
            {
                Focus();
                ShowMenu();
            }
            base.OnMouseDown(e);
        }

        protected override void OnGotFocus(EventArgs e)
        {
            Invalidate();
            base.OnGotFocus(e);
        }

        protected override void OnLostFocus(EventArgs e)
        {
            Invalidate();
            base.OnLostFocus(e);
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            _hover = false;
            if (!Enabled && _menu != null) _menu.Close();
            Invalidate();
            base.OnEnabledChanged(e);
        }

        // 设置页的 Enter 默认会触发“保存”，这里在聚焦下拉框时截获 Enter/空格/方向键。
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (!Enabled || !Focused) return base.ProcessCmdKey(ref msg, keyData);
            Keys code = keyData & Keys.KeyCode;
            Keys mods = keyData & Keys.Modifiers;
            if (code == Keys.Down)
            {
                if ((mods & Keys.Alt) != 0) ShowMenu();
                else if (_menu == null) SetSelectedIndex(_selectedIndex + 1, true);
                return true;
            }
            if (code == Keys.Up)
            {
                if (_menu == null) SetSelectedIndex(_selectedIndex - 1, true);
                return true;
            }
            if (code == Keys.Enter || code == Keys.Space)
            {
                ShowMenu();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void ShowMenu()
        {
            if (!Enabled || _items.Count == 0 || _menu != null) return;
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Renderer = new ToolStripProfessionalRenderer(new ThemeColorTable(_palette));
            menu.ShowImageMargin = false;
            menu.ShowCheckMargin = false;
            menu.Font = Ui.Body(13f);
            menu.BackColor = _palette.Surface;
            menu.ForeColor = _palette.Text;
            menu.MinimumSize = new Size(Width, 0);
            for (int i = 0; i < _items.Count; i++)
            {
                int index = i;
                ToolStripMenuItem item = new ToolStripMenuItem(_items[index]);
                bool selected = index == _selectedIndex;
                item.ForeColor = selected ? _palette.AccentInk : _palette.Text;
                item.Font = Ui.Body(13f, selected ? FontStyle.Bold : FontStyle.Regular);
                item.Click += delegate
                {
                    SetSelectedIndex(index, true);
                    try { menu.Close(); } catch { }
                };
                menu.Items.Add(item);
            }
            menu.Closed += delegate
            {
                if (ReferenceEquals(_menu, menu)) _menu = null;
                _opened = false;
                if (!IsDisposed) Invalidate();
                // 不在 Closed 回调里同步 Dispose（ToolStrip 正在收尾），稍后再释放。
                System.Windows.Forms.Timer disposeTimer = new System.Windows.Forms.Timer();
                disposeTimer.Interval = 120;
                disposeTimer.Tick += delegate
                {
                    disposeTimer.Stop();
                    disposeTimer.Dispose();
                    try { menu.Dispose(); } catch { }
                };
                disposeTimer.Start();
            };
            _menu = menu;
            _opened = true;
            Invalidate();
            menu.Show(this, new Point(0, Height + Dpi.S(2)));
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                ContextMenuStrip menu = _menu;
                _menu = null;
                if (menu != null)
                {
                    try { menu.Close(); } catch { }
                    try { menu.Dispose(); } catch { }
                }
            }
            base.Dispose(disposing);
        }
    }

    /// <summary>在滚动、按键或文本变化时向上层发通知的 RichTextBox，用于同步自绘滚动条。</summary>
    internal sealed class ResultBox : RichTextBox
    {
        public event EventHandler Scrolled;

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (Scrolled == null) return;
            int msg = m.Msg;
            if (msg == Native.WM_VSCROLL || msg == Native.WM_HSCROLL || msg == Native.WM_MOUSEWHEEL ||
                msg == Native.WM_KEYDOWN || msg == Native.WM_KEYUP || msg == Native.WM_SIZE || msg == Native.WM_SETTEXT)
            {
                Scrolled(this, EventArgs.Empty);
            }
        }
    }

    /// <summary>
    /// 覆盖在原生 RichTextBox 滚动条之上的主题化外观层。
    /// 命中测试返回 HTTRANSPARENT，让点击、拖拽继续穿透给下方完好的原生滚动条，
    /// 只隐藏系统默认的白色外观并按 GetScrollInfo 重绘滑块。
    /// </summary>
    internal sealed class ScrollOverlay : Control
    {
        private readonly RichTextBox _target;
        private readonly Palette _palette;
        private readonly Color _background;
        private readonly Color _trackColor;

        public ScrollOverlay(RichTextBox target, Palette palette)
            : this(target, palette, palette.Surface, palette.SurfaceAlt)
        {
        }

        public ScrollOverlay(RichTextBox target, Palette palette, Color background, Color trackColor)
        {
            _target = target;
            _palette = palette;
            _background = background;
            _trackColor = trackColor;
            BackColor = background;
            TabStop = false;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            SetStyle(ControlStyles.Selectable, false);
            AccessibleRole = AccessibleRole.ScrollBar;
            AccessibleName = "滚动条";
            Cursor = Cursors.Default;
            Visible = false;
        }

        protected override void WndProc(ref Message m)
        {
            // 命中测试透明化，使原生滚动条接收全部鼠标交互；滚轮则显式转发给目标文本框。
            if (m.Msg == Native.WM_NCHITTEST)
            {
                m.Result = (IntPtr)Native.HTTRANSPARENT;
                return;
            }
            if (m.Msg == Native.WM_MOUSEWHEEL)
            {
                if (_target != null && _target.IsHandleCreated)
                {
                    Native.SendMessage(_target.Handle, Native.WM_MOUSEWHEEL, m.WParam, m.LParam);
                }
                return;
            }
            base.WndProc(ref m);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(_background);
            if (_target == null || !_target.IsHandleCreated) return;

            // 由原生滚动条的 nPage/total/nPos 推算滑块高度和位置，保证与真实滚动状态一致。
            Native.SCROLLINFO info = new Native.SCROLLINFO();
            info.cbSize = (uint)Marshal.SizeOf(typeof(Native.SCROLLINFO));
            info.fMask = (uint)Native.SIF_ALL;
            if (!Native.GetScrollInfo(_target.Handle, Native.SB_VERT, ref info)) return;

            long total = (long)info.nMax - info.nMin + 1;
            if (info.nPage <= 0 || total <= info.nPage) return;

            int arrowArea = Dpi.S(14);
            int trackTop = arrowArea;
            int trackBottom = Height - arrowArea;
            if (trackBottom <= trackTop + 4) return;
            int trackHeight = trackBottom - trackTop;

            int barWidth = Dpi.S(5);
            int barX = (Width - barWidth) / 2;
            if (barX < 0) barX = 0;
            Drawing.FillRound(g, _trackColor, new RectangleF(barX, trackTop, barWidth, trackHeight), Dpi.SF(2.5f));

            int thumbHeight = (int)Math.Round(trackHeight * (double)info.nPage / total);
            int minThumb = Dpi.S(24);
            if (thumbHeight < minThumb) thumbHeight = minThumb;
            if (thumbHeight > trackHeight) thumbHeight = trackHeight;

            long maxPosition = total - info.nPage;
            double ratio = maxPosition > 0 ? (double)(info.nPos - info.nMin) / (double)maxPosition : 0.0;
            if (ratio < 0.0) ratio = 0.0;
            if (ratio > 1.0) ratio = 1.0;
            int thumbTop = trackTop + (int)Math.Round((trackHeight - thumbHeight) * ratio);
            Drawing.FillRound(g, _palette.BorderStrong, new RectangleF(barX, thumbTop, barWidth, thumbHeight), Dpi.SF(2.5f));

            DrawChevron(g, arrowArea, true);
            DrawChevron(g, arrowArea, false);
        }

        private void DrawChevron(Graphics g, int arrowArea, bool up)
        {
            int cx = Width / 2;
            int cy = up ? arrowArea / 2 : Height - arrowArea / 2;
            float half = Dpi.SF(3.2f);
            float vertical = Dpi.SF(1.8f);
            PointF[] points;
            if (up)
            {
                points = new PointF[]
                {
                    new PointF(cx - half, cy + vertical),
                    new PointF(cx, cy - vertical),
                    new PointF(cx + half, cy + vertical)
                };
            }
            else
            {
                points = new PointF[]
                {
                    new PointF(cx - half, cy - vertical),
                    new PointF(cx, cy + vertical),
                    new PointF(cx + half, cy - vertical)
                };
            }
            using (Pen pen = new Pen(_palette.TextMuted, Dpi.SF(1.3f)))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                g.DrawLines(pen, points);
            }
        }
    }
}
