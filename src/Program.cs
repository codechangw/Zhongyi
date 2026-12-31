// 程序入口：区分主程序与 UIA 取词子进程，负责单实例互斥、全局异常兜底与诊断收尾。
using System;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Zhongyi
{
    internal static class Program
    {
        // 单实例互斥量，Local\ 前缀表示只在当前用户会话内生效，避免重复启动多个托盘实例。
        private const string MutexName = @"Local\Zhongyi.SingleInstance.v1";
        // 第二实例启动时通过该事件通知已有实例打开设置窗口，随后自身立即退出。
        private const string ActivateEventName = @"Local\Zhongyi.Activate.v1";
        // 防止 FirstChanceException 回调内部再抛异常造成递归重入。
        [ThreadStatic] private static bool _inFirstChanceLog;

        // STA 线程是 WinForms 与 UI Automation 的要求。
        [STAThread]
        private static int Main(string[] args)
        {
            // Onova 及依赖 DLL 以资源嵌入单文件 exe；必须在任何 Onova 类型被加载前注册解析器。
            EmbeddedAssemblies.Install();

            // 同一 exe 以 --uia-worker 启动时作为隐藏子进程运行：把 UIA 当作不可信的原生代码隔离，
            // 第三方提供程序崩溃或卡死不会拖垮托盘主进程。
            if (UiaWorkerProcess.IsWorkerInvocation(args))
            {
                return UiaWorkerProcess.RunWorker();
            }

            bool openSettings = false;
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string arg = (args[i] ?? string.Empty).Trim().ToLowerInvariant();
                    if (arg == "--settings" || arg == "/settings")
                    {
                        openSettings = true;
                    }
                }
            }

            // 互斥量创建失败（例如系统拒绝命名对象）时按单实例处理，避免因诊断能力缺失而拒绝启动。
            bool createdNew;
            Mutex mutex = null;
            try
            {
                mutex = new Mutex(true, MutexName, out createdNew);
            }
            catch
            {
                createdNew = true;
            }

            if (!createdNew)
            {
                Diag.Info("Second instance detected; signaling the existing instance and exiting");
                SignalExistingInstance();
                if (mutex != null)
                {
                    try { mutex.Dispose(); } catch { }
                }
                return 0;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Ui.Init();
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += OnThreadException;
            AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
            TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
            if (Diag.TraceEnabled)
            {
                AppDomain.CurrentDomain.FirstChanceException += OnFirstChanceException;
            }
            Diagnostics.BeginSession();
            UiaWorkerProcess.CleanupOrphanedArtifacts();

            TrayApp app = null;
            EventWaitHandle activation = null;
            try
            {
                activation = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
                app = new TrayApp(openSettings);
                TrayApp capturedApp = app;
                EventWaitHandle capturedActivation = activation;
                Thread listener = new Thread(delegate()
                {
                    while (true)
                    {
                        try
                        {
                            capturedActivation.WaitOne();
                            if (capturedApp.IsExiting) break;
                            capturedApp.SignalActivate();
                        }
                        catch
                        {
                            break;
                        }
                    }
                });
                listener.IsBackground = true;
                listener.Name = "Zhongyi.ActivationListener";
                listener.Start();

                Application.Run(app);
                Diagnostics.EndSession();
            }
            catch (Exception ex)
            {
                Diag.Exception("Fatal startup/runtime error", ex);
                try
                {
                    MessageBox.Show("中意启动失败或意外停止：\n" + ex.Message +
                                    "\n\n诊断日志已保存到：\n" + SettingsStore.LogPath +
                                    "\n\n请重新启动中意后，从托盘菜单“导出诊断日志…”导出并发送给开发者。",
                        "中意", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                catch
                {
                }
                return 1;
            }
            finally
            {
                UiaWorkerProcess.KillAll();
                if (activation != null)
                {
                    try { activation.Dispose(); } catch { }
                }
                if (mutex != null)
                {
                    try { mutex.ReleaseMutex(); } catch { }
                    try { mutex.Dispose(); } catch { }
                }
            }
            return 0;
        }

        private static void SignalExistingInstance()
        {
            try
            {
                using (EventWaitHandle activation = EventWaitHandle.OpenExisting(ActivateEventName))
                {
                    activation.Set();
                }
            }
            catch
            {
            }
        }

        private static void OnThreadException(object sender, ThreadExceptionEventArgs e)
        {
            HandleUnexpected(e.Exception, false);
        }

        private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            HandleUnexpected(e.ExceptionObject as Exception, e.IsTerminating);
        }

        private static void OnUnobservedTaskException(object sender, UnobservedTaskExceptionEventArgs e)
        {
            Diag.Exception("Unobserved task exception", e.Exception);
            e.SetObserved();
        }

        private static void OnFirstChanceException(object sender, FirstChanceExceptionEventArgs e)
        {
            if (_inFirstChanceLog) return;
            _inFirstChanceLog = true;
            try
            {
                Diag.Debug("First-chance " + e.Exception.GetType().FullName + ": " + e.Exception.Message);
            }
            catch
            {
            }
            finally
            {
                _inFirstChanceLog = false;
            }
        }

        private static void HandleUnexpected(Exception exception, bool fatal)
        {
            if (exception == null) return;
            Diag.Exception(fatal ? "FATAL unhandled exception" : "UI thread exception", exception);
            try
            {
                string summary = exception.Message ?? exception.GetType().Name;
                if (summary.Length > 400) summary = summary.Substring(0, 400) + "...";
                string logPath = SettingsStore.LogPath;
                string message;
                if (fatal)
                {
                    message = "中意遇到严重错误，即将退出。\n\n" + summary +
                              "\n\n诊断日志已保存到：\n" + logPath +
                              "\n\n请重新启动中意，右键托盘图标 →“导出诊断日志…”，把生成的文件发给开发者。";
                }
                else
                {
                    message = "中意遇到一个错误，已记录诊断日志。\n\n" + summary +
                              "\n\n程序会尝试继续运行；如果问题反复出现，请右键托盘图标 →“导出诊断日志…”，把生成的文件发给开发者。";
                }
                MessageBox.Show(message, "中意", MessageBoxButtons.OK, fatal ? MessageBoxIcon.Error : MessageBoxIcon.Warning);
            }
            catch
            {
            }
        }
    }
}
