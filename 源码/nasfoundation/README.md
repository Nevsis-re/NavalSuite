# NaSFoundation mod 框架 · 1.3.0

> **发行声明（V1.3.0）**
>
> | 项目 | 内容 |
> | --- | --- |
> | 套件名称 | NaSFoundation（mod 基础框架）+ NaSLauncher（启动器） |
> | 版本 | 框架 1.3.0 · 启动器 V1.0-nevsis(11) · 各 mod 版本各自独立计数 |
> | 作者 | nevsis |
> | 基准环境 | NavalArt（Unity 2021.3.14f1c1）、BepInEx 5.4.23.6 x64、.NET Framework 4.8 |
> | 用途 | 在运行时加载、隔离、启停多个 BepInEx 插件与 NaSMods 格式 mod，让修改同一处游戏逻辑的 mod 可以并存 |
> | 是否包含游戏源码 | **不包含**。本套件不附带、不分发 `Assembly-CSharp.dll` 或任何游戏程序集，也不修改游戏目录中的程序集文件 |
> | 修改游戏的方式 | 安装到 BepInEx 后，由各 mod 在运行时通过 Harmony 给游戏方法挂补丁；NaSFoundation 只负责加载与隔离，不改变游戏文件本身 |
> | 安装边界 | 只写 `BepInEx\plugins`、`BepInEx\NaSMods`、`BepInEx\config\NaSFoundation`（以及 NaSLauncher 自己目录里的 `NaSLauncher.ini`） |
> | 卸载 | 删除上述文件与目录即可，游戏目录不会留下对程序集的改动 |
> | 完整性 | 包与各 dll 的 SHA256 见随包的 `SHA256.txt` |

## 1. 它解决什么问题

游戏本体同一处逻辑（比如"飞机弹药初始化"）只能被一种改法生效，两个插件同时 `[HarmonyPatch]` 同一个方法时，结果取决于补丁顺序，且互相不知道对方存在，往往要先把代码合并。

NaSFoundation 的做法：

1. **运行时隔离加载**：每个 mod 用 `Assembly.Load(byte[])` 单独装进内存，框架挂一个 `AssemblyResolve` 让 mod 之间可以互相引用，但**不要求先合并代码**；
2. **补丁按 mod 归属**：每个 mod 用自己的 `Harmony` 实例（`nas.<modId>`）打补丁，框架记录"哪个方法被哪些 mod 改过"，加载完打印冲突清单，方便排查；
3. **服务总线 / 事件总线**：mod 通过字符串键注册服务、发布事件。想要利用别的 mod 的增强时**查得到就用、查不到就退化成原版行为**——这就是"有兼容内容但非必要前置"；
4. **可单独启停**：`NaSMods` 里的每个 mod 都有 `mod.info` 的 `enabled`；`plugins` 里的 dll 用 `.dll.disabled` 改名关闭；启动器一键切换；
5. **不碰游戏程序集**：所有改动都在运行时，`Assembly-CSharp.dll` 保持原版（启动器可以校验并在被替换时提示还原）。

## 2. 目录布局

```
<游戏根目录>
├─ NavalArt.exe
├─ winhttp.dll                         ← BepInEx doorstop
└─ BepInEx
   ├─ core\                            ← BepInEx 本体
   ├─ plugins\
   │  ├─ NaSFoundation.dll             ← 框架（必需）
   │  └─ suilt.RgbLight.dll            ← 也可以直接放这里（BepInEx 原生方式）
   ├─ NaSMods\                         ← 框架托管的 mod
   │  ├─ navalsuite.base\
   │  │  ├─ mod.info
   │  │  └─ suilt.NavalSuite.Core.dll
   │  ├─ navalsuite.radar\
   │  ├─ navalsuite.weapons\
   │  ├─ navalsuite.air\
   │  ├─ navalsuite.builder\
   │  ├─ navalsuite.perf\
   │  ├─ navalsuite.tactics\
   │  ├─ navalsuite.entry\
   │  └─ rgblight\
   └─ config\NaSFoundation\            ← 框架与各 mod 的配置
```

启动器 `NaSLauncher.exe` **单独打包、可以放在任意目录**（推荐放在游戏根目录旁边），它只读写游戏目录里的文件。

## 3. mod.info 格式

INI 风格，`key = value`，`#` 开头是注释，数组用逗号/分号/竖线分隔：

