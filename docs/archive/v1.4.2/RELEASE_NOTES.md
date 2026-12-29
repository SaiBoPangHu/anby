# AnbyPet v1.4.2 · 历史监测版

调整额度查询、任务检查与后台缓存频率。两种服务的外部查询错峰，减少同一时刻的进程开销。

## 后台开销

- 两种额度查询错开约 30 秒。上一项仍在运行时，下一项会继续等待。打开监测页优先刷新较旧的数值。
- 监测页可见时每项约 1 分钟，只有桌宠可见时每项约 3 分钟，两者均不可见时每项约 5 分钟。可用的本地状态栏快照仍按原节奏读取。
- 任务活跃或等待确认时，按约 5 秒的节奏检查进程和任务。空闲时每 15 秒检查新进程，复用无变化的数据库索引。文件变化会触发重新读取，另设定期复查。
- 仍可独立运行，游戏帧率沿用 [v1.4.1](https://github.com/SaiBoPangHu/anby/releases/tag/v1.4.1) 的独立客户端和共享采集机制。没有改动现有自启动偏好。

## 下载与运行

- 适用 Windows x64 桌面环境。推荐下载 AnbyPet-v1.4.2-windows-x64.zip 并完整解压至当前用户能写入的目录。EXE 已嵌入所需图像，用户自行安装并登录所需的 AI 客户端。
- 首次手动启动默认登记当前用户的登录启动项。可在系统托盘右键菜单关闭「登录时启动」。双击程序或左键点托盘图标可以召回安比。
- 右键安比可打开监测面板。帧率使用内嵌的 [Intel PresentMon 2.6.0](https://github.com/GameTechDev/PresentMon/releases/tag/v2.6.0) 读取，系统权限、游戏路径和前台状态均可能影响结果。便携包中附带 Intel 的 MIT 许可文本。
- 独立桌宠不需要 USB、手机和副屏服务。如果还在运行其他版本，请先从对应托盘退出。使用 [Anby Hub](https://github.com/SaiBoPangHu/anby-hub) 的用户可停用其中的桌宠模块以免重复提醒、重复查询。

## 数据与外部服务

程序在同目录的 AnbyPet 子目录保存设置、额度和查询缓存。读取已登录的本机 Codex 与 Antigravity 客户端的进程及本地任务状态。额度查询可能通过相应客户端联网。可选的 Antigravity CLI 需自行取得并放在 AnbyPet\agy\bin\agy.exe。额度重置公告来自 [T Salon](https://www.tsalon.tech/en/whenreset/)，公告页可跳转至 X 原帖。游戏角色与同人素材说明见 [第三方来源](https://github.com/SaiBoPangHu/anby/blob/main/THIRD_PARTY_NOTICES.md)。

升级前保存计时结果并退出托盘程序。备份自己的数据目录后再替换 EXE。回退时恢复原 EXE 与对应备份。卸载前关闭登录启动，再退出并按需清理程序和数据。不要向公开仓库上传自己的运行数据、日志和账号配置。

## 文件校验与源码范围

本次补发使用留存的原版程序。原始 Git 提交未保存，标签和 AnbyPet-v1.4.2-reference-source.zip 提供从留存文件复原的参考源码。编译核对结果和差异边界见[该版说明](https://github.com/SaiBoPangHu/anby/tree/v1.4.2#核验范围)。开发主线已转为独立精简桌宠。

运行 Get-FileHash .\AnbyPet.exe -Algorithm SHA256，确认结果与下方值逐字符相同。校验文件 SHA256SUMS.txt 也列出便携包的摘要。

E74B91DAD6C445E856A7A7345C1688687791DEE77241B49CAE58218CDDD4702B