# 参与贡献

感谢你愿意参与 NavalSuite！这是一个共创项目，任何形式的贡献都欢迎：
报告 bug、补文档、改进性能、加新功能、做本地化、帮忙看反编译逻辑。

## 先读这些

- [`docs/项目结构与构建.md`](docs/项目结构与构建.md)：目录结构、构建与打包命令、版本号同步点
- [`docs/完整开发记录.md`](docs/完整开发记录.md)：逐版开发史与实测数据（很长，按需查）
- [`docs/功能介绍.md`](docs/功能介绍.md)：现有功能清单（避免重复实现）
- [`docs/严正声明.md`](docs/严正声明.md)：修改范围、第三方授权、免责

## 环境

| 需要 | 说明 |
| --- | --- |
| Windows 10/11 + PowerShell 5.1 | 所有脚本都按 5.1 编写并保存为 **UTF-8 with BOM** |
| .NET SDK | `build.ps1` 自动找 `sdk\*\Roslyn\bincore\csc.dll`，也可用 `NAVALSUITE_CSC` 指定 |
| 正版 NavalArt 1.6.1 | 编译需要 `Assembly-CSharp.dll`、`BepInEx` 等引用；设置 `NAVALART_DIR` 指向游戏目录 |
| Git | 可选，方便 diff |

> 仓库里**不包含**游戏本体、游戏程序集或反编译代码，这些都需要你自己从正版游戏里取。

## 构建与自检

```powershell
$env:NAVALART_DIR = "<游戏目录>"

.\源码\navalsuite\build.ps1          # 期望 OK -> 8 assemblies
.\源码\nasfoundation\build.ps1       # 期望 OK -> out\NaSFoundation.dll
.\源码\nasfoundation\launcher\build_launcher.ps1
```

不启动游戏也能跑的校验脚本：

| 脚本 | 作用 |
| --- | --- |
| `源码\navalsuite\verify.ps1` | 检查所有 `[HarmonyPatch]` 目标是否存在于游戏程序集 |
| `源码\navalsuite\test_core.ps1` | 配置表解析 / 宽松 ID 匹配 / 注释与顺序的单元测试 |
| `源码\navalsuite\probe_targets.ps1` | 反射打印关键类型与字段 |
| `工具\tools\validate_cfg.ps1` | 校验 `weapons.txt` / `radars.txt`（ID 合法性、MOD 残留、重复键、空值） |

## 代码约定

1. **只加不改**：修 bug / 加功能之外的纯格式化、纯注释 PR 请单独提交，方便 review。
2. **不写死本机路径**：游戏目录一律来自 `NAVALART_DIR` 或参数；包内文本不得出现盘符。
3. **`.ps1` 必须 UTF-8 BOM**；写回用
   `[IO.File]::WriteAllText($p, $t, (New-Object Text.UTF8Encoding($true)))`。
4. **日志统一前缀**：`[模块名]`，例如 `[雷达]`、`[AAM]`、`[帧分解]`。
5. **配置表向后兼容**：新增字段要给默认值并写进 `Tables.cs` 的模板与注释；读不到旧字段时不能崩。
6. **不要把游戏文件放进仓库**（`Assembly-CSharp.dll`、`.namod` 原件等一律不进）。

## 版本号

格式 `V<版本号>-<作者>(<该作者第几次修改>)`，例如 `V1.0-nevsis(34)`。
四处必须同步：

- `源码\navalsuite\Modules\Ui\VersionTag.cs`（`PlugVer`）
- `源码\navalsuite\Core\Suite.cs`（`Version`）
- `工具\tools\pack_test_package.ps1`（`$ver`）
- `工具\tools\pack_split.ps1`（`$Ver`）

如果你要做自己的版本，把作者名换成自己的、括号内从 `(1)` 重新计数即可
（例如 `V1.1-yourname(1)`），并在 README 里注明是基于 NavalSuite 修改。

## 提交 PR

1. Fork 本仓库，新建分支（`feat/xxx`、`fix/xxx`）。
2. 改完先跑构建；涉及配置表的改动再跑 `validate_cfg.ps1`。
3. 提交信息建议：`feat(radar): ...` / `fix(aam): ...` / `docs: ...`。
4. PR 描述里写清：改了什么、为什么、怎么验证的（贴 `[模块]` 日志或游戏内截图）。

## Issue

- **Bug**：附游戏版本、插件版本、`BepInEx\LogOutput.log` 相关片段、复现步骤；能定位到配置表就附上配置行。
- **功能建议**：说明使用场景与期望行为；如果游戏 1.6 本体已有该功能，请先确认不是重复。
- **兼容性**：注明其它 mod / 覆盖层软件（ReShade、录屏、加速器）与硬件信息。

## 行为准则

- 对事不对人，技术讨论保持克制与友善；
- 不提交作弊用途的改动（联机/公共对局禁用本套件的相关功能）；
- 不提交盗版、破解、未授权的第三方内容。