```ini
id = suilt.navalsuite.base          # 唯一 id，依赖关系用它
name = NavalSuite 基础运行库
version = 1.0                     # 每个 mod 各自计数，启动器里显示
author = nevsis
description = 一句话说明
dependencies =                      # 必需前置，缺失则跳过本 mod
optionalDependencies =              # 可选前置，缺失只打日志，不跳过
conflicts =                         # 声明后与这些 id 互斥
loadAfter =                         # 排序提示（不影响依赖语义）
assemblies = suilt.NavalSuite.Core.dll
autoPatch = 0                       # 1 = 框架自动扫描本 mod 的 [HarmonyPatch] 类并打补丁
enabled = 1                         # 0 = 跳过，启动器可改
workshopId =                        # 创意工坊 id（可选，启动器显示/打开用）
```

- `id` 缺省会退化成文件夹名；`enabled` 缺省视为 1。
- `assemblies` 可写多个 dll；加载顺序按声明顺序。
- `autoPatch = 1` 适合"纯补丁 mod"；若 mod 自己 `Harmony.PatchAll()`（例如 BepInEx 插件），保持 `0`。
- mod 里如果放的是 `BaseUnityPlugin` + `[BepInPlugin]` 的入口 dll，框架会像 BepInEx 一样实例化它（`AddComponent` 到框架宿主），因此老的 BepInEx 插件可以**不改代码**直接变成 NaSMod。

## 4. 加载流程

1. `NaSFoundation` 由 BepInEx 正常加载（`plugins\NaSFoundation.dll`，GUID `nas.foundation`）；
2. 扫描 `BepInEx\NaSMods\*`，读 `mod.info`，跳过 `enabled = 0`；
3. 按 `dependencies` + `loadAfter` 拓扑排序（检测环、检测缺失必需前置、检测 conflicts），不可加载的 mod 记一条错误并跳过，不影响其它 mod；
4. 逐个 `Assembly.Load(bytes)` → 注册到 `AppDomain.AssemblyResolve`；
5. 实例化 `NaSMod` 子类 / BepInEx 插件类；
6. `autoPatch = 1` 的 mod 扫描 `[HarmonyPatch]` 类并逐个 `Patch()`，冲突登记到 `PatchIndex`；
7. 加载完毕打印：成功/跳过数量、服务列表、"方法 X 被 N 个 mod 同时修改"的冲突清单；
8. 每帧驱动 `OnUpdate`，`OnGUI` 驱动 `OnGui`，`LateUpdate` 驱动 `OnLateUpdate`；mod 抛异常会被框架捕获并记日志，不会拖死游戏。

## 5. 公开 API（节选）

`NaSApi`（框架程序集内，转给 mod 用）：

| API | 说明 |
| --- | --- |
| `NaSApi.GlobalVersion` | 框架 API 版本（`1.0.0`），mod 可据此判断兼容 |
| `NaSApi.GameRoot` / `ModsDir` / `ConfigDir` | 游戏根、`NaSMods`、框架配置目录 |
| `NaSApi.LogInfo/LogWarning/LogError/LogException` | 带 `[modId]` 前缀的日志 |
| `NaSApi.Bind<T>(modId, section, key, default, desc)` | 每个 mod 独立配置 `config\NaSFoundation\<modId>.cfg` |
| `NaSApi.Harmony(modId)` | 取该 mod 专属 Harmony 实例（补丁可按 mod 单独卸载） |
| `NaSApi.RegisterService/GetService/HasService` | 服务总线：能力协商，缺失时退回原版行为 |
| `NaSApi.Subscribe/Publish` | 事件总线（`all.loaded` 在全部 mod 加载完后触发） |
| `NaSApi.IsEnabled(modId)` / `GetMod(modId)` | 查询其它 mod 是否加载 |
| `NaSApi.FindType/FindMethod/CallStatic/SetField/GetField` | 反射工具，访问游戏内部类型 |
| `NaSApi.ValidateGameModFolders()` | 校验 `NavalArt_Data\Mods` 里"文件夹名 = .namod 名" |

脚本式 mod（不编译 dll）可以继承 `NaSMod`：

```csharp
public sealed class MyMod : NaSMod
{
    public override void OnLoad()
    {
        Context.Log.LogInfo("hello from " + Info.Id);
        Context.RegisterService("combat.damageMultiplier", 1.5f);
        Context.EveryFrame(Update);
    }
    private void Update() { /* ... */ }
}
```

`NaSModContext` 提供 `Log / Harmony / ModDir / Config / EveryFrame / EveryGui / EveryLateFrame / RegisterService / GetService / HasService / Subscribe`。

## 6. 启动器 NaSLauncher

