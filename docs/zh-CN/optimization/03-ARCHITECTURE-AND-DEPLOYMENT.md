# 03. 安装架构、并行流水线与企业级能力演进

## 现状与目标

RelaxPack 目前已经建立了可靠的单机事务安装引擎，但在**构建与安装吞吐量**、**运行中应用升级体验**、**大型依赖与增量分发**以及**企业 IT 管理集成**上，与成熟商业方案（WiX Burn、Inno Setup、MSIX、Velopack）仍有明显演进空间。

---

## 一、并行化打包与解压流水线

### 现状
- 在 [PackageCompiler.cs](../../../src/RelaxPack.Compiler/PackageCompiler.cs#L403-L412) 中，多组件固实流（`base.br` 及多个 `components/<id>.br`）是单线程顺序压缩的。
- 在 [Bundle.cs](../../../src/RelaxPack.Core/Bundle.cs#L202-L221) 中，多组件解压是串行的，且解压、磁盘写入与 SHA-256 计算在同一线程阻塞执行。

### 优化方案
1. **编译器组件级并行压缩（Phase 1 可落地）**：
   - 当包内包含多个固实组（基础载荷 + 多个可选组件）时，可并行将各组件压缩到独立临时流/临时文件，全部完成后按确定性顺序（`manifest.Files` 组序）写入最终 ZIP 归档。
   - **确定性保证**：由于各组独立压缩且按固定顺序合并入最终归档，最终生成的 `Setup.exe` 与串行打包逐字节一致。
2. **解压、写盘与升级本地复用流水线**：
   - 暂存阶段通过边写边算 SHA-256、128 KiB 大缓冲、NTFS 预分配与进度节流直接消除 50% 磁盘回读；
   - 升级时利用已通过收据校验的同卷旧目录，对未变化文件实现本地复用（跳过重复解压），进一步缩短大包小版本升级耗时；
   - 后续可结合双缓冲队列与分块固实流实现多核并行解压。

---

## 二、Windows Restart Manager 占用进程诊断与优雅处理

### 现状
- 当升级或卸载遇到正在运行的目标文件被锁定时，[Installer.cs](../../../src/RelaxPack.Windows/Installer.cs) 会抛出 `InstallFileInUseException`，提示用户关闭程序后重试，但**无法告诉用户究竟是哪一个进程占用了该文件**（例如后台托盘进程、浏览器插件、杀毒软件或命令行终端）。

### 优化方案
1. **Phase 1（只读诊断增强，零风险）**：
   - 在 `RelaxPack.Windows` 中通过 P/Invoke 封装 Windows 原生 `rstrtmgr.dll`（`RmStartSession`、`RmRegisterResources`、`RmGetList`、`RmEndSession`）。
   - 当探测到文件被占用并构造 `InstallFileInUseException` 时，自动查询锁定该文件的进程列表（应用名称、可执行文件名、PID），将其附加到错误消息与部署日志中，例如：
     `File is in use: app.dll (locked by: MyApp.exe [PID 12345]).`
   - 若系统不支持或查询失败，静默降级为原有错误消息，绝不影响原有事务和退出码契约。
2. **Phase 2（交互式关闭与重启）**：
   - 在 GUI 安装/升级向导中展示占用进程列表，提供“尝试关闭这些程序并在完成后重启”选项（调用 `RmShutdown` / `RmRestart`），或在静默模式下提供 `--close-applications` 显式开关。
   - 对无法热替换的共享/系统文件，支持 `MoveFileEx(MOVEFILE_DELAY_UNTIL_REBOOT)` 并返回标准重启码 `3010`。

---

## 三、在线引导器（Web Bootstrapper）与依赖链式安装

### 现状
- 目前 `.NET Runtime` 仅支持前置检查并在缺失时拒绝安装；所有可选组件必须完整打入单个 `Setup.exe`。

### 演进设计（Phase 3）
1. **外部载荷与分卷（Detached Payload）**：
   - 支持将大体积组件输出为独立的 `.rpkg` / `.bin` 伴随文件（附带 SHA-256 清单），解决单文件超过 2 GB 的 PE 限制与大文件 SmartScreen 扫描耗时问题。
2. **Web Bootstrapper 模式**：
   - 仅分发轻量化签名 Bootstrapper（内嵌 `manifest.json` 和各组件下载 URL + SHA-256），安装时按用户勾选的组件按需 HTTPS 下载并校验。
3. **前置运行时链式安装（Prerequisite Chaining）**：
   - 在 `runtimeRequirements` 中支持声明官方下载源或内嵌的离线安装器，缺失时引导用户或静默执行安装并重新校验，降低最终用户安装门槛。

---

## 四、增量差量更新（Delta Patch）

### 演进设计（Phase 3）
- 新增 `relaxpack diff OLD_SETUP NEW_SETUP OUTPUT_PATCH` 命令：
  1. 对比新旧版本的 `manifest.Files`；
  2. 对完全未变化的文件直接复用本机已安装目录中的已校验文件（零传输）；
  3. 对变化的大文件（`.dll` / `.exe` / 资源包）生成基于 **Zstd 字典差量** 或 **bsdiff** 的二进制补丁；
  4. Bootstrapper 升级时先验证本机收据与原文件哈希，在同卷暂存目录内基于旧文件 + 补丁重建新文件并校验目标 SHA-256，最后沿用现有的原子目录重命名提交。
- 该设计与 RelaxPack 现有的**收据哈希校验 + 同卷暂存 + 原子提交**架构天然契合，无需重写事务引擎。

---

## 五、企业级系统集成补齐

针对商业软件与企业 IT 部署的常见缺口，按需逐步扩展项目 Schema：
- **机器级集成**：HKLM 通用注册表、All Users 桌面/开始菜单快捷方式、系统环境变量与 `PATH` 的安全去重追加/回滚。
- **Shell 与协议集成**：文件扩展名关联（ProgID / OpenWith）、自定义 URL Protocol（`myapp://`）。
- **服务增强**：支持升级/卸载前自动停止并在成功后恢复启动运行中的服务，以及可选的服务运行账户配置。
- **企业分发元数据**：`relaxpack export --winget` / `--intune` 自动生成标准化清单与检测规则。
