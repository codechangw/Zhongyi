using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Security.Principal;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Zhongyi
{
    /// <summary>
    /// Keeps a short, bounded diagnostic trail and builds a single shareable report.
    /// It never records selected text, translations, context text or the API key.
    /// </summary>
    internal static class Diagnostics
    {
        private const string MarkerName = "session.lock";

        public static bool PreviousSessionAbnormal { get; private set; }
        public static string PreviousSessionInfo { get; private set; }
        public static string MarkerPath { get { return Path.Combine(SettingsStore.DataDir, MarkerName); } }

        public static void BeginSession()
        {
            PreviousSessionAbnormal = false;
            PreviousSessionInfo = string.Empty;
            try
            {
                string marker = MarkerPath;
                if (File.Exists(marker))
                {
                    string previous = string.Empty;
                    try { previous = File.ReadAllText(marker, Encoding.UTF8).Trim(); } catch { }
                    PreviousSessionAbnormal = true;
                    PreviousSessionInfo = previous;
                    Diag.Warn("Previous session did not exit normally. marker=[" + OneLine(previous) + "]");
                }
            }
            catch (Exception ex)
            {
                Diag.Debug("Unable to inspect session marker: " + ex.Message);
            }

            Diag.Info("========== 中译启动 ==========");
            Diag.Info("version=" + Ui.Version +
                      " assembly=" + AssemblyVersion() +
                      " os=" + Environment.OSVersion.VersionString +
                      " os64=" + Environment.Is64BitOperatingSystem +
                      " proc64=" + Environment.Is64BitProcess +
                      " clr=" + Environment.Version +
                      " cpus=" + Environment.ProcessorCount);
            try
            {
                Diag.Info("exe=" + Application.ExecutablePath + " dataDir=" + SettingsStore.DataDir);
            }
            catch
            {
            }
            if (PreviousSessionAbnormal)
            {
                Diag.Info("previous-session=abnormal");
            }

            try
            {
                Directory.CreateDirectory(SettingsStore.DataDir);
                File.WriteAllText(MarkerPath,
                    "pid=" + Process.GetCurrentProcess().Id.ToString() +
                    "; started=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") +
                    "; version=" + Ui.Version + Environment.NewLine,
                    new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                Diag.Debug("Unable to write session marker: " + ex.Message);
            }
        }

        public static void EndSession()
        {
            Diag.Info("正常退出");
            try
            {
                if (File.Exists(MarkerPath)) File.Delete(MarkerPath);
            }
            catch (Exception ex)
            {
                Diag.Debug("Unable to remove session marker: " + ex.Message);
            }
        }

        public static string BuildReport(AppSettings settings)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("中译诊断日志 / Zhongyi diagnostics");
            sb.AppendLine("说明: 本文件用于排查自动退出、快捷键取词和翻译显示问题；不会包含 API Key。");
            sb.AppendLine("生成时间: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss zzz"));
            sb.AppendLine("程序版本: " + Ui.Version + " (assembly " + AssemblyVersion() + ")");
            sb.AppendLine("可执行文件: " + Safe(Application.ExecutablePath));
            sb.AppendLine("数据目录: " + Safe(SettingsStore.DataDir));
            sb.AppendLine("操作系统: " + Environment.OSVersion.VersionString +
                          " | OS64=" + Environment.Is64BitOperatingSystem +
                          " | 进程64=" + Environment.Is64BitProcess);
            sb.AppendLine(".NET Framework: " + DotNetRelease() + " | CLR=" + Environment.Version);
            sb.AppendLine("CPU: " + Environment.ProcessorCount.ToString() + " logical");
            sb.AppendLine("区域: " + System.Globalization.CultureInfo.CurrentCulture.Name +
                          " | UI=" + System.Globalization.CultureInfo.CurrentUICulture.Name);
            sb.AppendLine("管理员权限: " + (IsElevated() ? "yes" : "no"));
            sb.AppendLine("命令行: " + Safe(Environment.CommandLine));
            sb.AppendLine("UI Automation: " + DescribeUia());
            try
            {
                Process process = Process.GetCurrentProcess();
                sb.AppendLine("内存: workingSet=" + (process.WorkingSet64 / 1048576L).ToString() + " MB" +
                              " private=" + (process.PrivateMemorySize64 / 1048576L).ToString() + " MB");
            }
            catch
            {
            }
            try
            {
                using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
                {
                    sb.AppendLine("DPI: " + g.DpiX.ToString("0.#") + "x" + g.DpiY.ToString("0.#"));
                }
                foreach (Screen screen in Screen.AllScreens)
                {
                    sb.AppendLine("显示器: primary=" + screen.Primary + " bounds=" + screen.Bounds + " working=" + screen.WorkingArea);
                }
            }
            catch
            {
            }
            sb.AppendLine("诊断开关: ZHONGYI_DEBUG=" + (Diag.DebugEnabled ? "on" : "off") +
                          " ZHONGYI_TRACE=" + (Diag.TraceEnabled ? "on" : "off") +
                          " ZHONGYI_API_KEY=" + (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ZHONGYI_API_KEY")) ? "not-set" : "set"));
            sb.AppendLine("日志上限: " + (Diag.MaxLogBytes / 1024L).ToString() + " KiB x 2 (zhongyi.log + zhongyi.log.old)");
            if (PreviousSessionAbnormal)
            {
                sb.AppendLine("上次会话: 未正常退出 [" + OneLine(PreviousSessionInfo) + "]");
            }
            else
            {
                sb.AppendLine("上次会话: 未检测到异常退出标记（可能正常退出，或来自未启用会话标记的旧版本）");
            }
            sb.AppendLine("当前会话标记: " + Safe(MarkerPath));
            sb.AppendLine();
            sb.AppendLine("===== 设置摘要（不包含 API Key） =====");
            if (settings == null)
            {
                sb.AppendLine("(settings unavailable)");
            }
            else
            {
                sb.AppendLine("model=" + Safe(settings.Model));
                sb.AppendLine("baseUrl=" + SafeBaseUrl(settings.BaseUrl));
                sb.AppendLine("target=" + Safe(settings.Target));
                sb.AppendLine("doubleCopy=" + settings.DoubleCopy.ToString() +
                              " triggerHotkey=" + Safe(settings.TriggerHotkey));
                sb.AppendLine("followSelection=" + settings.FollowSelection.ToString() +
                              " explainSelection=" + settings.ExplainSelection.ToString());
                sb.AppendLine("hotkey=" + (string.IsNullOrEmpty(settings.Hotkey) ? "(none)" : Safe(settings.Hotkey)));
                sb.AppendLine("autoStart=" + settings.AutoStart.ToString() + " theme=" + Safe(settings.Theme));
                sb.AppendLine("apiKeyConfigured=" + (!string.IsNullOrEmpty(settings.ApiKey)).ToString());
            }
            sb.AppendLine();
            sb.AppendLine("===== 日志（最近 " + (Diag.MaxLogBytes / 1024L).ToString() + " KiB x 2，超出自动滚动） =====");
            sb.Append(Diag.ReadLogsForReport());
            return sb.ToString();
        }

        private static string AssemblyVersion()
        {
            try
            {
                Version version = Assembly.GetExecutingAssembly().GetName().Version;
                return version == null ? "unknown" : version.ToString();
            }
            catch
            {
                return "unknown";
            }
        }

        private static string DotNetRelease()
        {
            try
            {
                RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
                using (baseKey)
                using (RegistryKey key = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full"))
                {
                    if (key != null)
                    {
                        object release = key.GetValue("Release");
                        object version = key.GetValue("Version");
                        if (release != null)
                        {
                            return (version == null ? "4.x" : version.ToString()) + " (release " + release.ToString() + ")";
                        }
                    }
                }
            }
            catch
            {
            }
            return "(unknown)";
        }

        private static string DescribeUia()
        {
            try
            {
                Type element = Type.GetType(
                    "System.Windows.Automation.AutomationElement, UIAutomationClient, Version=4.0.0.0, Culture=neutral, PublicKeyToken=31bf3856ad364e35",
                    false);
                if (element == null)
                {
                    element = Type.GetType("System.Windows.Automation.AutomationElement, UIAutomationClient", false);
                }
                if (element == null) return "UIAutomationClient type not found";
                return "available (" + element.Assembly.FullName + ")";
            }
            catch (Exception ex)
            {
                return "load failed: " + ex.GetType().Name + ": " + ex.Message;
            }
        }

        private static bool IsElevated()
        {
            try
            {
                WindowsIdentity identity = WindowsIdentity.GetCurrent();
                WindowsPrincipal principal = new WindowsPrincipal(identity);
                return principal.IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch
            {
                return false;
            }
        }

        private static string SafeBaseUrl(string value)
        {
            Uri uri;
            if (Uri.TryCreate(value ?? string.Empty, UriKind.Absolute, out uri))
            {
                return uri.GetLeftPart(UriPartial.Authority);
            }
            return "(invalid)";
        }

        private static string Safe(string value)
        {
            return string.IsNullOrEmpty(value) ? string.Empty : value.Replace("\r", " ").Replace("\n", " ");
        }

        private static string OneLine(string value)
        {
            return Safe(value).Trim();
        }
    }
}
