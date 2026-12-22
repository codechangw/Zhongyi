using System;
using System.Threading;
using System.Windows.Forms;

namespace Zhongyi
{
    internal static class Program
    {
        private const string MutexName = @"Local\Zhongyi.SingleInstance.v1";
        private const string ActivateEventName = @"Local\Zhongyi.Activate.v1";

        [STAThread]
        private static int Main(string[] args)
        {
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
            }
            catch (Exception ex)
            {
                Diag.Error("Fatal error: " + ex);
                try
                {
                    MessageBox.Show("中译启动失败：\n" + ex.Message, "中译", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                catch
                {
                }
                return 1;
            }
            finally
            {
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
            HandleUnexpected(e.Exception);
        }

        private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            HandleUnexpected(e.ExceptionObject as Exception);
        }

        private static void HandleUnexpected(Exception exception)
        {
            if (exception == null) return;
            Diag.Error("Unhandled exception: " + exception);
            try
            {
                MessageBox.Show("中译遇到意外错误：\n" + exception.Message + "\n\n程序会继续运行。", "中译",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch
            {
            }
        }
    }
}
