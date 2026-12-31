// 启动时检查 GitHub 最新 Release；用户确认后下载、校验并交给独立脚本替换当前 exe 并重启。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Zhongyi
{
    /// <summary>更新流程中的中文错误信息。</summary>
    internal sealed class UpdateException : Exception
    {
        public UpdateException(string message) : base(message) { }
        public UpdateException(string message, Exception inner) : base(message, inner) { }
    }

    internal sealed class UpdateInfo
    {
        public Version Version;
        public string TagName = string.Empty;
        public string DownloadUrl = string.Empty;
        public string ReleaseUrl = string.Empty;
        public long AssetSize;
    }

    internal static class UpdateService
    {
        public const string LatestReleaseApiUrl = "https://api.github.com/repos/codechangw/Zhongyi/releases/latest";
        private const string AssetName = "Zhongyi.exe";
        private static readonly HttpClient Http = CreateHttpClient();
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();

        static UpdateService()
        {
            try
            {
                // 与 DeepSeek 请求一致，显式打开 TLS 1.2，兼容较旧的 .NET Framework 设置。
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
            }
            catch
            {
            }
        }

        public static Version CurrentVersion
        {
            get { return NormalizeVersion(Assembly.GetExecutingAssembly().GetName().Version); }
        }

        private static HttpClient CreateHttpClient()
        {
            HttpClientHandler handler = new HttpClientHandler();
            handler.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            handler.UseCookies = false;
            HttpClient client = new HttpClient(handler);
            client.Timeout = TimeSpan.FromMinutes(5);
            return client;
        }

        internal static Version NormalizeVersion(Version version)
        {
            if (version == null) return new Version(0, 0, 0, 0);
            int build = version.Build < 0 ? 0 : version.Build;
            int revision = version.Revision < 0 ? 0 : version.Revision;
            return new Version(version.Major, version.Minor, build, revision);
        }

        internal static string FormatVersion(Version version)
        {
            if (version == null) return "0.0.0";
            Version v = NormalizeVersion(version);
            string text = v.Major.ToString(CultureInfo.InvariantCulture) + "." +
                          v.Minor.ToString(CultureInfo.InvariantCulture) + "." +
                          v.Build.ToString(CultureInfo.InvariantCulture);
            if (v.Revision > 0) text += "." + v.Revision.ToString(CultureInfo.InvariantCulture);
            return text;
        }

        internal static Version ParseTagVersion(string tagName)
        {
            if (string.IsNullOrEmpty(tagName)) return null;
            string text = tagName.Trim();
            if (text.StartsWith("v", StringComparison.OrdinalIgnoreCase)) text = text.Substring(1);
            int suffix = text.IndexOfAny(new char[] { '-', '+', ' ' });
            if (suffix >= 0) text = text.Substring(0, suffix);
            Version version;
            if (!Version.TryParse(text, out version)) return null;
            return NormalizeVersion(version);
        }

        private static string GetString(Dictionary<string, object> values, string key)
        {
            object value;
            if (values == null || !values.TryGetValue(key, out value) || value == null) return string.Empty;
            return Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
        }

        private static bool GetBool(Dictionary<string, object> values, string key)
        {
            object value;
            if (values == null || !values.TryGetValue(key, out value) || value == null) return false;
            if (value is bool) return (bool)value;
            bool parsed;
            return bool.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), out parsed) && parsed;
        }

        private static long GetLong(Dictionary<string, object> values, string key)
        {
            object value;
            if (values == null || !values.TryGetValue(key, out value) || value == null) return 0;
            try
            {
                return Convert.ToInt64(value, CultureInfo.InvariantCulture);
            }
            catch
            {
                return 0;
            }
        }

        /// <summary>解析 GitHub releases/latest 返回的 JSON；只有比 currentVersion 更新的正式版本才返回结果。</summary>
        internal static UpdateInfo ParseLatestRelease(string json, Version currentVersion)
        {
            Dictionary<string, object> root;
            try
            {
                root = Json.DeserializeObject(json) as Dictionary<string, object>;
            }
            catch (Exception ex)
            {
                throw new UpdateException("检查更新失败：服务器返回内容无法解析。", ex);
            }
            if (root == null) return null;
            if (GetBool(root, "draft") || GetBool(root, "prerelease")) return null;

            string tagName = GetString(root, "tag_name");
            Version latest = ParseTagVersion(tagName);
            if (latest == null) throw new UpdateException("检查更新失败：无法识别版本号 " + tagName + "。");
            if (latest <= NormalizeVersion(currentVersion)) return null;

            string downloadUrl = string.Empty;
            long assetSize = 0;
            object assetsValue;
            if (root.TryGetValue("assets", out assetsValue))
            {
                object[] assets = assetsValue as object[];
                if (assets != null)
                {
                    for (int i = 0; i < assets.Length; i++)
                    {
                        Dictionary<string, object> asset = assets[i] as Dictionary<string, object>;
                        if (asset == null) continue;
                        string name = GetString(asset, "name");
                        if (!string.Equals(name, AssetName, StringComparison.OrdinalIgnoreCase)) continue;
                        downloadUrl = GetString(asset, "browser_download_url");
                        assetSize = GetLong(asset, "size");
                        break;
                    }
                }
            }
            if (string.IsNullOrEmpty(downloadUrl))
            {
                throw new UpdateException("发现新版本 " + tagName + "，但发布中缺少 Zhongyi.exe 下载附件。");
            }

            UpdateInfo info = new UpdateInfo();
            info.Version = latest;
            info.TagName = tagName;
            info.DownloadUrl = downloadUrl;
            info.ReleaseUrl = GetString(root, "html_url");
            info.AssetSize = assetSize;
            return info;
        }

        /// <summary>查询 GitHub 最新正式 Release；已是最新时返回 null。</summary>
        public static async Task<UpdateInfo> CheckForUpdateAsync(Version currentVersion, CancellationToken cancellationToken)
        {
            if (currentVersion == null) currentVersion = CurrentVersion;
            using (CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                timeout.CancelAfter(15000);
                try
                {
                    using (HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, LatestReleaseApiUrl))
                    {
                        request.Headers.UserAgent.ParseAdd("Zhongyi/" + FormatVersion(currentVersion));
                        request.Headers.Accept.ParseAdd("application/vnd.github+json");
                        using (HttpResponseMessage response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false))
                        {
                            if (response.StatusCode == HttpStatusCode.NotFound) return null;
                            if (!response.IsSuccessStatusCode)
                            {
                                throw new UpdateException("检查更新失败：GitHub 返回 " + ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture) + "。");
                            }
                            string json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                            return ParseLatestRelease(json, currentVersion);
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    if (cancellationToken.IsCancellationRequested) throw;
                    throw new UpdateException("检查更新超时，请稍后重试。");
                }
                catch (UpdateException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    throw new UpdateException("检查更新失败：" + ex.Message, ex);
                }
            }
        }

        /// <summary>下载 Release 中的 Zhongyi.exe 到目标路径；返回下载的字节数。</summary>
        public static async Task DownloadUpdateAsync(UpdateInfo info, string destinationPath, Action<int> progress, CancellationToken cancellationToken)
        {
            if (info == null || string.IsNullOrEmpty(info.DownloadUrl)) throw new UpdateException("没有可用的更新下载地址。");
            if (string.IsNullOrEmpty(destinationPath)) throw new UpdateException("没有有效的更新保存路径。");
            string directory = Path.GetDirectoryName(destinationPath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            try
            {
                using (HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, info.DownloadUrl))
                {
                    request.Headers.UserAgent.ParseAdd("Zhongyi/" + FormatVersion(CurrentVersion));
                    request.Headers.Accept.ParseAdd("application/octet-stream");
                    using (HttpResponseMessage response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false))
                    {
                        if (!response.IsSuccessStatusCode)
                        {
                            throw new UpdateException("下载更新失败：GitHub 返回 " + ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture) + "。");
                        }
                        long total = response.Content.Headers.ContentLength ?? info.AssetSize;
                        using (Stream input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using (FileStream output = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None))
                        {
                            byte[] buffer = new byte[81920];
                            long received = 0;
                            int lastPercent = -1;
                            int read;
                            while ((read = await input.ReadAsync(buffer, 0, buffer.Length, cancellationToken).ConfigureAwait(false)) > 0)
                            {
                                await output.WriteAsync(buffer, 0, read, cancellationToken).ConfigureAwait(false);
                                received += read;
                                if (progress != null && total > 0)
                                {
                                    int percent = (int)Math.Min(100, received * 100 / total);
                                    if (percent != lastPercent)
                                    {
                                        lastPercent = percent;
                                        progress(percent);
                                    }
                                }
                            }
                            output.Flush();
                            if (progress != null && lastPercent != 100) progress(100);
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (UpdateException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new UpdateException("下载更新失败：" + ex.Message, ex);
            }
        }

        /// <summary>校验下载的 PE 文件大小与程序集版本，避免把不完整或错误的内容替换到程序位置。</summary>
        internal static void ValidateDownloadedExecutable(string path, UpdateInfo info)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) throw new UpdateException("下载的更新文件不存在。");
            long length = new FileInfo(path).Length;
            if (length < 1024) throw new UpdateException("下载的更新文件不完整。");
            if (info.AssetSize > 0 && length != info.AssetSize)
            {
                throw new UpdateException("下载的更新文件大小与发布信息不一致。");
            }
            Version actual;
            try
            {
                actual = NormalizeVersion(AssemblyName.GetAssemblyName(path).Version);
            }
            catch (Exception ex)
            {
                throw new UpdateException("下载的更新文件不是有效的程序。", ex);
            }
            if (actual != NormalizeVersion(info.Version))
            {
                throw new UpdateException("下载的更新文件版本与发布信息不一致（实际 " + FormatVersion(actual) + "，期望 " + FormatVersion(info.Version) + "）。");
            }
        }

        private static string PsQuote(string value)
        {
            return "'" + (value ?? string.Empty).Replace("'", "''") + "'";
        }

        /// <summary>生成等待旧进程退出、替换 exe 并重启的 PowerShell 脚本。</summary>
        internal static string BuildUpdaterScript(string newExePath, string targetExePath, int currentPid, string logPath)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("$ErrorActionPreference = 'Stop'");
            sb.AppendLine("$target = " + PsQuote(targetExePath));
            sb.AppendLine("$new = " + PsQuote(newExePath));
            sb.AppendLine("$backup = $target + '.bak'");
            sb.AppendLine("$log = " + PsQuote(logPath));
            sb.AppendLine("function Write-UpdateLog([string]$message) {");
            sb.AppendLine("    try {");
            sb.AppendLine("        $dir = Split-Path -Parent $log;");
            sb.AppendLine("        if ($dir -and -not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }");
            sb.AppendLine("        Add-Content -LiteralPath $log -Value ((Get-Date).ToString('yyyy-MM-dd HH:mm:ss') + ' ' + $message) -Encoding UTF8");
            sb.AppendLine("    } catch { }");
            sb.AppendLine("}");
            sb.AppendLine("function Copy-WithRetry([string]$source, [string]$destination, [int]$attempts) {");
            sb.AppendLine("    for ($i = 0; $i -lt $attempts; $i++) {");
            sb.AppendLine("        try {");
            sb.AppendLine("            Copy-Item -LiteralPath $source -Destination $destination -Force -ErrorAction Stop");
            sb.AppendLine("            return $true");
            sb.AppendLine("        } catch {");
            sb.AppendLine("            if ($i -eq 0) { Write-UpdateLog ('Copy busy, will retry: ' + $_.Exception.Message) }");
            sb.AppendLine("            Start-Sleep -Milliseconds 200");
            sb.AppendLine("        }");
            sb.AppendLine("    }");
            sb.AppendLine("    return $false");
            sb.AppendLine("}");
            sb.AppendLine("Write-UpdateLog 'Updater started; waiting for old process to exit'");
            sb.AppendLine("try {");
            string pidText = currentPid.ToString(CultureInfo.InvariantCulture);
            // 不用 Wait-Process：部分环境里它可能直接抛错；改为自己轮询，并在旧进程超时未退出时安全地强制结束它。
            sb.AppendLine("    $waitStart = Get-Date");
            sb.AppendLine("    while (((Get-Date) - $waitStart).TotalSeconds -lt 10) {");
            sb.AppendLine("        $old = Get-Process -Id " + pidText + " -ErrorAction SilentlyContinue");
            sb.AppendLine("        if (-not $old) { break }");
            sb.AppendLine("        Start-Sleep -Milliseconds 200");
            sb.AppendLine("    }");
            sb.AppendLine("    $old = Get-Process -Id " + pidText + " -ErrorAction SilentlyContinue");
            sb.AppendLine("    if ($old) {");
            sb.AppendLine("        $sameExe = $false");
            sb.AppendLine("        try {");
            sb.AppendLine("            if ($old.Path) {");
            sb.AppendLine("                $oldFull = [System.IO.Path]::GetFullPath($old.Path)");
            sb.AppendLine("                $targetFull = [System.IO.Path]::GetFullPath($target)");
            sb.AppendLine("                if ([string]::Equals($oldFull, $targetFull, [System.StringComparison]::OrdinalIgnoreCase)) { $sameExe = $true }");
            sb.AppendLine("            }");
            sb.AppendLine("        } catch { }");
            sb.AppendLine("        if (-not $sameExe) { throw '旧版本进程仍未退出，且进程路径与目标程序不一致。' }");
            sb.AppendLine("        Write-UpdateLog 'Old process did not exit within 10s; terminating it'");
            sb.AppendLine("        try { Stop-Process -Id " + pidText + " -Force -ErrorAction Stop } catch { }");
            sb.AppendLine("        try { [void]$old.WaitForExit(5000) } catch { }");
            sb.AppendLine("        if (Get-Process -Id " + pidText + " -ErrorAction SilentlyContinue) { throw '无法结束旧版本进程，请手动关闭后重试。' }");
            sb.AppendLine("        Remove-Item -LiteralPath (Join-Path (Split-Path -Parent $log) 'session.lock') -Force -ErrorAction SilentlyContinue");
            sb.AppendLine("    }");
            sb.AppendLine("    if (-not (Test-Path -LiteralPath $new)) { throw '找不到已下载的更新文件。' }");
            sb.AppendLine("    if (Test-Path -LiteralPath $backup) { Remove-Item -LiteralPath $backup -Force }");
            sb.AppendLine("    if (-not (Copy-WithRetry $target $backup 25)) { throw '无法备份当前程序文件。' }");
            sb.AppendLine("    try {");
            // 旧进程刚退出时 exe 可能仍被文件系统/安全软件短暂占用，替换必须重试而不是一次失败就放弃。
            sb.AppendLine("        if (-not (Copy-WithRetry $new $target 150)) { throw '替换程序文件失败：目标文件持续被占用。' }");
            sb.AppendLine("        Remove-Item -LiteralPath $new -Force -ErrorAction SilentlyContinue");
            sb.AppendLine("        Start-Process -FilePath $target");
            sb.AppendLine("        Start-Sleep -Milliseconds 800");
            sb.AppendLine("        Remove-Item -LiteralPath $backup -Force -ErrorAction SilentlyContinue");
            sb.AppendLine("        Write-UpdateLog 'Update installed; new version started'");
            sb.AppendLine("    } catch {");
            sb.AppendLine("        if (Test-Path -LiteralPath $backup) {");
            sb.AppendLine("            $restored = Copy-WithRetry $backup $target 50");
            sb.AppendLine("            Write-UpdateLog ('Rollback result: ' + $restored)");
            sb.AppendLine("        }");
            sb.AppendLine("        throw");
            sb.AppendLine("    }");
            sb.AppendLine("} catch {");
            sb.AppendLine("    Write-UpdateLog ('Update failed: ' + $_.Exception.Message)");
            sb.AppendLine("    try {");
            sb.AppendLine("        Add-Type -AssemblyName System.Windows.Forms");
            sb.AppendLine("        [System.Windows.Forms.MessageBox]::Show('自动更新失败：' + $_.Exception.Message + \"`n`n请从 GitHub Releases 手动下载最新版本。\", '中意更新失败', [System.Windows.Forms.MessageBoxButtons]::OK, [System.Windows.Forms.MessageBoxIcon]::Error) | Out-Null");
            sb.AppendLine("    } catch { }");
            sb.AppendLine("} finally {");
            sb.AppendLine("    Remove-Item -LiteralPath $PSCommandPath -Force -ErrorAction SilentlyContinue");
            sb.AppendLine("}");
            return sb.ToString();
        }

        /// <summary>启动独立的 PowerShell 更新脚本；调用方随后应尽快退出当前进程。</summary>
        public static Process StartUpdater(string newExePath, string targetExePath, int currentPid)
        {
            string tempScript = Path.Combine(Path.GetTempPath(), "Zhongyi-updater-" + Guid.NewGuid().ToString("N") + ".ps1");
            string logPath = Path.Combine(SettingsStore.DataDir, "update.log");
            string script = BuildUpdaterScript(newExePath, targetExePath, currentPid, logPath);
            File.WriteAllText(tempScript, script, new UTF8Encoding(true));
            string powershell = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell\\v1.0\\powershell.exe");
            if (!File.Exists(powershell)) powershell = "powershell.exe";
            ProcessStartInfo start = new ProcessStartInfo();
            start.FileName = powershell;
            start.Arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + tempScript + "\"";
            start.UseShellExecute = false;
            start.CreateNoWindow = true;
            start.WindowStyle = ProcessWindowStyle.Hidden;
            start.WorkingDirectory = Path.GetTempPath();
            return Process.Start(start);
        }
    }
}
