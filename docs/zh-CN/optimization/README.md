# RelaxPack 架构与压缩率优化路线图

本文档集系统性梳理 RelaxPack 与成熟商业安装器体系（Inno Setup、WiX/Burn、MSIX、7-Zip SFX、Velopack/Omaha 等）在**压缩比率**、**引擎体积与启动性能**以及**生产级安装架构**上的差距，并给出分阶段、可验证、保持契约兼容的实施方案。

## 设计原则

所有优化必须遵循 RelaxPack 既有的工程底线（见 [AGENTS.md](../../../AGENTS.md) 与 [ARCHITECTURE.md](../ARCHITECTURE.md)）：

1. **确定性构建**：相同输入文件、项目配置与引擎字节，必须产出逐字节一致的 `Setup.exe`。
2. **向后兼容与契约稳定**：保留 CLI 退出码（0/2/3/4/5）、JSON Schema 版本 1 契约，以及对格式 1/2/3 旧包的完整读取能力。
3. **事务安全不退化**：不削弱同卷暂存、原子目录切换、收据所有权验证、重解析点防护与单文件 SHA-256 校验。
4. **零额外运行时依赖**：Bootstrapper 保持独立原生可执行文件，不引入外部系统运行时前提。

## 文档索引

| 文档 | 核心主题 | 关键收益 |
| --- | --- | --- |
| [01-COMPRESSION-AND-ARCHIVE.md](01-COMPRESSION-AND-ARCHIVE.md) | 压缩比率与归档格式优化 | 固实文件类型排序、Brotli 窗口与质量调优、高熵文件 Store 旁路、跨组件去重，以及中长期 LZMA2/Zstd + BCJ 路线 |
| [02-ENGINE-SIZE-AND-STARTUP.md](02-ENGINE-SIZE-AND-STARTUP.md) | Native AOT 引擎体积与冷启动优化 | 引擎体积从 ~5.15 MB 显著压降、消除大包打开时的重复全量哈希阻塞、签名包卸载缓存瘦身方案 |
| [03-ARCHITECTURE-AND-DEPLOYMENT.md](03-ARCHITECTURE-AND-DEPLOYMENT.md) | 安装架构、并行流水线与企业级能力 | 多组件并行打包、Windows Restart Manager 占用进程诊断、Web Bootstrapper/依赖链式安装与增量差量更新路线 |

## 分阶段实施优先级

### Phase 1：立竿见影（低风险、高收益、不引入原生第三方库）

- **AOT 引擎体积裁剪**：优化 `RelaxPack.Bootstrapper` 的 Native AOT 发布参数（优先体积、裁剪无用框架特性），同时验证 4 种内置语言与 Windows UI 正常。
- **固实流文件排序优化**：在不破坏格式 2/3 兼容性的前提下，按文件扩展名/类型分组排序后再写入固实流，大幅提升滑动窗口内的字典命中率。
- **Brotli 窗口与压缩参数调优**：将硬编码的 `Quality = 5` / 默认 4 MB 窗口升级为更优的窗口与压缩策略（含最大 16 MB 窗口与高压缩档位），并支持不可压缩高熵文件的旁路考量。
- **打包端去重与并行优化**：消除冗余的重复磁盘读取，并支持多组件固实流并行压缩。
- **Windows Restart Manager 进程诊断**：在 `InstallFileInUseException` 触发时自动查询并附带占用该文件的进程名与 PID，大幅提升升级/卸载排错体验。

### Phase 2：格式演进与核心引擎升级（中期）

- **格式 4（跨组件内容寻址 + Store 旁路 + 分块固实）**：高熵媒体/压缩文件自动走 `NoCompression` 旁路不污染字典；支持跨组件整文件去重与多核并行解压。
- **大包冷启动优化**：打开 Setup 展示向导时仅验证尾部与清单，流式解压阶段完成单文件 SHA-256 校验（或后台校验），消除数百 MB/GB 安装包的启动卡顿。
- **原生压缩器集成（Zstd / LZMA2 + BCJ）**：通过静态链接原生解码器到 AOT Bootstrapper，突破 Brotli 在大型 PE 二进制载荷上的压缩率天花板。

### Phase 3：商业生态与企业级能力（长期）

- **Web Bootstrapper 与前置依赖链式安装**：支持按需下载可选组件与自动安装缺失的 .NET Runtime / VC++ Redist。
- **差量更新（Delta Patch）**：基于版本间二进制差量或块级同步降低 70%–95% 升级带宽。
- **企业分发与深度系统集成**：扩展文件关联、URL 协议、PATH 合并、服务自动启停与 Winget/Intune 清单生成。

## 实测基线与优化记录

> 以下为 Phase 1 与 Phase 2（格式 4 `solidBrotliMax` + `Installer` I/O 优化）落地后的实际构建与基准测试测量数据。

### 1. 引擎体积与 Phase 1 基准（`RelaxPack.Cli` Release 输出 `1,081,424` 字节，`solidBrotliDedup`）

| 指标 | 优化前基线 (0.1.10) | 优化后实测 (0.1.11) | 变化 |
| --- | --- | --- | --- |
| x64 Native AOT 引擎体积 | `6,820,352` 字节 (6.50 MiB) | `5,565,952` 字节 (5.31 MiB) | **-1,254,400 字节 (-18.4%)** |
| 基准载荷压缩后体积 | `414,880` 字节 | `408,760` 字节 | **-6,120 字节 (-1.5%)** |
| 基准 `Setup.exe` 总体积 | `7,235,232` 字节 | `5,974,712` 字节 | **-1,260,520 字节 (-17.4%)** |
| 基准打包耗时 | `287 ms` | `249 ms` | **-13.2%** |

### 2. 压缩模式横向对比（`RelaxPack.Studio` Release 输出 + PNG 混合载荷，未压缩 `935,961` 字节）

| 压缩模式 | 格式版本 | 载荷体积（字节） | 占原始大小 | 相对 `optimal` 缩减 | 打包耗时 |
| --- | --- | ---: | ---: | ---: | ---: |
| `optimal`（逐文件 Deflate） | 1 | `434,384` | 46.41% | 基线 | `337 ms` |
| `solidBrotliDedup`（亲和排序 + Q7 + 16 MiB 窗口） | 3 | `350,992` | 37.50% | **-19.2%** | `239 ms` |
| `solidBrotliMax`（BCJ + Store 旁路 + 跨组去重 + Q11 + 16 MiB 窗口） | 4 | `325,816` | **34.81%** | **-25.0%** | `1,771 ms` |

### 3. 回归验证状态

- **全解决方案 Release 构建**：`RelaxPack.slnx` 9/9 项目 0 警告 0 错误通过。
- **确定性构建**：格式 3 多组件并行编译与格式 4 `solidBrotliMax` 连续两次编译 SHA-256 均逐字节一致，`inspect --package --sha256` 退出码 `0`。
- **可执行测试（`RelaxPack.Tests`）**：驱动存储、设备绑定、收据卸载、Setup 卸载与重命名重试、单文件进度取消、格式 3 去重/便携 ZIP/修复、以及新增的 **BCJ 无损往返与格式 4（Store 旁路、跨组件去重、并行收据校验、修复与卸载）** 均已全部通过。
- **待本地完整验收**：在具备 PowerShell 7 与 HKCU 注册表写权限的常规 Windows 终端中运行 `./verify.ps1 -OutputDirectory out/verify-opt` 可完成含 HKCU 注册表写入的全套端到端验收。
