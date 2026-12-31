// Win32 API 封装：剪贴板监听、全局快捷键、低级鼠标钩子、SendInput 按键注入与键盘毁键计算。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Zhongyi
{
    internal static class Native
    {
        // Windows 消息常量：系统剪贴板、热键、滚动、鼠标、键盘与自绘命中测试。
        public const int WM_CLIPBOARDUPDATE = 0x031D;
        public const int WM_HOTKEY = 0x0312;
        public const int WM_VSCROLL = 0x0115;
        public const int WM_HSCROLL = 0x0114;
        public const int WM_MOUSEWHEEL = 0x020A;
        public const int WM_NCHITTEST = 0x0084;
        public const int WM_KEYDOWN = 0x0100;
        public const int WM_KEYUP = 0x0101;
        public const int WM_SIZE = 0x0005;
        public const int WM_SETTEXT = 0x000C;
        public const int EM_SETMARGINS = 0x00D3;
        public const int EC_RIGHTMARGIN = 0x0002;
        public const int HTTRANSPARENT = -1;
        public const int SB_VERT = 1;
        public const int SIF_ALL = 0x17;
        public const int SM_CXVSCROLL = 2;
        // 应用自定义消息（WM_APP 之后）：第二实例激活、系统主题变化、点击浮窗外、发现应用更新。
        public const int WM_APP = 0x8000;
        public const int WM_APP_ACTIVATE = WM_APP + 1;
        public const int WM_APP_THEME_CHANGED = WM_APP + 2;
        public const int WM_APP_OUTSIDE_CLICK = WM_APP + 3;
        public const int WM_APP_UPDATE_AVAILABLE = WM_APP + 4;
        public const int WH_MOUSE_LL = 14;
        public const int WM_LBUTTONDOWN = 0x0201;
        public const int WM_RBUTTONDOWN = 0x0204;
        public const int WM_MBUTTONDOWN = 0x0207;
        public const int WM_XBUTTONDOWN = 0x020B;
        // SendInput / RegisterHotKey 用到的输入类型、按键标志与修饰键常量。
        public const int INPUT_KEYBOARD = 1;
        public const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
        public const uint KEYEVENTF_KEYUP = 0x0002;
        public const uint MOD_ALT = 0x0001;
        public const uint MOD_CONTROL = 0x0002;
        public const uint MOD_SHIFT = 0x0004;
        public const uint MOD_NOREPEAT = 0x4000;

        public delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MSLLHOOKSTRUCT
        {
            public POINT pt;
            public uint mouseData;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct INPUT
        {
            public uint type;
            public InputUnion U;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct SCROLLINFO
        {
            public uint cbSize;
            public uint fMask;
            public int nMin;
            public int nMax;
            public uint nPage;
            public int nPos;
            public int nTrackPos;
        }

        [StructLayout(LayoutKind.Explicit)]
        public struct InputUnion
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
            [FieldOffset(0)] public HARDWAREINPUT hi;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct HARDWAREINPUT
        {
            public uint uMsg;
            public ushort wParamL;
            public ushort wParamH;
        }

        // P/Invoke 声明：按用途分组为剪贴板监听、全局热键、窗口查询、输入注入与消息钩子。
        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool AddClipboardFormatListener(IntPtr hwnd);
        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool RemoveClipboardFormatListener(IntPtr hwnd);
        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("user32.dll")]
        public static extern uint GetClipboardSequenceNumber();
        [DllImport("user32.dll")]
        public static extern short GetAsyncKeyState(int vKey);
        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
        [DllImport("user32.dll")]
        public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
        [DllImport("user32.dll", SetLastError = true)]
        public static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);
        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);
        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("user32.dll")]
        public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);
        [DllImport("user32.dll")]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")]
        public static extern bool GetScrollInfo(IntPtr hwnd, int bar, ref SCROLLINFO info);
        [DllImport("user32.dll")]
        public static extern int GetSystemMetrics(int index);
        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr GetModuleHandle(string lpModuleName);

        public static bool IsKeyDown(int virtualKey)
        {
            return (GetAsyncKeyState(virtualKey) & 0x8000) != 0;
        }

        // 左右 Shift/Ctrl/Alt 以及 Win 键，用于等待用户松开触发快捷键后再模拟按键。
        public static bool IsModifierDown()
        {
            return IsKeyDown(0xA0) || IsKeyDown(0xA1) || IsKeyDown(0xA2) || IsKeyDown(0xA3) ||
                   IsKeyDown(0xA4) || IsKeyDown(0xA5) || IsKeyDown(0x5B) || IsKeyDown(0x5C);
        }

        // 通过 SendInput 模拟一次 Ctrl+C（按 Ctrl → 按 C → 抬 C → 抬 Ctrl）。
        public static bool SendCtrlC()
        {
            INPUT[] inputs = new INPUT[4];
            inputs[0] = KeyInput(0x11, false);
            inputs[1] = KeyInput(0x43, false);
            inputs[2] = KeyInput(0x43, true);
            inputs[3] = KeyInput(0x11, true);
            int size = Marshal.SizeOf(typeof(INPUT));
            uint sent = SendInput((uint)inputs.Length, inputs, size);
            return sent == inputs.Length;
        }

        /// <summary>
        /// 连续发送 N 次组合键（如 Ctrl+Shift+Left）。修饰键全程保持按下，
        /// 结束时按相反顺序释放，用于键盘方式扩展选区。
        /// </summary>
        public static bool SendKeyChord(bool ctrl, bool shift, bool alt, ushort virtualKey, int repeat)
        {
            if (repeat < 1) repeat = 1;
            List<INPUT> inputs = new List<INPUT>();
            bool extended = IsExtendedKey(virtualKey);
            if (ctrl) inputs.Add(KeyInput(0x11, false));
            if (shift) inputs.Add(KeyInput(0x10, false));
            if (alt) inputs.Add(KeyInput(0x12, false));
            for (int i = 0; i < repeat; i++)
            {
                inputs.Add(KeyInput(virtualKey, false, extended));
                inputs.Add(KeyInput(virtualKey, true, extended));
            }
            if (alt) inputs.Add(KeyInput(0x12, true));
            if (shift) inputs.Add(KeyInput(0x10, true));
            if (ctrl) inputs.Add(KeyInput(0x11, true));
            int size = Marshal.SizeOf(typeof(INPUT));
            INPUT[] array = inputs.ToArray();
            uint sent = SendInput((uint)array.Length, array, size);
            return sent == array.Length;
        }

        // 方向键、PageUp/Down、Home/End、Insert、Delete 需要标记 KEYEVENTF_EXTENDEDKEY。
        private static bool IsExtendedKey(ushort virtualKey)
        {
            return (virtualKey >= 0x21 && virtualKey <= 0x28) || virtualKey == 0x2D || virtualKey == 0x2E;
        }

        private static INPUT KeyInput(ushort virtualKey, bool keyUp, bool extended = false)
        {
            INPUT input = new INPUT();
            input.type = INPUT_KEYBOARD;
            input.U.ki.wVk = virtualKey;
            input.U.ki.wScan = 0;
            uint flags = keyUp ? KEYEVENTF_KEYUP : 0;
            if (extended) flags |= KEYEVENTF_EXTENDEDKEY;
            input.U.ki.dwFlags = flags;
            input.U.ki.time = 0;
            input.U.ki.dwExtraInfo = IntPtr.Zero;
            return input;
        }
    }

    /// <summary>解析与规范化全局快捷键字符串（如 "Ctrl+Alt+Q"），并转换为 Win32 修饰键与虚拟键码。</summary>
    internal sealed class HotkeySpec
    {
        public uint Modifiers;
        public uint VirtualKey;
        public Keys Key;
        public string Text;

        public static bool TryParse(string spec, out HotkeySpec result)
        {
            result = null;
            if (string.IsNullOrEmpty(spec)) return false;
            string[] parts = spec.Split(new char[] { '+' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) return false;

            Keys modifiers = Keys.None;
            for (int i = 0; i < parts.Length - 1; i++)
            {
                string mod = parts[i].Trim().ToLowerInvariant();
                if (mod == "ctrl" || mod == "control") modifiers |= Keys.Control;
                else if (mod == "alt") modifiers |= Keys.Alt;
                else if (mod == "shift") modifiers |= Keys.Shift;
                else return false;
            }
            if (modifiers == Keys.None) return false;

            Keys key;
            if (!TryParseKey(parts[parts.Length - 1].Trim(), out key)) return false;
            result = FromKeys(modifiers, key);
            return result != null;
        }

        public static HotkeySpec FromKeys(Keys modifiers, Keys key)
        {
            Keys cleanModifiers = modifiers & (Keys.Control | Keys.Alt | Keys.Shift);
            if (cleanModifiers == Keys.None || !IsSupportedKey(key)) return null;
            HotkeySpec spec = new HotkeySpec();
            spec.Key = key;
            spec.VirtualKey = (uint)(key & Keys.KeyCode);
            spec.Modifiers = 0;
            if ((cleanModifiers & Keys.Control) == Keys.Control) spec.Modifiers |= Native.MOD_CONTROL;
            if ((cleanModifiers & Keys.Alt) == Keys.Alt) spec.Modifiers |= Native.MOD_ALT;
            if ((cleanModifiers & Keys.Shift) == Keys.Shift) spec.Modifiers |= Native.MOD_SHIFT;
            spec.Text = Format(cleanModifiers, key);
            return spec;
        }

        public static string Format(Keys modifiers, Keys key)
        {
            string text = string.Empty;
            if ((modifiers & Keys.Control) == Keys.Control) text += "Ctrl+";
            if ((modifiers & Keys.Alt) == Keys.Alt) text += "Alt+";
            if ((modifiers & Keys.Shift) == Keys.Shift) text += "Shift+";
            return text + KeyLabel(key);
        }

        public static bool IsSupportedKey(Keys key)
        {
            Keys code = key & Keys.KeyCode;
            if (code >= Keys.A && code <= Keys.Z) return true;
            if (code >= Keys.D0 && code <= Keys.D9) return true;
            if (code >= Keys.F1 && code <= Keys.F12) return true;
            return code == Keys.Space;
        }

        public static string KeyLabel(Keys key)
        {
            Keys code = key & Keys.KeyCode;
            if (code >= Keys.A && code <= Keys.Z) return ((char)('A' + (code - Keys.A))).ToString();
            if (code >= Keys.D0 && code <= Keys.D9) return ((char)('0' + (code - Keys.D0))).ToString();
            if (code >= Keys.F1 && code <= Keys.F12) return "F" + (1 + (code - Keys.F1)).ToString();
            if (code == Keys.Space) return "Space";
            return code.ToString();
        }

        private static bool TryParseKey(string text, out Keys key)
        {
            key = Keys.None;
            if (string.IsNullOrEmpty(text)) return false;
            if (text.Length == 1)
            {
                char c = char.ToUpperInvariant(text[0]);
                if (c >= 'A' && c <= 'Z') { key = (Keys)c; return true; }
                if (c >= '0' && c <= '9') { key = (Keys)((int)Keys.D0 + (c - '0')); return true; }
            }
            string upper = text.ToUpperInvariant();
            if (upper == "SPACE") { key = Keys.Space; return true; }
            if (upper.StartsWith("F"))
            {
                int number;
                if (int.TryParse(upper.Substring(1), out number) && number >= 1 && number <= 12)
                {
                    key = (Keys)((int)Keys.F1 + number - 1);
                    return true;
                }
            }
            return false;
        }
    }

    /// <summary>剪贴板读写封装：对短暂占用做重试，并支持临时覆写后完整还原原剪贴板内容。</summary>
    internal static class ClipboardHelper
    {
        public static string GetText()
        {
            for (int i = 0; i < 6; i++)
            {
                try
                {
                    if (Clipboard.ContainsText()) return Clipboard.GetText();
                    return null;
                }
                catch (ExternalException)
                {
                    Thread.Sleep(15);
                }
            }
            return null;
        }

        public static IDataObject GetDataObject()
        {
            for (int i = 0; i < 6; i++)
            {
                try
                {
                    return Clipboard.GetDataObject();
                }
                catch (ExternalException)
                {
                    Thread.Sleep(15);
                }
            }
            return null;
        }

        /// <summary>
        /// 在临时用选区文本覆写剪贴板前，把现有内容复制成独立的 DataObject。
        /// Clipboard.GetDataObject() 返回的对象绑定实时剪贴板，内容变化后无法用来还原。
        /// </summary>
        public static IDataObject CloneClipboardData()
        {
            IDataObject source = GetDataObject();
            if (source == null) return null;
            try
            {
                string[] formats = source.GetFormats(false);
                if (formats == null || formats.Length == 0) return null;
                DataObject clone = new DataObject();
                bool added = false;
                for (int i = 0; i < formats.Length; i++)
                {
                    string format = formats[i];
                    if (string.IsNullOrEmpty(format)) continue;
                    try
                    {
                        object value = source.GetData(format, false);
                        object copy = CloneClipboardValue(value);
                        if (copy == null) continue;
                        clone.SetData(format, false, copy);
                        added = true;
                    }
                    catch
                    {
                        // 厂商私有剪贴板格式可能不可读，能保留多少就保留多少。
                    }
                }
                return added ? clone : null;
            }
            catch
            {
                return null;
            }
        }

        private static object CloneClipboardValue(object value)
        {
            if (value == null) return null;
            if (value is string) return value;
            string[] files = value as string[];
            if (files != null) return (string[])files.Clone();
            byte[] bytes = value as byte[];
            if (bytes != null) return (byte[])bytes.Clone();
            MemoryStream memoryStream = value as MemoryStream;
            if (memoryStream != null) return CopyStream(memoryStream);
            Stream stream = value as Stream;
            if (stream != null) return CopyStream(stream);
            Bitmap bitmap = value as Bitmap;
            if (bitmap != null)
            {
                try { return new Bitmap(bitmap); } catch { return null; }
            }
            Image image = value as Image;
            if (image != null)
            {
                try { return new Bitmap(image); } catch { return null; }
            }
            // 基于句柄、无法脱离源进程存活的私有格式有意跳过。
            return null;
        }

        private static MemoryStream CopyStream(Stream source)
        {
            try
            {
                long position = 0;
                try { position = source.Position; } catch { }
                MemoryStream copy = new MemoryStream();
                try { if (source.CanSeek) source.Position = 0; } catch { }
                byte[] buffer = new byte[81920];
                int read;
                while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
                {
                    copy.Write(buffer, 0, read);
                }
                copy.Position = 0;
                try { source.Position = position; } catch { }
                return copy;
            }
            catch
            {
                return null;
            }
        }

        public static bool SetDataObject(IDataObject data)
        {
            if (data == null) return false;
            try
            {
                Clipboard.SetDataObject(data, true, 8, 40);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static bool SetText(string text)
        {
            try
            {
                Clipboard.SetDataObject(text == null ? string.Empty : text, true, 8, 40);
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>发送 Ctrl+C，并以系统剪贴板序号变化为准等待复制完成，避免读到旧内容。</summary>
        public static async Task<string> CopySelectedTextAsync(int timeoutMs)
        {
            uint before = Native.GetClipboardSequenceNumber();
            if (!Native.SendCtrlC()) return null;

            Stopwatch watch = Stopwatch.StartNew();
            int changedAt = -1;
            while (watch.ElapsedMilliseconds < timeoutMs)
            {
                await Task.Delay(25);
                uint after = Native.GetClipboardSequenceNumber();
                if (after == before) continue;
                string text = GetText();
                if (!string.IsNullOrEmpty(text)) return text;
                if (changedAt < 0) changedAt = (int)watch.ElapsedMilliseconds;
                if (watch.ElapsedMilliseconds - changedAt > 300) return null;
            }
            return null;
        }

        public static async Task<bool> WaitForModifiersReleasedAsync(int timeoutMs)
        {
            Stopwatch watch = Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < timeoutMs)
            {
                if (!Native.IsModifierDown()) return true;
                await Task.Delay(15);
            }
            return !Native.IsModifierDown();
        }
    }
}
