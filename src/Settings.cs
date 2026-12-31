// 设置持久化（DPAPI 加密 API Key）、诊断日志以及目标语言选项。
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace Zhongyi
{
    /// <summary>运行时设置快照。修改前先 Clone，校验通过后再整体替换，避免半应用状态。</summary>
    internal sealed class AppSettings
    {
        public string ApiKey = string.Empty;
        public string BaseUrl = "https://api.deepseek.com";
        public string Model = "deepseek-flash";
        public string Target = "auto";
        // 连按两次触发：TriggerHotkey 为 Ctrl+C 时走剪贴板复制检测（不占用复制键），
        // 其他组合键则由 RegisterHotKey 独占，需按两次 WM_HOTKEY 才触发。
        public bool DoubleCopy = true;
        public string TriggerHotkey = "Ctrl+C";
        // 关闭后新内容在原位置刷新；固定窗口时始终不跟随光标。
        public bool FollowSelection = true;
        // 是否在一次流式请求中同时返回译文与简体中文解释。
        public bool ExplainSelection = true;
        // 全局单次触发快捷键，空字符串表示未设置。
        public string Hotkey = string.Empty;
        public bool AutoStart = false;
        public string Theme = "system";
        // 用户手动调整过的浮窗尺寸（逻辑像素）；0 表示自动适配内容。
        public int PopupWidth = 0;
        public int PopupHeight = 0;
        // 用户手动调整过的原文框 / 译文框高度（逻辑像素）；0 表示使用默认高度。
        public int SourceBoxHeight = 0;
        public int ResultBoxHeight = 0;
        public bool ShowUsage = false;
        // 启动时是否检查 GitHub 最新 Release；旧配置缺少该字段时默认开启。
        public bool CheckUpdates = true;
        // 原文框 / 译文框的字体家族与字号（逻辑像素，随系统 DPI 缩放）。
        public string SourceFontFamily = AppFonts.DefaultFamily;
        public float SourceFontSize = AppFonts.DefaultSourceSize;
        public string ResultFontFamily = AppFonts.DefaultFamily;
        public float ResultFontSize = AppFonts.DefaultResultSize;

        public static AppSettings CreateDefault()
        {
            return new AppSettings();
        }

        public AppSettings Clone()
        {
            AppSettings copy = new AppSettings();
            copy.ApiKey = ApiKey;
            copy.BaseUrl = BaseUrl;
            copy.Model = Model;
            copy.Target = Target;
            copy.DoubleCopy = DoubleCopy;
            copy.TriggerHotkey = TriggerHotkey;
            copy.FollowSelection = FollowSelection;
            copy.ExplainSelection = ExplainSelection;
            copy.Hotkey = Hotkey;
            copy.AutoStart = AutoStart;
            copy.Theme = Theme;
            copy.PopupWidth = PopupWidth;
            copy.PopupHeight = PopupHeight;
            copy.SourceBoxHeight = SourceBoxHeight;
            copy.ResultBoxHeight = ResultBoxHeight;
            copy.ShowUsage = ShowUsage;
            copy.CheckUpdates = CheckUpdates;
            copy.SourceFontFamily = SourceFontFamily;
            copy.SourceFontSize = SourceFontSize;
            copy.ResultFontFamily = ResultFontFamily;
            copy.ResultFontSize = ResultFontSize;
            return copy;
        }

        /// <summary>把来自文件或界面的值收敛为合法范围，并统一快捷键与主题的标准写法。</summary>
        public void Normalize()
        {
            if (ApiKey == null) ApiKey = string.Empty;
            ApiKey = ApiKey.Trim();
            if (string.IsNullOrWhiteSpace(BaseUrl)) BaseUrl = "https://api.deepseek.com";
            BaseUrl = BaseUrl.Trim();
            if (BaseUrl.IndexOf("://", StringComparison.Ordinal) < 0) BaseUrl = "https://" + BaseUrl;
            if (string.IsNullOrWhiteSpace(Model)) Model = "deepseek-flash";
            Model = Model.Trim();
            Target = Languages.Get(Target).Code;
            Theme = Themes.NormalizeMode(Theme);
            Hotkey = (Hotkey ?? string.Empty).Trim();
            HotkeySpec parsed = null;
            if (Hotkey.Length > 0 && !HotkeySpec.TryParse(Hotkey, out parsed)) Hotkey = string.Empty;
            if (Hotkey.Length > 0) Hotkey = parsed.Text;
            if (string.IsNullOrWhiteSpace(TriggerHotkey)) TriggerHotkey = "Ctrl+C";
            TriggerHotkey = TriggerHotkey.Trim();
            HotkeySpec triggerSpec = null;
            if (!HotkeySpec.TryParse(TriggerHotkey, out triggerSpec)) TriggerHotkey = "Ctrl+C";
            else TriggerHotkey = triggerSpec.Text;
            if (PopupWidth < 0) PopupWidth = 0;
            if (PopupHeight < 0) PopupHeight = 0;
            if (PopupWidth > 10000) PopupWidth = 10000;
            if (PopupHeight > 10000) PopupHeight = 10000;
            if (SourceBoxHeight < 0) SourceBoxHeight = 0;
            if (ResultBoxHeight < 0) ResultBoxHeight = 0;
            if (SourceBoxHeight > 10000) SourceBoxHeight = 10000;
            if (ResultBoxHeight > 10000) ResultBoxHeight = 10000;
            SourceFontFamily = AppFonts.ResolveFamily(SourceFontFamily, AppFonts.DefaultFamily);
            ResultFontFamily = AppFonts.ResolveFamily(ResultFontFamily, AppFonts.DefaultFamily);
            SourceFontSize = AppFonts.NormalizeSize(SourceFontSize, AppFonts.DefaultSourceSize);
            ResultFontSize = AppFonts.NormalizeSize(ResultFontSize, AppFonts.DefaultResultSize);
        }
    }

    /// <summary>落盘 JSON 的数据结构。新增开关使用可空布尔，保证旧版本配置缺省时沿用默认值。</summary>
    internal sealed class SettingsDto
    {
        public int Version { get; set; }
        // DPAPI 加密后的 Base64 文本，明文 API Key 永不写入磁盘。
        public string ApiKeyProtected { get; set; }
        public string BaseUrl { get; set; }
        public string Model { get; set; }
        public string Target { get; set; }
        public bool DoubleCopy { get; set; }
        public string TriggerHotkey { get; set; }
        public bool? FollowSelection { get; set; }
        public bool? ExplainSelection { get; set; }
        public string Hotkey { get; set; }
        public bool AutoStart { get; set; }
        public string Theme { get; set; }
        public int? PopupWidth { get; set; }
        public int? PopupHeight { get; set; }
        public int? SourceBoxHeight { get; set; }
        public int? ResultBoxHeight { get; set; }
        public bool? ShowUsage { get; set; }
        public bool? CheckUpdates { get; set; }
        public string SourceFontFamily { get; set; }
        public float? SourceFontSize { get; set; }
        public string ResultFontFamily { get; set; }
        public float? ResultFontSize { get; set; }
    }

    /// <summary>管理 settings.json 与诊断日志所在的本地数据目录，以及 API Key 的 DPAPI 加解密。</summary>
    internal static class SettingsStore
    {
        // DPAPI 的附加熵，用于区分本程序的数据（并非加密密钥；保护依赖当前 Windows 用户凭据）。
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Zhongyi.ApiKey.v1");
        // 串行化配置文件的读写与替换，避免并发保存相互踩踏。
        private static readonly object FileLock = new object();
        private static string _dataDir;

        // 允许用 ZHONGYI_DATA_DIR 覆盖数据目录，方便测试或多配置隔离；默认在 LocalAppData\Zhongyi。
        public static string DataDir
        {
            get
            {
                if (_dataDir == null)
                {
                    try
                    {
                        string env = Environment.GetEnvironmentVariable("ZHONGYI_DATA_DIR");
                        if (!string.IsNullOrWhiteSpace(env))
                        {
                            _dataDir = Path.GetFullPath(env.Trim());
                        }
                        else
                        {
                            _dataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Zhongyi");
                        }
                    }
                    catch
                    {
                        _dataDir = Path.Combine(Path.GetTempPath(), "Zhongyi");
                    }
                }
                return _dataDir;
            }
        }

        public static string SettingsPath { get { return Path.Combine(DataDir, "settings.json"); } }
        public static string LogPath { get { return Path.Combine(DataDir, "zhongyi.log"); } }

        /// <summary>读取配置；文件损坏或解密失败时回退到默认值，不阻断启动。</summary>
        public static AppSettings Load()
        {
            AppSettings settings = AppSettings.CreateDefault();
            try
            {
                if (File.Exists(SettingsPath))
                {
                    string json = File.ReadAllText(SettingsPath, Encoding.UTF8);
                    JavaScriptSerializer serializer = new JavaScriptSerializer();
                    SettingsDto dto = serializer.Deserialize<SettingsDto>(json);
                    if (dto != null)
                    {
                        if (!string.IsNullOrEmpty(dto.ApiKeyProtected))
                        {
                            try
                            {
                                settings.ApiKey = Unprotect(dto.ApiKeyProtected);
                            }
                            catch (Exception ex)
                            {
                                Diag.Error("Unable to decrypt the saved API key: " + ex.Message);
                                settings.ApiKey = string.Empty;
                            }
                        }
                        if (!string.IsNullOrEmpty(dto.BaseUrl)) settings.BaseUrl = dto.BaseUrl;
                        if (!string.IsNullOrEmpty(dto.Model)) settings.Model = dto.Model;
                        // 旧配置里的 deepseek-chat 已不再作为默认模型，加载时自动迁移到 deepseek-flash。
                        if (dto.Version < 2 && string.Equals(settings.Model, "deepseek-chat", StringComparison.OrdinalIgnoreCase))
                        {
                            settings.Model = "deepseek-flash";
                        }
                        if (!string.IsNullOrEmpty(dto.Target)) settings.Target = dto.Target;
                        if (!string.IsNullOrEmpty(dto.Theme)) settings.Theme = dto.Theme;
                        if (dto.Hotkey != null) settings.Hotkey = dto.Hotkey;
                        if (dto.TriggerHotkey != null) settings.TriggerHotkey = dto.TriggerHotkey;
                        settings.DoubleCopy = dto.DoubleCopy;
                        if (dto.FollowSelection.HasValue) settings.FollowSelection = dto.FollowSelection.Value;
                        if (dto.ExplainSelection.HasValue) settings.ExplainSelection = dto.ExplainSelection.Value;
                        settings.AutoStart = dto.AutoStart;
                        if (dto.PopupWidth.HasValue) settings.PopupWidth = dto.PopupWidth.Value;
                        if (dto.PopupHeight.HasValue) settings.PopupHeight = dto.PopupHeight.Value;
                        if (dto.SourceBoxHeight.HasValue) settings.SourceBoxHeight = dto.SourceBoxHeight.Value;
                        if (dto.ResultBoxHeight.HasValue) settings.ResultBoxHeight = dto.ResultBoxHeight.Value;
                        if (dto.ShowUsage.HasValue) settings.ShowUsage = dto.ShowUsage.Value;
                        if (dto.CheckUpdates.HasValue) settings.CheckUpdates = dto.CheckUpdates.Value;
                        if (!string.IsNullOrEmpty(dto.SourceFontFamily)) settings.SourceFontFamily = dto.SourceFontFamily;
                        if (dto.SourceFontSize.HasValue) settings.SourceFontSize = dto.SourceFontSize.Value;
                        if (!string.IsNullOrEmpty(dto.ResultFontFamily)) settings.ResultFontFamily = dto.ResultFontFamily;
                        if (dto.ResultFontSize.HasValue) settings.ResultFontSize = dto.ResultFontSize.Value;
                    }
                }
            }
            catch (Exception ex)
            {
                Diag.Error("Unable to load settings: " + ex.Message);
            }

            // 开发/自动化用的可选覆盖项：设置环境变量后优先于文件里保存的 API Key。
            try
            {
                string envKey = Environment.GetEnvironmentVariable("ZHONGYI_API_KEY");
                if (!string.IsNullOrWhiteSpace(envKey)) settings.ApiKey = envKey.Trim();
            }
            catch
            {
            }

            settings.Normalize();
            return settings;
        }

        /// <summary>先写同目录临时文件再原子替换，避免进程中断留下半截 settings.json。</summary>
        public static void Save(AppSettings settings)
        {
            settings.Normalize();
            SettingsDto dto = new SettingsDto();
            dto.Version = 9;
            dto.ApiKeyProtected = string.IsNullOrEmpty(settings.ApiKey) ? string.Empty : Protect(settings.ApiKey);
            dto.BaseUrl = settings.BaseUrl;
            dto.Model = settings.Model;
            dto.Target = settings.Target;
            dto.DoubleCopy = settings.DoubleCopy;
            dto.TriggerHotkey = settings.TriggerHotkey;
            dto.FollowSelection = settings.FollowSelection;
            dto.ExplainSelection = settings.ExplainSelection;
            dto.Hotkey = settings.Hotkey;
            dto.AutoStart = settings.AutoStart;
            dto.Theme = settings.Theme;
            dto.PopupWidth = settings.PopupWidth;
            dto.PopupHeight = settings.PopupHeight;
            dto.SourceBoxHeight = settings.SourceBoxHeight;
            dto.ResultBoxHeight = settings.ResultBoxHeight;
            dto.ShowUsage = settings.ShowUsage;
            dto.CheckUpdates = settings.CheckUpdates;
            dto.SourceFontFamily = settings.SourceFontFamily;
            dto.SourceFontSize = settings.SourceFontSize;
            dto.ResultFontFamily = settings.ResultFontFamily;
            dto.ResultFontSize = settings.ResultFontSize;

            JavaScriptSerializer serializer = new JavaScriptSerializer();
            string json = serializer.Serialize(dto);
            lock (FileLock)
            {
                Directory.CreateDirectory(DataDir);
                string temp = SettingsPath + ".tmp";
                File.WriteAllText(temp, json, new UTF8Encoding(false));
                if (File.Exists(SettingsPath))
                {
                    File.Replace(temp, SettingsPath, null);
                }
                else
                {
                    File.Move(temp, SettingsPath);
                }
            }
        }

        private static string Protect(string plainText)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(plainText);
            byte[] encrypted = ProtectedData.Protect(bytes, Entropy, DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(encrypted);
        }

        private static string Unprotect(string protectedText)
        {
            byte[] encrypted = Convert.FromBase64String(protectedText);
            byte[] bytes = ProtectedData.Unprotect(encrypted, Entropy, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(bytes);
        }
    }

    /// <summary>
    /// 只记录时间、线程号、级别与元数据，不记录选中文本、译文、上下文或 API Key。
    /// 由 ZHONGYI_DEBUG=1 / ZHONGYI_TRACE=1 开启更详细的调试输出，日志写失败绝不影响主流程。
    /// </summary>
    internal static class Diag
    {
        // 单个日志文件上限，超出后转存为 .old（共保留两份）。
        public const long MaxLogBytes = 512 * 1024;
        private static readonly object LogLock = new object();
        private static readonly Encoding LogEncoding = new UTF8Encoding(false);
        private static bool _debugChecked;
        private static bool _debug;
        private static bool _traceChecked;
        private static bool _trace;

        public static bool DebugEnabled
        {
            get
            {
                if (!_debugChecked)
                {
                    _debug = IsEnabled("ZHONGYI_DEBUG") || IsEnabled("ZHONGYI_TRACE");
                    _debugChecked = true;
                }
                return _debug;
            }
        }

        public static bool TraceEnabled
        {
            get
            {
                if (!_traceChecked)
                {
                    _trace = IsEnabled("ZHONGYI_TRACE");
                    _traceChecked = true;
                }
                return _trace;
            }
        }

        private static bool IsEnabled(string name)
        {
            return string.Equals(Environment.GetEnvironmentVariable(name), "1", StringComparison.Ordinal);
        }

        public static void Info(string message)
        {
            Write("INFO", message);
        }

        public static void Warn(string message)
        {
            Write("WARN", message);
        }

        public static void Debug(string message)
        {
            if (DebugEnabled) Write("DEBUG", message);
        }

        public static void Error(string message)
        {
            Write("ERROR", message);
        }

        public static void Exception(string context, Exception exception)
        {
            string detail = exception == null ? "(no exception object)" : exception.ToString();
            Write("ERROR", (string.IsNullOrEmpty(context) ? "Exception" : context) + ": " + detail);
        }

        public static void WarnException(string context, Exception exception)
        {
            string detail = exception == null ? "(no exception object)" : exception.ToString();
            Write("WARN", (string.IsNullOrEmpty(context) ? "Warning" : context) + ": " + detail);
        }

        // 日志写失败时做有限次退避重试，应对杀软/同步盘短暂占用文件。
        private static void Write(string level, string message)
        {
            try
            {
                lock (LogLock)
                {
                    Directory.CreateDirectory(SettingsStore.DataDir);
                    string path = SettingsStore.LogPath;
                    string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") +
                                  " [" + level + "][T" + Thread.CurrentThread.ManagedThreadId.ToString() + "] " +
                                  (message ?? string.Empty) + Environment.NewLine;
                    for (int attempt = 0; attempt < 4; attempt++)
                    {
                        try
                        {
                            try
                            {
                                FileInfo info = new FileInfo(path);
                                if (info.Exists && info.Length > MaxLogBytes)
                                {
                                    string old = path + ".old";
                                    if (File.Exists(old)) File.Delete(old);
                                    File.Move(path, old);
                                }
                            }
                            catch
                            {
                            }
                            File.AppendAllText(path, line, LogEncoding);
                            return;
                        }
                        catch (IOException)
                        {
                            if (attempt == 3) return;
                            Thread.Sleep(15 * (attempt + 1));
                        }
                        catch (UnauthorizedAccessException)
                        {
                            if (attempt == 3) return;
                            Thread.Sleep(15 * (attempt + 1));
                        }
                    }
                }
            }
            catch
            {
                // 诊断设施绝不能把主程序带崩。
            }
        }

        internal static string ReadLogsForReport()
        {
            lock (LogLock)
            {
                StringBuilder sb = new StringBuilder();
                AppendLogSection(sb, SettingsStore.LogPath + ".old", "zhongyi.log.old");
                AppendLogSection(sb, SettingsStore.LogPath, "zhongyi.log");
                if (sb.Length == 0) sb.AppendLine("(no log entries)");
                return sb.ToString();
            }
        }

        private static void AppendLogSection(StringBuilder sb, string path, string label)
        {
            try
            {
                if (!File.Exists(path)) return;
                string text = File.ReadAllText(path, Encoding.UTF8);
                if (text.Length == 0) return;
                sb.AppendLine("----- " + label + " (" + text.Length.ToString() + " chars) -----");
                sb.AppendLine(text.TrimEnd());
                sb.AppendLine();
            }
            catch (Exception ex)
            {
                sb.AppendLine("(unable to read " + label + ": " + ex.GetType().Name + ")");
            }
        }
    }

    internal sealed class LanguageOption
    {
        public string Code;
        public string Chip;
        public string Name;
        public string Prompt;
    }

    /// <summary>支持的目标语言列表；Code 用于配置与缓存键，Prompt 用于拼接提示词。</summary>
    internal static class Languages
    {
        // auto 表示按源文语种自动决定方向：主要是中文则译英，否则译简体中文。
        public static readonly LanguageOption[] All = new LanguageOption[]
        {
            Make("auto", "智能", "智能中↔英", "If the source text is mainly in Chinese, translate it into English; otherwise, translate it into Simplified Chinese."),
            Make("zh-CN", "简体", "简体中文", "Simplified Chinese (简体中文)"),
            Make("zh-TW", "繁體", "繁體中文", "Traditional Chinese (繁體中文)"),
            Make("en", "English", "English", "English"),
            Make("ja", "日本語", "日本語", "Japanese (日本語)"),
            Make("ko", "한국어", "한국어", "Korean (한국어)")
        };

        private static LanguageOption Make(string code, string chip, string name, string prompt)
        {
            LanguageOption option = new LanguageOption();
            option.Code = code;
            option.Chip = chip;
            option.Name = name;
            option.Prompt = prompt;
            return option;
        }

        public static LanguageOption Get(string code)
        {
            for (int i = 0; i < All.Length; i++)
            {
                if (string.Equals(All[i].Code, code, StringComparison.OrdinalIgnoreCase)) return All[i];
            }
            return All[0];
        }
    }
}
