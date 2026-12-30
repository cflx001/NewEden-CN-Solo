# 新伊甸单机版 · NewEden-CN-Solo

在 Windows 上运行自己的离线世界。用中文 GM 面板管理角色和舰船，在普通零安星系编排红蓝舰队，或沿星门航线观察采矿、运输和护航 AI。

**首次游玩**请选 Windows x64 自包含包，按下方步骤准备客户端副本和目录数据。**已有 v1.0.0 世界**请先读[升级与回退指南](UPGRADE.md)。[本版更新说明](RELEASE_NOTES.md)包含主要玩法和限制。

> 项目基于 [Eden-Server](https://github.com/Deep-Space-Simulations/Eden-Server) 修改。游戏文件由玩家合法自行准备。仅支持 Windows 24.01 **Build 3662168**，不随附客户端、游戏资源、游戏数据库、个人存档或本地凭据。
>
> 本项目与 CCP hf. 没有关联，未获其认可或赞助。EVE Online 及相关商标、素材归 CCP 所有。请遵守 CCP EULA 与当地法律，仅用于个人离线学习或实验。不要将服务开放到公网。

## 先选安装方式

| 你手上的文件 | 还需准备 |
| --- | --- |
| `win-x64-self-contained.zip`，推荐 | Windows 10/11 x64、Microsoft Edge WebView2 Runtime。包中自带 .NET 运行时 |
| `win-x64-framework-dependent.zip`，小体积 | 除上述系统与 WebView2 外，还要安装 x64 的 .NET 10 Windows Desktop Runtime 和 ASP.NET Core Runtime |
| 源码，或需要首次生成目录数据库 | Windows x64、PowerShell 7、.NET 10 SDK。生成目录另需 64 位 Python 3.11 或更高版本 |

两个玩家包任选一个。下载后可在 PowerShell 中用 `Get-FileHash -Algorithm SHA256 -LiteralPath "完整压缩包文件名.zip"` 与同版 `SHA256SUMS.txt` 核对。请解压到**旧版、源码树和游戏目录以外的独立空文件夹**，避免初始化脚本识别为源码安装或启动器读到上层配置。以下命令使用 PowerShell 7，示例中的 X 盘和文件夹请替换为自己的位置。

## 第一次开服

### 1. 准备独立客户端

选择同时含有 `tq` 和 `ResFiles` 的 Build 3662168 原目录。关闭游戏，为完整副本预留磁盘空间。目标目录应为空，且与原目录互不嵌套。在解压目录或源码根目录运行一次以下命令。

```powershell
.\tools\DevelopmentClient.ps1 -PrepareFrom "X:\Games\EVE-3662168" -DevelopmentRoot "X:\EdenDev\3662168"
```

以后在启动器中选择 **X:\EdenDev\3662168**，也就是新副本的根目录。已有经该脚本准备好的匹配副本可复用。缺少准备标记或校验失败时，请检查版本、资源缓存和复制是否完成，切勿手动补标记或直接选择日常游戏目录。

### 2. 放好目录数据库

- 已有匹配的 `catalog.sqlite` 时，将它复制到玩家包的 `Server\data\catalog.sqlite`。首次安装可自行新建 `data` 文件夹。
- 没有目录数据库时，另取同版本源码，在**源码根目录**执行下面的命令。生成工具需要 .NET SDK、Python 和匹配的静态数据归档。首次运行若本机没有缓存会尝试联网下载并校验归档，也可通过 `-Archive` 指定已有的对应归档。

```powershell
.\tools\Setup-Catalog.ps1 -DevelopmentRoot "X:\EdenDev\3662168" -Output ".\src\Eden.Server\data\catalog.sqlite"
```

请在新源码目录生成。以上命令指定了输出文件，避免沿用旧版设置的 `EDEN_DATA_DIR`。如目标文件已存在，先备份或另选空目录。使用玩家包时，将生成的文件复制到上方位置。新世界由服务端创建，无需下载别人的存档。

### 3. 启动本机管理台

在**玩家包根目录**执行以下命令，或运行 `EdenGM.exe`，按首次配置向导选择准备好的副本。初始化会生成本机配置和随机管理员凭据，并使用 Windows 当前用户的 DPAPI 加密保存。

```powershell
.\setup.ps1 -ClientRoot "X:\EdenDev\3662168"
.\EdenGM.exe
```

1. 点击「开服」，等待管理页加载。新世界没有市场快照时，点击「使用离线渐进市场创建并启动」。如需标准市场，请先导入匹配的订单快照。自定义世界配置使用高级设置和标准创建按钮。
2. 等待世界就绪，必要时点击「刷新后台」。进入「上帝模式」确认角色、停靠点和当前舰船。
3. 点击「启动游戏」。如果希望吉他 4-4 有 GM 供货，首次在「吉他供货」中选择需要的商品并铺货。后续在支持的市场模式下可以恢复已登记的供货。
4. 结束时先正常退出游戏，再点「安全停服」。等服务停止后再备份整个数据目录。

## 第一次试什么

### 中文 GM 面板

在「舰船与物品」输入“毒蜥”、英文名或 TypeID，先核对页面上方的目标角色和停靠点，再选择发往机库或礼品队列。中文词库需要客户端中的 `localization_fsd_zh`，缺失时部分物品会显示英文或 ID。启动器「角色管理」支持离线改名、自定义头像、默认头像 Cantabile 和恢复 3D 头像。

![GM 舰船与物品分区中搜索毒蜥级](docs/images/v1.2/gm.png)

### 零安沙盒战场

在普通 0.0 星系出站后打开「沙盒战场」`/battlefield`。选择「AI 玩家小队 0.0 遭遇战」，把纳米风筝队填入红队、反收割队填入蓝队，再调整两队成员和距离。部署后可观战、增援、重赛或清场。战场单位只在内存中运行，不进入真实资产、市场、声望或击杀榜。

![五种小队预设和菱形 NPC 混编选项](docs/images/v1.2/battlefield.png)

### 看 AI 如何跟随你移动

打开「AI 生态」`/ecology`，观察完整运行、简化运行和暂停的人数。默认本星系完整运行，周边一跳简化运行，更远的 AI 暂停。穿过星门后再次查看。暂停的角色仍占用人口名额，空间站或矿带的存在并不保证有常驻 AI。

![隔离测试世界中 AI 的周边一跳调度与星系任务](docs/images/v1.2/ecology.png)

### 自动集火

安装本地 HUD 包后，经 EdenGM 一键游玩。在太空中央仪表左下方单击“自动集火”。
绿色“开”，灰色“关”，琥珀色“同步中”表示还没收到服务器确认。角色默认关闭，沿用之前保存的状态。
如果客户端还是原版，可用本地频道的 `!autofire on`、`!autofire off`、`!autofire status` 和 `!autofire next`。
见[独立客户端和恢复步骤](docs/protocol/modding.md#solo-hud-build-3662168)。

- 只会使用在线炮台和定向导弹发射器。自己锁定目标后，按完成锁定的先后顺序选一个，切换界面高亮不会换靶。
- 手动操作过的武器组会保留给你控制。解除全部锁定后重新锁定或将开关关掉再打开可恢复。
- 服从安全设置，绿灯下在高安不自动攻击玩家。零安等允许交战的地点，锁定友军也可能开火。给友军维修前先关闭并确认停火。
- 已发射的导弹继续飞行。详细范围见[自动集火说明](docs/protocol/combat.md#automatic-focus-fire)。

### 在游戏里打开维护窗口

先在 GM 页「游戏内指令」核对账号权限。修改权限后需重新登录游戏。在游戏聊天框输入 `/gm` 查看指令，获授权后可用 `/gm menu` 打开维修与补电菜单。若客户端占用单斜杠，尝试 `//gm` 或 `//gm menu`。

![游戏内指令分区说明权限、命令与维护菜单](docs/images/v1.2/commands.png)

## 从源码运行与打包

完成上面的副本准备和目录生成后，在源码根目录执行以下命令。初始化脚本会构建服务端、控制程序和 GM 启动器。只有在已完成构建时才使用 `-SkipBuild`。

```powershell
.\launcher\scripts\setup.ps1 -ClientRoot "X:\EdenDev\3662168"
.\launcher\EdenGM\bin\Release\net10.0-windows\EdenGM.exe
```

以下命令只在本地 `release-dist` 目录生成 Windows 玩家包。源码中的 `AGENTS.md`、`docs/README.md` 和 `docs/development-client.md` 提供开发说明。仓库的 Actions 工作流支持手动构建，推送版本标签会触发发布流程。

```powershell
.\launcher\scripts\build-release.ps1 -Version v1.2.0
.\launcher\scripts\build-release.ps1 -Version v1.2.0 -FrameworkDependent
```

## 本机设置与备份

玩家包配置在根目录，源码配置在 `launcher\`。配置文件为 `config.json`，相对路径以配置文件所在目录为基准。请对照随附的 `config.example.json` 检查设置。

| 字段 | 作用 |
| --- | --- |
| `clientRoot` | 已准备的独立副本根目录 |
| `serverExe`、`serverWorkingDir` | 玩家包默认使用 `Server\Eden.Server.exe` 和 `Server`，源码方式由脚本探测 |
| `dataDir`、`dotnetRoot` | 默认使用服务端工作目录内的 `data`。可指定独立 .NET 目录 |
| `adminPort`、`gamePort`、`gatewayPort` | 默认分别为 26003、26000、26001 |
| `adminUser`、`credentialFile` | 管理员身份与当前 Windows 用户的加密凭据文件 |
| `pilotName`、`defaultCharacterName` | 本地登录标识 Pilot 或 Wing。默认新角色名为 Cantabile |

管理页仅供本机使用。更换设备或 Windows 用户后请重新初始化凭据。不要分享个人配置、凭据、管理员密钥、数据库、日志、客户端副本或显示本机路径的截图。进行 GM 高风险操作前先安全停服并备份。

## 致谢与许可

上游项目为 [Deep-Space-Simulations/Eden-Server](https://github.com/Deep-Space-Simulations/Eden-Server)。修改版遵循 [MIT 许可证](LICENSE)。详见[第三方声明](THIRD_PARTY_NOTICES.md)和[各依赖的许可全文](licenses/)。

### English summary

NewEden-CN-Solo is a Chinese-oriented modification of Eden for local Windows play. It includes a GM console, a launcher and a server. Bring your own legally obtained Build 3662168 client and matching catalog. Keep the original game directory separate and back up your saves before upgrading. This project is unaffiliated with CCP hf.
