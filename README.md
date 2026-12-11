# RelaxPack 0.1

[English](README.en.md)

RelaxPack 是独立的 Windows 打包工具，可将一个或多个已构建的文件目录打包成 `Setup.exe`，也可同时生成便携 ZIP。CLI 用于自动化，CLI 与可选的 WPF Studio 共用 JSON 项目格式和编译器。可以从[普通文件示例](examples/files/project.json)或现有应用发布目录开始。

## Windows 工具包

按系统架构解压 CI 产物 `relaxpack-tools-win-x64` 或 `relaxpack-tools-win-arm64`，保留其中的目录结构。用 `studio/RelaxPack.Studio.exe` 打开 `example/project.json`，在构建选项卡选择 **Build setup**。Studio 会查找同一工具包中的引擎，默认输出到 `%LOCALAPPDATA%/RelaxPack/Builds`。可以浏览选择其他路径，也可以输入相对于项目目录的路径。

默认工具包中的 CLI 需要同架构的 .NET 11 Runtime，Studio 需要 .NET 11 Desktop Runtime。工具包内附原生 Bootstrapper。使用 `publish-tools.ps1 -SelfContained`，或手动运行 Windows 工作流时选择 `publish_self_contained`，可生成后缀为 `-self-contained` 的自包含工具包。[Windows 工具工作流](https://github.com/nanaminato/RelaxPack/actions/workflows/windows.yml)

```powershell
.\cli\RelaxPack.Cli.exe compile example/project.json example-output
.\studio\RelaxPack.Studio.exe example/project.json
```

Studio 的 **导入文件夹** 使用现成的构建产物，**导入运行时要求** 从所选 EXE 及其相邻运行时配置中读取受支持的 .NET 要求。Studio 会记住所选界面语言。选用系统语言时遵循 Windows 设置，`RELAXPACK_LANGUAGE` 可覆盖当前进程的启动语言。内置语言目录位于 `src/RelaxPack.Localization/Locales` 和 `src/RelaxPack.Studio/Locales`，构建时会嵌入相应产物。发布前可用 `./verify-locales.ps1` 检查消息键和占位符。

<a name="publish-and-verify-a-tools-bundle"></a>

## 发布并验证工具包

在源码根目录使用 PowerShell 7 执行以下命令。构建和发布需要 .NET SDK 11.0.100，以及包含 C++ 桌面开发工作负载和 Windows SDK 的 Visual Studio Build Tools，以支持 Native AOT。

```powershell
./publish-engine.ps1 -Runtime win-x64 -Output out/engine
./publish-tools.ps1 -Runtime win-x64 -Engine out/engine/RelaxPack.Bootstrapper.exe -OutputDirectory out/tools-win-x64
./verify-tools.ps1 -Bundle out/tools-win-x64 -Architecture x64 -OutputDirectory out/tools-smoke
```

ARM64 发布的两个命令都使用 `win-arm64`，验证时使用 `arm64`。验证自包含工具包时，给 `publish-tools.ps1` 和 `verify-tools.ps1` 都传入 `-SelfContained`。每次发布和冒烟测试都使用新的输出目录。引擎脚本以源码目录解析相对 `-Output` 路径，工具包脚本以调用者的当前目录解析显式路径。

| 失败阶段 | 排查位置 |
| --- | --- |
| 发布 Native AOT Bootstrapper | 查看 `publish-engine.ps1` 的 `dotnet publish` 输出，检查 SDK、MSVC 工具集和目标架构的 Windows SDK。 |
| 找不到 Bootstrapper 或 PE 架构不匹配 | 检查第一步的输出，确保第二步的 `-Engine` 和 `-Runtime` 匹配。 |
| 发布 CLI 或 Studio | 根据阶段标题找到项目和输出目录，查看首条还原或构建错误。 |
| 组装工具包 | 检查 `engine/RelaxPack.Bootstrapper.exe`、`example/` 和 `SKILL.md`。CLI 按相对位置发现引擎。 |
| 工具包冒烟测试 | 以相同架构和运行时打包方式重跑 `verify-tools.ps1`，查看失败断言及输出目录内的项目或 Setup。 |

## 构建和运行

```powershell
dotnet build RelaxPack.slnx -c Release
.\publish-engine.ps1
$cli = 'src/RelaxPack.Cli/bin/Release/net11.0/RelaxPack.Cli.dll'
dotnet $cli validate examples/files/project.json
dotnet $cli plan examples/files/project.json
dotnet $cli compile examples/files/project.json out/engine/RelaxPack.Bootstrapper.exe out/example
.\out\example\Example.PlainFiles-1.0-Setup.exe --silent --directory "$PWD/out/example-install"
.\out\example\Example.PlainFiles-1.0-Setup.exe --silent --directory "$PWD/out/example-install" --uninstall
dotnet src/RelaxPack.Tests/bin/Release/net11.0/RelaxPack.Tests.dll out/engine/RelaxPack.Bootstrapper.exe out/tests
dotnet run --project src/RelaxPack.Studio -c Release
```

每次都使用新的输出目录。安装程序按产品 ID 和安装目录匹配收据。保留对应版本的 Setup 以便修复，把可修改的用户数据存到独立目录。发现安装目录内有意外文件或内容已被修改时，引擎会停止并保留这些文件。安装、升级和修复在暂存前按所选载荷的未压缩大小检查目标卷的可用空间。

在 JSON 中设置 `compression`，或在 Studio 选择载荷压缩方式。默认 `optimal` 使用均衡的逐文件 Deflate，`fastest` 优先构建速度，`smallestSize` 优先减小文件，`none` 直接存储原始字节。

- `solidBrotli` 需要 Bootstrapper 0.1.9 或更高版本，使用包格式 2。基础载荷和每个组件分别使用一个 Brotli 流。Setup 验证载荷校验和，并只解压选中的组，在提交前验证每个文件的 SHA-256。
- `solidBrotliDedup` 需要 Bootstrapper 0.1.10 或更高版本，使用包格式 3。同组中长度和 SHA-256 都相同的文件还要逐字节比对，确认后仅存储一份。Setup 将各路径恢复为独立文件并在暂存中验证。
- 当前工具继续读取旧格式。安装收据沿用格式 1，便携 ZIP 仍以标准逐文件 Deflate 保存完整文件。

原 Setup 丢失后，可以用独立 Bootstrapper 根据收据卸载。当前用户安装需要产品 ID 和绝对安装路径。计算机范围的卸载需要管理员权限，并通过产品 ID 解析固定的 Program Files 路径、检查受保护的容器。

卸载可以清理部分程序文件已缺失的安装。普通卸载校验剩余文件的哈希。发现 DLL 等安装文件被修改时，图形卸载器会显示文件路径并允许选择「强制卸载」或取消。静默卸载需显式添加 `--force-uninstall`。

强制卸载依据有效收据删除安装文件，并清理应用拥有的快捷方式、注册值和适用的服务或驱动。此模式跳过安装包自带的卸载操作，避免运行可能已替换的文件。额外文件、链接或归属冲突仍需先处理。程序正在使用文件时，请关闭程序后重试。旧版缓存卸载器无法处理修改过的文件时，可使用新版独立 Bootstrapper 对同一收据执行卸载，例如下面的命令加上 `--force-uninstall`。

```powershell
.\RelaxPack.Bootstrapper.exe --uninstall-receipt --product-id Example.PlainFiles --directory "$PWD/out/example-install" --silent
```

```powershell
.\RelaxPack.Bootstrapper.exe --uninstall-machine-receipt --product-id Example.Service --silent
```

设置 `registerInstalledApp` 或使用 `--register-app` 将应用注册到 Windows 的“已安装的应用”。当前用户模式写入 HKCU，并将卸载程序缓存到 `%LOCALAPPDATA%/RelaxPack/Uninstallers`。计算机模式写入 HKLM，并使用受保护的 Program Files 产品容器。计算机范围的交互卸载可以请求 UAC，静默卸载需要已提升的进程。`installedAppIcon` 可指定必装 EXE 或 ICO 的目标路径，大小写须匹配。`icon` 单独控制 Setup 自身的图标。

未签名的包只缓存引擎，签名包缓存完整 Setup 以保留签名。引擎验证现有缓存的 SHA-256 后可复用它。卸载会清理由产品拥有的注册值，缓存可供复用。已安装大小以所选载荷计算，向上取整到 KiB。

当前用户交互安装未指定 `--directory` 时，Setup 会读取该产品在 HKCU 中登记的目录，并在确认目录有匹配的当前用户安装收据后打开升级或维护界面。没有有效登记时使用包内默认目录。显式指定的目录优先。

当前用户可以安装到已存在的空目录。目录含有文件或子目录但缺少 RelaxPack 安装收据时，向导会提示选择其他位置，安装程序会保留原有内容。

当前用户升级使用同一安装向导显示版本、目录、进度和结果。升级沿用已有组件选择，命令行显式选择的组件优先。需要单独审批外部操作的安装包继续使用审批流程。

安装向导和通用确认窗口可以拖动边框调整大小，内容区域和底部按钮随窗口重排。错误详情会换行，可滚动查看并复制完整路径。若安装文件与收据不一致，请从与原安装匹配的可信备份恢复文件后重试。

Studio 支持表单和 JSON 编辑、文件计划预览以及使用已发布的 Bootstrapper 构建。若输出目录已存在，Studio 为本次构建创建子目录。**打开输出** 指向当前项目和输出路径下最近一次成功构建。将项目 JSON 保存在源目录内时，Studio 会添加排除项。另存为会按新位置重新计算源和安装图标的相对路径。

使用 **预览已构建的安装程序** 查看介绍、许可、路径编辑器和组件提示。`Setup.exe --preview --language ja-JP` 可指定预览语言。`--silent --preview` 验证嵌入清单后退出。Studio 也可用当前编辑内容构建临时的未签名预览，预览退出后清理临时文件。

更多内容见 [Agent 打包技能](skills/relaxpack/SKILL.md)和[产物打包设计](docs/zh-CN/ARTIFACT-PACKAGING.md)。

## CLI 契约

运行 `relaxpack --help` 查看命令，运行 `relaxpack plan --help` 查看具体用法。

| 命令 | 参数 |
| --- | --- |
| `init` | `PROJECT DIRECTORY [ID NAME VERSION PUBLISHER] [--entry EXE]` |
| `inspect` | `--package SETUP_EXE` 或 `--runtime-requirements APP_EXE`，另支持下文列出的部署和驱动检查。 |
| `validate` | `PROJECT` |
| `plan` | `PROJECT` 或 `--deployment PROJECT [--components ID,ID]` |
| `compile` | `PROJECT [ENGINE_EXE] NEW_OUTPUT_DIRECTORY` |
| `capabilities`、`schema`、`version` | 无参数 |

除帮助外，成功结果写入 stdout，格式为 JSON。错误写入 stderr。用法错误返回 2，数据无效返回 3，I/O、语言目录或引擎发现失败返回 4。语言选择的优先级从低到高为当前界面语言、`RELAXPACK_LANGUAGE`、`--language TAG`。全局语言选项放在命令前。`--language-file PATH` 接受覆盖消息键的 JSON 对象，缺少的键使用内置译文。无效文件返回 `INVALID_LANGUAGE_FILE`。JSON 字段名、诊断代码和退出状态保持一致，底层系统诊断保留原文。

`init` 从现成发布目录生成配置。仅提供项目路径和源目录时，目录名用作产品名，也会在合法时用作产品 ID，否则使用 `Example.Product`。分发前核对 ID、默认版本 `1.0` 和默认发布者 `Unspecified`。项目 JSON 在源目录内时会被排除，输出目录应位于所有源目录之外。

`inspect --package` 在不运行 Setup 的情况下验证归档与每个文件的摘要，报告清单、可执行文件的 SHA-256、PE 证书表是否存在以及 `engineArchitecture`。后者指安装程序的架构，应用的架构和运行时要求见清单。可另用 SignTool 验证发布者信任。检查下载的安装程序时，传入 `--sha256 HEX` 预先核对发布者给出的摘要，失败时 stderr 返回 `PACKAGE_SHA256_MISMATCH`，退出码为 4。

`compile` 成功后返回有序的 `artifacts`，并在 `artifactDetails` 中给出各文件的绝对 `path`、`bytes` 和小写 `sha256`，覆盖 Setup、可选 ZIP 和 `SHA256SUMS.txt`。JSON 解析或反序列化错误以 `INVALID_PROJECT` 报告，`diagnostic.path` 是属性路径，`line` 和 `byteColumn` 是从 1 开始的 UTF-8 位置，未知时为 `null`。语义错误在可定位时给出路径，行和列为 `null`。

`inspect --runtime-requirements APP_EXE` 读取 Windows apphost 及相邻或内嵌的运行时配置，返回受支持的框架要求数组，无法推断时返回 `null`。`inspect --deployment EXE` 还报告部署类型、架构、单文件标记和诊断。运行 `init --entry EXE` 时，未确认的元数据会出现在 `warnings` 中。Studio 的 **扫描包中的应用程序** 会应用源过滤规则，将推断出的要求分配给应用所在组件。为 .NET Framework 构建的程序报告 `net-framework` 和 `targetFramework`，并以 `LEGACY_FRAMEWORK_RUNTIME_NOT_CHECKED` 提示旧版运行时不在 Setup 的现代 .NET 检查范围内。

### 驱动检查

| 用法 | 结果 |
| --- | --- |
| `inspect --driver-inf PATH` | 用 SetupAPI 检查 INF 的签名并读取 `DriverVer`。失败返回 `DRIVER_INF_INVALID`，退出码 4。 |
| `inspect --driver-package INF x64\|arm64 MEMBER [MEMBER ...]` | 以 INF 为基准校验显式列出的成员，至少包含一个目标架构的 SYS。失败返回 `DRIVER_PACKAGE_INVALID`，退出码 4。 |
| `inspect --driver-store INF x64\|arm64 MEMBER [MEMBER ...]` | 在匹配架构的原生 Windows 上检查签名并查询 Driver Store。失败返回 `DRIVER_STORE_INSPECTION_FAILED`，退出码 4。 |
| `inspect --driver-root-package INF x64\|arm64 HARDWARE_ID MEMBER [MEMBER ...]` | 检查 ROOT 包，并确认硬件 ID 是生效的 INF 模型节中的主硬件 ID。 |
| `inspect --driver-device INSTANCE_ID`、`inspect --driver-hardware HARDWARE_ID` | 查询实例绑定，或列出硬件 ID 的全部精确匹配，包括当前未出现的实例。读取失败返回 `DRIVER_DEVICE_INSPECTION_FAILED`，退出码 4。 |
| `inspect --driver-installation PRODUCT_ID` | 查看计算机安装收据、备份、选中设备、日志阶段、待重启状态和当前绑定。读取现有受保护的安装需要提升权限。 |

专用 VM 可用 `--driver-validation-only`、`--driver-store-deployment` 和 `--driver-device-deployment` 编译验证、驱动存储或设备部署包。所需最低 Bootstrapper 版本依次为 0.1.3、0.1.7 和 0.1.8。设备操作返回 3010 时，重启 Windows 后再次执行同一操作确认绑定。[驱动与运行时部署设计](docs/zh-CN/DRIVER-AND-RUNTIME-DEPLOYMENT.md)

### 部署计划

`plan PROJECT` 列出所有文件映射。`plan --deployment PROJECT` 报告全新安装的选中文件、未压缩 `payloadBytes`、目标路径模板、前置要求、操作权限和失败行为。计划只读取输入。`registryTargets` 列出注册表配置单元、键、值名及 Windows 类型，`installedApp` 单独报告卸载注册。`operations` 可包含提升权限、许可确认、应用启动和外部操作授权。修改安装的操作使用独占事务锁，并包含中断恢复。驱动项目会在 `driverCompileOption` 中给出显式编译选项。

## 为安装包签名

使用未签名的 Bootstrapper 编译，并提供 Windows SDK SignTool、当前用户“个人”存储中具有可访问私钥的代码签名证书和可选的 RFC 3161 时间戳服务。CLI 与 Studio 均支持这些选项。省略 `--timestamp` 可离线签名。RelaxPack 在签名后生成校验和，SignTool 失败时会丢弃暂存输出。

```powershell
dotnet $cli compile project.json out/engine/RelaxPack.Bootstrapper.exe out/signed `
    --sign-tool $signTool --certificate $thumbprint --timestamp $timestampUrl
& $signTool verify /pa /v out/signed/Example.PlainFiles-1.0-Setup.exe
```

Setup 支持 `--silent`、`--gui`、`--directory PATH`、`--repair`、`--uninstall`、`--log NEW_FILE`、`--language TAG` 和 `--language-file FILE`。双击 Setup 打开图形安装器，不会弹出终端。自动化使用 `--silent`，带参数的图形安装使用 `--gui`。若 Shell 启动图形程序后立即返回，自动化需要显式等待安装进程结束后再读取退出码。退出码 0 表示成功，2 表示用法错误，4 表示失败，5 表示取消。

Setup 必须能打开指定的新日志文件才开始部署。日志中的 `RESULT SUCCESS`、`RESULT FAILED` 或 `RESULT CANCELLED` 及退出码与界面语言无关。故障记录包含异常类型、HRESULT 和诊断。早退或进程中断可能缺少结果行，自动化应同时读取进程退出码。若日志在运行期间无法继续写入，Setup 会在 stderr 提示一次并继续事务。

打包时可在项目 JSON 中设置 `"folderPicker": "classic"`，或给 `relaxpack compile` 加 `--folder-picker classic`。默认是 `modern`，使用 Windows 大窗口。命令行参数优先于项目设置。安装向导只显示一个「浏览…」按钮。 显式设置文件夹选择器需要 Bootstrapper 0.1.10 或更高版本。

Studio 的 **安装程序消息** 对应 `installerCatalogs`，可按语言和消息键嵌入自定义文案。以下配置添加法语完成消息。

```json
"installerCatalogs": [
  { "language": "fr", "messages": { "complete": "Opération terminée." } }
]
```

Setup 按完整语言标签、上级标签和匹配的内置语言查找消息，缺失内容用内置文案填充。当前用户范围内，显式外部语言文件优先。品牌、组件说明和许可证还可回退到 `en-US`。四步图形向导的语言选择器位于欢迎页，初始语言随 Windows，可用 `--language TAG` 预选。当前用户首次安装、可编辑目标目录且最多五个可选组件时使用四步向导。切换语言会立即更新向导文案和组件名称。内置界面包括英语、简体中文、繁体中文和日语。

确认页显示发布者、安装范围、目标目录和版本。同版本交互安装可选择修复或重装，显式选择组件时除外。取消会在提交前丢弃暂存文件。升级或修复在开始提交前保留原安装。交互确认默认聚焦 **取消**。许可通过 `licenses` 数组配置，每项包含 `language` 和 `text`，并应提供 `en-US` 回退。静默部署可通过 `--silent --accept-license` 确认已接受许可。

## 项目格式

[JSON Schema](relaxpack.schema.json) 描述格式版本 1。运行 `relaxpack schema` 可查看 CLI 内嵌的副本。源路径相对于项目文件，目标路径相对于安装根目录，统一使用正斜杠。省略目标表示安装根目录。空的或省略的包含列表匹配所有文件，排除规则优先。`*` 匹配同一路径段，`?` 匹配一个字符，`**` 可跨目录，匹配不区分大小写。编译会报告目标冲突和重解析点，并省略空目录。共享目标目录的映射应使用一致的大小写，避免便携 ZIP 解压出两个不同目录。 发布前运行 `relaxpack validate PROJECT` 检查跨字段引用、路径和其他语义约束。

| 字段 | 用法 |
| --- | --- |
| `shortcuts` | 每项包含不带 `.lnk` 的 `name`、`desktop` 或 `startMenu` 位置，以及指向包内可执行文件的相对 `target`。可通过 `component` 绑定到可选组件。 |
| `registry` | 设置 `Software/` 下的 `key`、`name` 和字符串 `value`。空名称表示默认值，支持 `{installDir}`。默认为 HKCU 中的 `REG_SZ`。`dword: true`、`qword: true` 分别启用十进制字符串表示的无符号 32 位和 64 位整数。`REG_QWORD` 需要 Bootstrapper 0.1.1，`expandString: true` 生成的 `REG_EXPAND_SZ` 需要 0.1.2。 |
| `environmentVariables` | 配置当前 Windows 用户的完整字符串值，可使用 `{installDir}`。Setup 记录到收据，并尝试广播环境更新。已有进程保留继承的环境。 |
| `actions` | 声明 `preInstall`、`postInstall`、`preUninstall`、`postUninstall`。运行必装的包内 EXE，参数按数组原样传递，默认超时 60 秒。静默部署需要 `--allow-actions`，修复和自动恢复跳过这些操作。 |
| `installDirectory` | 默认是 `{localAppData}/Programs/{productId}`。模板以 `{localAppData}/` 开头，`{productId}` 占据完整路径段。使用 `--directory` 可覆盖当前用户安装的路径。 |
| `scope: "machine"` | 固定安装到 `{programFiles}/RelaxPack.{productId}/App`。交互安装通过 UAC 请求提升，静默安装需要已提升的进程。可登记 Windows 服务。当前用户快捷方式、注册表、环境变量和外部操作只用于用户范围。提升后的调用不支持外部语言文件或自定义日志路径。 |
| `services` | 配置带产品 ID 前缀的 `name`、`displayName` 和基础载荷内的 EXE 路径。使用 LocalService 账户，默认手动启动。`automaticStart: true` 表示开机自动启动。配置完成后服务保持停止，升级或卸载前应先停止正在运行的服务。 |
| `components` | 指定 `id`、`name` 和可选 `default`，在源映射中使用 `component` 分配文件。无组件的映射属于必装载荷，便携 ZIP 会载入所有组件。 |
| `componentTranslations` | 通过 `component`、`language`、`name` 和 `description` 本地化组件。优先选定语言，再按安装消息所用语言和 `en-US` 回退。 |
| `branding`、`icon` | 用 `language`、`title`、`description` 本地化 Setup 品牌文案，提供 `en-US` 回退。`icon` 是项目相对 ICO 路径，使用 Native AOT Bootstrapper，在附加包和签名前写入 EXE。 |
| `launchAfterInstall` | 指向必装 EXE。普通用户在图形安装或升级成功后，可以从完成页启动已验证的应用。 |

Setup 校验收据所记录的快捷方式、注册表值和环境变量后才进行修改或删除。外部操作沿用 Setup 的 Windows 令牌。安装前操作从暂存目录运行，卸载前操作从安装目录运行，失败会阻止提交。安装后操作从已提交的目录运行，卸载后操作从移除目录运行，失败在提交后报告。

使用 `--silent --components manual,examples` 明确选择组件，空列表只安装基础文件。全新安装默认按包配置选择，升级和修复保留收据中仍有效的选择。图形模式未传入组件列表时，四步向导在安装选项页集中显示可选组件，其他安装对话框会逐个询问。

### .NET 运行时

`init --entry EXE` 和 Studio 可从受支持的相邻或内嵌元数据推断要求。发布产物已自包含时使用自带运行时。旧版策略、预览版、自定义框架和无法识别的部署元数据需要手动核对。框架依赖应用用 `runtimeRequirements` 声明要求，例如 x64 WPF 应用可同时要求 `Microsoft.NETCore.App` 和 `Microsoft.WindowsDesktop.App`，并设置 `minimumVersion` 和 `architecture`。

普通用户安装优先检查 `DOTNET_ROOT_<ARCH>`、64 位 Windows 上供 x86 使用的 `DOTNET_ROOT(x86)`，以及 `DOTNET_ROOT`。存在但不兼容的覆盖目录会导致检查失败。之后会检查 HKLM 32 位注册表视图中对应架构的 InstallLocation，缺少注册时检查 Windows 标准目录。计算机范围及提升后的 Setup 跳过环境变量覆盖。Setup 在安装和修复前检查所选稳定运行时的必要文件，卸载可以在运行时被移除后进行。

Studio 的 **运行时** 页面支持 `Disable`（写入 `exactVersion: true`）、`LatestPatch`（仅补丁范围）及 `Minor`、`LatestMinor`、`Major`、`LatestMajor`（写入相应的 `rollForward`）。导入保留 runtimeconfig 中的策略和按框架覆盖，未指定时使用 .NET 的 `Minor` 默认值。[.NET 运行时版本选择](https://learn.microsoft.com/en-us/dotnet/core/versions/selection)

## Windows 验收

在源码根目录从普通用户的 PowerShell 7 会话运行 `./verify.ps1`。它构建解决方案，发布新的 x64 Native AOT 引擎，并执行 Windows 验收。重复运行时指定新的 `-OutputDirectory`。`-Authenticode` 使用 Windows SDK SignTool 和临时的当前用户证书验证签名包检查和静默部署。

```powershell
./verify.ps1 -Suite Installer -OutputDirectory out/retry-installer
./verify.ps1 -Suite Cli -OutputDirectory out/retry-cli
./verify.ps1 -Suite DotNet -OutputDirectory out/retry-dotnet
```

`Installer` 运行安装、修复、卸载和恢复测试。`Cli` 检查命令契约、驱动检查和普通文件示例。`DotNet` 验证 .NET 示例、前置要求和生命周期，并生成无 .NET 的 VM 测试包。[验收脚本索引](AGENTS.md#find-and-rerun-an-acceptance-check)

CI 提供对应架构的 `relaxpack-no-dotnet-vm-kit`。将内容复制到干净的 Windows 10/11 VM，从该目录使用 Windows PowerShell 5.1 运行 `powershell.exe -NoProfile -File .\Test-NoDotNetRuntime.ps1 -DedicatedVm`。脚本验证现代 .NET 缺失、安装程序摘要、框架依赖包拒绝安装，以及自包含应用的安装、运行和卸载。保留 `vm-evidence-*/results.json`。

### Windows 服务验收

[服务示例](examples/windows-service/project.json)打包自包含的 Native AOT 服务。先发布与 Bootstrapper 同架构的服务，再用 CLI 或 Studio 构建。

```powershell
dotnet publish examples/windows-service/Example.Service.csproj -c Release -r win-x64 -p:PublishAot=true -p:DebugType=None -o out/service-example-publish
dotnet $cli validate examples/windows-service/project.json
dotnet $cli compile examples/windows-service/project.json out/engine/RelaxPack.Bootstrapper.exe out/service-example-setup
```

测试脚本为唯一测试产品 ID 构建两个版本，并生成 `service-result.json`。专用测试机上可在管理员 PowerShell 添加 `-RunElevated` 检查 SCM 注册、启动、停止、运行中服务拒绝替换、升级和卸载。普通用户会话可用 `-CheckUnelevated` 检查未提升的静默安装和两个静默卸载入口均被拒绝。

```powershell
.\examples\windows-service\Test-ServicePackage.ps1 -Cli $cli -Engine out/engine/RelaxPack.Bootstrapper.exe -OutputDirectory out/service-acceptance
```

交互验收在启用 UAC 的一次性 Windows 桌面进行。用 `--gui` 从普通用户会话依次测试取消 UAC（退出码 5）、批准安装 1.0（退出码 0，LocalService 服务为手动启动且已停止）、批准升级 2.0（自动启动且升级后仍停止），最后从 Windows 设置卸载。核对已安装应用信息、SCM 注册和 Program Files 中的 `App` 目录，并记录 Windows 版本、架构、账户类型、两份 Setup 的哈希和每步结果。

## 独立仓库

复制源码时保留本地构建配置和示例，省略生成的 `bin`、`obj` 和 `out`。本地 Directory.Build 文件隔离上级目录中的构建策略。应用的构建和打包配方放在各自的仓库。Windows 工作流使用 Git 跟踪文件的导出，在原生 x64 和 ARM64 运行器上验证安装及服务，并发布对应工具包。[架构与状态](docs/zh-CN/ARCHITECTURE.md) · [RelaxDesk 打包目录](https://github.com/nanaminato/RelaxDesk/tree/main/packaging/relaxpack)
