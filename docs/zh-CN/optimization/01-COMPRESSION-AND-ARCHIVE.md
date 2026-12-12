# 01. 压缩比率与归档格式优化

## 现状分析

当前 RelaxPack 支持 3 种包格式（见 [Bundle.cs](../../../src/RelaxPack.Core/Bundle.cs) 与 [PackageCompiler.cs](../../../src/RelaxPack.Compiler/PackageCompiler.cs)）：

- **格式 1**：逐文件 ZIP Deflate（`optimal` / `fastest` / `smallestSize` / `none`）。
- **格式 2（`solidBrotli`）**：按基础载荷和各组件分别打包为独立的 Brotli 固实流（`solid/base.br`、`solid/components/<id>.br`）。
- **格式 3（`solidBrotliDedup`）**：在格式 2 基础上增加**同组内整文件完全一致去重**（长度 + SHA-256 + 逐字节校验）。

与 Inno Setup（LZMA2 + BCJ2）、7-Zip SFX、MSIX 相比，当前实现存在以下压缩率瓶颈：

1. **Brotli 参数硬编码偏低**：[PackageCompiler.cs](../../../src/RelaxPack.Compiler/PackageCompiler.cs#L406) 固定使用 `Quality = 5`，未配置 `Window`（默认 `22`，即 4 MB 窗口；Brotli 标准支持最大 `24`，即 16 MB 窗口）。
2. **缺少固实排序（Solid Sorting）**：`Plan()` 返回的文件按目标路径字母序排列。不同目录下的 `.dll`、`.json`、`.xml` 会被图片、字体或大资源文件打断，导致跨文件相似数据超出滑动窗口。
3. **高熵文件污染字典**：`.png`、`.jpg`、`.mp4`、`.woff2`、`.zip` 等已压缩数据进入固实流后，既无压缩收益，又会挤出窗口内有价值的文本/代码字典历史，并拖慢压缩与解压速度。
4. **去重仅限单组内**：格式 3 的去重表按组件组隔离，若多个组件或基础载荷与可选组件包含相同文件（例如共享依赖 DLL、资源文件），无法共享同一份存储。
5. **缺少 PE 可执行文件预处理（BCJ / BCJ2）与大字典 LZMA2/Zstd**：对于以 `.exe` / `.dll` 为主的 Windows 应用，缺乏地址归一化滤波器和 64 MB+ 字典，压缩率存在算法级天花板。

---

## 优化方案

### 1.1 固实流文件按类型分组排序（零破坏、立即兼容格式 2/3）

**原理**：
`Bundle.ReadFiles` 严格按照 `manifest.Files` 中各组件组内的文件顺序从固实流顺序读取字节。因此，**无需改变包格式号，也无需修改旧版 Bootstrapper 解压逻辑**，只要在 `PackageCompiler.WriteFiles` 写入固实流前，对每个组件组内的文件按确定性规则重排，并将重排后的顺序写入 `manifest.Files`，即可在 100% 兼容格式 2/3 的前提下显著提升固实压缩率。

**确定性排序键**：
1. **压缩亲和桶（Affinity Bucket）**：
   - 桶 0：高可压缩文本/配置/脚本（`.json`, `.xml`, `.txt`, `.md`, `.config`, `.yaml`, `.yml`, `.ini`, `.csv`, `.html`, `.css`, `.js`, `.svg`, `.inf`, `.ps1`, `.cmd`, `.bat`）
   - 桶 1：PE 二进制与调试符号（`.dll`, `.exe`, `.sys`, `.ocx`, `.pyd`, `.node`, `.pdb`）
   - 桶 2：其他未分类通用二进制/数据文件
   - 桶 3：低压缩率/已压缩高熵文件（`.png`, `.jpg`, `.jpeg`, `.webp`, `.gif`, `.mp3`, `.mp4`, `.ogg`, `.wav`, `.flac`, `.woff`, `.woff2`, `.zip`, `.7z`, `.gz`, `.br`, `.zst`, `.cab`, `.pak`, `.asar`）——放到固实流**最末尾**，避免污染前面可压缩文件的滑动窗口！
2. **扩展名**（不区分大小写，OrdinalIgnoreCase 排序，保证同类文件紧邻）
3. **文件名（不含目录）**（让不同子目录下同名或相似命名的模块紧邻，例如多语言卫星程序集 `*.resources.dll`）
4. **目标相对路径**（Ordinal 兜底，保证完全确定性）

### 1.2 Brotli 窗口与压缩等级调优

- **增大滑动窗口至 16 MB（`Window = 24`）**：Brotli 解压端标准支持 10–24 窗口，旧版 Bootstrapper 的 `BrotliStream` 原生支持解压 `Window = 24` 的流，**完全向后兼容**。
- **提升压缩质量**：
  - `solidBrotli` / `solidBrotliDedup`：将质量从 `5` 提升至经过实测权衡的更优值（例如 `Quality = 6` 或 `7` 配合 `Window = 24`），在压缩时间可控的前提下显著提升压缩率；
  - 可选新增高压缩配置（如未来在 schema 允许时提供 `compressionLevel` 或 `solidBrotliMax` 使用 `Quality = 9~11` + `Window = 24` 供 CI 正式发版使用）。
- **注意确定性**：在相同 .NET 运行时版本下，固定 `Quality` 和 `Window` 参数生成的 Brotli 流完全确定。

### 1.3 格式 4 演进设计（`solidBrotliMax`：BCJ 滤波器 + Store 旁路 + 跨组件去重 + 极限压缩）

当升级至 Bootstrapper 0.1.11+ 时，引入包格式 4（对应项目配置 `"compression": "solidBrotliMax"`，采用 `Quality = 11, Window = 24`）：

1. **纯 C# 轻量 x86/x64 BCJ 滤波器（零第三方依赖）**：
   - 针对 `.exe` / `.dll` / `.sys` / `.ocx` / `.pyd` / `.node` 等 PE 二进制文件，在写入固实流前应用可逆的 x86/x64 `E8`/`E9` 相对地址转绝对地址变换，并在 `manifest.Files` 中标记 `bcj: true`；
   - 解压阶段执行逆变换无损还原原始字节并校验原始文件的 SHA-256，通常可为 PE 二进制载荷额外带来 **5%–15%** 的压缩率提升。
2. **高熵文件彻底 Store 旁路**：
   - 对已知已压缩扩展名（`.png`, `.jpg`, `.mp4`, `.woff2`, `.zip`, `.7z`, `.pak` 等）标记 `stored: true`，直接以 `NoCompression` 写入 `stored/<sha256>`，彻底绕过 Brotli 编解码，既不污染字典又避免高熵数据轻微膨胀与无效 CPU 开销。
3. **跨组件全局内容去重**：
   - `stored/<sha256>` 天然实现全包跨组件共享存储；
   - 固实流中，基础载荷（必装 `base`）与可选组件之间实现跨组件去重（可选组件可直接复用基础载荷中同长度、同 SHA-256 的文件，同时可选组件之间依然保持隔离，不破坏按需只解压选中组件的设计）。

### 1.4 突破算法天花板：Zstd / LZMA2 + BCJ（中长期）

若要与 Inno Setup / 7-Zip SFX 在大型二进制包（50 MB–1 GB+）上正面竞争：

1. **BCJ 预处理滤波器**：针对 `.exe` / `.dll` / `.sys` 文件，在压缩前执行轻量的 x86/x64 或 ARM64 BCJ 变换（代码量仅 ~100 行纯 C#，零依赖，压缩/解压开销极低），解压后再逆变换。
2. **Zstd（带 Long-Range Matching）或 LZMA2**：
   - **优先推荐 Zstd**：解压速度极快（单核 >500 MB/s，远超 Brotli 和 LZMA2），支持 `--long=27`（128 MB 长距离匹配），压缩率接近 LZMA2，且原生 C 库静态链接到 Native AOT Bootstrapper 仅增加 ~150 KB 体积。
   - **极致体积可选 LZMA2**：适合对下载体积极度敏感、不介意较长打包/解压耗时的场景。

---

## 验证方法

1. 对相同测试样本（例如 `examples/dotnet-wpf` 自包含发布产物、`examples/files`、含图片与多 DLL 的混合目录）分别测量：
   - 压缩前总字节数；
   - 优化前后 `solidBrotli` 与 `solidBrotliDedup` 的载荷字节数与最终 `Setup.exe` 字节数；
   - 打包耗时与静默安装解压耗时。
2. 连续编译两次验证 `Setup.exe` 的 SHA-256 完全一致（确定性构建验证）。
3. 使用 `relaxpack inspect --package` 验证所有文件哈希与清单完整性。
