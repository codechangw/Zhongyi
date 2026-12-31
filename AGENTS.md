# AGENTS.md

给在此仓库工作的编程代理的约定。面向用户的功能说明见 [README.md](README.md)。

## 项目概览

- **中意** 是 Windows 10/11 上的轻量 AI 桌面翻译工具：C# 5 + WinForms，单 exe（Onova 更新库及其依赖内嵌在 exe 中）。
- 运行时仅依赖系统自带的 .NET Framework 4.8；编译使用框架自带的 `csc.exe`，不需要 .NET SDK、Visual Studio 或 NuGet。
- 主要源码在 `src/`：`PopupForm.cs`（翻译浮窗）、`TrayApp.cs`（托盘/热键/设置应用）、`SettingsForm.cs`、`Settings.cs`、`DeepSeekClient.cs`、`StructuredResponse.cs`、`UpdateService.cs`（更新检查与替换）、`Controls.cs`、`Theme.cs`、`AppFonts.cs` 等。
- 没有正式测试工程或包管理配置。用户配置与日志默认在 `%LOCALAPPDATA%\Zhongyi\`，不属于仓库。

## 构建与验证

- 在仓库根目录构建：

  ```powershell
  powershell -ExecutionPolicy Bypass -File .\build.ps1
  ```

  产物是 `dist\Zhongyi.exe`，该二进制需要随源码变更提交。
- 如果 `dist\Zhongyi.exe` 正在运行，编译会因文件被占用而失败。先确认并停止旧实例，构建后再启动验证。
- 改动源码后至少跑一次完整构建。涉及 UI 时要实际验证对应流程；必要时用隔离数据目录测试，避免污染真实配置：

  ```powershell
  $env:ZHONGYI_DATA_DIR = 'C:\path\to\temp\data'
  ```

  可用 `ZHONGYI_API_KEY` 临时提供 Key；不要打印或提交任何真实 Key。
- 仓库没有内置测试入口。需要自动化验证时，可在系统临时目录写一次性 C# 校验程序，与 `src\*.cs` 一起交给框架 `csc.exe` 编译（用 `/main:` 指定测试入口），验证完删除临时文件。涉及真实 API 的测试只调用必要次数；UI 测试可参考现有控件结构与绘制方式。

## 代码约定

- **保持 C# 5 语法**：不要使用字符串插值、模式匹配、`nameof`、表达式体成员、`?.` 等新语法。
- 注释和用户可见文案使用中文；注释解释“为什么”或非显然的行为。
- UI 为自绘 WinForms。颜色使用 `Palette`（深色/浅色/跟随系统），尺寸使用逻辑像素常量再经 `Dpi.S` / `Dpi.SF` 换算，不要硬编码物理像素。新增控件需支持主题切换，并保持固定尺寸下不重叠、不越界。
- 不要无必要地引入第三方库、项目文件或安装器。保持单文件、单进程、绿色版风格。
- 涉及文本、上下文或 API 的代码不得把原文、译文、解释、上下文或 API Key 写入日志/诊断报告；日志只记录元数据和错误。

## 设置与数据

- `AppSettings` 新增字段时，需要同步：默认值、`Clone`、`Normalize`、`SettingsDto`、`SettingsStore.Load/Save`；保存时递增 `dto.Version`，旧配置缺失字段时使用兼容默认值。当前格式为 Version 9（v1.10.0 起）。
- API Key 用 DPAPI 加密保存，明文不得落盘。
- 主题或影响浮窗外观的设置变化，需要让 `TrayApp.ApplySettings` 销毁/重建隐藏浮窗（参见字体设置分支），避免旧控件状态残留。
- 浮窗尺寸（`PopupWidth`、`PopupHeight`、`SourceBoxHeight`、`ResultBoxHeight`）通过几何回调保存；字体字段为 `SourceFontFamily`、`SourceFontSize`、`ResultFontFamily`、`ResultFontSize`。

## 提示词与结果展示

- 模型默认 `deepseek-flash`，请求会关闭思考模式。流式解释由 `SectionStreamParser` 按 `<translation>` / `<explanation>` 分段解析；解析要容忍标签分片、大小写和缺失标签。
- 单个英文单词的读音规则：`DeepSeekClient.IsSingleEnglishWord` 本地判定后，在提示词中要求把美式 IPA 放在 `<translation>` 内的译文后同一行（斜杠包裹），不是独立标签或额外请求。非单词不请求读音。
- 结果区展示由 `PopupForm.BuildResultDisplayText` 和解释流式回调共同决定，必须保持一致：译文与解释之间空一行，`【解释】` 标题与解释正文同一行。自适应高度用同一函数测量。
- 复制译文只含译文行（单词含音标），不含解释；原文框可直接编辑，托盘菜单仍是打开空白手动输入框的入口，浮窗头部不再有 `+` 按钮。

## 自动更新

- 更新使用 Onova 2.6.13（MIT）：`UpdateService` 用 `GithubPackageResolver` 查询固定仓库 `codechangw/Zhongyi` 的 Releases，包资产名匹配 `Zhongyi-update-*.zip`；版本取自 Release 名称（`Zhongyi vX.Y.Z`），无匹配资产或版本不高于当前程序集时不更新。下载用 `ZipPackageExtractor`，更新助手与依赖都来自 `lib/onova`。
- `AppSettings.CheckUpdates` 默认 `true`，旧配置缺失字段时也默认开启。`TrayApp` 只在启动时开关为开启的情况下后台检查一次；关闭时不得发起检查请求。检查失败只写诊断日志，不影响启动和翻译；发现更新才通过 `WM_APP_UPDATE_AVAILABLE` 在 UI 线程弹出是否更新的确认。
- 设置页更新开关右侧的“检查更新”按钮用于手动检测：点击时按钮进入“检查中…”禁用态，`TrayApp.CheckForUpdatesManuallyAsync` 复用同一 `UpdateService.CheckForUpdateAsync`。发现新版本时确认后沿用自动更新流程，失败时弹窗提示；**已是最新时不要弹窗**，改为在按钮上方显示绿色提示“已是最新版”，3 秒后由 `SettingsForm` 的计时器自动清除。关闭设置页时取消未完成的检查并停止提示计时器。
- 用户确认后 `UpdateService.PrepareUpdateAsync` 让 Onova 下载并解压到 `%LOCALAPPDATA%\Onova\<入口程序集名>\<版本>\`，随后校验解压出的 exe 程序集版本；`LaunchUpdater` 才启动 Onova 自带的外部助手（从 Onova 程序集嵌入资源释放到 Onova 存储目录）等待旧进程退出、覆盖单文件 exe 并重启。不要再改回 PowerShell 脚本或手工下载 `Zhongyi.exe.new`。
- Onova 自带的 `Onova.Updater.exe` 是控制台子系统程序，且 Onova 用 `UseShellExecute=true` 启动它，`CreateNoWindow` 无效会短暂弹出 cmd 窗口。`PrepareUpdateAsync` 在校验后把解压出的 `%LOCALAPPDATA%\Onova\<入口程序集名>\<入口程序集名>.Updater.exe` 的 PE 子系统从 CUI(3) 改成 GUI(2)，实现无窗口更新；更新 Onova 版本后必须确认该 PE 仍是 PE32，并实测更新仍能成功。
- Onova 与全部运行时依赖位于 `lib/onova/*.dll`，由 `build.ps1` 用 `/resource:...,Zhongyi.Embedded.<文件名>` 嵌入单文件 exe，由 `src/EmbeddedAssemblies.cs` 注册 `AssemblyResolve` 加载；`Program.Main` 第一行必须在任何 Onova 类型被 JIT 前调用 `EmbeddedAssemblies.Install()`。不要删掉 `lib/onova` 或把 DLL 放到 exe 旁边。
- `UpdateService` 的静态构造函数必须在 Onova 的 HttpClient 初始化前启用 TLS 1.2，否则旧版 .NET Framework 上检查会报“发送请求时出错”。
- `build.ps1` 同时生成 `dist/Zhongyi-update-<版本>.zip`（根目录只含 `Zhongyi.exe`，已加入 `.gitignore`）。发布时必须同时上传独立 `Zhongyi.exe` 与该 zip；zip 内程序文件名必须保持 `Zhongyi.exe`，用户重命名 exe 后 Onova 无法替换。测试更新必须用临时目录中的旧版本 exe，不要替换真实的 `dist\Zhongyi.exe` 或正在运行的程序。

## 版本、文档与发布

- 升版本时同时修改 `src/Theme.cs` 的 `Ui.Version` 与 `src/AssemblyInfo.cs` 的 `AssemblyVersion` / `AssemblyFileVersion`，并重新构建 `dist\Zhongyi.exe`。
- 保持 `README.md` 简洁，只描述当前功能、用法、限制与构建方式；不要再堆叠历史测试记录或大段内部实现。
- UI 变化时更新 `docs/` 下对应截图（深色/浅色浮窗与设置），并人工查看截图确认文字和布局正确。
- 发布时在目标提交上打注释标签（如 `v1.9.0`）并推送到 `origin`，再创建对应的 GitHub Release，标题沿用 `Zhongyi vX.Y.Z`，附上最新 `dist\Zhongyi.exe` 和中文更新说明。
- 提交/推送前检查 `git status` 和 `git diff --check`；不要把临时测试文件、设置文件、日志或密钥留在仓库中。
