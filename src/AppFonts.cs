// 原文 / 译文可选的常用字体与字号：集中定义默认值、候选项和合法性校验，设置页与浮窗共用。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Text;
using System.Globalization;

namespace Zhongyi
{
    internal static class AppFonts
    {
        public const string DefaultFamily = "Microsoft YaHei UI";
        public const float DefaultSourceSize = 13f;
        public const float DefaultResultSize = 15.5f;
        public const float MinSize = 8f;
        public const float MaxSize = 48f;

        // 每项是同一个字体家族在不同系统语言下的名称；取第一个已安装的名称作为实际家族名。
        private static readonly string[][] CommonFamilyAliases = new string[][]
        {
            new string[] { "Microsoft YaHei UI" },
            new string[] { "微软雅黑", "Microsoft YaHei" },
            new string[] { "等线", "DengXian" },
            new string[] { "宋体", "SimSun" },
            new string[] { "新宋体", "NSimSun" },
            new string[] { "黑体", "SimHei" },
            new string[] { "楷体", "KaiTi" },
            new string[] { "仿宋", "FangSong" },
            new string[] { "Microsoft JhengHei UI", "Microsoft JhengHei" },
            new string[] { "Segoe UI" },
            new string[] { "Arial" },
            new string[] { "Calibri" },
            new string[] { "Cambria" },
            new string[] { "Consolas" },
            new string[] { "Georgia" },
            new string[] { "Times New Roman" },
            new string[] { "Verdana" },
            new string[] { "Tahoma" }
        };

        private static readonly float[] PresetSizes = new float[]
        {
            8f, 9f, 10f, 11f, 12f, 13f, 14f, 15f, 15.5f, 16f, 17f, 18f, 20f, 22f, 24f, 28f, 32f, 36f, 40f, 48f
        };

        private static readonly object Sync = new object();
        private static HashSet<string> _installed;
        private static List<string> _commonFamilies;

        private static void EnsureInstalled()
        {
            if (_installed != null) return;
            lock (Sync)
            {
                if (_installed != null) return;
                HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                try
                {
                    using (InstalledFontCollection fonts = new InstalledFontCollection())
                    {
                        foreach (FontFamily family in fonts.Families)
                        {
                            if (family != null && !string.IsNullOrEmpty(family.Name)) set.Add(family.Name);
                        }
                    }
                }
                catch
                {
                    // 枚举失败时保留空集合，后面的 ResolveFamily 会保留调用方传入的名称。
                }
                _installed = set;
            }
        }

        private static List<string> CommonFamilies()
        {
            EnsureInstalled();
            lock (Sync)
            {
                if (_commonFamilies != null) return _commonFamilies;
                List<string> list = new List<string>();
                for (int i = 0; i < CommonFamilyAliases.Length; i++)
                {
                    string[] aliases = CommonFamilyAliases[i];
                    for (int j = 0; j < aliases.Length; j++)
                    {
                        if (_installed.Contains(aliases[j]))
                        {
                            list.Add(aliases[j]);
                            break;
                        }
                    }
                }
                if (list.Count == 0) list.Add(DefaultFamily);
                _commonFamilies = list;
                return _commonFamilies;
            }
        }

        /// <summary>返回本机已安装的常用字体（中文系统上为本地化后的字体名）。</summary>
        public static string[] GetCommonFamilies()
        {
            return CommonFamilies().ToArray();
        }

        private static string ResolveInstalled(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            string trimmed = name.Trim();
            if (trimmed.Length == 0) return null;
            if (_installed.Contains(trimmed))
            {
                // 返回系统提供的规范大小写，避免保存用户输入的小写别名。
                foreach (string installed in _installed)
                {
                    if (string.Equals(installed, trimmed, StringComparison.OrdinalIgnoreCase)) return installed;
                }
                return trimmed;
            }
            if (_installed.Count == 0) return trimmed;
            for (int i = 0; i < CommonFamilyAliases.Length; i++)
            {
                string[] aliases = CommonFamilyAliases[i];
                bool matches = false;
                for (int j = 0; j < aliases.Length; j++)
                {
                    if (string.Equals(aliases[j], trimmed, StringComparison.OrdinalIgnoreCase)) { matches = true; break; }
                }
                if (!matches) continue;
                for (int j = 0; j < aliases.Length; j++)
                {
                    if (_installed.Contains(aliases[j])) return aliases[j];
                }
                return null;
            }
            return null;
        }

        /// <summary>优先使用请求的字体；缺失时回退到 fallback，再回退到第一个已安装的常用字体。</summary>
        public static string ResolveFamily(string requested, string fallback)
        {
            EnsureInstalled();
            string resolved = ResolveInstalled(requested);
            if (!string.IsNullOrEmpty(resolved)) return resolved;
            resolved = ResolveInstalled(fallback);
            if (!string.IsNullOrEmpty(resolved)) return resolved;
            List<string> common = CommonFamilies();
            if (common.Count > 0) return common[0];
            return DefaultFamily;
        }

        public static float NormalizeSize(float size, float fallback)
        {
            if (float.IsNaN(size) || float.IsInfinity(size) || size <= 0f) return fallback;
            if (size < MinSize) size = MinSize;
            if (size > MaxSize) size = MaxSize;
            return (float)Math.Round(size * 2f, MidpointRounding.AwayFromZero) / 2f;
        }

        public static string FormatSize(float size)
        {
            return size.ToString("0.#", CultureInfo.InvariantCulture);
        }

        public static float ParseSize(string text, float fallback)
        {
            float value;
            if (!string.IsNullOrEmpty(text) &&
                float.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value))
            {
                return NormalizeSize(value, fallback);
            }
            return fallback;
        }

        /// <summary>字号下拉项：常用字号，并保证当前值一定出现在列表中。</summary>
        public static string[] GetSizeChoices(float current)
        {
            List<float> sizes = new List<float>(PresetSizes);
            float normalized = NormalizeSize(current, DefaultSourceSize);
            bool found = false;
            for (int i = 0; i < sizes.Count; i++)
            {
                if (Math.Abs(sizes[i] - normalized) < 0.001f) { found = true; break; }
            }
            if (!found) sizes.Add(normalized);
            sizes.Sort();
            string[] result = new string[sizes.Count];
            for (int i = 0; i < sizes.Count; i++) result[i] = FormatSize(sizes[i]);
            return result;
        }

        /// <summary>把当前值补进字体列表，避免老配置中不在常用列表里的已安装字体被丢掉。</summary>
        public static string[] WithCurrent(string[] items, string current)
        {
            if (items == null) items = new string[0];
            for (int i = 0; i < items.Length; i++)
            {
                if (string.Equals(items[i], current, StringComparison.OrdinalIgnoreCase)) return items;
            }
            string[] result = new string[items.Length + 1];
            result[0] = current;
            Array.Copy(items, 0, result, 1, items.Length);
            return result;
        }
    }
}
