# AnbyPet v1.4.3 · 历史监测版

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

## 文件校验与源码范围

本次补发使用留存的原版程序。原始 Git 提交未保存，标签和 AnbyPet-v1.4.3-reference-source.zip 提供从留存文件复原的参考源码。编译核对结果和差异边界见[该版说明](https://github.com/SaiBoPangHu/anby/tree/v1.4.3#核验范围)。开发主线已转为独立精简桌宠。

运行 Get-FileHash .\AnbyPet.exe -Algorithm SHA256，确认结果与下方值逐字符相同。校验文件 SHA256SUMS.txt 也列出便携包的摘要。

1FDEE745C401DFBBBF8C229D762E0B8857B57236B2A8CBCA089F45B282506DD0