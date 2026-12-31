// 主题配色、DPI 缩放、字体缓存、圆角与无边框窗体基类，全程序界面统一走这套绘制约定。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Zhongyi
{
    /// <summary>所有窗口共用的一套显式配色，分浅色与深色两张色板。</summary>
    internal sealed class Palette
    {
        public bool IsDark;
        public Color Window;
        public Color Surface;
        public Color SurfaceAlt;
        public Color SurfaceHover;
        public Color Border;
        public Color BorderStrong;
        public Color Text;
        public Color TextSecondary;
        public Color TextMuted;
        public Color AccentStart;
        public Color AccentEnd;
        public Color AccentText;
        public Color AccentSoft;
        public Color AccentInk;
        public Color AccentBorder;
        public Color SelectionBack;
        public Color SelectionText;
        public Color Success;
        public Color SuccessSoft;
        public Color Danger;
        public Color DangerSoft;
        public Color Warning;

        public static Palette CreateLight()
        {
            Palette p = new Palette();
            p.IsDark = false;
            p.Window = Color.FromArgb(0xF6, 0xF7, 0xFB);
            p.Surface = Color.FromArgb(0xFF, 0xFF, 0xFF);
            p.SurfaceAlt = Color.FromArgb(0xF1, 0xF3, 0xF8);
            p.SurfaceHover = Color.FromArgb(0xE8, 0xEC, 0xF4);
            p.Border = Color.FromArgb(0xE4, 0xE7, 0xEF);
            p.BorderStrong = Color.FromArgb(0xC8, 0xD0, 0xDE);
            p.Text = Color.FromArgb(0x17, 0x1B, 0x24);
            p.TextSecondary = Color.FromArgb(0x4E, 0x58, 0x6B);
            p.TextMuted = Color.FromArgb(0x84, 0x8D, 0xA0);
            p.AccentStart = Color.FromArgb(0x2E, 0x63, 0xF1);
            p.AccentEnd = Color.FromArgb(0x4B, 0x7C, 0xFF);
            p.AccentText = Color.White;
            p.AccentSoft = Color.FromArgb(0xEA, 0xF1, 0xFF);
            p.AccentInk = Color.FromArgb(0x26, 0x5A, 0xDB);
            p.AccentBorder = Color.FromArgb(0xB8, 0xCC, 0xFF);
            p.SelectionBack = Color.FromArgb(0xCF, 0xE0, 0xFF);
            p.SelectionText = Color.FromArgb(0x0F, 0x17, 0x2A);
            p.Success = Color.FromArgb(0x0B, 0x9A, 0x6A);
            p.SuccessSoft = Color.FromArgb(0xE5, 0xF7, 0xEF);
            p.Danger = Color.FromArgb(0xC9, 0x3B, 0x3B);
            p.DangerSoft = Color.FromArgb(0xFD, 0xEC, 0xEC);
            p.Warning = Color.FromArgb(0xA5, 0x6A, 0x12);
            return p;
        }

        public static Palette CreateDark()
        {
            Palette p = new Palette();
            p.IsDark = true;
            p.Window = Color.FromArgb(0x0E, 0x10, 0x15);
            p.Surface = Color.FromArgb(0x17, 0x1A, 0x22);
            p.SurfaceAlt = Color.FromArgb(0x1D, 0x22, 0x2C);
            p.SurfaceHover = Color.FromArgb(0x27, 0x2D, 0x3A);
            p.Border = Color.FromArgb(0x26, 0x2C, 0x38);
            p.BorderStrong = Color.FromArgb(0x39, 0x42, 0x54);
            p.Text = Color.FromArgb(0xF2, 0xF5, 0xFA);
            p.TextSecondary = Color.FromArgb(0xB4, 0xBD, 0xCD);
            p.TextMuted = Color.FromArgb(0x7F, 0x8A, 0x9D);
            p.AccentStart = Color.FromArgb(0x35, 0x64, 0xEC);
            p.AccentEnd = Color.FromArgb(0x4E, 0x7B, 0xFF);
            p.AccentText = Color.White;
            p.AccentSoft = Color.FromArgb(0x1A, 0x2B, 0x4E);
            p.AccentInk = Color.FromArgb(0x97, 0xB7, 0xFF);
            p.AccentBorder = Color.FromArgb(0x36, 0x51, 0x8F);
            p.SelectionBack = Color.FromArgb(0x2B, 0x4A, 0x86);
            p.SelectionText = Color.White;
            p.Success = Color.FromArgb(0x40, 0xDB, 0xA0);
            p.SuccessSoft = Color.FromArgb(0x12, 0x32, 0x27);
            p.Danger = Color.FromArgb(0xFF, 0x7D, 0x89);
            p.DangerSoft = Color.FromArgb(0x3A, 0x1D, 0x23);
            p.Warning = Color.FromArgb(0xF2, 0xBF, 0x6E);
            return p;
        }
    }

    /// <summary>根据「跟随系统 / 浅色 / 深色」解析出当前生效的色板。</summary>
    internal static class Themes
    {
        public static readonly Palette Light = Palette.CreateLight();
        public static readonly Palette Dark = Palette.CreateDark();

        public static string NormalizeMode(string mode)
        {
            if (string.IsNullOrEmpty(mode)) return "system";
            string m = mode.Trim().ToLowerInvariant();
            if (m == "light" || m == "dark" || m == "system") return m;
            return "system";
        }

        public static Palette Resolve(string mode)
        {
            string m = NormalizeMode(mode);
            if (m == "dark") return Dark;
            if (m == "light") return Light;
            return IsSystemDark() ? Dark : Light;
        }

        public static bool IsSystemDark()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    if (key != null)
                    {
                        object value = key.GetValue("AppsUseLightTheme");
                        if (value is int) return ((int)value) == 0;
                    }
                }
            }
            catch
            {
                // 注册表项缺失或不可访问时按浅色处理。
            }
            return false;
        }
    }

    /// <summary>托盘菜单与字体下拉菜单共用的 ToolStrip 配色，让弹出列表跟随深浅主题。</summary>
    internal sealed class ThemeColorTable : ProfessionalColorTable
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

    /// <summary>把设计时的逻辑像素换算成当前屏幕 DPI 下的物理像素。</summary>
    internal static class Dpi
    {
        // 以 96 DPI 为基准（100% 缩放），只在合理范围内采信系统 DPI。
        public static float Factor = 1f;

        public static void Init()
        {
            try
            {
                using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
                {
                    float f = g.DpiX / 96f;
                    if (f > 0.5f && f < 4f) Factor = f;
                }
            }
            catch
            {
                Factor = 1f;
            }
        }

        public static int S(float logical)
        {
            return (int)Math.Round(logical * Factor, MidpointRounding.AwayFromZero);
        }

        public static float SF(float logical)
        {
            return logical * Factor;
        }
    }

    /// <summary>字体与版本常量。字号统一用逻辑像素，由 Dpi.SF 按 DPI 缩放并缓存 Font 实例。</summary>
    internal static class Ui
    {
        public static string UiFamily = "Microsoft YaHei UI";
        public static string DisplayFamily = "Segoe UI";
        public static string SansFamily = "Segoe UI";
        public static string IconFamily = "Segoe MDL2 Assets";
        public static string MonoFamily = "Consolas";
        public const string Version = "1.12.1";

        private static readonly Dictionary<string, Font> FontCache = new Dictionary<string, Font>();
        private static bool _initialized;

        public static void Init()
        {
            if (_initialized) return;
            Dpi.Init();
            HashSet<string> families = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using (InstalledFontCollection installed = new InstalledFontCollection())
                {
                    foreach (FontFamily family in installed.Families)
                    {
                        families.Add(family.Name);
                    }
                }
            }
            catch
            {
            }

            UiFamily = Pick(families, new string[] { "Microsoft YaHei UI", "Microsoft YaHei", "DengXian", "SimSun" }, "Microsoft Sans Serif");
            DisplayFamily = Pick(families, new string[] { "Segoe UI Variable Display", "Segoe UI", "Arial" }, "Arial");
            SansFamily = Pick(families, new string[] { "Segoe UI Variable Text", "Segoe UI", "Arial" }, "Arial");
            IconFamily = Pick(families, new string[] { "Segoe Fluent Icons", "Segoe MDL2 Assets", "Segoe UI Symbol" }, "Segoe UI Symbol");
            MonoFamily = Pick(families, new string[] { "Cascadia Mono", "Consolas", "Courier New" }, "Courier New");
            // 按候选优先级挑选系统实际安装的字体，避免缺字体时 WinForms 回退到难看的默认字体。
            _initialized = true;
        }

        private static string Pick(HashSet<string> families, string[] candidates, string fallback)
        {
            for (int i = 0; i < candidates.Length; i++)
            {
                if (families.Contains(candidates[i])) return candidates[i];
            }
            return fallback;
        }

        public static Font Get(string family, float logicalPx, FontStyle style)
        {
            Init();
            string key = family + "|" + logicalPx.ToString("0.###", CultureInfo.InvariantCulture) + "|" + ((int)style).ToString(CultureInfo.InvariantCulture);
            lock (FontCache)
            {
                Font font;
                if (FontCache.TryGetValue(key, out font)) return font;
                try
                {
                    font = new Font(family, Dpi.SF(logicalPx), style, GraphicsUnit.Pixel);
                }
                catch
                {
                    font = new Font(FontFamily.GenericSansSerif, Dpi.SF(logicalPx), style, GraphicsUnit.Pixel);
                }
                FontCache[key] = font;
                return font;
            }
        }

        public static Font Body(float logicalPx) { return Get(UiFamily, logicalPx, FontStyle.Regular); }
        public static Font Body(float logicalPx, FontStyle style) { return Get(UiFamily, logicalPx, style); }
        public static Font Display(float logicalPx, FontStyle style) { return Get(DisplayFamily, logicalPx, style); }
        public static Font Sans(float logicalPx, FontStyle style) { return Get(SansFamily, logicalPx, style); }
        public static Font Icon(float logicalPx) { return Get(IconFamily, logicalPx, FontStyle.Regular); }
        public static Font Mono(float logicalPx) { return Get(MonoFamily, logicalPx, FontStyle.Regular); }
    }

    /// <summary>圆角路径、渐变填充、颜色混合与文本测量等 GDI+ 绘制工具。</summary>
    internal static class Drawing
    {
        public const TextFormatFlags SingleLine = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
        public const TextFormatFlags Wrapped = TextFormatFlags.NoPadding | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl;

        public static GraphicsPath RoundRect(RectangleF rect, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            float diameter = Math.Min(radius * 2f, Math.Min(rect.Width, rect.Height));
            if (diameter <= 0.1f)
            {
                path.AddRectangle(rect);
                return path;
            }
            path.AddArc(rect.X, rect.Y, diameter, diameter, 180f, 90f);
            path.AddArc(rect.Right - diameter, rect.Y, diameter, diameter, 270f, 90f);
            path.AddArc(rect.Right - diameter, rect.Bottom - diameter, diameter, diameter, 0f, 90f);
            path.AddArc(rect.X, rect.Bottom - diameter, diameter, diameter, 90f, 90f);
            path.CloseFigure();
            return path;
        }

        public static void FillRound(Graphics g, Color color, RectangleF rect, float radius)
        {
            using (GraphicsPath path = RoundRect(rect, radius))
            using (SolidBrush brush = new SolidBrush(color))
            {
                g.FillPath(brush, path);
            }
        }

        public static void FillRoundGradient(Graphics g, Color start, Color end, RectangleF rect, float radius)
        {
            using (GraphicsPath path = RoundRect(rect, radius))
            using (LinearGradientBrush brush = new LinearGradientBrush(rect, start, end, LinearGradientMode.Horizontal))
            {
                g.FillPath(brush, path);
            }
        }

        public static void DrawRound(Graphics g, Color color, RectangleF rect, float radius, float width)
        {
            using (GraphicsPath path = RoundRect(rect, radius))
            using (Pen pen = new Pen(color, width))
            {
                pen.Alignment = PenAlignment.Center;
                g.DrawPath(pen, path);
            }
        }

        public static Color Blend(Color a, Color b, float amount)
        {
            if (amount < 0f) amount = 0f;
            if (amount > 1f) amount = 1f;
            return Color.FromArgb(
                a.A + (int)Math.Round((b.A - a.A) * amount),
                a.R + (int)Math.Round((b.R - a.R) * amount),
                a.G + (int)Math.Round((b.G - a.G) * amount),
                a.B + (int)Math.Round((b.B - a.B) * amount));
        }

        public static Color Alpha(Color color, int alpha)
        {
            if (alpha < 0) alpha = 0;
            if (alpha > 255) alpha = 255;
            return Color.FromArgb(alpha, color.R, color.G, color.B);
        }

        public static Size Measure(Graphics g, string text, Font font)
        {
            if (text == null) text = string.Empty;
            return TextRenderer.MeasureText(g, text, font, new Size(int.MaxValue, int.MaxValue), SingleLine);
        }

        public static int MeasureWrappedHeight(Graphics g, string text, Font font, int width, int maxLines)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            Size size = TextRenderer.MeasureText(g, text, font, new Size(width, int.MaxValue), Wrapped);
            int lineHeight = Math.Max(1, font.Height);
            int lines = (int)Math.Ceiling(size.Height / (double)lineHeight);
            if (maxLines > 0 && lines > maxLines) lines = maxLines;
            return lines * lineHeight;
        }
    }

    /// <summary>窗口外观辅助：深色标题栏、圆角（Win11 用 DWM，旧系统用 Region）与标题栏拖动。</summary>
    internal static class Chrome
    {
        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWCP_ROUND = 2;
        private const int WM_NCLBUTTONDOWN = 0xA1;
        private const int HTCAPTION = 2;
        private const int CS_DROPSHADOW = 0x00020000;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        public static int DropShadowStyle { get { return CS_DROPSHADOW; } }

        private static bool SupportsDwmCorners
        {
            get { return Environment.OSVersion.Version.Build >= 22000; }
        }

        /// <summary>在句柄创建后以及窗体尺寸变化后调用，同步深色标题栏与圆角。</summary>
        public static void Apply(Form form, Palette palette, int radiusLogical)
        {
            if (form == null || !form.IsHandleCreated) return;
            try
            {
                int dark = palette.IsDark ? 1 : 0;
                DwmSetWindowAttribute(form.Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
            }
            catch
            {
            }

            bool roundedByDwm = false;
            if (SupportsDwmCorners)
            {
                try
                {
                    int preference = DWMWCP_ROUND;
                    int hr = DwmSetWindowAttribute(form.Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref preference, sizeof(int));
                    roundedByDwm = (hr == 0);
                }
                catch
                {
                }
            }

            if (roundedByDwm)
            {
                if (form.Region != null)
                {
                    Region old = form.Region;
                    form.Region = null;
                    old.Dispose();
                }
            }
            else
            {
                SetRoundedRegion(form, Dpi.S(radiusLogical));
            }
        }

        public static void SetRoundedRegion(Form form, int radius)
        {
            if (form.Width <= 0 || form.Height <= 0) return;
            using (GraphicsPath path = Drawing.RoundRect(new RectangleF(0, 0, form.Width, form.Height), radius))
            {
                Region old = form.Region;
                form.Region = new Region(path);
                if (old != null) old.Dispose();
            }
        }

        public static void BeginDrag(Form form)
        {
            if (form == null || !form.IsHandleCreated) return;
            ReleaseCapture();
            SendMessage(form.Handle, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
        }
    }

    /// <summary>无边框自绘窗口基类：统一关闭自动缩放、开启双缓冲并应用圆角/投影。</summary>
    internal class ChromeForm : Form
    {
        protected Palette Palette;
        protected readonly int CornerRadiusLogical;
        private readonly bool _toolWindow;

        public ChromeForm(Palette palette, int cornerRadiusLogical, bool toolWindow)
        {
            Palette = palette;
            CornerRadiusLogical = cornerRadiusLogical;
            _toolWindow = toolWindow;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            DoubleBuffered = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ClassStyle |= Chrome.DropShadowStyle;
                // 工具窗口不出现在任务栏和 Alt+Tab 列表中（浮窗用）。
                if (_toolWindow) cp.ExStyle |= 0x00000080; // WS_EX_TOOLWINDOW
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Chrome.Apply(this, Palette, CornerRadiusLogical);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (IsHandleCreated) Chrome.Apply(this, Palette, CornerRadiusLogical);
        }

        public void ApplyPalette(Palette palette)
        {
            Palette = palette;
            BackColor = palette.Window;
            OnPaletteChanged();
            Chrome.Apply(this, Palette, CornerRadiusLogical);
            Invalidate(true);
        }

        protected virtual void OnPaletteChanged()
        {
        }
    }
}
