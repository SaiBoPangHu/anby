# AnbyPet v1.4.0 · 历史监测版参考源码

[下载原版 Windows x64 程序](https://github.com/SaiBoPangHu/anby/releases/tag/v1.4.0) · [当前独立桌宠](https://github.com/SaiBoPangHu/anby) · [融合项目 Anby Hub](https://github.com/SaiBoPangHu/anby-hub)

这里保存由历史项目源文件复原的参考树。早期版本未保留可确认的完整原始 Git 提交。本次整理使用当时的监测版测试源码副本，去掉独立测量用的插桩，再结合对应时期留存的源文件核验构建。参考树不含测试工作区、运行数据或账号配置，保留了原程序用于游戏识别的路径规则。

## 核验范围

- 原版程序的 SHA-256 为 BC924194DD7F1C908E53BF88AD0F7F525E6691970633D4917C6A6063762E55C5 。
- 用本树重新编译后，按类型和方法名核对 957 个具有方法体的托管方法，其 IL 原始字节以及 43 个具名托管资源分别计算 SHA-256，逐项与原程序比对相符。
- 此项检查未比较每个元数据表或所有 PE 字段，也不保证原始注释、空格或源码布局一致。编译时间、模块标识及资源顺序会影响整个文件的摘要。需要原始发布文件时请使用上方下载链接。

## 从源码构建

使用 Windows x64 与系统自带的 .NET Framework 64 位 C# 编译器。在 PowerShell 中从当前目录运行以下命令。脚本校验随附的 PresentMon 版本后将全身动作、图标、采集器及许可嵌入 EXE。编译过程不启动桌宠，不修改登录设置。

~~~powershell
.\build.ps1
(Get-Item .\AnbyPet.exe).VersionInfo.FileVersion
~~~

旧版可能依赖特定游戏安装布局。其他游戏库可在 src/AnbyGames.cs 中查看和修改规则后重新编译。与外部服务连接前请阅读[第三方组件与许可范围](THIRD_PARTY_NOTICES.md)。 

加入前台游戏识别、同机单采集器和帧率共享。与支持相同协议的副屏同时使用时，两端可以在桌宠退出或收起后交接采集。

## 游戏帧率

- 打开监测面板后，桌宠只为识别到的前台游戏请求帧率。切到时钟、秒表、倒计时或收起面板时，桌宠立即撤回请求。托盘菜单或桌宠自身短暂获得焦点时，如果原游戏窗口仍可见且未最小化，面板继续显示它的读数。
- 桌宠可以独立使用。与支持共享帧率的安比副屏助手在同一 Windows 登录会话中监测同一游戏时，双方共用一次 PresentMon 采集。任一端停止使用后，另一端可以继续采集或接手，接手期间读数可能短暂中断。
- 采集器用 PresentMon 的显示帧间隔估算帧率，按游戏进程筛选，并选取有效帧最多的交换链。切换目标时清除旧游戏的读数。没有有效帧、读数过期或缺少采集权限时，面板显示小安比。
- 帧率共享只使用本机内存，包含进程编号、采样状态、时间和帧间隔。桌宠无需访问副屏助手的设置或配对信息，也不会为此打开网络端口。

## 识别范围

桌宠按前台窗口所属程序的路径判断游戏，包含 `D:\Game\steam\steamapps\common` 下的游戏和 `D:\Game` 下已收录的米哈游、战网、英雄联盟、云顶之弈、红警及植物大战僵尸等游戏。排除 Wallpaper Engine、Steam 平台及已识别的安装、崩溃报告等辅助程序。其他目录保留对 `ZenlessZoneZero`、`YuanShen`、`GenshinImpact` 和 `StarRail` 的识别。无法读取程序路径或未收录的游戏可能不显示帧率。副屏控制中心的自定义进程名只对副屏生效。

## 升级

先结束需要保留结果的秒表或倒计时，再从桌宠托盘菜单选择「退出」。在原位置替换 `AnbyPet.exe`，保留同级 `AnbyPet\` 数据目录，然后重新打开。桌宠独立采集时会在 `AnbyPet\fps\` 内校验并按需释放内置 PresentMon 2.6.0 与许可证。

## 离线验证

[离线检查](https://github.com/SaiBoPangHu/anby/blob/main/tests/VerifyFrames.cs)使用构建好的桌宠程序集和模拟帧记录，检查游戏名单、帧间隔解析、内置工具完整性和损坏恢复。它不会启动桌宠、游戏或采集器。

## 下载与运行

- 适用 Windows x64 桌面环境。推荐下载 AnbyPet-v1.4.0-windows-x64.zip 并完整解压至当前用户能写入的目录。EXE 已嵌入所需图像，用户自行安装并登录所需的 AI 客户端。
- 首次手动启动默认登记当前用户的登录启动项。可在系统托盘右键菜单关闭「登录时启动」。双击程序或左键点托盘图标可以召回安比。
- 右键安比可打开监测面板。帧率使用内嵌的 [Intel PresentMon 2.6.0](https://github.com/GameTechDev/PresentMon/releases/tag/v2.6.0) 读取，系统权限、游戏路径和前台状态均可能影响结果。便携包中附带 Intel 的 MIT 许可文本。
- 独立桌宠不需要 USB、手机和副屏服务。如果还在运行其他版本，请先从对应托盘退出。使用 [Anby Hub](https://github.com/SaiBoPangHu/anby-hub) 的用户可停用其中的桌宠模块以免重复提醒、重复查询。

## 数据与外部服务

程序在同目录的 AnbyPet 子目录保存设置、额度和查询缓存。读取已登录的本机 Codex 与 Antigravity 客户端的进程及本地任务状态。额度查询可能通过相应客户端联网。可选的 Antigravity CLI 需自行取得并放在 AnbyPet\agy\bin\agy.exe。额度重置公告来自 [T Salon](https://www.tsalon.tech/en/whenreset/)，公告页可跳转至 X 原帖。游戏角色与同人素材说明见 [第三方来源](https://github.com/SaiBoPangHu/anby/blob/main/THIRD_PARTY_NOTICES.md)。

升级前保存计时结果并退出托盘程序。备份自己的数据目录后再替换 EXE。回退时恢复原 EXE 与对应备份。卸载前关闭登录启动，再退出并按需清理程序和数据。不要向公开仓库上传自己的运行数据、日志和账号配置。