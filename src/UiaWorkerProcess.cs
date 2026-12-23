using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Zhongyi
{
    /// <summary>
    /// A single UIA context capture running in a child process. Treating UIA as untrusted
    /// native code keeps a provider crash or hang from terminating the tray application.
    /// </summary>
    internal sealed class UiaCaptureJob
    {
        private readonly Process _process;
        private readonly Stopwatch _watch = Stopwatch.StartNew();
        private readonly string _requestPath;
        private readonly string _resultPath;
        private int _killRequested;
        private int _timedOut;

        private UiaCaptureJob(Process process, string requestPath, string resultPath)
        {
            _process = process;
            _requestPath = requestPath;
            _resultPath = resultPath;
        }

        public Task<UiaSelectionResult> Completion { get; private set; }

        public bool TimedOut
        {
            get { return Interlocked.CompareExchange(ref _timedOut, 0, 0) != 0; }
        }

        public int ProcessId
        {
            get
            {
                try { return _process.Id; }
                catch { return 0; }
            }
        }

        public static UiaCaptureJob Start(string selectedText, IntPtr expectedForeground)
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "Zhongyi");
            Directory.CreateDirectory(tempDir);
            string id = Guid.NewGuid().ToString("N");
            string requestPath = Path.Combine(tempDir, "uia-" + id + ".req");
            string resultPath = Path.Combine(tempDir, "uia-" + id + ".res");
            File.WriteAllText(requestPath, selectedText ?? string.Empty, new UTF8Encoding(false));

            ProcessStartInfo info = new ProcessStartInfo();
            info.FileName = typeof(UiaCaptureJob).Assembly.Location;
            info.Arguments = UiaWorkerProcess.WorkerArgument;
            info.UseShellExecute = false;
            info.CreateNoWindow = true;
            info.WindowStyle = ProcessWindowStyle.Hidden;
            info.EnvironmentVariables[UiaWorkerProcess.RequestEnv] = requestPath;
            info.EnvironmentVariables[UiaWorkerProcess.ResultEnv] = resultPath;
            info.EnvironmentVariables[UiaWorkerProcess.ForegroundEnv] =
                expectedForeground.ToInt64().ToString(CultureInfo.InvariantCulture);

            Process process = null;
            try
            {
                process = Process.Start(info);
            }
            catch
            {
                TryDelete(requestPath);
                throw;
            }
            if (process == null)
            {
                TryDelete(requestPath);
                throw new InvalidOperationException("UIA helper process could not start.");
            }

            UiaCaptureJob job = new UiaCaptureJob(process, requestPath, resultPath);
            Diag.Info("UIA helper started: pid=" + job.ProcessId.ToString() +
                      ", fg=" + expectedForeground.ToInt64().ToString(CultureInfo.InvariantCulture));
            UiaWorkerProcess.RegisterActive(job);
            job.Completion = Task.Run((Func<UiaSelectionResult>)job.WaitAndRead);
            return job;
        }

        public void Kill(bool timedOut)
        {
            if (timedOut) Interlocked.Exchange(ref _timedOut, 1);
            if (Interlocked.Exchange(ref _killRequested, 1) != 0) return;
            bool killed = false;
            try
            {
                if (!_process.HasExited)
                {
                    _process.Kill();
                    killed = true;
                }
            }
            catch (Exception ex)
            {
                Diag.Warn("Unable to kill UIA helper pid=" + ProcessId.ToString() + ": " + ex.GetType().Name + ": " + ex.Message);
                return;
            }
            if (killed)
            {
                Diag.Info("UIA helper " + (timedOut ? "timed out and was killed" : "was canceled and killed") +
                          ": pid=" + ProcessId.ToString() + ", elapsedMs=" + _watch.ElapsedMilliseconds.ToString());
            }
        }

        private UiaSelectionResult WaitAndRead()
        {
            int exitCode = int.MinValue;
            UiaSelectionResult result = null;
            try
            {
                _process.WaitForExit();
                exitCode = _process.ExitCode;
                result = UiaWorkerProcess.ReadResult(_resultPath);
            }
            catch (Exception ex)
            {
                Diag.WarnException("UIA helper wait failed", ex);
            }
            finally
            {
                _watch.Stop();
                UiaWorkerProcess.UnregisterActive(this);
                Diag.Info("UIA helper exit: pid=" + ProcessId.ToString() +
                          ", exitCode=" + exitCode.ToString() +
                          ", timedOut=" + TimedOut.ToString() +
                          ", elapsedMs=" + _watch.ElapsedMilliseconds.ToString() +
                          ", result=" + UiaWorkerProcess.Describe(result));
                try { _process.Dispose(); } catch { }
                TryDelete(_requestPath);
                TryDelete(_resultPath);
            }
            return result;
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path)) File.Delete(path);
            }
            catch
            {
            }
        }
    }

    internal static class UiaWorkerProcess
    {
        public const string WorkerArgument = "--uia-worker";
        public const string RequestEnv = "ZHONGYI_UIA_REQUEST";
        public const string ResultEnv = "ZHONGYI_UIA_RESULT";
        public const string ForegroundEnv = "ZHONGYI_UIA_FOREGROUND";

        private static readonly object ActiveLock = new object();
        private static readonly List<UiaCaptureJob> ActiveJobs = new List<UiaCaptureJob>();

        [DllImport("kernel32.dll")]
        private static extern uint SetErrorMode(uint mode);

        public static bool IsWorkerInvocation(string[] args)
        {
            return args != null && args.Length == 1 &&
                   string.Equals(args[0], WorkerArgument, StringComparison.Ordinal);
        }

        internal static void RegisterActive(UiaCaptureJob job)
        {
            if (job == null) return;
            lock (ActiveLock) { ActiveJobs.Add(job); }
        }

        internal static void UnregisterActive(UiaCaptureJob job)
        {
            if (job == null) return;
            lock (ActiveLock) { ActiveJobs.Remove(job); }
        }

        public static void KillAll()
        {
            UiaCaptureJob[] jobs;
            lock (ActiveLock)
            {
                jobs = ActiveJobs.ToArray();
            }
            for (int i = 0; i < jobs.Length; i++)
            {
                try { jobs[i].Kill(false); } catch { }
            }
        }

        /// <summary>Removes request/result files left behind if a previous run or helper was terminated abruptly.</summary>
        public static void CleanupOrphanedArtifacts()
        {
            try
            {
                string tempDir = Path.Combine(Path.GetTempPath(), "Zhongyi");
                if (!Directory.Exists(tempDir)) return;
                string[] files = Directory.GetFiles(tempDir, "uia-*");
                int removed = 0;
                for (int i = 0; i < files.Length; i++)
                {
                    string name = Path.GetFileName(files[i]) ?? string.Empty;
                    if (name.EndsWith(".req", StringComparison.OrdinalIgnoreCase) ||
                        name.EndsWith(".res", StringComparison.OrdinalIgnoreCase))
                    {
                        try
                        {
                            File.Delete(files[i]);
                            removed++;
                        }
                        catch
                        {
                        }
                    }
                }
                if (removed > 0) Diag.Info("Removed " + removed.ToString() + " stale UIA helper temp file(s)");
            }
            catch (Exception ex)
            {
                Diag.Debug("Unable to clean stale UIA helper files: " + ex.Message);
            }
        }

        /// <summary>Entry point for the hidden helper process. Runs on the [STAThread] main thread.</summary>
        public static int RunWorker()
        {
            try
            {
                SetErrorMode(0x0001 | 0x0002 | 0x8000); // no OS crash dialog; WER can still record the event
            }
            catch
            {
            }
            AppDomain.CurrentDomain.UnhandledException += WorkerUnhandled;

            string requestPath = Environment.GetEnvironmentVariable(RequestEnv);
            string resultPath = Environment.GetEnvironmentVariable(ResultEnv);
            if (string.IsNullOrEmpty(requestPath) || string.IsNullOrEmpty(resultPath))
            {
                return 2;
            }

            try
            {
                Diag.Info("UIA helper process: begin pid=" + Process.GetCurrentProcess().Id.ToString());
                string selectedText = File.ReadAllText(requestPath, Encoding.UTF8);
                IntPtr expectedForeground = ReadForegroundHandle();
                if (expectedForeground != IntPtr.Zero && Native.GetForegroundWindow() != expectedForeground)
                {
                    Diag.Info("UIA helper: foreground changed before capture; skipping");
                    WriteResult(resultPath, new UiaSelectionResult { Completed = true });
                    return 0;
                }

                UiaSelectionResult result = SelectionContextProvider.TryUia(selectedText);
                if (result == null) result = new UiaSelectionResult();

                if (expectedForeground != IntPtr.Zero && Native.GetForegroundWindow() != expectedForeground)
                {
                    Diag.Info("UIA helper: foreground changed during capture; discarding context");
                    result.Context = null;
                    result.SelectionMatched = false;
                    result.TextControlFocused = false;
                    result.Completed = true;
                }

                WriteResult(resultPath, result);
                return 0;
            }
            catch (Exception ex)
            {
                Diag.WarnException("UIA helper process failed", ex);
                return 3;
            }
        }

        private static void WorkerUnhandled(object sender, UnhandledExceptionEventArgs e)
        {
            try
            {
                Diag.Exception("UIA helper unhandled exception", e.ExceptionObject as Exception);
            }
            catch
            {
            }
            Environment.Exit(125);
        }

        private static IntPtr ReadForegroundHandle()
        {
            string raw = Environment.GetEnvironmentVariable(ForegroundEnv);
            long value;
            if (!long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out value)) return IntPtr.Zero;
            return new IntPtr(value);
        }

        internal static void WriteResult(string path, UiaSelectionResult result)
        {
            bool completed = result != null && result.Completed;
            bool matched = result != null && result.SelectionMatched;
            bool textControl = result != null && result.TextControlFocused;
            string before = result != null && result.Context != null ? result.Context.Before : string.Empty;
            string after = result != null && result.Context != null ? result.Context.After : string.Empty;
            StringBuilder sb = new StringBuilder();
            sb.Append("Completed=").Append(completed ? "1" : "0").Append('\n');
            sb.Append("SelectionMatched=").Append(matched ? "1" : "0").Append('\n');
            sb.Append("TextControlFocused=").Append(textControl ? "1" : "0").Append('\n');
            sb.Append("Before=").Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(before ?? string.Empty))).Append('\n');
            sb.Append("After=").Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(after ?? string.Empty))).Append('\n');
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        internal static UiaSelectionResult ReadResult(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string[] lines = File.ReadAllLines(path, Encoding.UTF8);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i] ?? string.Empty;
                int split = line.IndexOf('=');
                if (split <= 0) continue;
                values[line.Substring(0, split).Trim()] = line.Substring(split + 1).Trim();
            }
            string completedValue;
            if (!values.TryGetValue("Completed", out completedValue)) return null;

            UiaSelectionResult result = new UiaSelectionResult();
            result.Completed = completedValue == "1";
            string value;
            if (values.TryGetValue("SelectionMatched", out value)) result.SelectionMatched = value == "1";
            if (values.TryGetValue("TextControlFocused", out value)) result.TextControlFocused = value == "1";
            string before = DecodeValue(values, "Before");
            string after = DecodeValue(values, "After");
            if (before.Length > 0 || after.Length > 0)
            {
                result.Context = SelectionContext.Create(before, after, SelectionContextProvider.MaxContextCharsPerSide);
            }
            return result;
        }

        private static string DecodeValue(Dictionary<string, string> values, string key)
        {
            string raw;
            if (!values.TryGetValue(key, out raw) || string.IsNullOrEmpty(raw)) return string.Empty;
            return Encoding.UTF8.GetString(Convert.FromBase64String(raw));
        }

        internal static string Describe(UiaSelectionResult result)
        {
            if (result == null) return "none";
            return "completed=" + result.Completed.ToString() +
                   ", matched=" + result.SelectionMatched.ToString() +
                   ", textControl=" + result.TextControlFocused.ToString() +
                   ", context=" + (result.Context != null && result.Context.HasAny ? "yes" : "no");
        }
    }
}
