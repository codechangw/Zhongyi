using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace Zhongyi
{
    internal sealed class AppSettings
    {
        public string ApiKey = string.Empty;
        public string BaseUrl = "https://api.deepseek.com";
        public string Model = "deepseek-flash";
        public string Target = "auto";
        public bool DoubleCopy = true;
        public string TriggerHotkey = "Ctrl+C";
        public bool FollowSelection = true;
        public bool ExplainSelection = true;
        public string Hotkey = string.Empty;
        public bool AutoStart = false;
        public string Theme = "system";
        public int PopupWidth = 0;
        public int PopupHeight = 0;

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
            return copy;
        }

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
        }
    }

    internal sealed class SettingsDto
    {
        public int Version { get; set; }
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
    }

    internal static class SettingsStore
    {
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Zhongyi.ApiKey.v1");
        private static readonly object FileLock = new object();
        private static string _dataDir;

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
                    }
                }
            }
            catch (Exception ex)
            {
                Diag.Error("Unable to load settings: " + ex.Message);
            }

            // A convenient, deliberately optional escape hatch for development and automation.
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

        public static void Save(AppSettings settings)
        {
            settings.Normalize();
            SettingsDto dto = new SettingsDto();
            dto.Version = 5;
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

    internal static class Diag
    {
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
                // Diagnostics must never take the application down.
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

    internal static class Languages
    {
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
