# AnbyPet v1.4.3 · 历史监测版参考源码

[下载原版 Windows x64 程序](https://github.com/SaiBoPangHu/anby/releases/tag/v1.4.3) · [当前独立桌宠](https://github.com/SaiBoPangHu/anby) · [融合项目 Anby Hub](https://github.com/SaiBoPangHu/anby-hub)

这里保存由历史项目源文件复原的参考树。早期版本未保留可确认的完整原始 Git 提交。本次整理使用当时的监测版测试源码副本，去掉独立测量用的插桩，再结合对应时期留存的源文件核验构建。参考树不含测试工作区、运行数据或账号配置，保留了原程序用于游戏识别的路径规则。

## 核验范围

- 原版程序的 SHA-256 为 1FDEE745C401DFBBBF8C229D762E0B8857B57236B2A8CBCA089F45B282506DD0 。
- 用本树重新编译后，按类型和方法名核对 977 个具有方法体的托管方法，其 IL 原始字节以及 43 个具名托管资源分别计算 SHA-256，逐项与原程序比对相符。
- 此项检查未比较每个元数据表或所有 PE 字段，也不保证原始注释、空格或源码布局一致。编译时间、模块标识及资源顺序会影响整个文件的摘要。需要原始发布文件时请使用上方下载链接。

## 从源码构建

使用 Windows x64 与系统自带的 .NET Framework 64 位 C# 编译器。在 PowerShell 中从当前目录运行以下命令。脚本校验随附的 PresentMon 版本后将全身动作、图标、采集器及许可嵌入 EXE。编译过程不启动桌宠，不修改登录设置。

~~~powershell
.\build.ps1
(Get-Item .\AnbyPet.exe).VersionInfo.FileVersion
~~~

旧版可能依赖特定游戏安装布局。其他游戏库可在 src/AnbyGames.cs 中查看和修改规则后重新编译。与外部服务连接前请阅读[第三方组件与许可范围](THIRD_PARTY_NOTICES.md)。 

为 Codex 和 Antigravity 额度查询设置超时、连续失败退避及历史快照回退。保留时钟、帧率和监测面板。

## 额度查询

- Codex 查询最多等待约 10 秒。Antigravity 自身的等待时间设为 18 秒，桌宠在约 20 秒后结束无响应的查询。停止查询时还需少量进程收尾时间。
- 移除 Antigravity 失败后 15 秒的额外重试。查询失败时，同一服务的最短启动间隔从 1 分钟逐步延长到 2、4、8 分钟。原有后台间隔更长时使用后台间隔。重新打开面板不会提前触发仍在等待的服务。
- 保留上次有效额度及其原始采集时间。账号查询失败时 Codex 可使用更新的本地快照。任一服务查询成功后单独恢复常规频率。网络持续缓慢时，显示的历史数据可能较旧。
- 两项查询继续错开至少约 30 秒。游戏帧率的共享与独立采集、桌宠显示和开机设置沿用上一版本。

## 下载与运行

- 适用 Windows x64 桌面环境。推荐下载 AnbyPet-v1.4.3-windows-x64.zip 并完整解压至当前用户能写入的目录。EXE 已嵌入所需图像，用户自行安装并登录所需的 AI 客户端。
- 首次手动启动默认登记当前用户的登录启动项。可在系统托盘右键菜单关闭「登录时启动」。双击程序或左键点托盘图标可以召回安比。
- 右键安比可打开监测面板。帧率使用内嵌的 [Intel PresentMon 2.6.0](https://github.com/GameTechDev/PresentMon/releases/tag/v2.6.0) 读取，系统权限、游戏路径和前台状态均可能影响结果。便携包中附带 Intel 的 MIT 许可文本。
- 独立桌宠不需要 USB、手机和副屏服务。如果还在运行其他版本，请先从对应托盘退出。使用 [Anby Hub](https://github.com/SaiBoPangHu/anby-hub) 的用户可停用其中的桌宠模块以免重复提醒、重复查询。

## 数据与外部服务

程序在同目录的 AnbyPet 子目录保存设置、额度和查询缓存。读取已登录的本机 Codex 与 Antigravity 客户端的进程及本地任务状态。额度查询可能通过相应客户端联网。可选的 Antigravity CLI 需自行取得并放在 AnbyPet\agy\bin\agy.exe。额度重置公告来自 [T Salon](https://www.tsalon.tech/en/whenreset/)，公告页可跳转至 X 原帖。游戏角色与同人素材说明见 [第三方来源](https://github.com/SaiBoPangHu/anby/blob/main/THIRD_PARTY_NOTICES.md)。

升级前保存计时结果并退出托盘程序。备份自己的数据目录后再替换 EXE。回退时恢复原 EXE 与对应备份。卸载前关闭登录启动，再退出并按需清理程序和数据。不要向公开仓库上传自己的运行数据、日志和账号配置。