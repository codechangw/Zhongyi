# Onova runtime files

Vendored for the single-file build. All files are copied unmodified from NuGet packages and embedded
as resources in `dist/Zhongyi.exe` by `build.ps1` (loaded via `src/EmbeddedAssemblies.cs`).

| File | Package | Version | License |
| --- | --- | --- | --- |
| Onova.dll | [Onova](https://github.com/Tyrrrz/Onova) | 2.6.13 | MIT |
| System.Text.Json.dll | System.Text.Json | 8.0.5 | MIT |
| System.Runtime.InteropServices.RuntimeInformation.dll | System.Runtime.InteropServices.RuntimeInformation | 4.3.0 | MIT |
| Microsoft.Bcl.AsyncInterfaces.dll | Microsoft.Bcl.AsyncInterfaces | 8.0.0 | MIT |
| System.Text.Encodings.Web.dll | System.Text.Encodings.Web | 8.0.0 | MIT |
| System.Buffers.dll | System.Buffers | 4.5.1 | MIT |
| System.Memory.dll | System.Memory | 4.5.5 | MIT |
| System.Runtime.CompilerServices.Unsafe.dll | System.Runtime.CompilerServices.Unsafe | 6.0.0 | MIT |
| System.Threading.Tasks.Extensions.dll | System.Threading.Tasks.Extensions | 4.5.4 | MIT |
| System.ValueTuple.dll | System.ValueTuple | 4.5.0 | MIT |
| System.Numerics.Vectors.dll | System.Numerics.Vectors | 4.5.0 | MIT |

The app-level workflow uses `GithubPackageResolver` and `ZipPackageExtractor`. Updates are published as a
zip asset matching `Zhongyi-update-*.zip` (containing only `Zhongyi.exe` in its root). Onova extracts its
own updater helper from its embedded resources at runtime; no DLLs are placed next to `Zhongyi.exe`.
