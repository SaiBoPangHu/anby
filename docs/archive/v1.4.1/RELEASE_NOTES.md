# AnbyPet v1.4.1 · 历史监测版

统一帧率显示的取整规则，短时缺帧时继续使用有效批次。更新日志包含保留窗口和诊断方式。

## 游戏帧率

- 桌宠可独立运行。与同一 Windows 会话中的安比副屏助手监测同一前台游戏时，双方仍共用一个 PresentMon 采集进程。收起监测页或切换到时钟后，桌宠释放采集请求。
- 桌宠保留原始帧间隔换算出的精度，仅在显示时取整。比如 58.47 FPS 显示 58，58.50 FPS 显示 59，低于 1 FPS 的正值显示小于 1 FPS。监测卡片和无障碍描述共用同一份显示文字。
- 采集器短暂没有返回新帧时，桌宠最多保留最近 2.5 秒内的有效批次，保留原始时间和序号。新批次到达后正常刷新。旧读数过期或游戏切换时，面板等待新的有效读数。
- 正常运行时不会写入帧率日志。对照测试仅在显式启用[本机诊断](https://github.com/SaiBoPangHu/anby/blob/main/tests/README.md)时记录读数。

## 使用与升级

右键安比打开监测页，查看已识别前台游戏的帧率。[游戏识别和升级说明](https://github.com/SaiBoPangHu/anby/blob/main/docs/releases/v1.4.0.md#识别范围)仍然适用。手机和桌宠各自刷新界面，在游戏帧率变化时可能看到相邻批次的不同读数。

## 下载与运行

- 适用 Windows x64 桌面环境。推荐下载 AnbyPet-v1.4.1-windows-x64.zip 并完整解压至当前用户能写入的目录。EXE 已嵌入所需图像，用户自行安装并登录所需的 AI 客户端。
- 首次手动启动默认登记当前用户的登录启动项。可在系统托盘右键菜单关闭「登录时启动」。双击程序或左键点托盘图标可以召回安比。
- 右键安比可打开监测面板。帧率使用内嵌的 [Intel PresentMon 2.6.0](https://github.com/GameTechDev/PresentMon/releases/tag/v2.6.0) 读取，系统权限、游戏路径和前台状态均可能影响结果。便携包中附带 Intel 的 MIT 许可文本。
- 独立桌宠不需要 USB、手机和副屏服务。如果还在运行其他版本，请先从对应托盘退出。使用 [Anby Hub](https://github.com/SaiBoPangHu/anby-hub) 的用户可停用其中的桌宠模块以免重复提醒、重复查询。

## 数据与外部服务

程序在同目录的 AnbyPet 子目录保存设置、额度和查询缓存。读取已登录的本机 Codex 与 Antigravity 客户端的进程及本地任务状态。额度查询可能通过相应客户端联网。可选的 Antigravity CLI 需自行取得并放在 AnbyPet\agy\bin\agy.exe。额度重置公告来自 [T Salon](https://www.tsalon.tech/en/whenreset/)，公告页可跳转至 X 原帖。游戏角色与同人素材说明见 [第三方来源](https://github.com/SaiBoPangHu/anby/blob/main/THIRD_PARTY_NOTICES.md)。

升级前保存计时结果并退出托盘程序。备份自己的数据目录后再替换 EXE。回退时恢复原 EXE 与对应备份。卸载前关闭登录启动，再退出并按需清理程序和数据。不要向公开仓库上传自己的运行数据、日志和账号配置。

## 文件校验与源码范围

本次补发使用留存的原版程序。原始 Git 提交未保存，标签和 AnbyPet-v1.4.1-reference-source.zip 提供从留存文件复原的参考源码。编译核对结果和差异边界见[该版说明](https://github.com/SaiBoPangHu/anby/tree/v1.4.1#核验范围)。开发主线已转为独立精简桌宠。

运行 Get-FileHash .\AnbyPet.exe -Algorithm SHA256，确认结果与下方值逐字符相同。校验文件 SHA256SUMS.txt 也列出便携包的摘要。

F1E3DA1BE16994AC62E29CC29521E25356DD16E92A46EBEDAEA4B79F60D9251C