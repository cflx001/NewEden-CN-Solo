# 第三方许可与致谢 / Third-Party Notices

NewEden-CN-Solo 是基于 Eden（Eden-Server）的修改版。本文件列出发布包中随附的第三方组件及其许可，以及本项目依赖的开发与测试工具。完整许可文本位于 [`licenses/`](licenses/) 目录；发布压缩包内同样包含该目录。

## 上游项目

| 项目 | 地址 | 许可 |
| --- | --- | --- |
| Eden-Server（Eden） | <https://github.com/Deep-Space-Simulations/Eden-Server> | MIT，Copyright (c) 2026 Eden contributors |

上游的 MIT 许可全文见仓库根目录的 [`LICENSE`](LICENSE)。NewEden-CN-Solo 对上游的修改（中文界面、上帝模式 GM 管理页、中文词库、启动器与打包脚本等）同样以 MIT 许可发布。上游仓库中的 Carbon 参考来源说明见 [`docs/carbon-license.md`](docs/carbon-license.md)。

## 随发布包分发的运行时组件

| 组件 | 版本 | 许可 | 版权 / 备注 |
| --- | --- | --- | --- |
| .NET 10 Runtime / ASP.NET Core（仅自包含发布包内含） | 10.x | MIT | Copyright (c) .NET Foundation and Contributors |
| Microsoft.Data.Sqlite | 10.0.0 | MIT | Copyright (c) Microsoft Corporation |
| Microsoft.EntityFrameworkCore.Abstractions | 10.0.0 | MIT | Copyright (c) Microsoft Corporation |
| Microsoft.EntityFrameworkCore.Sqlite | 10.0.0 | MIT | Copyright (c) Microsoft Corporation |
| Microsoft.Extensions.Caching.Memory | 10.0.0 | MIT | Copyright (c) Microsoft Corporation |
| SQLitePCLRaw.bundle_e_sqlite3 | 3.0.3 | Apache-2.0 | Copyright (c) Eric Sink / SQLitePCLRaw contributors |
| SQLite（`e_sqlite3` 原生库） | 随 SQLitePCLRaw 分发 | Public Domain | SQLite 官方声明见 <https://www.sqlite.org/copyright.html> |
| Google.Protobuf | 3.36.2 | BSD-3-Clause | Copyright (c) Google Inc. |
| Grpc.AspNetCore.Server / Grpc.Core.Api / Grpc.Net.* | 2.85.0 | Apache-2.0 | Copyright (c) The gRPC Authors |
| YamlDotNet | 18.1.2 | MIT | Copyright (c) Antoine Aubry |
| CommunityToolkit.HighPerformance | 8.4.2 | MIT | Copyright (c) .NET Foundation and Contributors |
| ZLinq | 1.6.1 | MIT | Copyright (c) Cysharp, Inc. |
| Microsoft.Web.WebView2 | 1.0.4443.33 | BSD 风格许可（WebView2 SDK License） | Copyright (c) Microsoft Corporation。完整文本见 [`licenses/WebView2-LICENSE.txt`](licenses/WebView2-LICENSE.txt) 与 [`licenses/WebView2-NOTICE.txt`](licenses/WebView2-NOTICE.txt) |

说明：

- Microsoft Edge WebView2 Runtime 通常由用户系统或 Microsoft 提供，不由本项目打包；EdenGM 使用 WebView2 SDK 托管本地管理页面。使用 WebView2 还需遵守 Microsoft 的适用条款。
- 自包含发布包含 .NET 运行时文件；依赖框架发布不包含 .NET 运行时，由用户另行安装 .NET 10 Runtime/Windows Desktop Runtime。
- 组件许可文本：MIT 见 [`licenses/MIT.txt`](licenses/MIT.txt)，Apache-2.0 见 [`licenses/Apache-2.0.txt`](licenses/Apache-2.0.txt)，BSD-3-Clause 见 [`licenses/BSD-3-Clause.txt`](licenses/BSD-3-Clause.txt)。

## 仅在开发、构建或测试中使用，不包含在发布包内

| 组件 | 版本 | 许可 |
| --- | --- | --- |
| Microsoft.NET.Test.Sdk | 17.14.1 | MIT |
| xunit | 2.9.3 | Apache-2.0 |
| xunit.runner.visualstudio | 3.1.5 | Apache-2.0 |
| Grpc.Tools | 2.85.0 | Apache-2.0（构建期工具） |
| CSharpier / .NET 格式化工具（通过 `.config/dotnet-tools.json` 还原） | 见工具清单 | MIT（各自项目） |
| Python 3.11+ 与 Python 脚本依赖（目录生成脚本使用） | 由用户环境提供 | 见上游 `tools/` 与 `tests/` 说明 |

## 游戏资产与商标

- 本仓库和发布包**不包含** EVE Online 客户端文件、游戏图形/音频/数据资源、`catalog.sqlite`、`world.sqlite`、管理员密码或用户凭据。
- EVE Online 及相关商标、名称、图形与数据归 CCP hf. 及其关联公司所有。本项目是非官方的单机学习/离线实验项目，与 CCP 没有关联，也未获 CCP 认可或赞助。
- 使用项目前，请确认你拥有合法的 EVE Online 客户端，并遵守 CCP 的最终用户许可协议（EULA）及适用法律；请勿将服务器暴露到公网或用于侵犯知识产权的用途。

如发现第三方通知遗漏或版本不符，请通过仓库 Issue 反馈。
