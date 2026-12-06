# NavalSuite

[![CI](https://github.com/Nevsis-re/NavalSuite/actions/workflows/ci.yml/badge.svg)](https://github.com/Nevsis-re/NavalSuite/actions/workflows/ci.yml)  [![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)  [![最新发行](https://img.shields.io/github/v/release/Nevsis-re/NavalSuite?include_prereleases&label=release)](https://github.com/Nevsis-re/NavalSuite/releases/latest)

[English](#english) · **中文**

> NavalArt 单机版的开源增强套件：雷达三波段与信息链 HUD、fa18 数据链 / 空空导弹多目标齐射、
> 武器与弹药扩容、僚机与战术视角、船坞工具、性能与画质调优、配置表编辑器……
> **不改游戏本体**，全部通过 BepInEx + Harmony 在运行时注入。

- 当前版本：**V1.0-nevsis(34)** ｜ 适配 NavalArt 1.6.1（Build 1926，Unity 2021.3）+ BepInEx 5.4 x64
- 打赏（自愿，不影响功能）：<https://ifdian.net/a/nevsis>
- 问题反馈：<https://github.com/Nevsis-re/NavalSuite/issues> ｜ 3837544690@qq.com

这是一个**共创项目**：源码、构建脚本、打包脚本、文档全在仓库里。欢迎任何人
提 Issue、提 PR，或 Fork 后创建自己的版本（版本号换成 `V1.1-yourname(1)` 即可）。

## 快速开始

1. 到 [Releases](../../releases/latest) 下载 `NavalSuite_test_package_V*.zip`（一次装全）；想拆开装就下 `split_*.zip`，只要源码下 `NavalSuite_source_V*.zip`。
2. 解压到任意位置（**不要**解压进游戏目录）。
3. 双击 `安装.bat`，按提示输入游戏目录；或命令行 `安装.bat "<游戏目录>"`。
4. 启动游戏，主菜单版本号后出现 `V1.0-nevsis(34)` 即安装成功。
5. 卸载：双击 `卸载.bat`（默认保留配置表，加 `-PurgeConfig` 连配置一起删）。

> Release 附件用 ASCII 文件名（`NavalSuite_test_package_*`、`split_03_plugin_*` 等），避免 GitHub 把中文替换成点；解压后的内部目录仍是中文名。`n`n安装脚本**不预设盘符、不查 Steam 注册表**，游戏目录一律由使用者填入；安装前后
`Assembly-CSharp.dll` 的哈希不变，游戏本体不会被改动。

## 功能一览

| 模块 | 内容 |
| --- | --- |
| 雷达与信息链 | 三波段（米波 / S 波段 / X 波段）探测分级，HUD 按波段显示尺寸、敌我与名称、航速，可按波段锁定 |
| fa18 集成 | 机载数据链、AAM 多目标齐射、干扰弹、弹药挂载（fa18 演示 mod 由 **tsw** 制作并授权） |
| 武器与弹药 | `weapons.txt` / `radars.txt` 配置表扩容，逐零件字段注释 |
| 僚机与战术视角 | F1~F4 视角、中队编队、通信通道容量 |
| 船坞工具 | 2992 倒角、画线填充、框选、合批、白模 / 彩模、挂载、补给件 |
| 性能与画质 | 帧分解、物理频率、画质档、渲染节奏、GPU 实例化、多线程、UI 缓存、夜景压暗 |
| 其它 | 界面本地化、配置表编辑器、版本号标签 |

详细说明见 [`docs/功能介绍.md`](docs/功能介绍.md)；开发全过程与逐版实测数据见
[`docs/完整开发记录.md`](docs/完整开发记录.md)。

## 从源码构建

需要 .NET SDK（自带 Roslyn `csc`）与一份正版 NavalArt（需要其中的托管程序集做引用）：

```powershell
$env:NAVALART_DIR = "<游戏目录>"

# 插件（8 个程序集 -> 源码\navalsuite\out）
powershell -NoProfile -ExecutionPolicy Bypass -File .\源码\navalsuite\build.ps1

# 框架与启动器（-> 源码\nasfoundation\out）
powershell -NoProfile -ExecutionPolicy Bypass -File .\源码\nasfoundation\build.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\源码\nasfoundation\launcher\build_launcher.ps1
```

打包（分装 / 测试包 / 套件 / 源码包）：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\工具\tools\pack_split.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\工具\tools\pack_test_package.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\源码\nasfoundation\pack.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\工具\tools\pack_source.ps1
```

> 所有 `.ps1` 必须是 **UTF-8 with BOM**（Windows PowerShell 5.1 读无 BOM 的中文会变乱码）。
> 构建/打包脚本不写死路径，游戏目录由 `NAVALART_DIR` 或参数传入。

构建细节、目录结构与版本号同步点见 [`docs/项目结构与构建.md`](docs/项目结构与构建.md)。

## 参与贡献

见 [`CONTRIBUTING.md`](CONTRIBUTING.md)。简单说：

1. Fork → 新建分支 → 改代码（保持 UTF-8 BOM、只加注释不改逻辑的改动请单独 PR）；
2. 跑 `.\源码\navalsuite\build.ps1` 确认 `OK -> 8 assemblies`；
3. 提交 PR，说明改了什么、怎么验证的（有游戏内截图/日志更好）。

## 许可证与第三方

- 本项目自有代码与文档：**MIT**，见 [`LICENSE`](LICENSE)。
- **NavalArt**：RZEntertainment，版权归原作者；本仓库**不含**游戏本体与游戏程序集。
- **BepInEx 5 / Harmony / MonoMod**：各自开源许可。
- **fa18 演示 mod**：作者 **tsw**，经原作者授权集成与适配，版权归原作者；二次分发请遵守原作者许可。
- **ReShade 6.8.0 Addon**：由启动器从官网下载，不随包分发。

允许基于本仓库创建自己的版本，但请保留 `docs/严正声明.md` 与 `docs/功能介绍.md`，
按 `V<版本>-<作者>(<n>)` 规则换作者名，且不要声称是原作者发布的官方版本。

## 打赏

如果这个项目对你有帮助，可以通过爱发电支持后续开发：<https://ifdian.net/a/nevsis>

---

## English

NavalSuite is an open-source enhancement suite for the single-player game **NavalArt**:
three-band radar & info-chain HUD, fa18 datalink / multi-target AAM salvo, weapon & ammo
config expansion, wingman & tactical camera, dock tools, performance/visual tuning and a
config-table editor. It **never modifies game files** — everything is injected at runtime
through BepInEx 5 + Harmony.

Requirements: NavalArt 1.6.1 (Build 1926, Unity 2021.3), BepInEx 5.4 x64.
Install: unzip the release package anywhere, run `install.bat` and type your game path
(the installer has no hard-coded drives), then launch the game.

License: MIT for the original code; NavalArt © RZEntertainment; the fa18 demo mod © tsw
(used with permission); BepInEx/Harmony/MonoMod under their own licenses.
Contributions are welcome — see [CONTRIBUTING.md](CONTRIBUTING.md).
