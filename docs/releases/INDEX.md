# 版本索引与来源

桌宠、过往的监测版和 [Anby Hub](https://github.com/SaiBoPangHu/anby-hub) 各有定位。独立桌宠可以离线显示角色，读取服务额度需要对应的账号和客户端。Anby Hub 是融合 Windows 桌宠、手机副屏与 AI 工作台的独立仓库。

| GitHub 下载 | 选择依据 |
|---|---|
| [v1.4.3-standalone](https://github.com/SaiBoPangHu/anby/releases/tag/v1.4.3-standalone) | [单桌宠精简快照](v1.4.3-standalone.md)，保留额度、任务、桌面互动，不编译旧硬件监测与时钟 |
| [v1.4.3](https://github.com/SaiBoPangHu/anby/releases/tag/v1.4.3) | [额度超时和重试退避](v1.4.3.md)，包含旧监测面板与帧率 |
| [v1.4.2](https://github.com/SaiBoPangHu/anby/releases/tag/v1.4.2) | [后台额度错峰与任务缓存](v1.4.2.md) |
| [v1.4.1](https://github.com/SaiBoPangHu/anby/releases/tag/v1.4.1) | [帧率取整与短时缺帧处理](v1.4.1.md) |
| [v1.4.0](https://github.com/SaiBoPangHu/anby/releases/tag/v1.4.0) | [监测版前台游戏识别与共享帧率](v1.4.0.md) |
| [v1.3.0](https://github.com/SaiBoPangHu/anby/releases/tag/v1.3.0) | [巡游、桌面演出、时钟和跨屏行为](v1.3.0.md) |
| [v1.2.0](https://github.com/SaiBoPangHu/anby/releases/tag/v1.2.0) · [v1.1.0](https://github.com/SaiBoPangHu/anby/releases/tag/v1.1.0) · [v1.0.0](https://github.com/SaiBoPangHu/anby/releases/tag/v1.0.0) | 早期发布及当时的说明 |

## 为什么会有两份 1.4.3

先有带监测面板的 v1.4.3，随后又形成一份独立精简构建。Windows 的版本资源都标成 1.4.3.0。发布时保留这两份原件，用 `-standalone` 后缀标识精简版。二者 SHA-256 如下。

| 构建 | 原始 EXE 的 SHA-256 |
|---|---|
| v1.4.3 监测版 | `1FDEE745C401DFBBBF8C229D762E0B8857B57236B2A8CBCA089F45B282506DD0` |
| v1.4.3-standalone 精简版 | `BA58CD77994615DBC59467C6E9BB056AF6C45DB0C01BE5EA9E8675D64D8ABAFF` |

## 历史源码与二进制

v1.4.0 至 v1.4.3 以留存的当期 EXE 为发行依据。整理前没有可核对的逐版原始提交。以下四个标签均附带复原参考源码，下载页同时保留原版程序。不要用当前精简版的 build.ps1 生成历史监测版，也不要将 GitHub 自动打包的 Source code 当成 Windows 安装包。

每次切换前，请退出当前运行的桌宠并备份个人配置与缓存。如果还在使用计时页，请先保存计时结果。Windows 登录启动项记录具体路径，建议固定安装位置，避免不同版本相互替换启动项。

## 如何复核历史源码

从相应标签下载源码，按标签内的 README 编译。然后将该版本的原版 EXE 下载到另一个目录，根据发行页上的 SHA256SUMS.txt 校验。使用当前主分支的 [Compare-AnbyBuild.ps1](../../tests/Compare-AnbyBuild.ps1) 和 PowerShell 7.2 或更新版本，对照两个文件，脚本只读取文件。

~~~powershell
.\tests\Compare-AnbyBuild.ps1 -Release .\download\AnbyPet.exe -Rebuilt .\rebuilt\AnbyPet.exe
~~~

| 标签与构建说明 | 核对的托管方法体 | 核对的具名托管资源 |
| --- | ---: | ---: |
| [v1.4.0](https://github.com/SaiBoPangHu/anby/tree/v1.4.0) | 957 | 43 |
| [v1.4.1](https://github.com/SaiBoPangHu/anby/tree/v1.4.1) | 967 | 43 |
| [v1.4.2](https://github.com/SaiBoPangHu/anby/tree/v1.4.2) | 979 | 43 |
| [v1.4.3](https://github.com/SaiBoPangHu/anby/tree/v1.4.3) | 977 | 43 |
| [v1.4.3-standalone](https://github.com/SaiBoPangHu/anby/tree/v1.4.3-standalone) | 901 | 41 |

上述版本逐项核对相符。检查范围限于方法体的 IL 字节和具名托管资源，未覆盖全部元数据、原生资源、签名与文件头。编译时间和模块标识等差异会改变完整文件摘要。原始 Git 提交、注释和排版无法由此核实。
