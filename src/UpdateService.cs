// 自动更新基于 Onova：从 GitHub Releases 读取更新包、下载并解压到 Onova 存储目录，再由 Onova 的外部助手替换 exe 并重启。
using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Onova;
using Onova.Models;
using Onova.Services;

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

        public string TagName
        {
            get { return "v" + UpdateService.FormatVersion(Version); }
        }
    }

    internal static class UpdateService
    {
        // 只接受本仓库 Release 中 matching 该文件名的 zip；用户仍可下载同 Release 的独立 Zhongyi.exe。
        public const string RepositoryOwner = "codechangw";
        public const string RepositoryName = "Zhongyi";
        public const string PackageAssetPattern = "Zhongyi-update-*.zip";

        static UpdateService()
        {
            try
            {
                // 先于 Onova 的 HttpClient 初始化，兼容较旧的 .NET Framework TLS 默认值。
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

        private static UpdateManager CreateManager()
        {
            GithubPackageResolver resolver = new GithubPackageResolver(
                "https://api.github.com", RepositoryOwner, RepositoryName, PackageAssetPattern);
            return new UpdateManager(resolver, new ZipPackageExtractor());
        }

        private static string EntryAssemblyName()
        {
            Assembly entry = Assembly.GetEntryAssembly();
            return entry == null ? "Zhongyi" : entry.GetName().Name;
        }

        private static string EntryAssemblyFileName()
        {
            Assembly entry = Assembly.GetEntryAssembly();
            string location = entry == null ? null : entry.Location;
            return string.IsNullOrEmpty(location) ? "Zhongyi.exe" : Path.GetFileName(location);
        }

        /// <summary>Onova 解压后的单文件更新内容路径（存储布局由 Onova 2.6.13 定义）。</summary>
        internal static string PreparedExecutablePath(Version version)
        {
            string storage = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Onova", EntryAssemblyName());
            return Path.Combine(storage, version.ToString(), EntryAssemblyFileName());
        }

        /// <summary>查询 GitHub Release 中的更新包；当前已经是最新版本时返回 null。</summary>
        public static async Task<UpdateInfo> CheckForUpdateAsync(Version currentVersion, CancellationToken cancellationToken)
        {
            Version current = NormalizeVersion(currentVersion ?? CurrentVersion);
            using (CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                timeout.CancelAfter(15000);
                try
                {
                    using (UpdateManager manager = CreateManager())
                    {
                        CheckForUpdatesResult result = await manager.CheckForUpdatesAsync(timeout.Token).ConfigureAwait(false);
                        if (result == null || !result.CanUpdate || result.LastVersion == null) return null;
                        if (current >= NormalizeVersion(result.LastVersion)) return null;
                        UpdateInfo info = new UpdateInfo();
                        info.Version = result.LastVersion;
                        return info;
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

        /// <summary>下载并通过 Onova 解压更新包到隔离存储目录，不直接覆盖当前 exe。</summary>
        public static async Task PrepareUpdateAsync(UpdateInfo info, CancellationToken cancellationToken)
        {
            if (info == null || info.Version == null) throw new UpdateException("没有可用的更新版本。");
            try
            {
                using (UpdateManager manager = CreateManager())
                {
                    await manager.PrepareUpdateAsync(info.Version, null, cancellationToken).ConfigureAwait(false);
                    if (!manager.IsUpdatePrepared(info.Version))
                    {
                        throw new UpdateException("更新包未能正确准备，请稍后重试。");
                    }
                }
                ValidatePreparedExecutable(info);
                SuppressUpdaterConsoleWindow();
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

        /// <summary>校验 Onova 解压出的 exe 版本，确认内容完整后再交给 Onova 的外部助手替换并重启。</summary>
        internal static void ValidatePreparedExecutable(UpdateInfo info)
        {
            string path = PreparedExecutablePath(info.Version);
            if (!File.Exists(path))
            {
                throw new UpdateException("更新包中缺少当前程序文件（请保持程序名为 " + EntryAssemblyFileName() + "）。");
            }
            long length = new FileInfo(path).Length;
            if (length < 1024) throw new UpdateException("更新包中的程序文件不完整。");
            Version actual;
            try
            {
                actual = NormalizeVersion(AssemblyName.GetAssemblyName(path).Version);
            }
            catch (Exception ex)
            {
                throw new UpdateException("更新包中的程序文件无效。", ex);
            }
            if (actual != NormalizeVersion(info.Version))
            {
                throw new UpdateException("更新包中的程序版本与发布版本不一致（实际 " +
                                          FormatVersion(actual) + "，期望 " + FormatVersion(info.Version) + "）。");
            }
        }

        private static string UpdaterExecutablePath()
        {
            string storage = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Onova", EntryAssemblyName());
            return Path.Combine(storage, EntryAssemblyName() + ".Updater.exe");
        }

        // Onova 自带的外部助手是控制台程序，而 Onova 用 ShellExecute 启动它，
        // CreateNoWindow 不起作用。把解压出的 PE 子系统从 CUI(3) 改成 GUI(2)，
        // 让它像 WinExe 一样不分配控制台窗口；它只依赖文件日志，不依赖控制台。
        private static void SuppressUpdaterConsoleWindow()
        {
            string path = UpdaterExecutablePath();
            try
            {
                if (!File.Exists(path)) return;
                byte[] bytes = File.ReadAllBytes(path);
                if (bytes.Length < 0x100 || bytes[0] != 0x4D || bytes[1] != 0x5A) return;
                int peOffset = BitConverter.ToInt32(bytes, 0x3C);
                if (peOffset <= 0 || peOffset + 24 + 70 > bytes.Length) return;
                if (bytes[peOffset] != 0x50 || bytes[peOffset + 1] != 0x45 ||
                    bytes[peOffset + 2] != 0 || bytes[peOffset + 3] != 0) return;
                int optionalHeader = peOffset + 24;
                ushort magic = BitConverter.ToUInt16(bytes, optionalHeader);
                if (magic != 0x10B) return; // Onova.Updater.exe 是 PE32；其他格式不处理。
                int subsystemOffset = optionalHeader + 68;
                ushort subsystem = BitConverter.ToUInt16(bytes, subsystemOffset);
                if (subsystem == 2) return; // 已经是 IMAGE_SUBSYSTEM_WINDOWS_GUI。
                if (subsystem != 3)
                {
                    Diag.Warn("Unexpected Onova updater subsystem: " + subsystem.ToString(CultureInfo.InvariantCulture));
                    return;
                }
                bytes[subsystemOffset] = 2;
                bytes[subsystemOffset + 1] = 0;
                File.WriteAllBytes(path, bytes);
                Diag.Info("Onova updater console window suppressed");
            }
            catch (Exception ex)
            {
                // 隐藏窗口失败不应阻止更新，最坏情况下仍是可用的控制台更新器。
                Diag.Warn("Unable to suppress Onova updater console window: " + ex.Message);
            }
        }

        /// <summary>交给 Onova 的外部助手：等待当前进程退出、覆盖单文件 exe 并重启。</summary>
        public static void LaunchUpdater(UpdateInfo info)
        {
            if (info == null || info.Version == null) throw new UpdateException("没有可用的更新版本。");
            try
            {
                using (UpdateManager manager = CreateManager())
                {
                    manager.LaunchUpdater(info.Version, true, string.Empty);
                }
            }
            catch (UpdateException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new UpdateException("启动更新程序失败：" + ex.Message, ex);
            }
        }
    }
}
