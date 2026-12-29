# AnbyPet 的组件、数据与素材来源

以下按实际分发方式列出项目。GitHub 下载页和便携包都区分带监测功能的历史版与仅保留桌宠、AI 面板的精简快照。

## 随部分版本分发的程序

- [Intel PresentMon](https://github.com/GameTechDev/PresentMon) 用于采集 Windows 游戏显示帧间隔。历史版使用 [v2.6.0 发布的 x64 命令行工具](https://github.com/GameTechDev/PresentMon/releases/tag/v2.6.0)。版权声明为 Copyright (C) 2017–2024 Intel Corporation。完整 MIT 文本保存在同包的 [third_party/PresentMon/LICENSE.txt](third_party/PresentMon/LICENSE.txt)。
- v1.4.0 至 v1.4.3 的历史监测版在 EXE 中嵌入 PresentMon 及其许可文件。需要采集时会在应用数据目录的 fps 子目录中释放和校验。v1.4.3-standalone 不编译此功能，也不在 EXE 内携带采集器。源码仓库为保留历史构建资料，仍存放上游程序和许可证。
- 随历史版分发的原始 PresentMon 工具 SHA-256 为 `B2A706BC6AD475749E3B7E3409263AA1E6906D45BDCF993F6DBC0F660188F1AF`。

## 系统平台与按需连接的工具

| 名称 | 本项目中的作用 | 获取方式 |
|---|---|---|
| [Microsoft .NET Framework](https://dotnet.microsoft.com/download/dotnet-framework) 和 [Windows Forms](https://learn.microsoft.com/dotnet/desktop/winforms/) | 桌面界面、绘图、进程管理及构建 | Windows 本机提供或自行安装。未随包附带 .NET 安装程序 |
| [OpenAI Codex](https://github.com/openai/codex) | 在本机客户端可用并已登录时读取账号额度及本地任务摘要 | 用户自行安装并使用自己的账号，未打包 Codex 或任何账号信息 |
| [Google Antigravity](https://antigravity.google/) | 读取客户端的本地任务状态，使用可选的 agy 命令行工具查询额度或接收状态栏快照 | 用户自行安装和登录。发行包不含 agy.exe |
| [T Salon 重置雷达](https://www.tsalon.tech/en/whenreset/) | 读取[公开重置公告](https://www.tsalon.tech/api/reset/data/)，可按公告跳转至 X 原文 | 运行时请求。仅作公共事件提醒，账号剩余额度以原服务为准 |

监测版曾与安比副屏助手共用本地帧率数据。后续集成项目见 [Anby Hub](https://github.com/SaiBoPangHu/anby-hub)。独立桌宠无需安装副屏程序，无需连接手机。两个项目独立维护。

## 角色与项目许可范围

安比·德玛拉（Anby Demara）出自米哈游 / HoYoverse 的[《绝区零》](https://zenless.hoyoverse.com/)。本项目使用安比同人形象，立绘、动作帧、截图、图标、道具与游戏相关角色和商标的权利归各自权利人所有。项目与游戏官方无隶属或合作关系。公开仓库、下载或附带上游许可均不代表取得商业使用角色素材的授权。

PresentMon 的 MIT 许可仅适用于该第三方组件。其他工具、服务、数据和商标分别受原提供方条款约束。有关桌宠自有代码的许可，应以对应提交的根目录许可文件或作者明确授权为准。请勿将第三方许可自行扩大至整个桌宠或美术资源。