单独 exe（.NET Framework 4.8，WinForms，无需安装），功能：

| 页 | 功能 |
| --- | --- |
| Mod / 插件 | 列出 `NaSMods` 与 `plugins` 的所有 mod、**各自版本号**、作者、启用状态；一键启用/禁用（改 `mod.info` 或 `.dll.disabled`）；**ZIP 安装**（含 `mod.info` 就装到 NaSMods；第三方 BepInEx 插件装进 `plugins\<插件名>\` 独立子目录，写 `plugin.info`，升级前把旧目录备份到 `NaSMods\_backup\plugins`，拒绝覆盖 NavalSuite / NaSFoundation / BepInEx 自身文件）；**检查插件冲突**（同名 dll 多份、航空工坊要求 `NavalArtCustomAircraft.dll` 恰好一份）；卸载；打开目录 |
| 游戏 Mod 校验 | 检查 `NavalArt_Data\Mods\<文件夹>\<名>.namod`：缺 .namod / 多个 .namod / **文件夹名与 mod 名不一致**（游戏会找不到）；一键按 .namod 名修正文件夹 |
| 创意工坊 | 填 NavalArt 的 Steam AppID → 浏览器打开工坊页；扫描本机 Steam 库 `steamapps\workshop\content\<AppID>` 列出已订阅条目与其中的 `.namod` |
| 工具 / 设置 | BepInEx 版本/路径检测、**自动下载并安装 BepInEx**（地址可配置，默认 5.4.23.6 x64）、打开 ModTool、打开日志/配置目录、**校验游戏程序集**（大小+SHA256，被替换时红色提示）、从备份还原原版程序集、启动游戏 |
| 开发库 | 把 BepInEx / Harmony / MonoMod / Cecil / Unity 基础模块 / Newtonsoft.Json / NaSFoundation API 一键装到 `BepInEx\NaSDev\refs`；生成 `refs.txt`、`devlibs.txt`；一键生成可编译的 mod 模板工程（`mod.info` + `MyMod.cs` + `build.ps1`） |
| 声明 | 套件用途、不含游戏源码、修改内容、安装卸载、基准环境 |

配置文件：`NaSLauncher.ini`（与 exe 同目录，保存游戏目录/AppID/BepInEx 下载地址）。

## 7. 打包内容（发行包）

| 包 | 内容 |
| --- | --- |
| `NaSFoundation_1.3.0.zip` | `BepInEx\plugins\NaSFoundation.dll` + README/声明 + SHA256 |
| `mods\<id>_<version>.zip` | 单个 mod 的文件夹（`mod.info` + dll），逐个版本独立打包 |
| `NaSLauncher_V1.0-nevsis(11).zip` | `NaSLauncher.exe` + 启动器说明 |
| `NaSFoundation_套件_V1.3.0.zip` | 以上全部（框架 + 9 个 mod + 启动器 + 文档） |

安装：解压到游戏根目录（大包可以直接解压覆盖）；或把各 mod 的 zip 拖进启动器"安装 ZIP"。

## 8. 本版包含的 mod（版本各自计数）

| mod id | 版本 | 依赖 | 说明 |
| --- | --- | --- | --- |
| `suilt.navalsuite.base` | 0.16 | — | NavalSuite 公共运行库（配置表、零件索引、兼容层、额外存档钩子、加密） |
| `suilt.navalsuite.radar` | 0.16 | base | 雷达/视野/fa18 三波段/数据链 |
| `suilt.navalsuite.weapons` | 0.16 | base | 舰炮/导弹数值、齐射、弹药量、补给 |
| `suilt.navalsuite.air` | 0.16 | base, radar, weapons（可选 tactics） | 飞机挂载、机种、额外存档、fa18 适配、模型导入 |
| `suilt.navalsuite.builder` | 0.16 | base | 倒角 2992、画线、白模 F10、彩模 F11、框选 |
| `suilt.navalsuite.perf` | 0.16 | base | 渲染优化、船坞性能、船体合批 |
| `suilt.navalsuite.tactics` | 0.16 | base, radar | F1~F4 接管友舰、RTS 中队、僚机 |
| `suilt.navalsuite` | 0.16 | 以上全部 | BepInEx 插件入口：初始化、汇总 Tick/面板、统一打补丁 |
| `suilt.rgblight` | 1.0.0 | — | 灯射线光效 + RGB 灯块 2991（完全独立，可单独使用） |

## 9. 已知限制

- **组件仍是"同一套件的分件"**：`base` 里的类型被其它组件在编译期引用，所以它们之间是硬依赖（`entry` 需要全部组件）。真正的"非必要前置"通过**服务总线**实现：新增的 mod 只需查服务，不必依赖具体组件。
- 框架不会替缺失的依赖造替身 dll；缺 `base` 时套件组件会加载失败（会打"加载失败"日志，不影响其它 mod）。
- **自动下载 BepInEx 需要外网**：本机离线时下载会失败并提示手动解压；下载地址可在启动器里改。
- **创意工坊**需要 Steam 与 NavalArt 的 AppID；未识别到 Steam 库时只提供"浏览器打开页面"，本地扫描为空。
- 补丁冲突只做**登记与提示**，不做自动裁决；两个 mod 改同一方法时仍按加载顺序叠加（先加载的在外层），需要人工确认。
- **第三方插件（如航空工坊 NavalArtCustomAircraft）不由本套件提供**：启动器只做「隔离安装 + 冲突检查」（独立子目录、plugin.info、升级备份、拒绝覆盖本套件文件），不谈授权、不分发对方文件；航空工坊要求 NavalArtCustomAircraft.dll 全游戏恰好一份，多份时会拒绝导出，启动器「检查插件冲突」会指出具体路径。
- 启动器只能在 Windows（.NET Framework 4.8）下运行；游戏内没有 UI 入口。
- 架构隔离是**托管层隔离**（`Assembly.Load` + 各自 Harmony），不是进程隔离；某个 mod 直接改游戏静态字段仍然会全局可见。

## 10. 版本号规则

- 统一为 `V<版本号>-<作者>(<该作者第几次修改>)`；启动器独立计数，当前 **V1.0-nevsis(11)**（框架 1.3.0，各 mod 1.0 / 1.0.0）。

- 框架 `NaSFoundation` 用 `主.次.修订`；启动器与框架同版本号；**每个 mod 的 `version` 独立计数**，启动器里逐行显示。
- 修改 mod 时只递增该 mod 的 `version`；依赖它的 mod 不需要跟着改。
- `NaSApi.GlobalVersion` 表示 API 兼容版本：只要向后兼容就不变，破坏性改动才 +1。

## 11. 开发库（NaSDev）

启动器「开发库」页把写 mod 需要的引用库统一装到 `BepInEx\NaSDev\refs`，只供编译引用，**不影响游戏运行**（游戏仍然只从 `BepInEx\core` 与 `NavalArt_Data\Managed` 加载自己的程序集）。

| 类别 | 库 |
| --- | --- |
| BepInEx | `BepInEx.dll`、`BepInEx.Harmony.dll`、`BepInEx.Preloader.dll` |
| Harmony | `0Harmony.dll`、`0Harmony20.dll`、`HarmonyXInterop.dll` |
| MonoMod | `MonoMod.RuntimeDetour.dll`、`MonoMod.Utils.dll` |
| Cecil | `Mono.Cecil.dll`、`Mono.Cecil.Rocks.dll`、`Mono.Cecil.Pdb.dll`、`Mono.Cecil.Mdb.dll` |
| Unity | `UnityEngine.CoreModule / IMGUIModule / UIModule / TextRenderingModule / PhysicsModule / ParticleSystemModule / AudioModule` |
| 第三方 | `Newtonsoft.Json.dll`、`Newtonsoft.Json.UnityConverters.dll` |
| 框架 API | `NaSFoundation.dll` |
| 游戏（参考） | `Assembly-CSharp.dll`、`Assembly-CSharp-firstpass.dll`（默认不复制，模板工程直接从 `NavalArt_Data\Managed` 引用） |

每个库显示版本、大小、是否已安装与来源；「安装推荐库」一次装好常用集合。安装后生成：

- `BepInEx\NaSDev\refs.txt`：每行一条 `/r:"…"` 编译引用参数；
- `BepInEx\NaSDev\devlibs.txt`：名称 / 版本 / 字节 / SHA256 / 游戏内来源。

「生成模板工程」会在 `BepInEx\NaSDev\模板` 写出 `mod.info`、`MyMod.cs`（`NaSMod` 示例，含服务注册）、`build.ps1`（引用 `refs` + 游戏程序集，用 .NET Framework csc 编译）与 `README.txt`；模板可直接编译出 `MyMod.dll`，丢进 `BepInEx\NaSMods\<文件夹>` 即能加载。

框架侧对应 API：`NaSApi.DevDir`（`BepInEx\NaSDev`）与 `NaSApi.DevRefsDir`（`BepInEx\NaSDev\refs`）。
