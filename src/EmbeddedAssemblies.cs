// Onova 及其依赖以嵌入资源形式随单文件 exe 分发，运行时按需从资源加载程序集。
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;

namespace Zhongyi
{
    internal static class EmbeddedAssemblies
    {
        private static readonly Dictionary<string, string> ResourceMap =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "Onova", "Zhongyi.Embedded.Onova.dll" },
                { "System.Text.Json", "Zhongyi.Embedded.System.Text.Json.dll" },
                { "System.Runtime.InteropServices.RuntimeInformation", "Zhongyi.Embedded.System.Runtime.InteropServices.RuntimeInformation.dll" },
                { "Microsoft.Bcl.AsyncInterfaces", "Zhongyi.Embedded.Microsoft.Bcl.AsyncInterfaces.dll" },
                { "System.Text.Encodings.Web", "Zhongyi.Embedded.System.Text.Encodings.Web.dll" },
                { "System.Buffers", "Zhongyi.Embedded.System.Buffers.dll" },
                { "System.Memory", "Zhongyi.Embedded.System.Memory.dll" },
                { "System.Runtime.CompilerServices.Unsafe", "Zhongyi.Embedded.System.Runtime.CompilerServices.Unsafe.dll" },
                { "System.Threading.Tasks.Extensions", "Zhongyi.Embedded.System.Threading.Tasks.Extensions.dll" },
                { "System.ValueTuple", "Zhongyi.Embedded.System.ValueTuple.dll" },
                { "System.Numerics.Vectors", "Zhongyi.Embedded.System.Numerics.Vectors.dll" }
            };

        private static readonly Dictionary<string, Assembly> Loaded =
            new Dictionary<string, Assembly>(StringComparer.OrdinalIgnoreCase);
        private static readonly object Sync = new object();
        private static int _installed;

        // 必须在任何触及 Onova 类型的代码被 JIT 之前调用（Program.Main 的第一行）。
        public static void Install()
        {
            if (Interlocked.Exchange(ref _installed, 1) == 1) return;
            AppDomain.CurrentDomain.AssemblyResolve += Resolve;
        }

        private static Assembly Resolve(object sender, ResolveEventArgs args)
        {
            string simpleName;
            try
            {
                simpleName = new AssemblyName(args.Name).Name;
            }
            catch
            {
                return null;
            }
            if (string.IsNullOrEmpty(simpleName)) return null;
            string resourceName;
            if (!ResourceMap.TryGetValue(simpleName, out resourceName)) return null;
            lock (Sync)
            {
                Assembly loaded;
                if (Loaded.TryGetValue(simpleName, out loaded)) return loaded;
                try
                {
                    Stream stream = typeof(EmbeddedAssemblies).Assembly.GetManifestResourceStream(resourceName);
                    if (stream == null) return null;
                    using (stream)
                    using (MemoryStream memory = new MemoryStream())
                    {
                        stream.CopyTo(memory);
                        loaded = Assembly.Load(memory.ToArray());
                    }
                    Loaded[simpleName] = loaded;
                    return loaded;
                }
                catch (Exception ex)
                {
                    try { Diag.Warn("Unable to load embedded assembly " + simpleName + ": " + ex.Message); } catch { }
                    return null;
                }
            }
        }
    }
}
