# 02. Native AOT 引擎体积与冷启动优化

## 现状分析

1. **Native AOT 引擎固定体积偏大**：
   - 根据 [ARCHITECTURE.md](../ARCHITECTURE.md#L13-L16)，当前 x64 Native AOT `RelaxPack.Bootstrapper.exe` 体积约为 **5.15 MB**。
   - 查看 [publish-engine.ps1](../../../publish-engine.ps1#L21) 与 [RelaxPack.Bootstrapper.csproj](../../../src/RelaxPack.Bootstrapper/RelaxPack.Bootstrapper.csproj)，目前仅传递了 `-p:PublishAot=true -p:DebugType=None`，未开启 .NET Native AOT 专门面向体积的裁剪与代码生成选项。
   - 对于中小型桌面工具（自身压缩后仅 1–10 MB），5.15 MB 的固定壳体积会直接导致整体压缩率看起来比 Inno Setup（~500 KB stub）差很多。

2. **大包冷启动存在全量载荷预读**：
   - 在 [Bundle.cs](../../../src/RelaxPack.Core/Bundle.cs#L63-L65) 中，`Bundle.Open` 每次打开包都会先对整个 payload 完整执行一次 `SHA256.HashData(view)`。
   - 当包体积达到数百 MB 或数 GB 时，用户双击 `Setup.exe` 到看到欢迎界面之前，磁盘必须先完整读取一遍安装包，造成明显的冷启动延迟；且随后的安装阶段还会再对每个解压出的文件计算一次 SHA-256。

3. **签名包的卸载缓存体积开销**：
   - 在 [Bundle.cs](../../../src/RelaxPack.Core/Bundle.cs#L48) 中，未签名包只缓存纯引擎前缀，但签名包为了保持 Authenticode 签名有效，会缓存**整个 Setup.exe**。当应用包达到数百 MB 时，会在 `%LOCALAPPDATA%/RelaxPack/Uninstallers` 或 Program Files 容器中额外占满同等磁盘空间。

---

## 优化方案

### 2.1 Native AOT 引擎体积裁剪（高优先级、立即实施）

在 `RelaxPack.Bootstrapper.csproj`（或 `publish-engine.ps1`）中针对 Native AOT 启用安全的体积优化开关：

| MSBuild 属性 | 推荐值 | 作用与安全性评估 |
| --- | --- | --- |
| `OptimizationPreference` | `Size` | 指示 ILC/LLVM 与本机链接器优先优化代码体积而非激进内联，典型可减少 15%–25% 体积，启动延迟几乎无感（10–15 ms 量级）。 |
| `StackTraceSupport` | `false` | 移除托管堆栈帧符号元数据。Bootstrapper 是面向终端用户的原生安装器，日志已有明确阶段名、异常类型、HRESULT 和消息，不需要完整托管行号栈。 |
| `EventSourceSupport` | `false` | 裁剪 ETW/EventSource 诊断基础设施，安装器无需 EventPipe 诊断。 |
| `UseSystemResourceKeys` | `true` | 移除 BCL 内部英文异常长字符串资源表（Bootstrap 面向用户的信息均走 `RelaxPack.Localization`）。 |
| `HttpActivityPropagationSupport` | `false` | 裁剪 HTTP 分布式追踪支撑代码。 |
| `MetadataUpdaterSupport` | `false` | 裁剪热重载支持代码。 |
| `DebuggerSupport` | `false` | Release AOT 引擎无需托管调试器钩子。 |
| `IlcGenerateCompleteTypeMetadata` | `false` | 仅保留必要的反射元数据（RelaxPack 已使用 Source Generated JSON，无需完整反射表）。 |
| `StripSymbols` | `true` | 剥离未使用的原生调试符号（与 `DebugType=None` 协同）。 |

> **关键约束**：**不得启用** `InvariantGlobalization=true`，因为 Bootstrapper 依赖 `CultureInfo` 处理系统语言回退（`zh-CN` / `zh-TW` / `ja-JP` / `en-US`）及大小写/区域格式化。需在实测中验证所有 4 种内置语言与 `--language` 切换完全正常。

### 2.2 消除打包与读取路径中的冗余 I/O

1. **格式 3 打包端双次读盘优化**：
   - 在 [PackageCompiler.cs](../../../src/RelaxPack.Compiler/PackageCompiler.cs#L449-L488) 的 `WriteDeduplicatedGroup` 中，唯一文件先被完整读取一遍算 SHA-256，然后 `input.Position = 0` 又完整读取一遍送入 Brotli 并重算 SHA-256。
   - **现状原因**：这是为了防范并发修改（TOCTOU）和先确定是否重复。对于小文件可以内存缓冲一次读完，对于大文件保留流式校验；同时可将 `buffer` 从 `128 KB` 复用并减少小对象分配。
2. **大包冷启动零阻塞优化（按需校验）**：
   - 对 `Bundle.Open` 增加 `verifyPayload` 可选参数（默认 `true` 保持现有 API 与 `inspect --package` 的严格全量校验语义），并开放 `Bundle.VerifyPayloadChecksum`；
   - 在交互式 GUI 启动向导阶段，先以 `verifyPayload: false` 仅验证尾部 Magic/长度与 `manifest.json` 立即弹出向导界面，用户确认安装后在正式解压暂存前完成完整载荷校验，做到数百 MB/GB 安装包点击即开且安全底线不退化。
3. **暂存与收据校验 I/O 优化**：
   - **边写边算哈希**：`Installer.StageFile` 在 `CopyPayload` 写入暂存文件时同步通过 `IncrementalHash` 计算 SHA-256，消除写完后重新全盘回读验证的双倍磁盘 I/O；
   - **大缓冲区 + NTFS 预分配 + 进度节流**：复制缓冲区从 `16 KiB` 提升至 `128 KiB`，创建目标文件时设置 `PreallocationSize = file.Bytes` 减少磁盘碎片，进度回调 `reportBytes` 按字节/时间节流避免大文件高频刷 UI；
   - **并行收据校验**：`ReadInstallation` 在文件数 ≥ 8 时采用受限并发 `Parallel.ForEach` + 128 KiB 缓冲并行校验已安装文件哈希，在 NVMe SSD 上将升级/修复/卸载前校验速度提升 **3–5 倍**。

### 2.3 签名包卸载缓存瘦身（中期方案）

- **问题根源**：签名包的 Authenticode 覆盖整个 PE + Payload，截断 Payload 会破坏签名。
- **商业级解法**：在编译签名包时，对**独立引擎（无 Payload）**额外执行一次 SignTool 签名，并将这个几 MB 的“已签名纯卸载引擎”作为可选的压缩条目（或独立产物）嵌入，或在注册卸载器时写入该已签名的轻量化引擎，彻底避免把 200 MB+ 的安装载荷复制到卸载缓存目录。

---

## 验证方法

1. 运行 `./publish-engine.ps1 -Runtime win-x64` 对比优化前后 `RelaxPack.Bootstrapper.exe` 的精确字节数。
2. 运行多次 `RelaxPack.Bootstrapper.exe --version` 测量冷/热启动延迟，确认无显著退化。
3. 运行完整 `./verify.ps1`（涵盖 Installer、Cli、DotNet 全部套件）验证裁剪后的 AOT 引擎没有任何 `MissingMetadataException`、本地化异常或 Win32 P/Invoke 回归。
