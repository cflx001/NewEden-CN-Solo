# 新伊甸单机版（NewEden-CN-Solo）

一个面向中文用户的 EVE Online 离线单机服务器与本地管理工具，基于
[Eden-Server](https://github.com/Deep-Space-Simulations/Eden-Server) 修改。提供中文界面与中文词库、上帝模式（GM）管理页、本地启动器和 `EdenControl` 控制程序，方便在一台 Windows 电脑上启动、管理和游玩自己的离线世界。

> **重要声明**
>
> - 本项目**不包含** EVE Online 客户端、游戏资源、`catalog.sqlite`、`world.sqlite`、管理员凭据或任何个人数据。
> - 你需要自行准备合法的 EVE Online 客户端（Windows，24.01，**Build 3662168**），并自行生成或提供匹配的游戏数据目录。
> - 本项目与 CCP hf. 没有关联，也未获 CCP 认可或赞助。EVE Online 及相关商标、素材归 CCP 所有。请遵守 CCP EULA 与当地法律，仅用于个人离线学习或实验，**不要把服务暴露到公网**。
> - 本项目是 Eden 的修改版，修改内容与上游的 MIT 许可说明见 [`LICENSE`](LICENSE) 与 [`THIRD_PARTY_NOTICES.md`](THIRD_PARTY_NOTICES.md)。

## 功能概览

- **中文界面与中文词库**：从本地客户端 `localization_fsd_zh` 加载中文名称，支持中文俗称、分类、市场分组浏览与检索。
- **上帝模式（GM）管理页**：本地管理后台，覆盖角色/账号、物品目录与发放、市场与空间站、地点搜索与传送、蓝图与制造、钱包/声望、服务器状态、自定义物品属性覆写等功能（具体以页面实际显示为准）。
- **本地启动器**：`EdenGM.exe` 用 WebView2 打开本机管理页，内置开服、启动游戏、安全停服、配置向导、本地管理员自动登录，以及独立的「角色管理」弹窗（离线修改角色名、裁剪自定义本地/二次元头像，内置原创默认头像 `Cantabile` 并支持一键恢复 3D 头像）。
- **`EdenControl` 控制程序**：负责校验客户端版本、准备本地登录参数、启动/停止服务端与启动游戏客户端。
- **单机数据流程**：世界数据保存在本地；首次启动通过向导生成随机本地管理员密码，并用 Windows DPAPI 加密保存。
- **可复现发布**：`EdenGM`、`EdenControl` 与服务端可打包为自包含或依赖框架的 Windows 发布包，由 GitHub Actions 自动构建。

## 环境要求

| 场景 | 要求 |
| --- | --- |
| 运行发布包 | Windows 10/11 x64；EVE Online 客户端 Build 3662168；自包含包无需安装 .NET，依赖框架包需要 .NET 10 Runtime 与 Windows Desktop Runtime；Windows 10 较旧版本可能需要安装 Microsoft Edge WebView2 Runtime |
| 从源码运行 | Windows 10/11 x64；.NET 10 SDK；PowerShell 7；Python 3.11 或更高版本（仅生成目录数据时需要）；EVE Online 客户端 Build 3662168 |
| 游戏客户端 | 目录中包含 `tq` 与 `ResFiles`；启动时会校验 `tq/start.ini`、`tq/code.ccp`、`tq/bin64/exefile.exe`、`tq/bin64/blue.dll` 的 SHA-256 |

## 快速开始（发布包）

发布包由 GitHub Actions 生成，包含 `EdenGM.exe`、`Control/`、`Server/`、`config.example.json`、`setup.ps1`、`licenses/` 等文件。

1. 下载并解压发布压缩包（例如 `NewEden-CN-Solo-v1.0.0-win-x64-self-contained.zip`）到一个新目录。
2. 准备数据目录：
   - 如果你已有 Eden 单机数据目录，把其中的 `data` 目录整体复制到发布包的 `Server\data`（或稍后在 `config.json` 中把 `dataDir` 指向已有数据目录）。至少需要 `catalog.sqlite`；已有世界还需要 `world.sqlite`。
   - 如果还没有数据，请使用源码仓库按下面的“从源码启动”生成 `catalog.sqlite`，然后把生成的 `data` 目录复制到 `Server\data`。发布包本身不包含游戏数据，也不包含目录生成脚本。
3. 初始化配置（推荐，PowerShell 7）：
   ```powershell
   .\setup.ps1 -ClientRoot "X:\Path\To\EVE-3662168"
   ```
   `-ClientRoot` 指向包含 `tq` 与 `ResFiles` 的客户端目录。脚本会校验 Build 3662168 文件、写入 `config.json`、生成随机本地管理员凭据并加密保存。也可以直接跳到第 4 步，首次运行 `EdenGM.exe` 时在配置向导中选择客户端目录并自动完成初始化。
4. 运行 `EdenGM.exe`。首次进入后：
   - 点击「配置」或按向导选择客户端目录，确认服务端路径（默认 `Server\Eden.Server.exe`）与数据目录；
   - 在管理后台完成世界初始化（例如导入市场预设、设置世界参数），然后回到控制台点击「开服」；
   - 世界就绪后点击「启动游戏」启动客户端。
5. 后台页面、账号与更多操作参见 [`docs/launcher.md`](docs/launcher.md) 和上游文档。

## 从源码启动

在仓库根目录使用 PowerShell 7：

```powershell
# 1. 准备一个测试用客户端副本（不要直接修改你的正式客户端）
.\tools\DevelopmentClient.ps1 -PrepareFrom "X:\Path\To\EVE-3662168" -DevelopmentRoot "X:\EdenDev\3662168"

# 2. 生成匹配的游戏目录数据 catalog.sqlite
.\tools\Setup-Catalog.ps1 -DevelopmentRoot "X:\EdenDev\3662168"

# 3. 构建并初始化本地配置（会生成 launcher\config.json 与本地管理员凭据）
.\launcher\scripts\setup.ps1 -ClientRoot "X:\Path\To\EVE-3662168"

# 4. 启动 GM 控制台
.\launcher\EdenGM\bin\Release\net10.0-windows\EdenGM.exe
```

说明：

- `Setup-Catalog.ps1` 需要 Python 3.11+ 和 .NET 10 SDK；它会在 `src\Eden.Server\data` 生成 `catalog.sqlite`。`setup.ps1` 默认使用该数据目录。
- 如需跳过 `setup.ps1` 中的构建步骤，可加 `-SkipBuild`。
- 仅构建服务端：`dotnet build src\Eden.Server`；仅构建启动器：`dotnet build launcher\EdenGM\EdenGM.csproj -c Release`。
- 详细的上游开发与测试说明见 [`AGENTS.md`](AGENTS.md)、[`docs/README.md`](docs/README.md) 与 [`docs/development-client.md`](docs/development-client.md)。

## 配置说明

配置文件位置：

- 源码：`launcher\config.json`
- 发布包：包根目录 `config.json`

该文件已被 `.gitignore` 忽略，**不要提交**。字段说明（默认值见 [`launcher/config.example.json`](launcher/config.example.json)）：

| 字段 | 说明 | 默认 |
| --- | --- | --- |
| `clientRoot` | EVE Build 3662168 客户端目录，包含 `tq` 与 `ResFiles` | 空（由配置向导设置） |
| `serverExe` | 服务端可执行文件；相对路径基于配置文件所在目录 | 源码 `..\src\Eden.Server\bin\Release\net10.0\Eden.Server.exe`；发布包 `Server\Eden.Server.exe` |
| `serverWorkingDir` | 服务端工作目录 | 自动推导；源码为 `src\Eden.Server`，发布包为 `Server` |
| `dataDir` | 数据目录（`catalog.sqlite`、`world.sqlite` 等所在目录） | 服务端工作目录下的 `data` |
| `dotnetRoot` | 可选：为服务端/控制程序指定 `DOTNET_ROOT` | 空 |
| `adminPort` | 本地管理后台 HTTP 端口 | `26003` |
| `gamePort` | 游戏端口 | `26000` |
| `gatewayPort` | HTTP 网关/API 端口 | `26001` |
| `adminUser` | 本地管理员用户名 | `LocalAdmin` |
| `credentialFile` | DPAPI 加密的本地管理员凭据文件（相对配置文件目录） | `LocalAdmin.xml` |
| `pilotName` | 启动器使用的登录账号标识（`Pilot` / `Wing`） | `Pilot` |
| `defaultCharacterName` | 新世界初始化时的默认 1 号角色名 | `Cantabile` |

`launcher/config.example.json` 中留空的字段表示由 `setup.ps1` 或启动器按上表默认值自动探测/填充。本地凭据文件通过当前 Windows 用户的 DPAPI 加密，只有同一用户在同一台电脑（或迁移了用户配置）上才能解密；更换 Windows 用户后需要重新初始化。

> 注意：`config.json` 中包含本机路径，属于个人配置。仓库根目录的 `.gitignore` 已忽略 `config.json`、`eden-launcher.json`、`LocalAdmin.xml`、`*.sqlite*`、`*.pdb`、`*.pickle`、`*.ccp`、`release-dist/` 等文件；如果你改动了忽略规则，请务必在提交前运行 `git status` 检查。

## 目录结构

```text
.
├─ src/                    Eden 服务端与客户端协议等项目
├─ launcher/
│  ├─ EdenControl/         本地启动/停服/客户端控制
│  ├─ EdenGM/              Windows 桌面启动器（WebView2）
│  ├─ scripts/
│  │  ├─ setup.ps1         初始化配置与管理员凭据
│  │  └─ build-release.ps1 构建发布 zip
│  └─ config.example.json
├─ docs/                   文档（含上游说明）
├─ tools/                  数据准备、开发客户端、格式化等脚本
├─ tests/                  测试
├─ licenses/               第三方许可全文
├─ .github/workflows/release.yml
├─ THIRD_PARTY_NOTICES.md
└─ README.md
```

## 发布与 GitHub Actions

仓库自带发布工作流 [`.github/workflows/release.yml`](.github/workflows/release.yml)：

- 手动触发（`workflow_dispatch`）：只构建并上传两个发布包作为 Actions Artifacts。
- 推送 `v*` 标签（例如 `v1.0.0`）：构建自包含（`self-contained`）与依赖框架（`framework-dependent`）两个 Windows x64 发布包，并在 GitHub Releases 创建版本、上传 zip 与 `SHA256SUMS.txt`。
- 本地构建示例：
  ```powershell
  pwsh .\launcher\scripts\build-release.ps1 -Version v1.0.0
  pwsh .\launcher\scripts\build-release.ps1 -Version v1.0.0 -FrameworkDependent
  ```
  产物位于 `release-dist/`（已被忽略）。发布包不包含 PDB、游戏数据、配置文件、凭据或日志。

发布前请确保你的 fork 没有绑定任何个人 token 或私有远端；贡献者与 Git 提交作者信息由你自行决定。推送到公开仓库前，请检查提交历史、配置与数据文件。

## 安全与隐私

- 管理后台与游戏服务默认仅监听 `127.0.0.1`。不要通过端口转发、反向代理或公网暴露本地服务；本地管理员具备完整 GM 权限。
- 不要将 `config.json`、`LocalAdmin.xml`、`*.administrators.json`、`*.admin-keys/`、`*.sqlite*`、`*.log`、`test.txt` 等文件提交到 Git 或分享给他人。
- 发布包与源码仓库不包含任何 EVE 客户端资产或游戏数据；准备客户端副本时请使用 `DevelopmentClient.ps1`，并把测试副本放在独立目录。
- 定期备份 `world.sqlite` 与数据目录；GM/上帝模式修改可能破坏存档，操作前请先停止服务端并备份。

## 已知限制

- 仅支持与 Build 3662168 匹配的 Windows 客户端；其他版本会校验失败。
- 发布包不包含 `catalog.sqlite` / `world.sqlite`，首次使用需要自行生成或复制已有数据。
- 本项目主要面向单机/本地局域实验；远程多人、公网部署与安全加固不在当前发布包的支持范围内。
- 中文词库依赖本地客户端的 `localization_fsd_zh` 数据（见 `docs/feature-notes.md`）；缺少中文数据的客户端会退回到英文/ID 显示。
- 上帝模式功能仍在演进，页面与字段可能随上游或后续更新变化。

## 文档与致谢

- 上游项目：[Deep-Space-Simulations/Eden-Server](https://github.com/Deep-Space-Simulations/Eden-Server)
- 上游文档：[`docs/README.md`](docs/README.md)、[`docs/architecture.md`](docs/architecture.md)、[`docs/feature-notes.md`](docs/feature-notes.md)
- 第三方许可：[`THIRD_PARTY_NOTICES.md`](THIRD_PARTY_NOTICES.md)、[`licenses/`](licenses/)
- 许可证：[`LICENSE`](LICENSE)（MIT）

---

### English summary

NewEden-CN-Solo is a modified, Chinese-oriented distribution of Eden, a self-hosted EVE Online server emulator. It adds Chinese UI/localization names, a local GM console, and Windows launcher/packaging scripts. It does **not** include any EVE Online client files, game data, `catalog.sqlite`, `world.sqlite`, credentials, or personal configuration. You must supply your own legal EVE Online client (Windows build 3662168) and prepare the data directory yourself. The server binds to loopback by default; do not expose it to the internet. See `THIRD_PARTY_NOTICES.md` for third-party licenses and attribution to the upstream Eden project.
