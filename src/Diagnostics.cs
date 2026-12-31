using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Security.Principal;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Zhongyi
{
    /// <summary>
    /// 维护有上限的诊断痕迹并生成一份可直接发送的可分享报告。
    /// 绝不记录选中文本、译文、上下文文本或 API Key。
    /// </summary>
    internal static class Diagnostics
    {
        // 会话标记：启动时创建、正常退出时删除；残留即说明上次进程异常终止。
        private const string MarkerName = "session.lock";

        public static bool PreviousSessionAbnormal { get; private set; }
        public static string PreviousSessionInfo { get; private set; }
        public static string MarkerPath { get { return Path.Combine(SettingsStore.DataDir, MarkerName); } }

        /// <summary>检查上次会话标记、记录本次启动环境，并写入新的会话标记。</summary>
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

            Diag.Info("========== 中意启动 ==========");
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

        /// <summary>汇总环境、脱敏后的设置摘要、近期崩溃事件与滚动日志，生成一份可发送的纯文本报告。</summary>
        public static string BuildReport(AppSettings settings)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("中意诊断日志 / Zhongyi diagnostics");
            sb.AppendLine("说明: 本文件用于排查自动退出、快捷键取词和翻译显示问题；包含环境、设置摘要、近期 Windows 崩溃事件与日志，不会包含 API Key。");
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
            AppendRecentCrashEvents(sb);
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
                " explainSelection=" + settings.ExplainSelection.ToString() +
                " showUsage=" + settings.ShowUsage.ToString() +
                " popupSize=" + settings.PopupWidth.ToString() + "x" + settings.PopupHeight.ToString() +
                " sourceBoxHeight=" + settings.SourceBoxHeight.ToString() +
                " resultBoxHeight=" + settings.ResultBoxHeight.ToString());
                sb.AppendLine("hotkey=" + (string.IsNullOrEmpty(settings.Hotkey) ? "(none)" : Safe(settings.Hotkey)));
                sb.AppendLine("autoStart=" + settings.AutoStart.ToString() + " theme=" + Safe(settings.Theme) +
                              " checkUpdates=" + settings.CheckUpdates.ToString());
                sb.AppendLine("sourceFont=" + Safe(settings.SourceFontFamily) + " " + AppFonts.FormatSize(settings.SourceFontSize) +
                              " resultFont=" + Safe(settings.ResultFontFamily) + " " + AppFonts.FormatSize(settings.ResultFontSize));
                sb.AppendLine("apiKeyConfigured=" + (!string.IsNullOrEmpty(settings.ApiKey)).ToString());
            }
            sb.AppendLine();
            sb.AppendLine("===== 日志（最近 " + (Diag.MaxLogBytes / 1024L).ToString() + " KiB x 2，超出自动滚动） =====");
            sb.Append(Diag.ReadLogsForReport());
            return sb.ToString();
        }

        // 通过 Windows Event Log 查询近 7 天提及 Zhongyi 的崩溃/挂起事件；权限不足时只记录失败原因。
        private static void AppendRecentCrashEvents(StringBuilder sb)
        {
            sb.AppendLine("===== 最近的 Windows 崩溃事件（Application 日志，最近 7 天） =====");
            try
            {
                DateTime sinceUtc = DateTime.UtcNow.AddDays(-7);
                string since = sinceUtc.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
                string query = "*[System[(Provider[@Name='Application Error' or @Name='.NET Runtime' or " +
                               "@Name='Windows Error Reporting' or @Name='Application Hang']) and " +
                               "TimeCreated[@SystemTime >= '" + since + "']]]";
                EventLogQuery eventQuery = new EventLogQuery("Application", PathType.LogName, query);
                List<string> matches = new List<string>();
                using (EventLogReader reader = new EventLogReader(eventQuery))
                {
                    while (true)
                    {
                        EventRecord record = reader.ReadEvent();
                        if (record == null) break;
                        try
                        {
                            string xml = null;
                            try { xml = record.ToXml(); } catch { }
                            bool mentionsApp = xml != null && xml.IndexOf("Zhongyi", StringComparison.OrdinalIgnoreCase) >= 0;
                            string message = null;
                            if (mentionsApp)
                            {
                                try { message = record.FormatDescription(); } catch { }
                                if (string.IsNullOrEmpty(message))
                                {
                                    message = "(event message unavailable; raw event XML follows)\n" + xml;
                                }
                            }
                            if (!string.IsNullOrEmpty(message))
                            {
                                DateTime? created = record.TimeCreated;
                                StringBuilder entry = new StringBuilder();
                                entry.Append(created.HasValue ? created.Value.ToString("yyyy-MM-dd HH:mm:ss") : "(no time)");
                                entry.Append(" | ").Append(record.ProviderName ?? "?");
                                entry.Append(" | ID ").Append(record.Id.ToString());
                                entry.AppendLine();
                                string clean = message.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
                                if (clean.Length > 2400) clean = clean.Substring(0, 2400) + "\n...(truncated)";
                                entry.Append(clean);
                                matches.Add(entry.ToString());
                                if (matches.Count > 20) matches.RemoveAt(0);
                            }
                        }
                        finally
                        {
                            record.Dispose();
                        }
                    }
                }
                if (matches.Count == 0)
                {
                    sb.AppendLine("未找到最近 7 天包含 Zhongyi 的 Application Error / .NET Runtime / Windows Error Reporting 事件。");
                    sb.AppendLine("如果进程是被系统或安全软件直接终止，也可能不会留下 WER 事件。");
                }
                else
                {
                    for (int i = matches.Count - 1; i >= 0; i--)
                    {
                        sb.AppendLine("-----");
                        sb.AppendLine(matches[i]);
                    }
                }
            }
            catch (Exception ex)
            {
                sb.AppendLine("(无法读取 Application 事件日志: " + ex.GetType().Name + ": " + ex.Message + ")");
            }
            sb.AppendLine();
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

        // 报告里只保留 API 地址的协议+主机部分，避免带出路径或查询串中的敏感信息。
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
