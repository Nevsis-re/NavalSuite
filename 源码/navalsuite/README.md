# Naval Suite —— 插件整合体

> **发行声明（V1.0-nevsis(29)）**
>
> | 项目 | 说明 |
> | --- | --- |
> | 用途 | NavalArt 单机增强插件：雷达/视野、武器数值、弹药与挂载、船坞工具、战术视角、性能与本地化。全部功能通过 Harmony 在**运行时**注入原版 `Assembly-CSharp`。 |
> | 不含游戏源码 | 本包**不携带、不替换**任何游戏程序集（旧版的 `gamepatch\Assembly-CSharp.dll` 做法已取消）。只含 9 个托管插件 dll（NavalSuite 8 个 + 独立灯效插件 suilt.RgbLight.dll）、可选 `FarEngagement.dll`、纯文本配置表与安装脚本。 |
> | 行为边界 | 无网络请求、无外部进程创建、无注册表写入、无 P/Invoke；文件读写仅限游戏目录、`BepInEx` 配置目录、存档目录与你手动指定的 OBJ/贴图路径。 |
> | 安装 / 卸载 | `install.bat "<游戏目录>"` / `uninstall.bat "<游戏目录>"`；若检测到旧版「原生改造版」ACS，安装器自动还原成原版。 |
> | 基准环境 | `<游戏目录>`（0.20.4 / Unity 2021.3.34f1，含 fa18 demo 的 NAModToolCore）；已完成静态审查与启动冒烟，游戏内玩法仍需实机验证。 |
> | 完整性 | 9 个 dll 与测试包的 SHA256 见文末「附录 A · 发行清单」。 |
> | 授权 | **fa18 演示 mod**（`fa18final.namod`、`fa18finalconfig.xml` 及配套 `Fa18Lock.dll` 隔离加载器）：经 fa18 mod **原作者授权**，允许在本套件中集成、改造并随分发包一起提供；原始作品版权仍归原作者，本套件只提供兼容层与运行时适配，不主张其著作权。**NavalArt 游戏本体及其资源**版权归 RZEntertainment / 原作者所有，本套件不含、不分发游戏程序集。ReShade 安装器由启动器从 [reshade.me](https://reshade.me/downloads/ReShade_Setup_6.8.0_Addon.exe) 下载，不再随包分发。 |
> | 版本号规则 | **版本号-作者(该作者第几次修改)**，例如 `V0.2-nevsis(2)` = 0.2 版 · 作者 nevsis · 该作者第 2 次修改。详见第六十七节。 |
>
> 声明格式参考 `demo\审计报告_FA18_Demo.md`（套件清单与哈希、逐项分析）；本 README 各节记录改动史与实测数据。

把原来 4 个功能重叠的插件（NavalMissileTweaks / NavalWeaponOverrides / NavalWingmanCommander / NavalArtPlus）合并成一个插件，所有写死的数值和零件 ID 全部搬到人可读的配置表里。

- **程序集（9 个，全部放 `BepInEx\plugins\`）**：`suilt.NavalSuite.dll`（入口）+ `.Core` / `.Radar` / `.Weapons` / `.Air` / `.Builder` / `.Tactics` / `.Perf`，以及独立插件 `suilt.RgbLight.dll`（灯射线光效 + RGB 灯块 2991，见第六十九节）。强相关功能同一 dll，弱相关分开。
- **配置表目录**：`<游戏目录>\BepInEx\config\NavalSuite\`
- **游戏内热重载**：F5（改完表不用重启）
- **表编辑器**：`<游戏目录>\配置表编辑器.cmd`（Windows Forms，源码在 `navalsuite\editor.ps1`；也可用任意文本编辑器直接改表）
- **测试包**：`<旧项目根>\dist\NavalSuite_测试包_V0.18-nevsis(25).zip`


## 一、配置表

全部是纯文本，格式统一：

```
# 注释随便写
零件ID.字段 = 值
```

- `#`、`//`、`;` 开头的整行是注释，行尾 `#` 之后也是注释
- `[分组]` 可行，只是给人看的
- 零件 ID 后面带 `(Clone)` 也认（游戏里实例名常是 `13433415(Clone)`）
- 表里没写的字段 = 保持原版

### `weapons.txt` —— 武器数值覆盖
按零件 ID 覆盖导弹发射架 / 舰炮 / 鱼雷 / 深水炸弹的数值。字段清单见文件头。

### `missiles.txt` —— 导弹机制参数（`global.*`）
| 键 | 说明 |
|---|---|
| `salvoFire` | 1 = 点一次发射整根发射架的所有管（防空弹除外） |
| `rateLimit` | 1 = 限制同一艘船同时在飞的齐射轮次 |
| `requireFireControl` | 1 = 没火控雷达就不许齐射（最少 1 轮） |
| `fireControlRadarIds` | 火控雷达零件 ID，逗号分隔；留空 = 不限轮次 |
| `roundTimeout` | 一轮齐射最多算多少秒（默认 90） |
| `dynamicInterception` | 1 = 拦截率随目标速度衰减（三阶） |
| `speedPenaltyBase` | 速度基准（m/s） |
| `minInterceptionRate` | 衰减后的拦截率下限 |
| `antiFlyObjectInterval` | 防空拦截扫描间隔（秒），原版 1.0 |
| `selfHitIgnore` | 1 = 导弹不打自己的发射平台 |

## 二、实现要点（为什么这么写）

1. **一个 Prefix 管多件事**：旧插件里 NavalMissileTweaks 的齐射 Prefix 和 NavalWeaponOverrides 的最小射程 Prefix
   抢同一个方法 `TubeLaunchClient`，谁后注册谁生效。现在合并成 `TubeLaunchPrefix`，先判盲区再判齐射。
2. **不 patch Mirror 织入方法**：旧插件 patch 的是 `InvokeUserCode_RpcDestroyMissile` 这种 Mirror 生成的方法名，
   Mirror 一改版就会 `PatchAll` 抛异常导致**整个插件不加载**。现在改成扫描 `NetworkServer.spawned` / `NetworkClient.spawned`，
   netId 消失就认为导弹已结算。
3. **逐类打补丁**：`Harmony.CreateClassProcessor(t).Patch()` 每个类单独 try/catch，
   某个目标方法改名只让那一项失效，不会拖垮整个插件。
4. **字段用反射写**（`Core\FieldRef.cs`）：游戏字段改名时只是这一项失效并打印一次警告，不会编译失败。
5. **模块自动发现**：`Core\Suite.cs` 反射扫描 `ISuiteModule` 实现，按 `Order` 排序初始化，新增模块不用改任何注册代码。

## 三、目录结构

```
navalsuite\
  Core\            CfgTable / Tables / Suite / ISuiteModule / PartIndex / FieldRef
  Modules\
    Weapons\       武器数值覆盖 + minRange 盲区
    Missiles\      整架齐射 / 火控轮次 / 动态拦截率 / 自击忽略 / 防空扫描限频
  _legacy\         4 个旧插件的原始源码（只作参考，不参与编译）
  build.ps1        编译（Roslyn csc 直编，不用 msbuild）
  deploy.ps1       编译 + 迁移旧配置 + 部署 + 停用被合并的旧插件
  editor.ps1       配置表编辑器
```

## 四、部署 / 回滚

```powershell
# 编译并部署（会自动把旧插件 DLL 挪到 BepInEx\_navalsuite_disabled）
pwsh -ExecutionPolicy Bypass -File .\navalsuite\deploy.ps1

# 只重编不改部署
pwsh -ExecutionPolicy Bypass -File .\navalsuite\build.ps1
```

回滚：删掉 `plugins\NavalSuite.dll`，把 `BepInEx\_navalsuite_disabled\*.dll` 挪回 `plugins\`。

## 五、注意

- 写有中文的 `.ps1` 必须存成 **UTF-8 with BOM**，否则 PowerShell 会按 GBK 解码，
  行尾中文字符会把换行吃掉，导致脚本语法被破坏（这个坑实际踩过）。
- BepInEx 会**递归**扫描 `plugins\` 下所有 dll，所以各插件 `obj\` 里的编译副本也会被当成插件加载，
  日志里那些 `Skipping [X] because a newer version exists` 就是这么来的。`deploy.ps1` 会把它们挪走。

## 六、雷达与装填（本轮新增）

### `radars.txt` —— 雷达探测距离（可见性）

原版没有探测距离机制（`Part_RangeFinder` 是空壳，`Ship_Manager.spotRange` 只声明不使用），这张表由插件实现。

**语义：雷达范围 = 能不能「看到」，不是能不能「打到」。**

- 敌船被己方任意一台传感器（装了雷达的舰船，或飞到远处的侦察机）覆盖时才算"被发现"；
- 没被发现的敌船：**不出现在雷达小地图上**，**敌方 AI 也不会把它当目标**（自己在哪都看不见的船，AI 就当它不存在）；
- 武器射程完全不受影响。想恢复旧行为（看到才能打到）就写 `global.limitWeaponRange = 1`。

| 键 | 说明 |
|---|---|
| `role` | `AA` 只对空 / `AS` 只对海 / `BOTH` 对空对海 |
| `rangeAA` | 对空探测距离（米） |
| `rangeAS` | 对海探测距离（米） |
| `global.visionEnabled` | 总开关，默认 1；写 0 = 回到原版全图可见 |
| `global.visionAffectsUI` | 默认 1：没发现的敌船不显示在小地图上 |
| `global.visionAffectsAI` | 默认 1：AI 只打己方看得到的船 |
| `global.bareVisionMeters` | 裸眼视野（米，默认 10000）：没配雷达也没带侦察机的船按这个范围看，0 = 不限制 |
| `global.rangeAA` / `global.rangeAS` | 没装雷达时的兜底探测距离，0 = 交给裸眼视野 |
| `global.limitWeaponRange` | 默认 0；写 1 则把视野同时当成武器射程上限（旧行为） |

传感器怎么算：一艘船 = 一台传感器，视野 = `max(它装的雷达范围, 它带的飞机的机种视野, 裸眼视野)`；
飞机飞出去以后**按飞机自己的位置**算视野，所以侦察机飞到前面能替全队开视野（飞机是"会飞的雷达"）。
同一队伍的传感器互相共享（队友看到 = 你看到）。

改完按 F5 热重载立刻生效（0.5 秒去抖，连按不会重复重载）。

示例：

```
306.role = BOTH
306.rangeAA = 60000          # 60km 发现空中目标
306.rangeAS = 40000          # 40km 发现海面目标
global.bareVisionMeters = 8000
```

### 侦察机 / 机种视野（同一张表）

飞机也能像雷达一样给**所在舰船**提供视野，取“雷达视野”和“飞机视野”的较大值：

| 键 | 说明 |
|---|---|
| `squadron.<机种>.visionMeters` | 该机种给所在舰船提供的视野（米），0 = 不提供，不写默认 0 |
| `global.aircraftVisionCapMeters` | 飞机视野的上限，默认 `20000`（20km）；表里写超过这个数的按上限收口 |
| `squadron.<机种>.attackRadiusMul` | 只改“交战半径”倍率（1 = 原版），改的是 `BuffedStats.AttackRadius`，不影响视野 |
| `squadron.<机种>.attackRadiusMeters` | 只改“交战半径”绝对值（米） |

```
squadron.Reconnaissance.visionMeters = 20000   # 侦察机给所在舰船 20km 视野（默认就是 20km）
squadron.Fighter.visionMeters = 5000           # 战斗机也能给 5km
squadron.Reconnaissance.attackRadiusMul = 3    # 只放大它自己的投弹/攻击半径，和视野无关
```

### 机种交战半径（和视野分开的两件事）

`attackRadiusMul` / `attackRadiusMeters` 改的是中队自己的 `Squadron.BuffedStats.AttackRadius`（决定它飞多远去投弹/攻击），
不改视野。想让"侦察机帮忙看更远"，用上面的 `visionMeters`；想让它自己跑更远，才用 `attackRadius*`。

另外，飞机本身也是传感器：它飞出母舰后，视野按**飞机自己的位置**算（半径就是 `visionMeters`），
所以侦察机飞到前面去，全队都能跟着"看见"更远的敌人。母舰停着不动时，飞机视野也会叠加到母舰上（取较大值）。

### `weapons.txt` 新增字段（发射架）

| 键 | 说明 |
|---|---|
| `tubeReloadTime` | 单管装填时间（秒）；不写 = 原版 |
| `shotsPerLoad` | 打几发之后才需要装填；不写/1 = 一发一装填 |

`shotsPerLoad` 让一个发射管连打 N 发再进装填，配合 `tubeReloadTime` 就能让多根管子错峰补位，而不是打完一根再等下一根。

## 七、模块一览

| 模块 | Order | 配置表 | 干什么 |
|---|---|---|---|
| Weapons | 10 | `weapons.txt` | 发射架/舰炮/鱼雷/深弹数值覆盖、`minRange` 盲区拦截、单管装填与连发 |
| Missiles | 20 | `missiles.txt` | 整架齐射、按火控雷达数量限制在飞轮数、拦截率随目标速度动态调整、防空弹扫描间隔、不命中己方 |
| Wingman | 30 | `ai.txt` + `aircraft.txt` | 友军 AI 僚机指挥（跟随/油门/中队起飞/炮塔目标同步/F9 面板） |
| AirPlus | 40 | `aircraft.txt` `perks.txt` `hidden.txt` `world.txt` `parts.txt` | 机型克隆（3001/3002/3003）、远程轰炸机、perk 改写、隐藏零件、装甲编辑、爆炸当量规则、UI 值缓存与布局节流、海面波谱 GPU 化 |
| Radar | 60 | `radars.txt` | 按零件设定对空/对海探测距离，夹住 `maxAARange`/`maxTurretRange`/`maxTorpedoRange` |

所有表都在 `BepInEx\config\NavalSuite\`，第一次进游戏时自动生成（带中文说明头），之后手改或按 F5 热重载。

### `ai.txt` —— 僚机（节选）

| 键 | 默认 | 说明 |
|---|---|---|
| `global.wingmanPartIds` | `940019,940023` | 装了这些零件的友军 AI 会被编为僚机 |
| `global.defaultDistance` | `800` | 默认编队距离 |
| `global.defaultBearing` | `-45` | 默认编队方位角 |
| `global.panelKey` | `F9` | 指挥面板按键；也可填 `F10`、`LeftControl` 这类 Unity KeyCode |
| `global.throttleFullDistance` / `throttleCruiseDistance` / `throttleStopDistance` | `1500` / `500` / `150` | 油门分档距离（远/中/近） |
| `global.throttleCruise` | `0.15` | 巡航油门 |
| `global.squadronAttackRange` / `squadronApproachStandoff` | `3500` / `3000` | 僚机航母中队交战/接近距离 |
| `global.useBackgroundThreading` | `0` | 1 = 编队点用后台线程算（旧默认 0 的写法有 bug，已修） |

`aircraft.txt` 里还可以按机型覆盖新登记僚机的初值：`<零件ID>.followDistance`、`<零件ID>.followBearing`。

#### 可见性对飞机同样生效

`global.visionAffectsAI = 1` 时，飞行中队也吃同一套视野规则：

- 中队指挥（`SquadronCommandAI`）只把"己方看得到"的敌舰当成编队攻击目标，看不见的从候选池剔除，下一帧重新挑最近的可见目标；
- 攻击机拿到的目标如果中途变得不可见，就当没有目标（回巡逻位，不会继续扑）；
- 战斗机只会去拦截"己方看得到"的敌方编队。

所以侦察机前出不只是给你开小地图视野，也会把轰炸机的目标池往前推——反过来，敌方飞机看不见你的编队就不会来拦截。
#### 接管组：按零件决定接管哪些行为

`ai.txt` 里可以写任意多个 `group.<组名>.*`，把“哪些零件算可指挥的友军”和“接管哪些行为”分开配置：

```
group.default.partIds       = 940019,940023
group.default.takeAim       = 1     # 炮塔强制打玩家锁定的目标
group.default.takeMissile   = 1     # 锁定同步 + 禁止自主反舰
group.default.followFighter = 0     # 战斗机让它自己拦截
group.default.followBomber  = 1
group.default.followTorpedo = 1
group.default.followDiveBomber = 1
group.default.followRecon   = 1

group.escort.partIds     = 300000
group.escort.takeMissile = 0        # 这组只跟随、不接管导弹
```

规则：

- `partIds` 与 `global.wingmanPartIds` 取并集，一起决定“谁是僚机”。
- 一艘船命中多个组时，按表里**先出现**的组算。
- 只靠 `global.wingmanPartIds` 识别、没写进任何组的僚机 = 全部行为都接管（与旧版一致）。
- 改完按 F5，接管组缓存会重建，不用重开存档。


### `aircraft.txt` —— 机型与挂弹

克隆机型全部由表驱动，代码里不再有硬编码 ID：

```
3001.cloneOf = 1477
3001.basePartId = 1476
3001.bombName = NUKE
3001.bombDamage = 1.165E+09
3001.bombPenetration = 16
3001.bombCount = 1

3002.cloneOf = 871
3002.bombName = 3002-AP
3002.bombDamage = 68800
3002.bombPenetration = 305
```

`global.remoteBomberIds = 693,1477` 决定哪些中队算“远程轰炸机”（会提前投放）；`attackRadius` 就是投放距离。

### `world.txt` —— 杂项开关

| 键 | 默认 | 说明 |
|---|---|---|
| `global.textCache` / `tmpTextCache` / `uguiCache` | `1` | UI 值去重（同一个值重复 set 直接跳过） |
| `global.layoutRebuildInterval` | `4` | 布局强制重建的最小间隔帧数 |
| `global.waveGpu` | `1` | 海面波谱改用 GPU（显卡能力不足自动跳过） |
| `global.armorAnyPart` | `1` | 允许给任意零件改装甲 |
| `global.squadronCapacityUnclamp` | `1` | 解除中队编队容量上限 |
| `global.explosionEnabled` / `explosionRules` | `1` / `nuke,ffar` | 按当量区间改写爆炸范围/伤害 |

### `hidden.txt` —— 隐藏零件

`<零件ID>.hidden = 1` 即把该零件从建造列表里隐藏（`parts.txt` 里写 `<零件ID>.hidden = 1` 同样生效）。
**旧插件里其实没有真正的隐藏清单**（它做的是把 `PartClass.Hide` 重新归类成可见），所以这里只有 250/154/1201 三条样例占位，需要按需要自己补。

## 八、编辑器

编辑器已经放到**游戏根目录**，直接双击即可：

```
<旧项目根>\配置表编辑器.cmd      ← 双击这个（会自动带 -STA 启动）
<旧项目根>\editor.ps1            ← 实际脚本，用 PowerShell ISE 打开按 F5 也行
```

源码仍在 `navalsuite\editor.ps1`，`deploy.ps1` 每次部署会自动同步到游戏根目录（`-NoEditor` 可跳过），
所以改完记得跑一次 `deploy.ps1`，或者直接改根目录那份再手工拷回来。

左侧树按 **表 → 零件类别 → 零件** 分层（武器表 6 类 611 个、雷达表 70 个），
`●` = 这张表里已配过、`○`（灰字）= 还没配过但也能点开；
右侧列出该零件**所有**可改字段，未填的显示成灰色提示行并在「来源·百科」列给换算建议，
底部说明框始终显示完整描述、不会截断。详见「十三、配置表编辑器」。

## 九、投放距离与爆炸范围（表驱动）

### 投放距离：`aircraft.txt`

```
# 飞到这个距离（米）就投弹，不写则用攻击半径边缘（原逻辑）
3001.releaseDistance = 3500
693.releaseDistance  = 2000
```

只对 `global.remoteBomberIds` 里的机型生效；匹配时先比零件 ID（含 MOD 零件的 `modPartId`），再退回“配置 ID 是对象名子串”，所以 `3001(Clone)` 也能命中。

### 爆炸范围：`world.txt`

按当量区间匹配（爆炸发生时游戏里已经拿不到“是谁发射的”，所以不按零件 ID 匹配）：

```
global.explosionRules = nuke,ffar

explosion.nuke.minDamage   = 100000
explosion.nuke.rangeMeters = 900      # 直接给定半径（米），优先于 rangeMul
explosion.nuke.damageMul   = 1

explosion.ffar.minDamage   = 500
explosion.ffar.maxDamage   = 500
explosion.ffar.type        = SAP      # HE / AP / SAP，空=不限
explosion.ffar.caliber     = -1       # -1=不限口径；填数字则要求口径完全相等
explosion.ffar.rangeMul    = 0.05
```

优先级：`rangeMeters > 0` 时用绝对值，否则用 `rangeMul` 乘原半径。

---

## 十、配置表模板的离线生成

9 张表（parts / missiles / weapons / radars / ai / aircraft / perks / hidden / world）都可以在没有启动游戏的情况下先生成好说明头，方便提前编辑：

```powershell
powershell -ExecutionPolicy Bypass -File navalsuite\tablegen.ps1
# 或指定别的目录
powershell -ExecutionPolicy Bypass -File navalsuite\tablegen.ps1 -Dir "D:\somewhere"
```

- `deploy.ps1` 每次部署都会顺带跑这一步，**只补缺失的表，不覆盖已存在的表**；加 `-NoTables` 可跳过。
- 生成器是纯 .NET 程序（`tools\TableGen.cs`），不引用 Unity；它在工作区 `out\tables` 里写好文件，再由 PowerShell 复制到配置目录（子进程直接写游戏目录会被文件沙箱拒绝）。
- 表里只有说明头、没有数据行；插件的每个模块在启动时会用 `SetDefault` 把默认值和中文注释追加进去，所以你手写的行不会被覆盖。

## 十一、其他插件的视野适配

NavalSuite 对外只暴露 `NavalSuite.VisionApi` 两个方法（`Enabled`、`CanSee(team, ship)`、`CanSeePosition(team, pos, isAir)`），
任何插件都可以通过反射调用，不必编译期依赖 NavalSuite。

已接入的插件：

| 插件 / 组件 | 位置 | 行为 |
|---|---|---|
| FarEngagement | `UI\EdgeIndicator.cs` 的 `EdgeIndicatorBehaviour.IsVisibleToPlayer` | 屏幕边缘的敌人红点/距离标签，只标记"雷达或侦察机真能看到"的敌舰；找不到 NavalSuite 或视野关掉时保持原样 |
| 原版 | `Modules\Radar\EnemyInfoVision.cs` → `UI_EnemyInfo.Update` Postfix | 敌舰头顶的血条/名字/距离，看不见时把 `CanvasGroup.alpha` 压到 0（不用 SetActive，否则它自己的 Update 停了就再也不会恢复） |
| 原版 | `Modules\Radar\LockVision.cs` → `Weapon_Camera.LockShip` / `LockSquadron` Prefix | 看不见的敌舰/机群不能锁定；被拦时补一条原版的 `No Target Found` 提示 |
| 原版 | `Modules\Radar\VisionVisuals.cs`，由 `Vision.Tick()` 每 0.25 秒驱动 | 看不见的敌舰连船体模型一起隐藏（关 Renderer，保留原 enabled 状态以便恢复；只动渲染，不动物理与逻辑） |

FarEngagement 的新配置在 `BepInEx\config\far.engagement.cfg` 的 `[EdgeIndicator]` 段：

    RespectVision = true    # true=只标记真能看到的敌人；false=照旧全部标记

排查提示：如果雷达小地图的敌舰点已经消失、但屏幕边缘还有红点，看这一项是不是被设成了 false，
或者 `RespectVision` 没生成（说明 FarEngagement.dll 还是旧版）。
### 看不见 = 真的看不见（所有 UI 与模型一起消失）

| 表现 | 由谁负责 | 关掉它的开关 |
|---|---|---|
| 雷达小地图上的红点 | `Modules\Radar\Vision.cs` 的 `RadarDotVisionPatch` | `global.visionAffectsUI = 0` |
| 敌舰头顶血条 / 名字 / 距离 | `Modules\Radar\EnemyInfoVision.cs` | `global.visionAffectsUI = 0` |
| 屏幕边缘的敌人红点与距离（FarEngagement） | 该插件的 `EdgeIndicator.RespectVision` | `far.engagement.cfg` 里 `RespectVision = false` |
| 敌舰船体模型 | `Modules\Radar\VisionVisuals.cs` | `global.visionEnabled = 0` |
| 锁定框 / 目标标记 | `Modules\Radar\LockVision.cs` | `global.visionAffectsLock = 0` |
| AI 选目标 | `Vision.cs` 的 `AiTargetVisionPatch` | `global.visionAffectsAI = 0` |

只想关掉某一项就改对应那一行；想看回原版全部表现就 `global.visionEnabled = 0`（同时会把隐藏的模型立刻恢复）。
## 十二、船坞渲染优化（Draw Call → GPU）

原版船坞里每个零件都会执行 `PartAttribute.ChangeColor()`：

```csharp
GetComponent<MeshRenderer>().material.color = col;   // Renderer.material 会克隆一份材质
```

`material` 每次访问都会生成一份**独立的材质实例**，于是：

- 5000 个零件 = 5000 份材质；
- 材质不同 ⇒ 引擎的动态批处理 / GPU 实例化**全部失效**；
- 最终就是 5000 次 Draw Call 全压在渲染线程与主线程上。

本插件按「基础材质 + 颜色」缓存共享材质，让同色零件指回同一份，并打开 `enableInstancing`：

| 键（`world.txt`） | 默认 | 说明 |
|---|---|---|
| `global.perfShareMaterials` | `1` | 1=船坞里让同色零件共用材质 |
| `global.perfInstancing` | `1` | 1=给共享材质打开 GPU Instancing（着色器支持时由 GPU 合批） |
| `global.perfOnlyInBuilder` | `1` | 1=只在船坞里替换材质（战斗里替换会影响受击闪白逻辑） |

按键（可在 `BepInEx\config\yourname.navalsuite.cfg` 改）：

- **F12** 渲染统计：零件数 / 渲染器数 / 独立材质数 / 独立网格数 / 理论批次 + 船坞计时 + 缓存命中次数
- **F8** 立刻重建一次共享材质（刚摆完零件、或改过颜色时用）
- **F9** 网格合并：把几千个零件烘成几百个批次，Draw Call 从零件数量级压到材质数量级；再按一次取消
- 船坞里零件数量变化时也会自动重建材质（节流 1 秒）

### 为什么合批不生效：独立网格

F12 在 12418 个零件的船上实测 `独立材质=88 独立网格=11439 理论批次=11462`。

材质共享能把材质压到 88 份，但**每个零件的网格都是独立生成的**（互不相同），
所以引擎既不能动态批处理也不能实例化 —— 只能一个零件一次 Draw Call，
这就是「鼠标不动、单核仍然吃满」的原因。要真正降下来只能把网格合并（F9）。

### F9 网格合并怎么用

1. 船摆完后按 **F12** 记下 `理论批次`
2. 按 **F9**，日志会打 `网格合并完成：原渲染器 N → 合并体 M 块`，通常 M 在几百量级
3. 此时船体是静态的：**要再摆/移动零件，必须先再按一次 F9 取消合并**
4. 合并会先自动做一次材质共享（否则上万份材质合并没有意义）

### 放置零件时的顿挫从哪来

F12 计时（12418 个零件实测）：

```
Data_Manager.CalculateShipData  次数=7  累计=1666ms  平均=238ms  峰值=960ms
Ship_Manager.InitializeShip     次数=1  累计=1329ms
UI_InfoPanel.RefreshInfo        次数=3  累计=317ms   峰值=164ms
Builder_Camera.BuilderUpdate    次数=72 累计=202ms   峰值=197ms
```

`CalculateShipData` 是「遍历全部零件重算重心/排水量」，单次 240ms 起，放一个零件会连带触发好几次。
现在有四层缓解：`RefreshInfo` 合帧（0.1 秒）、`ShipConfig` 缓存、`CalculateShipData` 结果缓存 0.35 秒
（F12 会打印命中次数）、网格合并后零件数不变但批次大减。


判断能省多少：看 F12 的 `独立材质` 与 `理论批次`。如果独立材质远大于 1 而理论批次接近零件数，
说明材质共享没生效（多半是零件带 `Part_ColorMask`，那类部件由它自己管颜色）。

## 十三、配置表编辑器

两种打开方式，效果一样：

- 双击 **`<旧项目根>\配置表编辑器.cmd`**（游戏根目录）
- PowerShell ISE 里 `F5` 运行 `<旧项目根>\editor.ps1`

### 界面按零件分层

左侧是树：**配置表 → 零件类别 → 零件**。只有「武器」和「雷达与视野」两张表会往下分零件，
其余表（导弹机制 / 僚机与 AI / 飞机 / 舰长技能 / 隐藏零件 / 世界）点表名就是平铺的键值列表。

- 类别节点写着「舰炮（422 个，已配 0）」——括号里是这一类在原版有多少个零件、你已经配了几个；
- 零件节点 `● 211 · 苏联 130mm/70 AK-130 舰炮` 里的 **●** 表示这张表里已经有它的行，**○**（灰字）表示还没配过；
  没配过的零件也能点开，照样能看到它所有可改的选项。

### 右侧列出「所有能改的选项」

选中零件后，右边表格按该零件的类别列出**全部**字段（舰炮 12 个、发射架 13 个、鱼雷 4 个、深弹 4 个），
已经配过的显示真实值，没配过的显示成**灰色提示行**（值列浅黄底）：

| 列 | 内容 |
| --- | --- |
| ID | 零件 ID |
| 字段 | 字段名 |
| 值 | 当前值；灰色行的值列留空，直接敲数字就写入 |
| 来源·百科 | 有百科数据时给换算建议，例如 `百科 29.5 km → 可填 29500 米`、`百科 90 发/分 → 可填 0.67 秒` |
| 注释 | 该字段的说明（来自表头） |

底部有一个**只读说明框**，始终显示当前行/当前零件的完整说明，文字自动换行、不会被省略；
窗口可以拉大，各列宽度也会跟着调整（最后一列填满剩余宽度）。

### 操作

| 操作 | 说明 |
| --- | --- |
| **Ctrl+S** | 保存（只回写数据行；注释、空行、`[分组]`、行序、文件编码与换行符都原样保留；没填过的灰色行不写盘） |
| **F5** | 重新载入（有未保存修改会先问） |
| **Ctrl+F** | 跳到筛选框（可按 ID / 字段 / 值 / 来源 / 注释过滤） |
| **Ctrl+N** | 新增一条空行 |
| 删除行 | 删掉选中行，保存后从文件里消失 |
| 校验 | 查空 ID、空字段、重复键、`(Clone)` 后缀、可疑字符 |
| 型号索引 | 用记事本打开 `_part_index.txt`（零件 → 百科型号对照） |
| 打开目录 | 打开配置表目录 |

改完保存后，在游戏里按 **F5** 热重载即可生效，不用重启。

### 两个命令行开关

```powershell
# 自检：解析全部表 → 回写 → 比对一致性（改完代码先跑这个）
powershell -ExecutionPolicy Bypass -File <旧项目根>\editor.ps1 -SelfTest

# 探针：不开窗，直接打印树的结构与某个零件的表格行（排查分层/可选项用）
powershell -STA -ExecutionPolicy Bypass -File <旧项目根>\editor.ps1 -Probe
```

## 十四、船坞信息面板补齐 + 发射架随动瞄准（本轮新增）

### 1. 零件信息面板显示更多数据

在船坞里查看零件时，面板末尾会按配置追加：

| 新增行 | 来源 | 说明 |
| --- | --- | --- |
| 最小射程 | `weapons.txt` 的 `<id>.minRange` | 只在写了该字段时显示 |
| 单管装填 / 每轮发数 | `<id>.tubeReloadTime` / `<id>.shotsPerLoad` | 发射架专用 |
| 火控雷达 | `missiles.txt` 的 `global.fireControlRadarIds` | 是 / 否 |
| 对空探测 / 对海探测 | `radars.txt` 的 `<id>.rangeAA` / `rangeAS` | 是 / 否，换算成 km |
| 随动瞄准 | `<id>.aimRotate` | 是 / 否 |

没配置的项不会显示，原版零件看起来和以前一样。

### 2. 导弹发射架随动瞄准

原版只在发射瞬间把发射箱转到一个写死的角度，平时不动。现在：

* **默认**：本来就会转的发射架（有 `animTarget`）自动随目标转动；
* 固定发射箱默认不动，想让它也转就写 `<id>.aimRotate = 1`；
* 目标取 `targetTransform`，没有就取 `targetShip` 的舰体中心；
* 发射动画（`animTime`）期间不插手，交回原版 LeanTween；
* 没目标时按 `aimReturn` 回正。

```ini
# 反舰发射架：水平随动，左右各 60°
13433415.aimRotate = 1
13433415.aimYawSpeed = 25
13433415.aimYawLimit = 60

# 防空发射架：再加俯仰 -5° ~ 60°
422452545.aimRotate = 1
422452545.aimPitch = 1
422452545.aimPitchSpeed = 30
422452545.aimPitchMin = -5
422452545.aimPitchMax = 60
```

F5 热重载后立即生效（新配置只影响之后重新套用的发射架，场上已有的按 F5 也会重套）。
## 十五、百科数据管线（爬取 → 众数 → 默认值）

目标：把"现实世界里这类武器一般打多远、拦截率多少、备弹多少、雷达看多远"整理成一组**默认值**，
用来填补原版与 mod 零件里那些明显离谱或缺失的数字。

### 1. 数据从哪来

| 来源 | 结果 | 说明 |
| --- | --- | --- |
| `baike.baidu.com/item/...` | 抓不到 | 返回 4416 字节反爬挑战页（`__PARIS_CHALLENGE_START__`） |
| `wapbaike.baidu.com/item/...` | **可用** | 移动版，正文与信息框都能拿到（射程/储弹/射速/拦截率） |
| `zh.wikipedia.org` | 超时 | 本机网络到维基不通，故以百科为准 |
| `web_search` | 只有链接 | 不返回摘要，不能靠搜索片段取数 |

原始抓取结果在 `navalsuite\data\`：

- `wiki_gun.csv` 14 个词条（舰炮 / 近防炮 / 高射炮）
- `wiki_missile.csv` 18 个词条（反舰 / 防空 / 巡航 / 鱼雷 / 反潜）
- `wiki_radar.csv` 9 个词条（对空 / 对海 / 火控 / 相控阵）

列定义分别是
`model,category,range_km,intercept_pct,ammo,rate_rpm,caliber_mm,source`、
`model,category,range_km,intercept_pct,ammo,speed_mach,warhead_kg,source`、
`model,role,range_aa_km,range_as_km,band,source`。
缺失字段留空，不编造。

### 2. 怎么算众数

```powershell
powershell -ExecutionPolicy Bypass -File navalsuite\tools\mode_fill.ps1
```

- 按 `category` 分组，对每个字段**分箱后取众数**（射程 1km、射速 10 发/分、备弹 10 发、拦截率 5%、雷达 10km）；
- 分箱后为 0 的值直接丢弃（避免"某一条没填"被算成 0）；
- 结果写到 `BepInEx\config\NavalSuite\_wiki_defaults.txt`，每行都带样本数：

```
#  gun.range_km = 24   # n=5 mode=2/5
#  ciws.rate_rpm = 4500   # n=5 mode=1/5
#  asm.range_km = 70   # n=5 mode=1/5
#  sam.range_km = 20   # n=3 mode=1/3
```

`n=` 是有效样本数，`mode=x/y` 是众数命中次数。样本数少（n=1）的项要当作"参考"，别当真理。

### 3. 怎么生效

```ini
global.wikiDefaults = 1     # 启动时读 _wiki_defaults.txt（只读，不改任何东西）
global.wikiAutoFill = 0     # 1 = 对"没在 weapons.txt 单独配置射程"的武器套用众数
```

- `wikiAutoFill = 1` 时：发射架按 `warheadType` 取 `asm.*` / `sam.*` 的 `range_km` 写进 `missileMaxRange`（该字段本身就是 km）；
  舰炮取 `gun.range_km × 1000` 写进 `maxRange`（米），射速快的还会把 `reloadTime` 压到 `60/rpm`。
- **显式配置永远优先**：`weapons.txt` 里写过 `missileMaxRange` / `maxRange` 的零件不会被覆盖。
- 每艘/每门被自动填过的武器只打一行日志：`[Wiki] <id> 未单独配置，按反舰导弹众数射程填 70 km`。

### 4. 已知局限

- mod 零件在百科里没有对应条目，众数只能作为"同类别参考值"，不能替代 mod 作者的设计；
- 不少型号词条只有定性描述（"超百公里"），这类一律留空；
- 众数会掩盖真实分布（现代反舰弹 70km 与 550km 同时存在），所以默认**不自动应用**，
  需要你逐条确认后再打开 `wikiAutoFill`，或直接把满意的数字抄进 `weapons.txt`。
---

## 十六、按零件型号匹配百科数据（_part_index.txt / _part_values.txt）

第十五节是"按类别取众数"。但同一个类别里既有 76mm 小炮也有 130mm 大炮，众数会互相打架。
所以再加一层**按型号**的匹配：拿零件名里自带的型号（`H/PJ-38型单管130毫米舰炮`、`AN/SPY-1`、`RGM-84` …）
去对百科里的型号名，对上了就用那一款自己的数值。

### 1. 生成

```powershell
cd <工作区>\navalsuite
tools\part_index.ps1            # 只重算索引
deploy.ps1                      # 部署时会自动重算（0.7 步）
```

输入：游戏的 `NavalArt_Data\Localization\parts.csv`（id → 中英文名）
+ `BepInEx\plugins\partdump.csv`（id → 组件，用来判断是舰炮/近防炮/导弹/雷达/鱼雷）
+ `data\wiki_*.csv`（第十五节的百科数据）。

输出两份，都在 `BepInEx\config\NavalSuite\`：

| 文件 | 用途 |
| --- | --- |
| `_part_index.txt` | 给人看。一行一个零件，`零件ID = 中文名 \| 英文名 \| 类别 \| 匹配到的型号 [数值]` |
| `_part_values.txt` | 给插件读。`part.<零件ID>.<字段> = 值`，另有 `part.<零件ID>.__ref = 1` 表示"这是按口径参考的" |

编辑器里点工具条 **型号索引** 直接打开 `_part_index.txt`。

### 2. 匹配规则

1. 先从零件名里抽型号 token：`AK-130`、`SPY-1`、`H/PJ-38`、`76mm/62` 这类，归一化成 `AK130`、`SPY1`、`HPJ38`；
2. 和百科型号名做 token 包含比对，再加中文名二元组重合度，够分才算命中；
3. **口径否决**：零件名里的 `76mm`/`130毫米` 和百科型号口径不一致时直接排除，
   避免出现"76mm 小炮匹配到 130mm 大炮"（这条规则修过一次典型误配）；
4. 名字匹配不上时退一步：同类别 + **同口径**，并在结果前标 `[按口径 76mm 参考]`；
5. 两者都失败 → 记 `(no wiki data)`，插件就按第十五节的类别众数走，或留给你自己填。

当前实测：671 个武器/雷达零件里 **78 个**按型号或口径命中（其中 68 门舰炮），
其余 593 个是 mod 零件或百科没有量化参数的型号。

### 3. 插件侧的取值优先级

```
weapons.txt 里显式写的值      ← 最高，永远覆盖
  ↓ 没写时
part.<零件ID>.<字段>（按型号）  ← _part_values.txt
  ↓ 没有该型号
<类别>.<字段>（众数）          ← _wiki_defaults.txt
  ↓ 都没有
游戏原版数值                    ← 什么都不改
```

只有 `world.txt` 里 `global.wikiAutoFill = 1` 时才会走中间两层；默认 0 = 只看你自己写的表。
自动填过的那一次会打日志，注明来源：

```
[Wiki] 211 未单独配置，按该型号的百科射程填 29.5 km
[Wiki] 286 未单独配置，按该型号的百科射程填 20 km（同口径参考）
```

### 4. 没匹配上的怎么办

- 先看 `_part_index.txt` 里那行写的是 `(no wiki data)` 还是 `[按口径 … 参考]`；
- 是 mod 零件：百科不会有，直接自己在 `weapons.txt` 里写一行 `零件ID.maxRange = 30000`；
- 是原版零件但没匹配上：说明型号名里没有可识别 token，把 `partdump.csv` 对应行的名字补进
  `tools\part_index.ps1` 的别名表（或在 `data\wiki_*.csv` 里把型号名改成零件名里的写法），重跑即可。

## 十七、「原版值」列 —— 看清每个零件原本是多少

编辑器现在会多一列 **原版值**（灰底、只读）：左边是游戏预制体里的原始数值，右边 `值（覆盖）` 是表里真正生效的值。

- 两边都有值时，说明你覆盖了原版——`当前值： 29500（已覆盖原版）`。
- `值（覆盖）` 空着，说明这一项没覆盖，游戏里跑的是原版值。
- 灰行（浅黄底）是「可以改但还没填」的字段，双击 `值（覆盖）` 直接写。
- 工具条 **填入原版值**：把选中行（或当前行）的 `值（覆盖）` 填成原版值，等于「显式钉住当前原版数值」，之后游戏更新了也不会跟着变。

### 原版值从哪来

插件在游戏里扫出每个原版零件的组件字段，写到 `<配置目录>\_part_defaults.txt`：

```
# 原版零件数值（插件自动导出，给配置表编辑器显示「原版值」用）
# 格式： part.<零件ID>.<字段> = 值
part.211.maxRange = 20900
part.211.reloadTime = 0.6
part.249.missileMaxRange = 315
```

- **首次**：`_part_defaults.txt` 不存在时进游戏会自动分帧扫一遍（每帧 80 个零件，不会卡）。
- **手动**：进游戏按 **F3** 立刻重扫并写盘（换了 mod、改了游戏文件之后按一下）。
- **关掉**：`world.txt` 里 `global.vanillaDefaults = 0` 关闭；`global.vanillaDefaultsAutoScan = 0` 只保留 F3 手动触发。

扫描用的是游戏自己的 `Mod_Manager.LoadPartAttribute(false, id, null, out error)` —— 它返回的是 `vanillaPartMap` 里的共享缓存对象，所以这里的代码**只读不写、不销毁**。

### 字段覆盖范围

`PartAttribute`（armor / density / volume）、`Weapon_Turrent`（12 项）、`Weapon_ASMLauncher`（17 项）、`Weapon_Torpedo`（6 项）、`DepthChargeLauncher`（9 项）、`Probe.accuracyGain` —— 都是「该类型的 public float / int 字段」，游戏加新字段时这里会自动带上。

## 十八、百科脚本也放到游戏目录了

`deploy.ps1` 现在会把这些同步到游戏目录，双击即可用：

```
<旧项目根>\生成百科数据.cmd          ← 双击：先算众数，再按型号匹配
<旧项目根>\tools\mode_fill.ps1       ← wiki_*.csv → _wiki_defaults.txt（众数）
<旧项目根>\tools\part_index.ps1      ← 按型号/口径匹配 → _part_index.txt、_part_values.txt
<旧项目根>\data\wiki_gun.csv         ← 抓来的数据（舰炮/近防炮/防空炮）
<旧项目根>\data\wiki_missile.csv     ← 导弹/鱼雷
<旧项目根>\data\wiki_radar.csv       ← 雷达
```

注意两个脚本都是按「脚本路径的上上级」找数据目录的，所以必须待在 `<游戏目录>\tools\` 下、CSV 待在 `<游戏目录>\data\` 下，不能平铺到根目录。想加型号就编辑 `<旧项目根>\data\wiki_*.csv`（列见第十五节），存成 UTF-8，然后双击 `生成百科数据.cmd`。

源码仍在 `navalsuite\tools\`，改完跑 `deploy.ps1` 会自动同步过去。

## 十九、打开编辑器自动补齐（每个零件 ID 只补一次）

打开编辑器时会自动做两步，不用再手点：

1. **缺文件就先生成**：`_part_values.txt` / `_wiki_defaults.txt` 不存在，就地调用 `<游戏目录>\tools\part_index.ps1`、`mode_fill.ps1` 生成（就是「网页数据」那一步）。
2. **补齐没配过的零件**：对 `weapons.txt` / `radars.txt` 里**还没有的字段**，把百科数值按下面的换算补成一行，行尾标 `# 自动补齐（百科）`：

   | 表字段 | 百科列 | 换算 |
   |---|---|---|
   | `maxRange` | `range_km` | ×1000（米） |
   | `missileMaxRange` | `range_km` | 原值（km） |
   | `reloadTime` | `rate_rpm` | 60 ÷ 射速（秒） |
   | `caliber` | `caliber_mm` | 原值 |
   | `damage` | `warhead_kg` | 原值 |
   | `interceptionRate` | `intercept_pct` | 原值（%） |
   | `missleMaxSpeed` | `speed_mach` | 原值 |
   | `rangeAA` / `rangeAS` | `range_aa_km` / `range_as_km` | ×1000（米） |
   | `role` | 两者都有→`BOTH`，只有对空→`AA`，只有对海→`AS` | — |

3. **只做一次**：处理过的零件 ID 记在 `_autofill.txt`，下次打开不会重复补，也绝不会覆盖你已经写好的值（只补"表里还没有的字段"）。

工具条：

- **自动补齐**：立刻补一次（不用等下次打开）。
- **重做全部**：清掉 `_autofill.txt` 记录后重新补一遍（仍然不会覆盖已有值）。
- **打开自动补齐**：勾选=每次打开自动补（默认勾上）；取消=只在点按钮时补。

命令行（用于脚本/调试）：`editor.ps1 -AutoFill` 补一次并打印统计后退出，不开窗。

### 原版数值为什么之前是 0 条

上一版在插件启动时（游戏还在加载）就开始扫零件，那时 `Mod_Manager.instance` 还没实例化，`LoadPartAttribute` 全返回 null，于是导出成空文件。现在改成**等 `Mod_Manager.instance` 可用才开始扫**，日志会依次出现：

```
[PartDefaults] 等 Mod_Manager 就绪后再扫描原版零件
[PartDefaults] 开始扫描 671 个原版零件
[PartDefaults] 扫描完成: 成功 671 / 失败 0
[PartDefaults] 已导出原版数值 N 项 → ...\_part_defaults.txt
```

如果还是 0 条，看日志里的 `首个失败原因`（会写明是 `LoadPartAttribute 返回 null` 还是具体的异常），或者按 F3 在进战斗后再导出一次。

## 二十、字段中文名（英文字段列往后放）

表格列从左到右现在是：

```
零件 ID │ 字段（中文） │ 原版值 │ 值（覆盖） │ 来源 / 百科建议 │ 注释 │ 字段（英文）
```

- **字段（中文）**：`maxRange` → `最大射程`、`missileMaxRange` → `导弹射程`、`tubeReloadTime` → `单管装填时间`……共收录 169 个字段名，表里实际用到的 119 个全部有中文（`editor.ps1 -SelfTest` 会打印覆盖率，缺一个都会列出来）。
- **字段（英文）**：挪到最后一列、灰色显示，仍然是保存时写进表里的名字；手动改这一格，中文列会自动跟着刷新。
- 只是「显示顺序」变了，程序内部单元格索引没动（`0 零件 ID / 1 英文 / 2 原版值 / 3 值 / 4 来源 / 5 注释 / 6 中文`），所以保存、筛选、原版值对比都照旧。
- 大小写敏感的重名（深水炸弹的 `MaxRange`/`ReloadTime`/`Damage`/`Depth` 与舰炮的 `maxRange`/`reloadTime`/`damage`）单独用一张有序哈希表区分，中文名都能对上。
## 廿一、保存不再丢值 / 型号提取 / 反舰·防空发射架拆分

### 1. 数值莫名丢失（已修）

旧版 `Save-Table` 只把「表格里显示出来的行」写回文件，其余行直接跳过——

```powershell
elseif ($script:dataRows.Line -contains $i) { continue }   # ← 旧逻辑：没显示的行 = 丢掉
```

所以在「按零件」或「按类别」视图里一保存，**别的零件的数据全被删掉**（真实事故：`weapons.txt` 从 231 行数据掉到 1 行）。现在的做法：

- 用 `$byLine`（行号 → 新文本）记录改动；**没出现在表格里的行原样保留**；
- 只有把「值」那一格清空且字段名还在时，才真的删行（`$val.Length -eq 0 -and $prop.Length -gt 0` → 值为 `$null`）；
- 新增行只在值非空时追加；
- 写盘前先把原文件复制成 `<表名>.txt.bak`；
- 状态栏提示改成 `已保存： weapons（改动 2 行 / 新增 0 行）`。

回归测试：`editor.ps1 -TestSave` 会把整套配置表复制到临时目录，走一遍「按零件视图 → 填一个空格 → 保存」，然后对比保存前后的数据行集合，打印

```
保存前数据行: 231
零件 13433415 的视图行数: 28
在空行填了值: True
保存后数据行: 232
丢失的行: 0
保留: 231 / 231
OK: 保存不会再弄丢别的零件
```

### 2. 型号 = 零件名里 `[...]` 的整段内容

`parts.csv` 里有 32 个零件名带方括号，全是导弹发射架：

| id | 零件名 | 提取出来的型号 |
|----|--------|----------------|
| 249 | 美国[RGM-84 “鱼叉”反舰导弹]导弹发射器 | `RGM-84 “鱼叉”反舰导弹` |
| 276 | 美国[ESSM "海麻雀"]防空导弹 MK41垂直发射系统 | `ESSM "海麻雀"` |
| 290 | 美国[RIM-174 "标准-6"]防空导弹 MK41垂直发射系统 | `RIM-174 "标准-6"` |

没有方括号的零件按 `【】` → `（）` → `()` 的顺序退让（鱼雷的型号在圆括号里，如 `533mm Mark 14 五联装鱼雷发射器 (Mark 15 Mod.0 鱼雷)`）。型号会写进 `_part_index.txt` 的 `model:` 段，编辑器详情面板第一行就显示「型号： …」。

### 3. 导弹发射架按弹头分反舰 / 防空

弹头规则：**`AA` = 防空（sam）**，**`HE` / `AP` / `SemiAp` = 反舰（asm）**。

- 弹头从游戏里导出：`PartDefaults.cs` 新增 `GrabEnums<T>()`，反射抓 `Weapon_ASMLauncher.warheadType`（枚举），写进 `_part_defaults.txt` 的 `part.<id>.warheadType = AA`。**要进一次游戏按 F3（或等自动扫描）才会出现这一项**。
- 没有弹头数据时（还没进游戏），`part_index.ps1` 按型号文本兜底：含 防空 / 舰空 / 海麻雀 / 标准 / `ESSM|HHQ|HQ-\d|SM-\d|RIM|Aster|CAMM|Sea Sparrow` → `sam`，其余 → `asm`。
- 探测到的弹头也会写进索引行的 `warhead: AA` 段，编辑器详情面板显示「弹头： AA（防空）」。

分类结果（本轮）：32 个发射架 → `asm` 16 / `sam` 16；百科命中 119 个零件（上一版 78 个），编辑器左侧多出「发射架（防空导弹）」节点。

### 4. 合批与装甲 / 模块视图

`TechView_Manager` 切到装甲视图或模块视图时会逐个零件换 `MeshRenderer.material`、把非物理件 `SetActive(false)`；此时如果 `DockBatcher` 把零件合成大网格，画面就会乱（用户反馈「合并导致装甲和模块视图异常」）。现在 `DockBatcher.Tick()` 开头加守卫：

```csharp
TechView_Manager tv = TechView_Manager.Instance;
if (tv != null && tv.techViewMode != TechView_Manager.TechViewMode.Normal)
{
    _idleTimer = 0f;
    if (IsMerged) Restore();
    _wasBusy = true;
    return;
}
```

非 Normal 视图下永不合并，并且会先把已有合批还原。
## 廿二、选定武器槽 / 攻击队形每三架一排 / 航空鱼雷 / 新增条目

### 1. 「选定武器」槽位（战斗热键 4，可在配置里改）

在原版 6 个槽位（高爆 / 穿甲 / 鱼雷 / 高级反潜 / 低级反潜 / 无）之外，新增第 7 个槽位 `SelectedMissile`：

- 按热键（默认 `4`，BepInEx 配置 `[战斗] 选定武器槽按键`）切过去；按钮是运行时用「低级反潜」按钮当模板克隆出来的，排在它后面，**图标直接取导弹面板第一枚可用导弹的贴图**，所以和面板里显示的一致。
- 左键攻击 = `UI_MissilePanel.LaunchFirstMissile()`：从导弹面板里挑**第一枚可用**的（跳过防空导弹 `MissileType.AA`、跳过已经发射/正在装填的管），调用它自己的 `LaunchThisMissile(missileIndex)`，锁定、射程、装填判定都用原版那套，成功后再触发 `PlayerShoot` 事件。
- 一枚可用都没有时弹提示 `NoMissileTargetTip`，不会静默失败。
- 相关代码：`ilspy\WeaponMode.cs`（新枚举值）、`ilspy\Weapon_Camera.cs`（`TickSelectedMissile` / `ChangeWeaponType` 的 `case 7`）、`ilspy\UI_BattleCanvas.cs`（`EnsureSelectedMissileButton` / `RefreshSelectedMissileIcon`）、`ilspy\UI_MissilePanel.cs`（`LaunchFirstMissile` / `UsableMissileCount` / `FirstMissileTexture`）、`ilspy\UI_MissileButton.cs`（记录 `missileIndex`）。

### 2. 轰炸机 / 俯冲轰炸机 / 鱼雷机：攻击时每三架一排

原版 `Squadron.GetBoidTarget(int index)` 在 `SquadronStatus.AttackDeploying` 下的三种队形：

| 机型 | 原版 | 现在 |
| --- | --- | --- |
| Bomber | `横向 10m × index + 前进 40m × index`，斜着拉成一长串 | 每排 3 架、横向 40m 间隔、后排依次向后 60m |
| DiveBomber | 围成环形（`cos/sin` 绕 `2π/count`） | 同上；距目标 400m 内仍压到 80m 高度 |
| TorpedoBomber | `GetTorpedoMoveTarget(index, 0)`（横向一字排开） | 同上 |

统一由新加的 `private Vector3 GetAttackFormationOffset(int index)` 计算：

```csharp
int num = index % 3;          // 第几列
int num2 = index / 3;         // 第几排
Vector3 normalized = Vector3.Cross(vector, Vector3.up).normalized;   // 横向
return normalized * (num - 1f) * 40f - vector * (num2 * 60f);        // 横向铺开、向后成列
```

鱼雷投放不受影响：`ReleaseWeapon()` 里仍用 `GetTorpedoMoveTarget(i, 1)` 的横向展开和 `torpedoSpreadAngle` 算落点。

### 3. 航空鱼雷字段

飞机克隆时除了炸弹参数，现在还能改鱼雷（键名都可选，写哪个改哪个，不写就用原版值）：

```
<飞机ID>.torpedoName / torpedoSpeed / torpedoCaliber / torpedoRange / torpedoHeight / torpedoDamage
```

实现是 `AircraftCloneService.ApplyTorpedoOverride`：遍历 `airWeapons` 里的 `AirWeapon_Torpedo`（字段 `torpedoName / speed / caliber / range / height / damage`）逐个赋值。注意**没有给这些键播种默认值**，否则会把原版鱼雷参数写空。

### 4. 舰载鱼雷定深

`weapons.txt`【鱼雷】段现在列出的字段是 `torpedoSpeed / maxRange / damage / loadTime / caliber / cruiseHeight`，其中 `cruiseHeight` 就是定深：

- `0` = 贴着水面，负数 = 水面下（原版默认 `-2`）；
- 插件侧 `WeaponsModule.TorpedoProps` 早就包含 `cruiseHeight`，之前只是表头没写、编辑器没列出来。

### 5. 编辑器：新增条目 + 显示全部零件

- 工具条新增「**新增条目**」：弹一个小窗口，零件 ID 默认取当前行，字段名可以从当前表的字段列表里选（也可以手打），值、注释自己填；确定后直接写进表文件、重载并跳到那个零件。
- 工具条新增「**显示全部零件**」：勾上以后类别里会带上 `(other)`，装饰、飞机、引擎、模块、隐藏件这些非武器零件也都会列出来（`_part_index.txt` 本来就有全部 1578 个 ID，只是编辑器默认只显示武器/雷达类别）。
## 廿三、合批门槛 / 进战斗修复 / 新建条目重做

### 1. 船坞合批只在 4000 零件以上生效
- `ilspy\DockBatcher.cs` 原本写死 `if (ship.childCount < 200) return;`，小船也在合批。合批本身要遍历全船渲染器、按 8m 格 × 材质分组、建大网格，再在鼠标一动时整套 `Restore()`，零件不多时这笔开销比省下来的提交开销更贵。
- 现在改成 `public static int MinPartsToMerge = 4000;` + `if (ship.childCount < MinPartsToMerge) return;`。
- 阈值可在 `world.txt` 里改：`global.dockMergeMinParts = 4000`（`0` = 永远合批；负数按 0 处理）。插件 `Modules\Perf\RenderPerf.cs` 的 `Read()` 里读这个键写进静态字段，默认值由 `SetDefault` 播种。
- 参考数据：用户那条 3608 零件的船现在**不会**合批；之前 3567 零件时合批是净亏的。

### 2. 战斗进不去 —— 空引用修复
- 根因：`ilspy\UI_BattleCanvas.cs` 的 `SetWeaponSelected(Button, bool)` 直接写 `weaponButton.transform.Find("Image_Select").gameObject.SetActive(...)`，没有任何判空；新增的「选定武器」槽位在 `ChangeWeaponType(int)` 开头无条件调 `SetWeaponSelected(selectedMissile, false)`，而这个按钮要等第一次切到槽位 7 才创建 —— 进战斗时 `ChangeWeaponType(0/1/…)` 一跑就是空引用，后续初始化中断。
- 修法：`SetWeaponSelected` 判空（按钮为空、`Image_Select` 子物体为空都直接返回）；`ChangeWeaponType` 的 `case 7` 先 `EnsureSelectedMissileButton()` 再选中。
- 顺带加固：`EnsureSelectedMissileButton()` 现在 `try/catch` + `go.SetActive(true)`（克隆模板平时可能是隐藏的，不点亮就看不见，这就是"新按钮有问题"的一半）+ `selectedMissile.onClick` 里判 `weaponCamera != null` + 日志 `[NavalSuite] 已创建「选定武器」槽位按钮`；`RefreshSelectedMissileIcon()` 同样 `try/catch`，没有导弹时打日志「暂时显示默认图标」。
- 诊断：`Weapon_Camera.ChangeWeaponType(int)` 第一行加 `[NavalSuite] 切换武器槽: N`，下次进战斗失败可以在 `BepInEx\LogOutput.log` 里看到切到哪一步停住。

### 3. 新建条目 —— 选类型 → 填 ID → 字段自动准备好
- 旧对话框一次只能加一个「字段 = 值」，还要手挑当前表，加飞机/导弹这类条目很别扭。
- 新流程（工具条「新建条目」）：
  1. **类型**下拉：把所有配置表按分节列出来，例如 `武器（发射架/舰炮/鱼雷/深弹） ｜ 导弹发射架（13 个字段）`、`飞机（克隆/投放/视野） ｜ 通用（7 个字段）`、`雷达与视野 ｜ 通用`、`导弹机制`、`僚机与 AI`、`舰长技能`、`隐藏零件`、`零件数据覆盖`、`全局开关`。
  2. **零件 ID**：手填，或按「取当前行 ID」从表格拿；飞机克隆 ID（3001/3002/3003）也照这个写法。
  3. 选完类型自动把该类型**全部字段**按 `字段 =      # 中文说明` 铺进大文本框（`准备字段` 按钮可重刷，切换类型也会自动刷）。
  4. 只填等号后面的值，空着的字段不会写入；行首 `#` 后面的都是说明可以不管。底部实时显示「已填 N 个字段」。
- 写入用 `Set-TableEntries(表文件, 零件ID, 字段值对, 注释)`：**同一个 ID 的字段就地覆盖**（不会产生重复键），没有的键追加到文件末尾，注释默认「手动新增」；写完自动 `Load-Table` 并把这个零件显示在表格里，状态栏提示「新增 N 个字段 / 覆盖 M 个」。
- 回归测试：`editor.ps1 -TestEntry`（无窗口，临时副本上跑）会打印类型清单、模板首行、两次写入结果，最后一行 `OK: 新建条目按 ID 写入、重复写只覆盖、别的零件没被动`。

### 4. PowerShell 5.1 的一个坑（写在这里免得再踩）
对「从对象属性拿到的 `List[object]`」用 `@($obj.Fields)` 会直接抛 `Argument types do not match`（`Get-TypeList` 里就中过），必须写 `foreach ($fd in $s.Fields)` 直接遍历。
## 廿四、飞机：五类机种，一类一套字段

### 24.1 表里就是五类飞机

`aircraft.txt` 现在按机种分五节，**每一节列的是这一类飞机能改的全部字段（37 个）**：

| 分节 | 代号 | 对应原版枚举 | 字段数 |
| --- | --- | --- | --- |
| F 战斗机 | `f` | `AircraftType.Fighter` | 37 |
| B 轰炸机 | `b` | `AircraftType.Bomber` | 37 |
| TB 鱼雷机 | `tb` | `AircraftType.TorpedoBomber` | 37 |
| DB 俯冲轰炸机 | `db` | `AircraftType.DiveBomber` | 37 |
| R 侦察机 | `r` | `AircraftType.Reconnaissance` | 37 |

编辑器「新建条目」的类型下拉里，飞机就是这 5 条（`飞机 ｜ F 战斗机（37 个字段）` …）。选中哪一类，文本框就把这一类的 37 个字段铺成模板；**零件 ID 会自动填成 `type.f` / `type.b` / `type.tb` / `type.db` / `type.r`**，只需要填值，写出来就是：

```
type.f.maxSpeed = 160
type.f.maneuverability = 70
type.db.bombingErrorY = 260
```

### 24.2 改整类 vs 改单个零件

```
原版零件默认值  <  type.<机种>.<字段>  <  <零件ID>.<字段>
```

- 整类：`type.f.maxSpeed = 160` —— 所有战斗机统一 160。
- 单个：`3003.maxSpeed = 150` —— 只把 3003 这一架破例。
- 优先级从低到高按上面那行来，所以同一个字段两边都写时，零件 ID 的赢。

字段分四组（每节 37 个都列全了）：

| 组 | 字段 |
| --- | --- |
| 克隆与外观 | `cloneFrom` `name` `aircraftType` `visualId` `hideFromInventory` |
| 飞行性能 | `maxSpeed` `maxHp` `climbRate` `takeoffRun` `capacity` `maneuverability` `firepower` `normalPitch` `foldable` `takeOffWay` `landingWay` |
| 攻击参数 | `attackRadius` `airCombatAmmo` `strafeWidth` `strafeRange` `strafeDeployDistance` `torDeployDistance` `torpedoDivision` `bombingErrorX` `bombingErrorY` |
| 炸弹与鱼雷 | `bombName` `bombType` `bombDamage` `bombPenetration` `bombCount` `bombRadius` `releaseDistance` `torpedoName` `torpedoSpeed` `torpedoCaliber` `torpedoRange` `torpedoHeight` `torpedoDamage` |

### 24.3 改机种（`aircraftType`）与它的两个坑

`<零件ID>.aircraftType = f` 可以把任意一架飞机的机种换掉（认 `f/b/tb/db/r`，也认 `Fighter/Bomber/...` 和中文名）。实现在 `navalsuite\Modules\AirPlus\AircraftTypeConfig.cs`，挂在 `Aircraft_Rts.InitializeAircraft` 的 Prefix/Postfix 上：

- **Prefix 改机种**：原版在这方法里会根据机种决定要不要装机枪特效，所以在初始化**之前**改。
- **Postfix 灌数值**：按 `type.<机种>.*` 再按 `<零件ID>.*` 套字段，同时把 `maxHp` 同步进 `runtimeData.MaxHp`（否则血条/伤害判定还是旧上限）。

两个坑：

1. **改成战斗机必须是真机枪**。原版 `if (aircraftType == Fighter)` 会把 `airWeapons` 硬转 `(AirWeapon_MachineGun)`，轰炸机改战斗机就地 `InvalidCastException`。所以改成 `f` 时会先检查机上有没有 `AirWeapon_MachineGun`，没有就跳过并写日志 `[AirPlus] 零件 X 想改成战斗机，但机上没有机枪，跳过`。
2. **起降方式会跟着回落**。改机种后原来的 `takeOffWay/landingWay` 多半不适用（水上飞机改成轰炸机还想在水面降落），所以除非你显式写了 `takeOffWay`/`landingWay`，否则退回 `Runway`（跑道起降）。

### 24.4 顺带修掉的进战斗崩溃

这一节和飞机无关，但同期修的，记在这里备查：进战斗就闪退的根因是**往战斗场景里的 MonoBehaviour 上加了参与序列化的字段**（`UI_BattleCanvas.selectedMissile`、`UI_MissileButton.missileIndex`），Unity 读旧场景二进制时按新布局越界，日志里表现为

```
The file 'E:/navalart/NavalArt_Data/level5' is corrupted! Remove it and launch unity again!
[Position out of bounds!]
Crash!!!
```

文件其实没坏（内部长度字段和实际字节数对得上），加 `[NonSerialized]` 就好了。**以后凡是给场景里已有的组件加字段，都要标 `[NonSerialized]`。**

### 24.5 自测曾经污染真实配置表（已修）

`-TestEntry` 原本在临时副本上跑，但 `Get-TypeList` / `Set-TableEntries` 都是按 `$Dir` 拼路径的，`$Dir` 还指着真实配置目录 → 自测会把 `990001.*` 和 `type.f.cloneFrom` 写进**真实**表里。现在自测一开始就把 `$Dir = $tmp`，跑完自动删临时目录；`-TestEntry` 还会额外校验「飞机正好 5 类、默认 ID 是 `type.f`、模板第一行能写成 `type.f.<字段>`」。
## 廿五、飞机表按机种裁剪 + 「＋按 ID 新建飞机」

### 1. 每类只列这类能改的字段
`aircraft.txt` 现在按五类机种分节，每节只列**这一类飞机真的有**的字段（不再 5×37 全摆）：

| 节 | 字段数 | 内容 |
|---|---|---|
| F 战斗机 | 16 | 11 项飞行性能 + attackRadius / airCombatAmmo / strafeWidth / strafeRange / strafeDeployDistance |
| B 轰炸机 | 21 | 11 项 + attackRadius / bombingErrorX,Y / bombName / bombType / bombDamage / bombPenetration / bombCount / bombRadius / releaseDistance |
| TB 鱼雷机 | 20 | 11 项 + attackRadius / torDeployDistance / torpedoDivision / torpedo* 五项 |
| DB 俯冲轰炸机 | 24 | 11 项 + attackRadius / bombingErrorX,Y / strafe* 三项 / bomb* 六项 / releaseDistance |
| R 侦察机 | 12 | 11 项 + attackRadius |
| ＋按 ID 新建飞机 | 5 | 身份字段：cloneFrom / name / aircraftType / visualId / hideFromInventory |

字段归属表写在 `editor.ps1` 的 `$script:AirCommon` / `$script:AirExtra`，改这里就能调整某类能改什么。

### 2. 新建飞机（按零件 ID）还在，改成"先问克隆和模型"
「新建条目」→ 类型选 **`飞机 ｜ ＋按 ID 新建飞机`** → 点「准备字段」（或直接选中该类型）时依次弹两个输入框：

1. **克隆自哪个零件**：写原版同型飞机的零件 ID（例 `762`）。
2. **用哪个零件的模型**：写零件 ID；直接确定 = 同克隆源。

然后模板自动生成：`cloneFrom` / `visualId` / `aircraftType` 已填好（机种由克隆源 `aircraftType` 判定），下面按这个机种列出**它该有的**字段，并且**每个字段都带上克隆源的原版数值**（来自 `_part_defaults.txt` 的 `part.<id>.<字段>`）。用户只需要改想改的那几行，再把「零件 ID」填成新零件号（如 `3003`）→「写入」。

> 自动填值依赖 `_part_defaults.txt` 里的飞机数据（游戏内进船坞后按 F3 导出，日志出现 `[PartDefaults] 已导出原版数值 N 项` 即可）。没有数据时模板只列字段不填值，并给一行提示。

### 3. 三个踩过的坑
- **字段名后至少要 2 个空格**：`Parse-Header` 的字段行正则是 `^([A-Za-z_][A-Za-z0-9_\.]*)\s*(?:[=:：]\s*|\s{2,})(.+)$`，名字最长（`strafeDeployDistance`，20 字符）时只剩 1 个空格 → 该字段被静默丢弃（F 从 16 变 15）。现在表头统一把字段名补到 21 列。
- **表头标题行不能以 ASCII 单词开头**：`# aircraft.txt —— …` 在补齐空格后会变成"字段 aircraft.txt"，凭空多出一个「通用」分节。改成 `# 飞机表（aircraft.txt）—— …`。
- **`Tables.cs` 里是 verbatim 字符串**：表头里不能出现半角双引号，`"身份字段"` 会把字符串提前结束 → `error CS1024 / CS1010`。统一用 `「」`。
## 廿六、船坞批量工具（框选 / 零件分组 / C 键复制 / 悬停零件 ID）

这批功能在**游戏侧**实现（`ilspy\BuilderMultiTools.cs`，已加入 `acsharp_out\build.rsp`，编译进 `Assembly-CSharp.dll`），不属于插件。

### 键位

| 操作 | 键 | 说明 |
| --- | --- | --- |
| 打开/关闭分组面板 | `Y` | 屏幕右侧面板 |
| 框选 | Select 模式下**左键从空白处拖出矩形** | 按住 `Ctrl`（或 `Shift`）追加到现有选择 |
| 复制选中零件 | `C` | 只有「按键设置里没有把单独 C 绑给别的动作」时才生效，面板底部会显示当前状态 |
| 悬停看零件 ID | 鼠标悬停在零件上 | 跟随鼠标显示 `ID 249 [组: 上层建筑]` + 零件名 |

`Y` / `C` 都避开了原版默认绑定（`KeybindManager`：`Ctrl+Z/Y/S`、`X`/`Delete`、`M`、`G`、`T`、`R`、`F4`、`Ctrl+C`=CopyVertex）。

### 框选

- 只有 `BuildMode.Select` 下生效；起点必须是**空白处**（射线没打到零件）。打到零件时保持原版「点选/再点复制」行为。
- 判定用零件世界坐标投影到屏幕后落在矩形里，**跳过隐藏（SetActive 关闭）的零件**，上限 300 个（超出只选前 300 并提示）。
- 选完后自动 `ConfirmMultiSelection()`，把整批注册进 `EditorObjectSelection`，这样原版 gizmo（`Gizmo.ControlledObjects = _selectedObjects`，见 `ZigEditor\EditorObjectSelection.cs:292`）能**一次移动/旋转/缩放整批**，不需要额外写位移代码（早前的「跟随位移」写法会和 gizmo 叠加，已删除）。
- 绘制复用原版 `Utils.GetScreenRect / DrawScreenRect / DrawScreenRectBorder`。

### 零件分组（类似图层）

面板（`Y`）每行一个分组：

- `○ / ●`：设为当前分组
- 点分组名：**整组选中**（全选进 `selectedObjects`，可直接 `T` 拖动 gizmo 整组移动、`R` 旋转）
- `藏 / 显`：整组 `SetActive(false/true)`，并 `DockBatcher.Reset()` 让合批重建时不含隐藏件
- `删`：逐个 `DeletePart(part, canUndo: true)`（可撤销），删完把分组从列表移除
- `加入选中 / 移出选中`：把当前选择并入/移出该组
- 6 个方向微调 `← → ↑ ↓ 前 后`：步长 = 当前网格步长（`Builder_Camera.whole`，默认 0.5），按住 `Shift` 放大 4 倍
- 顶部输入框 + `分组选中`：用当前选择新建分组（名字留空则自动「分组 N」）

**限制**：分组信息只存在本次会话（不进存档），重新载入船只后需要重新分组；隐藏的零件只是 `SetActive(false)`，不参与框选，但仍在船体数据里（存档/参数不受影响）。

### 代码改动点

- 新增 `ilspy\BuilderMultiTools.cs`（`PartGroup` + `BuilderMultiTools`），约 830 行。
- `ilspy\Builder_Camera.cs` 三处钩子：
  - `private void CopyPart(...)` → `public void CopyPart(...)`、`private void ChangeBuildMode(...)` → `public void ChangeBuildMode(...)`
  - `Update()` 里 `BuilderUpdate();` 之后 `try { BuilderMultiTools.Tick(this); } catch ...`
  - `OnGUI()` 开头（`if (!showCursorCoord) return;` **之前**，否则默认设置下画不出来）`try { BuilderMultiTools.DrawGUI(this); } catch ...`
- 没有给场景里已有的 MonoBehaviour 加任何**序列化字段**，所以不会重现第廿四节那种「读旧 level5 越界崩溃」（`[NonSerialized]` 教训）。
## 二十七、零件分组随船保存 + 存档文件夹只能打开一次

### 27.1 分组随船保存（旁挂文件，不进原版存档）
- 存船时把当前分组写到存档旁边的 `A.nsgroups`（`A.na` → `A.nsgroups`），**不动原版 XML**：没装 NavalSuite 的游戏照样能读这份船，删掉 `.nsgroups` 只会丢分组。
- 文件格式（UTF-8 无 BOM、制表符分隔）：`v 1` / `g <组名> <0/1 隐藏>` / `p <零件ID> <x> <y> <z>`（坐标相对船体根节点）。
- 读船时先清空旧分组，再按「零件 ID + 坐标最近」把零件接回来（平方距离大于 1 视为对不上，跳过并在控制台提示）；分组隐藏状态一并恢复，接完 `DockBatcher.Reset()`。
- 一起处理：`ShipSaveHelper.CopySave`（另存/复制存档时带走 `.nsgroups`）、`ShipSaveHelper.DeleteShipSave`（删档时删掉）；只读目录（Presets / 工坊）跳过保存并写一行日志。
- 代码：`ilspy\BuilderGroupSave.cs`（`OnShipSaved` / `OnShipLoaded` / `OnShipDeleted` / `OnShipCopied` / `ApplyHidden` / `FindBest`），由 `Builder_Camera.SaveShip` 末尾、`Builder_Camera.LoadShip` 末尾调用。

### 27.2 存档文件夹只能打开一次
- 原因：`UI_FileTreeNode.OnToggleChanged` 在 `!isOn` 时直接 `SetIsOnWithoutNotify(true)` 就返回；用户再点同一个文件夹时 Toggle 被 Unity 关掉又没有重新触发选中事件 → 面板不刷新，看起来「只能打开一次」。
- 修法：恢复勾选后**再 `OnSelectedEvent?.Invoke()`**（重新走 `OnOpenPath` → `LoadShipButtonsLocal`），并加 `ready` 标志忽略 `Init` 期间的首个回调（避免建树时误触发）。- 面板（Y 键）底部还有「立即存分组」按钮：不存船也能把当前分组写到当前存档旁边（没存过船会提示先存一次）。
- 隐藏只在「组被标记为隐藏」时执行 `SetActive(false)`，不会主动点亮零件，避免把装甲/模块视图里被原版关掉的零件又冒出来。

## 二十八、船坞批量工具第二轮（可拖动面板 / 框选修复 / 快捷键 / 右键菜单 / 删除条目 / 新飞机）

### 28.1 分组面板可以拖着走
面板改成 `GUI.Window`（`BuilderMultiTools.DrawPanel` → `GUI.Window(0x4E5355, panelWin, DrawPanelWindow, "零件分组 / 批量工具（拖标题栏移动）")`），
`GUI.DragWindow(new Rect(0f, 0f, panelWin.width, 22f))` 让它能按住标题栏拖动；位置存在静态 `panelWin` 里，
`PanelRect()` 每次会把它夹回屏幕内（不会被拖出画面），`MouseOverPanel()` 用的也是同一个矩形 —— 面板挪走后
「鼠标在面板上就不框选」的判定跟着一起走。

### 28.2 框选为什么之前没用 + 现在怎么判
旧实现要求「左键必须在空白处按下」（射线打到 `PartAttribute` 就不起手），而玩家框选时起手点几乎总落在船体上，
于是永远进不了框选状态。现在改成：

- 只要 `BuildMode.Select` 且没点在 UI/面板/gizmo 上，按下左键就起手；拖动超过 `MarqueeMinPixels = 8` 像素才算框选，
  松手时不足 8 像素就当普通点击，完全交给原版逻辑（所以「点一下选中」没被破坏）。
- 命中判定从「轴心点在矩形内」改成「零件**屏幕外框**与矩形相交」：`PartInRect()` 取 `GetComponentInChildren<Renderer>().bounds`
  的 8 个角投影到屏幕求包围盒，和框选矩形 `Overlaps`；没有 Renderer 时才退回轴心判定（`PointInRect`）。
- 按住 Ctrl / Shift 追加选择：起手时把现有选择快照进 `marqueeBase`（原版在 mouse-down 就 `DeselectPart()` 会清掉），
  松手后把快照补回来；上限 `MaxBatchSelect = 300`，超出会截断并在状态栏提示。

### 28.3 快捷键
| 键 | 作用 |
| --- | --- |
| `Y` | 开/关分组面板 |
| `C` | 复制选中零件（按键设置里若有人占了单独的 C 就不抢，面板底部会显示状态） |
| `I` | 把当前选择**加入**「当前分组」（没有分组就自动建「组 1」） |
| `O` | 把当前选择**移出**当前分组 |
| 右键单击零件 | 弹出右键菜单（按下与松手位移 > 6 像素视为转视角，不弹菜单） |
| `Esc` | 关掉右键菜单 |

### 28.4 右键菜单
`HandleContextMenu()` 在右键**没有拖动**的情况下射线选中零件（顺带 `SelectPart` 让它成为主选），`DrawContextMenu()` 画一个
深色小窗，六项：复制零件（C）/ 删除零件（X）/ 加入当前分组（I）/ 移出当前分组（O）/ 选中同 ID 零件 / 隐藏·显示这个零件。
删除与隐藏之后都会 `DockBatcher.Reset()`，避免合批缓存里残留已删零件的网格。

### 28.5 编辑器「删除条目」
工具条新增 `删除条目`（`$btnDelRow`）。流程：取当前零件（树里选中的，或表格当前行第一列；都没有就弹输入框问 ID）→
用 `Get-TableKeys` 数出这张表里该 ID 有多少条 → 弹确认（显示表名与条数）→ `Remove-TableEntries()` 删掉所有 `<id>.<字段>` 行，
写盘前先把原文件备份成 `.bak`（保留原 BOM 与换行风格）→ 重新 `Load-Table` + `Refresh-Tree`。

回归测试 `-TestDelete`（临时副本上跑）：`删除目标: 1333（3 条） / 函数返回删除条数: 3 / 备份 .bak: True / 删除后数据行: 230（期望 230） / 残留目标行: 0 / 误删其它行: 0 / OK`。

### 28.6 「新加不了飞机」的真实原因（不是需要 dnSpy / Visual Studio）
反编译核对（`ilspy\UI_InventoryPanel.cs` / `ilspy\Mod_Manager.cs`）后确认：**纯插件就够，不需要 dnSpy、不需要 Unity Editor、不需要重打 AssetBundle。**
问题出在五个地方，前两个是真 bug：

1. **表里写的键名和代码读的键名不一致**。`AircraftCloneService.CloneOne` 读的是 `cloneOf` / `visualOf`，而飞机表头里给玩家的是
   `cloneFrom` / `visualId` → `cfg.Has(newId,"cloneOf")` 直接 false，**静默 return，一行日志都没有**，所以「加了条目却什么都没发生」。
   现在两个写法都认（`AirPlusModule.Reload` 收集 `CloneIds` 时也认两种）。
2. **克隆体继承源件的 `basePartId` → 被零件库当成「变体」藏到基件下面**。`UI_InventoryPanel.InitVanillaParts`（:412-417）把
   `basePartId` 非空的零件塞进变体列表，`FilterNormalParts`（:736）不放进平铺列表，`AppendVariants`（:769）要手动点基件的展开箭头才显示。
   现在克隆默认 `basePartId = ""`（想当变体就在表里显式写 `basePartId`）。
3. **零件库列表只在 `UI_InventoryPanel.Start()` 里建一次**（`:278-293`），`OpenCanvas` 只 `RefreshInventory()` 重过滤，不会捡到新 ID。
   克隆成功后置 `NeedInventoryRefresh`，由 `Suite.Update` 调 `AircraftCloneService.TickRefresh()` 显式 `InitializeInventory() + RefreshInventory()`，
   日志打印「已刷新码头零件库（让新克隆的飞机出现在列表里）」。
4. **ID 必须是纯数字**：存档走 `RunTime_Manager.cs:562 int.Parse(id)`，非数字读档会炸；现在克隆前 `int.TryParse` 校验并打警告。
5. **生涯模式整类解锁**：`CareerPlayer.IsPartTypeUnlockRequired(PartClass.Aircraft)` 为真时新 ID 不显示（沙盒/取消该限制才行），这不是插件能绕的。

顺带确认（不用担心）：飞机的机库/中队是**按 `Aircraft_Rts` 组件枚举**的（`UI_SquadronPanel.cs:588-602`），没有 ID 白名单；
缺译名/缩略图会回落默认图（`UI_InventoryPanel.cs:402`）；`Aircraft_Rts` 与 `PartAttribute` 在同一个 GameObject 上，
`Instantiate` 克隆体不需要 `Resources/Parts/<新ID>` 存在。
## 二十九、框选卡死的原因与修法（批量选中路径）

**现象**：Select 模式左键拖出框后一松手，游戏定格（不是崩溃，日志里没有任何异常）。

**根因**：框选命中 N 个零件后，旧实现逐个调用原版 `Builder_Camera.AddToMultiSelection()`，而它里面除了登记列表，还会
**每个零件都重建一次「修改」面板 UI**（`UpdateMultiSelectWindow()` + `modifyImage.GetComponent<UI_ModifyPanel>().InitializePanelString("MultiSelection")`
→ `UI_ModifyPanel.InitializePanel()` → `Clear()` 后重新 `Instantiate` 几十个控件）。N=300 时就是 300 次面板重建、
上万次 Instantiate/Destroy，同时 Canvas 每帧都要重算布局 —— 主线程被按在地上，看起来就是"卡死"。

**修法**：给 `Builder_Camera` 加批量入口 `public void SelectMany(List<GameObject> parts, bool additive)`：

- 第一个零件走一次原版 `SelectPart()`（挂包围盒、`PartSelected` 事件、preview 材质、修改面板初始化各一次，正好够用）；
- 其余零件只做**列表登记 + 材质换成 preview**（`rawMaterials.Add(part.GetMaterial())` + `ChangeMaterial(go, preview, false)`），
  完全不碰 UI；
- 循环结束后统一 `UpdateMultiSelectWindow()` + `InitializePanelString("MultiSelection")` **一次**，再 `ConfirmMultiSelection()` 交给 gizmo。

复杂度从「N 次面板重建」降到「1 次」，N=300 时从分钟级降到百毫秒级。同一路径也接管了两处同样会卡的地方：
面板里的**整组选中**（`SelectGroup`）和右键菜单的**选中同 ID 零件**（`SelectSameId`），现在都改走 `SelectMany`。

**诊断日志**：每次框选会打一行

```
[MultiTools] 框选 137 件，扫描 12 ms，应用 84 ms
```

`扫描` 是遍历全船 `PartAttribute` 并做屏幕投影的时间（3596 件的船一般 10~20 ms），`应用` 是批量登记 + 换材质 + 一次面板刷新的时间。
如果某一边突然变成几千毫秒，就说明还有别的东西在拖后腿，直接把这一行发出来即可定位。
### 29.1 框选后「颜色被统一」的原版缺陷

框选/多选后取消选择，所有零件变成同一个颜色 —— 这是原版 `Builder_Camera.DeselectPart()` 的问题：

```csharp
for (int j = 0; j < selectedObjects.Count; j++)
{
    ChangeMaterial(selectedObjects[j], rawMaterial, israw: true);   // 全部用主选零件的材质！
}
```

`selectedObjects` / `rawMaterials` 本来是成对的（`AddToMultiSelection` 里每加一个零件就 `rawMaterials.Add(part.GetMaterial())`），
但这段恢复循环视而不见，一律拿主选零件的 `rawMaterial` 去刷每一个零件，于是多选一取消，全船零件都变成了主选零件的颜色。
单选时看不出问题，框选几十上百个就非常明显。

改成逐个用自己的材质恢复：

```csharp
Material material = ((j < rawMaterials.Count) ? rawMaterials[j] : rawMaterial);
if (material == null && selectedObjects[j] != null)
{
    MeshRenderer meshRenderer = selectedObjects[j].GetComponentInChildren<MeshRenderer>();
    if (meshRenderer != null) { material = meshRenderer.sharedMaterial; }   // GetMaterial() 抛过异常时的兜底
}
if (material != null && selectedObjects[j] != null)
{
    ChangeMaterial(selectedObjects[j], material, israw: true);
}
```

批量恢复（≥ 8 件）时会打一行 `[MultiTools] 逐个恢复材质：N 件`，方便确认走的是新逻辑。
注意：**框选期间**零件是 preview 高亮色（原版行为，用来显示"这些被选中了"），松手后按 Esc / 点空白处取消选择，颜色会逐件还原。
---

## 三十、编辑器：新建飞机问克隆源/模型、空值不建条目、飞机表零件树

### 30.1 「克隆源 ID / 外观模型 ID」重新可见（m06646）

旧实现把克隆源与模型藏在两次模态 `Ask-Text` 询问里（只有选「＋按 ID 新建飞机」才会弹），
选 F / B / TB / DB / R 分节并手填一个数字 ID 时完全不会问，看上去「从 ID 复制组件和模型的功能没了」。

现在 `Show-NewEntryDialog` 上直接多了两个输入框，选到 `aircraft` 表任意分节时显示：

| 控件 | 含义 | 写进表的键 |
| --- | --- | --- |
| 克隆源 ID | 从哪个原版零件复制组件与数值（必填） | `cloneFrom`（插件也认旧写法 `cloneOf`） |
| 外观模型 ID | 外观换用哪个零件的模型（可空 = 同克隆源） | `visualId`（也认旧写法 `visualOf`） |

点「准备字段」或切换类型时：`$doPrepare` 读这两个框 → `Get-AirNewEntryTemplate <clone> <visual> <secKey>`；
`secKey` 由分节名决定（`^TB` → tb、`^DB` → db、`^F` → f、`^B` → b、`^R` → r），
所以「选 F 分节 + 克隆源 762」得到的模板会带 `aircraftType = f`，而不是按克隆源猜。
身份字段之外还会自动补 `basePartId` / `hideCloneRenderers` / `hideFromInventory` 的用法说明（见 30.3）。

`Ask-Text` 函数保留（别的流程可能用），但新建飞机不再弹它。

### 30.2 空值不再建条目 —— 没写的字段直接继承克隆源（m06646）

`Get-AirNewEntryTemplate` 生成的模板现在是三层：

```
# 说明行（不写入）
cloneFrom = 762    # 必写：组件/数值从 762 复制
aircraftType = f   # 必写：机种
# maxSpeed = 550   # 继承克隆源；要改就删掉行首 #
# maxHp = 800      # 继承克隆源；要改就删掉行首 #
```

写入路径（`Show-NewEntryDialog` 尾部）本来就 `if ($val.Length -eq 0) { continue }`，
再配合「继承值全部是 `#` 注释行」，结果是：**只有用户主动删掉 `#` 并改过的字段才会进表**。
表里不再堆一堆和原版一模一样的数值，插件读不到键时按克隆源原值走，即「直接继承」。

### 30.3 飞机表头补全身份字段

`aircraft.txt` 的「＋按 ID 新建飞机」段现在列出 9 个身份字段（字段名统一 `PadRight(21) + ' '`，
否则 `Parse-Header` 的「两个空格」规则会静默丢字段）：

| 字段 | 说明 |
| --- | --- |
| `cloneFrom` / `cloneOf` | 克隆源零件 ID（两种写法插件都认） |
| `visualId` / `visualOf` | 外观模型零件 ID（空 = 同克隆源） |
| `name` | 新显示名（只影响 UI） |
| `aircraftType` | 机种 f / b / tb / db / r |
| `basePartId` | 库存里挂在哪个母型下（空 = 平铺） |
| `hideCloneRenderers` | 隐藏克隆源自带模型（1=隐藏） |
| `hideFromInventory` | 从库存隐藏（1=隐藏） |

### 30.4 飞机表现在有零件树

原来 `Test-PartsTable` 只认 `weapons` / `radars`，飞机表在左侧树里只有一个空节点，
已有条目（3001 / 3003 …）根本点不开 → 这也是「看不到克隆/模型字段」的原因之一。

改动：

- `Test-PartsTable` 增加 `aircraft`；
- `Get-CatalogIds` 对 aircraft 额外枚举 `_part_defaults.txt` 里所有 `part.<id>.aircraftType` 的 ID，
  所以没配过的原版飞机也会列出来（需要先按 F3 导出过一次原版值）；
- `Build-PartNodes` 对 aircraft 按 `Get-AirTypeKeyFromPart` 分类：战斗机 / 轰炸机 / 鱼雷机 / 俯冲轰炸机 / 侦察机 / 未分类；
- 新增 `Get-FieldsForPart($id,$cat)`：飞机表不分武器类别，把 6 个分节的字段合并去重后逐条列出，
  这样点开 869 就能看到 `basePartId`、`maxSpeed` … 全部可填字段（42 行）；
- 详情面板给飞机多打一行 `机种： …`。

### 30.5 事故记录：补丁误截表尾（已全量恢复）

补丁 v6 假设「＋按 ID 新建飞机」是 aircraft.txt 的最后一节，于是 `IndexOf` 到文件尾整段替换，
把文件末尾的 41 行数据（3001 / 3002 / 3003 / 869 / 870 / global.*）全删了。
已从同目录 `aircraft.txt.bak` 恢复全部 41 行并逐键校验；另把 15 行「22:08 那次保存前存在、
现在表里没有」的行（多为自动补齐误写到 `global.` 下的 `global.cloneFrom` / `global.name` 之类）
以注释形式补在文件末尾，需要时删掉 `#` 即可。

**教训**：改表头只替换「表头那一段」，不要一路截到文件尾；表头之后永远跟着数据行。

### 30.6 验证

`-SelfTest` / `-TestEntry` / `-TestSave` / `-TestDelete` 全 exit 0；`-Probe` 新增飞机段输出：

```
飞机表: 类别 1 个
  未分类（没有 aircraftType 数据）（6 个，已配 6）
选中飞机零件: ● 869 · 佩特利亚可夫 Pe-8 重型轰炸机（100kg FAB-100 高爆航弹*24）
  → 表格行数: 42
    [869] 原型零件 ID / basePartId  原版=  值=871
    [869] 最大速度 / maxSpeed  原版=  值=
```

进游戏按一次 F3（`_part_defaults.txt` 目前 0 条 `aircraftType`、0 条 `warheadType`），
飞机就会自动按机种分组、原版值列也会有数据。

## 三十一、克隆飞机起飞 / 克隆 perk / 4 号键武器栏 / 进战卡顿（m06866）

### 31.1 克隆飞机点了出击就没反应（连带掉线）
根因链（每步都能在源码里对照）：
1. `navalsuite\Modules\AirPlus\AircraftCloneService.cs` 克隆时 `clone.SetActive(false)`（模板必须关着）；
2. `ilspy\Mod_Manager.cs` 的 `CustomInstantiate` 只对 **mod 零件** 分支补 `SetActive(true)`，我们自己造的零件走非 mod 分支 → 克隆实例出生就是 inactive；
3. inactive 的 GameObject **不跑 Awake**，`Aircraft_Rts` 里缓存的 `thisAnimator` 等全是 null；
4. `ilspy\Squadron.cs` 的 `AddAircraftToSquadron` 是「先 `InitializeAircraft()`、后 `SetActive(true)`」；
5. `Aircraft_Rts.InitializeAircraft` 里 `animator.logWarnings = false` 对 null 解引用 → 异常从
   `Ship_Manager.UserCode_RpcSquadSortie` 抛出 → Mirror 判定 MessageHandler 抛异常 → **踢客户端**
   （`Player.log` 里就是 `Disconnecting connId=0 to prevent exploits from an Exception in MessageHandler: NullReferenceException`）。

修法：新增 `navalsuite\Modules\AirPlus\AircraftActivate.cs`
- Harmony Postfix 挂在 `Mod_Manager.CustomInstantiate`：实例化出来的对象如果含 `Aircraft_Rts` 且 `!activeSelf` → 立刻 `SetActive(true)`；
- `AircraftTypeConfigPatch` 的 Prefix 里也调一次（兜底）。
只碰「有 Aircraft_Rts 组件」的对象，船坞里被隐藏的普通零件不会被点亮。

### 31.2 中队机种和飞机对不上 → 整队被静默丢掉
`ilspy\UI_SquadronPanel.cs` 的 `ProcessDockSquadron` 会丢弃 `aircraftType != s.squadronType` 的飞机，
一架不剩时 `return false`，`Ship_Manager` 直接跳过这队 → 看起来就是「出击后没有飞机」。
克隆件的机种被飞机表改过（例如 `3004.aircraftType = tb`，而存档里那队还是 Fighter=3），于是整队消失。

修法：新增 `navalsuite\Modules\AirPlus\SquadronTypeFix.cs`，`ProcessDockSquadron` Prefix 里检查：
- 该队登记的飞机**全是同一机种** → 把 `squadronType` 改成那个机种（数据自愈，不用重新编队）；
- 机种混杂 → 只打警告日志，不动数据。
Postfix 在 `__result == false` 时补一条日志说明原因。

### 31.3 克隆出来的 perk 界面上不存在
perk 不按零件 ID 绑定，绑定键是 `SquadronPerk.Id + SquadronType`。
`ilspy\UI_SquadronPerkSelection.cs` 的 `Awake()` 读的是**字段** `PerkTable.Perks` 建 toggle，
而原来只在 `get_PerkTable` 上挂了 Postfix → Awake 先跑，101~104 一个按钮都没有。
修法：`PerkPatches.cs` 把逻辑抽成 `SquadronPerkRewrite.Apply(SquadronPerkTable)`（幂等），
getter Postfix 与新增的 `UI_SquadronPerkSelection.Awake` Prefix 都调它。
顺带修了两处配置问题（`perks.txt`）：删掉 `104.dependencies = 43`（43 号未必存在，会让 104 永远不可选）
与末尾 4 行空值（旧代码只看键在不在，会把原版规则整体覆盖成空）；新代码也不再让空值覆盖原值。

### 31.4 按 4 号（选定武器）整个武器栏消失
武器栏（`UI_BattleCanvas.weaponTypePanel`）只有 `ilspy\Camera_Tactics.cs` 的 `ToggleRTSMode` 会整体关掉：
进 RTS 视角时 `SetActive(false)`，退出时再点亮。当时日志里 `[FarEngagement][Diag] ... rts=True`，
所以从 RTS 视角切「选定武器」槽，看到的就是「整个武器栏没了」。
修法（两处）：
- `ilspy\Weapon_Camera.cs` 的 `ChangeWeaponType` case 7：先 `Camera_Tactics.Instance.ToggleRTSMode(false)` 退出 RTS，
  再把 `weaponTypePanel.SetActive(true)`，然后才切槽；
- `ilspy\UI_BattleCanvas.cs` 的 `ChangeWeaponType` case 7 再兜一次 `weaponTypePanel.SetActive(true)`；
- 同一函数末尾 `GetComponent<AudioSource>().PlayOneShot(weaponType)` 补判空（原版没判，UI 上没有 AudioSource 会直接 NRE 打断切换）。

### 31.5 刚进战斗卡顿 → 全量 A* Scan 挪到加载界面
卡顿是两段：
1. **船体装配**：`ilspy\RunTime_Manager.cs` 的 `LoadShipInternal` 在主线程逐个 `Instantiate` 一万多个零件，
   `Player.log` 实测 `[Load Player Ship] Total elapsed time: 2987 ms`；这段本来就在加载界面后面。
2. **A* 二次网格重扫**：`ilspy\MapManager.cs` 的 `WorldExtends` setter 会按 `worldExtends × 2 ÷ nodeSize`
   重建 GridGraph 并**同步** `AstarPath.Scan()`。战斗场景开局是原版 15000（256×256），
   而 FarEngagement 的 `Bounds.PathfindingBounds=200000` 会把边界抬高 → 再重建到 3334×3334 全量扫一次，
   这一次发生在进战后几秒，就是那一下明显卡顿。

修法：新增 `navalsuite\Modules\Perf\PathfindPreload.cs`
- Harmony Postfix 挂在 `MapManager.Awake`：加载阶段就把 `WorldExtends` 设成目标值（`global.pathfindBounds`，默认 200000，`-360` 是原版 margin），
  让**唯一一次**全量 Scan 落在加载界面里，进战后不再重扫；
- 开关 `world.txt` 的 `global.pathfindBounds`（米，0=不干预）。内存占用与原来最终状态一致（原本也会涨到 200000），只是提前。
- 装配那段仍同步；后续要彻底消除，得把 `LoadShipInternal` 的零件循环改成分帧协程（改动大、风险高，暂缓）。

### 31.6 本轮需要验证的点
- 进战斗 → 选一个装有克隆机的中队（3003/3004）→ 出击：飞机应正常起飞，**不再掉线**；
  日志里若出现 `[AirPlus] 飞机实例 ... 已激活` 说明补丁生效。
- 若某队机种写错：日志出现 `[AirPlus] 中队 X：存档机种 ... → 按实际飞机改成 ...`，该队应能正常出击。
- 中队 perk 面板：应能看到 101~104（Bomber/TorpedoBomber/DiveBomber/Fighter 各一个）。
- 战斗里按 4：即使之前在 RTS 视角，也应自动退回正常视角并显示武器栏；有可用反舰导弹时槽位图标=导弹面板图标。
- 进战斗：注意进战后 10 秒左右那一下卡顿是否消失（日志里 `[MapManager] Graph scan completed in Xms` 应只出现一次，且在加载阶段）。
---

## 三十二、本轮五项修复（取消网格寻路 / 4 号槽 / 克隆外观 / 爆炸范围 / 投弹队形）

### 32.1 取消网格寻路预置
- 删除 `navalsuite\Modules\Perf\PathfindPreload.cs`（原先在 `MapManager.Awake` 后把 A* 边界直接拉到 200000m 并同步 `Scan()`）。
- `navalsuite\Core\Suite.cs` 里 `PathfindPreload.Init()` 调用改成一行注释。
- `<旧项目根>\BepInEx\config\NavalSuite\world.txt`：`global.pathfindBounds = 0`（0 = 不干预；改回 200000 可重新启用）。
- 代价重申：不再预置时，进战后 A* 第一次扫是 15360m，边界不够会自己放大到 20 万米再扫一次（那一段卡顿会回来）。这是需求取舍，不是 bug。

### 32.2 4 号「选定武器」不出现的两层根因
1. **热键根本没触发**：`Suite.Update()` 里 `VanillaKey`（F3 导出原版数值）和 `MissileSlotKey`（4 号槽）两块被错误地嵌套在
   `if (Time.unscaledTime - _lastPerfTick > 0.5f) { ... }` 这个每 0.5 秒才跑一次的块里。
   `Input.GetKeyDown` 只在按下那一帧为真，所以实际能按到的概率约 1/30 —— 表现就是「按了没反应」。
   现在两块已移到 `Update()` 顶层，逐帧采样；F3 导出原版数值也一起修好了（原来也基本按不到）。
2. **按钮是懒创建的**：`WeaponType_SelectedMissile` 原来只在第一次切到第 7 槽时才 `Instantiate`。
   现在 `ilspy\UI_BattleCanvas.cs` 的 `InitWeaponTypeUI()` 末尾直接调 `EnsureSelectedMissileButton()`，
   进战斗就有这个槽位（默认不选中）。

### 32.3 克隆机换了外观但源模型还在
- 根因：我们原来用 `renderer.enabled = false` 藏源模型，但游戏里 `Renderer.enabled` 被三套可见性系统整体接管
  （`Aircraft_Rts.SetVisibleByPlayer`、`ShipAdvancedLOD`、`Physics_Manager`），出击瞬间会把缓存的 renderer 全部点亮
  （`Aircraft_Rts.cs:263` 缓存的是 `includeInactive: true` 的结果）。
- 修法：`AircraftCloneService.HideRenderers` 改成 **`DestroyImmediate` 销毁 Renderer + MeshFilter**（组件不存在就点不亮），
  `StripLogicComponents` 里两处 `Destroy` 也改 `DestroyImmediate`（否则同帧实例化出来的拷贝还会带着旧渲染器/第二架飞机逻辑）。
  顺序也调成「先挂新外观，挂成功了才销毁源模型」（`AttachVisual` 改为返回 `bool`），避免 `Resources.Load` 失败时整机透明。

### 32.4 爆炸范围修改失效
- 旧补丁挂在 `ArmorVsProjectileSolver.SolveExplosion` 上，改的是 `ExplosionProperties` 的**拷贝**，
  而爆炸特效半径用的是 `Ship_Manager.Damage()` 里算出的局部变量 `num2`，所以即便命中也不会让视觉半径变化；
  且 `explosion.Damage` 在那一步已经是曲线之后的值，玩家日常弹药的当量根本进不了 `nuke` 规则的窗口。
- 新补丁挂在 **`Ship_Manager.Damage(Ship_Manager.DamageArgs args)`** 上（唯一重载），Prefix 直接改
  `args.ExplodingRange`：`Damage()` 随后会算 `num2 = args.ExplodingRange * ExplosionRangeModifier`，
  这个 `num2` 同时喂给伤害球（`ExplosionProperties.Range` → `Physics.OverlapSphere`）和特效半径
  （`RpcSetLineRoute` / `BeforeRpcDamageEffects`），所以改一处两边都变。
- 新增全局倍率 `global.explosionRangeMul`（world.txt，默认 1）。想「一改就见效」就把它设成 1.5 / 2。
  原有 `explosion.<名>.minDamage/maxDamage/type/caliber/rangeMul/rangeMeters` 规则仍然可用。
- 诊断：首次命中打 `[AirPlus] 爆炸规则 <名> 命中：当量 A→B，爆炸半径 C→D`；
  首次没命中打 `[AirPlus] 爆炸规则一条都没命中（只提示一次）：当量=… 弹种=… 口径=… 爆炸半径=…`，
  照着这条日志里的真实数值去改规则窗口即可。

### 32.5 投弹队形（每三架一排）后部分飞机不攻击
- 事实：投放是**中队级原子事件**，`TickAttackDeploying` 只用**队形根节点** `transform.position` 过一个 100m 门槛，
  通过后 `ReleaseWeapon()` 一次性给整个 `planeList` 发弹；炸弹是服务端预制体直线飞向算好的落点。
  **不存在「某架飞不到投放距离所以不投」的判定**。
- 真问题：队形锚点被写成了「会移动的队形中心 `transform.position`」，还把所有排都排在锚点**之后**。
  12 架时最后一排落在根后方 180m，投放瞬间后排实际离目标 200~400m，炸弹要飞 1~3s；俯冲机的 80m 下压又只看根距离，
  于是后排提前改平 —— 看起来就是「这几架没俯冲、没投弹」。
- 修法（`ilspy\Squadron.cs`）：
  1. 三个分支（`DiveBomber` / `TorpedoBomber` / `Bomber`）锚点 `result = transform.position` → `result = attackMoveTarget`；
  2. 鱼雷机恢复掠海 `result.y = 35f`；
  3. `GetAttackFormationOffset` 纵向以投放点为中心前后摊开（`back = (row - lastRow*0.5) * 60`），并加 `index < 0` 防护
     （`Boid_Entity` 找不到本机时会返回 -1，原来所有 -1 会堆在同一个点）；
  4. 投放门槛按队形纵深放大：`limit = 100 + 60 * ((planeList.Count-1)/3)`，并把 y 归零后再比；
  5. 炸弹判定 `GetType() == typeof(AirWeapon_Bomb)` → `is AirWeapon_Bomb`（派生类不再被静默跳过）；
  6. 单机 `aircraftType` 过滤保持原版（外层看 `squadronType`、内层看每架自己的类型），克隆机机种不一致时那些架仍会跳过 ——
     这类「完全一颗都不投」请先看 `[AirPlus]` 的机种改写日志，或用编辑器把该克隆件的 `aircraftType` 改成与中队一致。
- **事故记录（已恢复）**：本轮补丁脚本里 `$t`（文件内容）和 `$T`（制表符）大小写撞车（PowerShell 变量名不区分大小写），
  把 `ilspy\Squadron.cs` 写成了 4 字节。已从原始反编译副本 `<本地目录>\ilspy\Squadron.cs` 完整恢复，
  再按上述 1~6 重新套用（其余原版逻辑未动）。教训：pwsh 变量名一律用小写、且不要用单字母。

### 32.6 部署与验证清单
- `NavalSuite.dll` 200704 字节、`Assembly-CSharp.dll` 4330496 字节，已复制到游戏目录。
- 进游戏后应看到：
  1. **不再有** `[Perf] 寻路网格已在场景加载预置到 200000m`；
  2. 战斗一开始武器栏里就有第 4 个槽位（图标来自导弹面板第一条反舰导弹；没有可用导弹时显示默认图标）；
  3. 按 4 后日志（Player.log）出现 `[NavalSuite] 切换武器槽: 7`（`Debug.Log` 只进 Player.log，不进 BepInEx 日志）；
  4. 带 `visualOf` 的克隆机出击时只剩新外观，不再有源模型；
  5. 改 `world.txt` 的 `global.explosionRangeMul`（或规则的 rangeMul/rangeMeters）后，爆炸火球与伤害范围一起变；
     `BepInEx\LogOutput.log` 会有一条「爆炸规则命中 / 一条都没命中」的诊断行；
  6. 12 架编队投放时后排不再拖在投放点后面 100m+，俯冲机也能压到位。
## 三十三、4 号「选定武器」/ 导弹面板 / RTS 弹回视角 / 取消网格寻路

### 33.1 4 号键「按了没反应」的三层原因

上一轮把热键从 0.5 秒节流块里挪出来以后，热键本身已经通了（Player.log 有 `选定武器槽热键：Weapon_Camera=ok` → `切换武器槽: 7`）。剩下的真因是第三层：

1. `Suite.Update()` 里 `MissileSlotKey` 与 `VanillaKey` 两块原本嵌在 `if (Time.unscaledTime - _lastPerfTick > 0.5f)` 内，每 0.5 秒才采样一次 `Input.GetKeyDown`，命中率约 1/30 —— 已上移到顶层。
2. `ilspy/Weapon_Camera.cs` 的 `ChangeWeaponType(int type)` 里 `case 7:` 旧守卫是
   `if (UI_MissilePanel.Instance == null || UsableMissileCount() == 0) { ShowTipMessage("NoMissileTargetTip"); break; }`，
   而 `UI_MissilePanel.IsMissileUsable` **跳过所有 AA 拦截弹**。玩家舰（CVN-81）装的都是 RIM-116 这类防空弹 →
   可用反舰弹数恒为 0 → 直接提示后 break，**从不调用** `UI_BattleCanvas.ChangeWeaponType(7)`，武器栏自然不会出现第 4 格。
   现在不判弹数：照常切槽（`weaponMode = SelectedMissile`、点亮武器栏），没弹时是发射那一刻才提示。
3. 第 4 格按钮是懒创建的（`EnsureSelectedMissileButton`），只在第一次切到 7 时才 `Instantiate`。现在 `UI_BattleCanvas.InitWeaponTypeUI()`
   末尾就预创建一次，进战斗武器栏直接有这一格。

配套改动：

- `UI_MissilePanel` 新增 `IsMissileLaunchable(UI_MissileButton)`（只排除已发射/装填中/被保持的），`UsableMissileCount()` 改用它（**含 AA**）。
- `LaunchFirstMissile()` / `FirstMissileTexture()` 改成两轮：第一轮反舰弹、第二轮 AA 兜底。这样只有防空弹的船按 4 也能发出去。
- `InitializeMissilePanel` 末尾统计 AGM/AAM 按钮数：**没有反舰弹就自动切到防空页**，否则玩家点开面板看到空白 AGM 页会以为「面板坏了」。
- 新增诊断日志 `[NavalSuite] 导弹面板初始化：按钮 N 个，可发射 M 枚`、`[NavalSuite] 选定武器槽（可用导弹 N）`。

### 33.2 RTS 视角被弹回正常视角

RTS 里 `Alpha1..0` 绑的是 `NAGameAction.SelectUnit1..10`（`KeybindManager.cs:1253-1289`，由 `UI_RTSCommandPanel` 消费），
而我们的 `Suite` 热键也用 `Input.GetKeyDown(Alpha4)`，并且上一轮在 `case 7:` 里加了 `Camera_Tactics.Instance.ToggleRTSMode(false)` —— 于是按 4 就退出 RTS，第 4 中队选不中、起飞不了。

修法：`case 7:` 删掉切视角（只在不处于 RTS 时点亮武器栏）；`Suite` 热键在 `Camera_Tactics.Instance.rtsEnabled` 时**整段让位**，只打一行
`[NavalSuite] RTS 视角中按下「选定武器槽」键，已让位给中队选择`。

### 33.3 取消网格寻路（A* 边界放大）

真正把 A* 网格拉大的是 FarEngagement 插件，不是 NavalSuite：

- `<旧项目根>\BepInEx\config\far.engagement.cfg` 的 `[Bounds] PathfindingBounds = 200000`（默认 500000，范围 15360..500000）。
- `Patches\PathfindingBoundsPatch.cs` 对 `Game.WorldExtendsForPathfinding` 的 getter 做 Postfix：`__result < target` 时抬到 200000。
- 200000m 的网格是 4 个 graph × 3334² ≈ 4.4×10⁷ 节点，进战瞬间同步 `Scan()`，这是「进战后十几秒一顿」的来源。

按需求直接取消：`PathfindingBounds = 15360`（原版值，等于不再放大）；顺手把 `DiagnosticOverlay = false`（关掉左上角诊断与刷屏）。
NavalSuite 自己的 `PathfindPreload.cs` 上一轮已删，`world.txt` 里 `global.pathfindBounds = 0`。

### 33.4 进战卡顿剩下的一块（本轮未动）

`Player.log`：`[Load Player Ship] Total elapsed time: 3010 ms`（12420 个零件逐个同步 Instantiate）、
`Unloading 18998 unused Assets ... Total: 191.49 ms`、352 条 `Load part ... failed due to error ... MissingMod`。
这是原版战斗初始化的主线程同步装配，插件层面只能靠「分帧装配」或「加载界面晚关」掩盖，属于下一轮工作。

### 33.5 验证点

1. 正常视角按 `4`：武器栏出现「选定武器」格（图标为导弹面板首位弹药图标）；`Player.log` 有 `切换武器槽: 7` 与 `选定武器槽（可用导弹 N）`。
2. 只有防空弹的船打开导弹面板：应自动停在防空页且列表有弹（日志 `导弹面板初始化：按钮 N 个，可发射 M 枚`）。
3. RTS 视角按 `4`：视角不动，仍是 RTS；`1`/`2`/`3`/`4` 能选中队、能起飞；日志出现「已让位给中队选择」。
4. 进战：BepInEx 日志不再出现 `[Perf] 进战前预置寻路边界`，FarEngagement 不再打「A* 网格 Scan() 卡顿」警告。
## 三十四、存档存不了（空引用）与克隆外观双重修复

### 34.1 报错原文与根因

`Player.log`：

```
Failed to save ship > System.NullReferenceException: Object reference not set to an instance of an object
  at Builder_Camera.SaveSinglePart (UnityEngine.Transform temp, System.Xml.XmlDocument xmlDoc, System.Boolean isChildPart, System.Int32 parentId) [0x002a5]
  at Builder_Camera.SaveShip (System.String savePath, System.Boolean resetSaveTipDot) [0x00169]
```

`SaveSinglePart` 里取颜色那一行：

```csharp
grey = ((!(temp.GetComponent<MeshRenderer>() != null))
        ? temp.GetComponentInChildren<MeshRenderer>().material.color
        : temp.GetComponent<MeshRenderer>().material.color);
```

`GetComponentInChildren<T>()` 默认 `includeInactive = false`，**零件被 `SetActive(false)` 时它返回 null**，紧接着 `.material` 就是空引用——
于是整艘船一个零件坏掉，`SaveShip` 直接进 catch，`return false`，存档失败。

两个都会触发：

1. **分组隐藏**：`BuilderMultiTools.ToggleGroupHidden` 会把组内零件 `SetActive(false)`，`BuilderGroupSave.ApplyHidden` 读档时也会。只要有过隐藏分组，存档就必炸。
2. **克隆件零渲染器**（我自己上一轮引入的）：`AircraftCloneService.HideRenderers` 用
   `GetComponentsInChildren<Renderer>(true)` 把所有渲染器 `DestroyImmediate` 掉，而调用顺序是「先 `AttachVisual` 贴外观、再 `HideRenderers`」——
   **连刚贴上去的 `<外观ID>_Visual` 的渲染器也一起销毁了**，克隆件变成完全隐形、且身上一个 MeshRenderer 都没有 → 存档必炸。

### 34.2 修法

- `ilspy/Builder_Camera.cs` 的 `SaveSinglePart` 取色改为：

```csharp
MeshRenderer colorRenderer = temp.GetComponent<MeshRenderer>();
if (colorRenderer == null) colorRenderer = temp.GetComponentInChildren<MeshRenderer>(true);
if (colorRenderer != null) grey = colorRenderer.material.color;
else UnityEngine.Debug.LogWarning("[NavalSuite] 存档：零件 " + temp.name + " 找不到任何 MeshRenderer，颜色按默认值保存");
```

  即：先取本体的、再连非激活子物体一起找、实在没有就按默认灰保存并打一行带零件 ID 的警告 —— **存档不再因为个别零件整体失败**。
  顺带把 `Part_Flag` 的 `temp.GetComponent<Part_Flag>().flagName` 也判空（零件被改名成 `107` 但没这个组件时会炸）。

- `navalsuite/Modules/AirPlus/AircraftCloneService.cs` 的 `HideRenderers` 增加 `IsInsideVisual(node, root)`：
  只销毁克隆体「自带」的模型渲染器 / `MeshFilter`，**名字以 `_Visual` 结尾的子树一律跳过**。
  这样替换外观留着、原模型藏住，克隆件也重新有 MeshRenderer，存档恢复正常。

### 34.3 关于 CVN-81

上一节把 CVN-81 当成玩家舰来判断「只有 AA 弹」是错的（它是敌舰）。4 号槽的修法本身不依赖这个判断：
`ChangeWeaponType(7)` 现在**不检查有无可用导弹**就切槽、点亮武器栏；按左键发射时才在 `LaunchFirstMissile` 里提示。
如果玩家舰根本没有导弹发射器（`ship.missileLaunchers.Length == 0`），导弹面板会是空列表，左键只会提示「无导弹目标」——这是数据层面的正常结果。

### 34.4 验证点

1. 船坞里有隐藏分组时存档：应成功；日志若出现 `存档：零件 X 找不到任何 MeshRenderer`，说明还有零件本身没渲染器（把 X 报给我）。
2. 克隆飞机（3001~3004）在船坞/零件库里：应显示**替换后的外观模型**（不再是原模型，也不是完全隐形）。
3. 重新进战斗按 `4`：武器栏出现「选定武器」格（前一轮已修），日志 `切换武器槽: 7`。
---

## 三十五、导弹速度 / 倍速卡顿 / 克隆飞机弹回机库

### 35.1 导弹发射后「极度缓慢」——配置把马赫当成了米每秒

`weapons.txt` 里被「自动补齐」写进去的：

```
249.missleMaxSpeed = 0.85    # 自动补齐（百科）
932.missleMaxSpeed = 0.85    # 自动补齐（百科）
```

百科 `wiki_missile.csv` 的 `speed_mach` 是**马赫数**（鱼叉 0.85 马赫），而游戏 `missleMaxSpeed` 的单位是 **m/s**。
0.85 直接塞进去 = 0.85 m/s，导弹自然「极度缓慢」。

生效链（每条都有代码依据）：

`navalsuite\Modules\Weapons\WeaponsModule.cs`（字段在册）→ `FieldRef.Set` 覆写 →
`ilspy\ZigAeroSpace\Weapon_ASMLauncher.cs:507 weaponCompo.maxSpeed = missleMaxSpeed;` →
`ilspy\Weapon_GenericMissile.cs:283 currentSpeed = Mathf.Clamp(currentSpeed, 0f, maxSpeed);`

修复：

- `weapons.txt`：`249.missleMaxSpeed = 289`、`932.missleMaxSpeed = 289`（0.85 × 340 ≈ 289 m/s）。
- `weapons.txt`：`249.damage` / `932.damage` 的自动补齐行注释掉。百科的 `warhead_kg=221` 是战斗部重量，不是伤害；鱼叉原版伤害是 20709。
- `editor.ps1:532`：`missleMaxSpeed` 改为 `speed_mach × 340`（`[math]::Round(...)`）；`editor.ps1:530`：`damage` 不再用 `warhead_kg` 自动填。
- `249.missileMaxRange = 315` 保留：这个字段单位就是 km（`ilspy\UI_MissileButton.cs` 里 `missileMaxRange * 1000f` 转换成米），315 km 与百科一致。

改完需要按 **F5** 重载配置（或重开战斗）才生效 —— 覆写发生在 `Weapon_ASMLauncher.Awake` / `InitializeMissileLauncher` 的 Postfix 里。

### 35.2 倍速卡顿时削减的三处热点

1. `navalsuite\Modules\AirPlus\SquadronPatches.cs`：`SquadronFormationOverflowPatch` 原来在 `SquadronFormation.GetPosition` 的 **Prefix** 里每次反射查找 `Slots` 字段，而这是「编队每帧 × 每架飞机」都会走的路径。改为 `SlotsOf(type)` 缓存 `Dictionary<SquadronFormation.Type, Vector3[]>`（表未初始化时不缓存）。
2. `navalsuite\Modules\Weapons\LauncherAim.cs`：随动瞄准原来每帧都重新找目标；改为每 `TargetRefresh = 0.2f` 秒刷新一次目标位置，其余帧用缓存，且已经回到静止角（`Quaternion.Angle < 0.5f`）时直接跳过旋转。
3. `navalsuite\Modules\Missiles\MissilePatches.cs` + `missiles.txt`：`global.antiFlyObjectInterval` 从 `0.1` 改回 `1.0`（原版值）。0.1 表示防空拦截扫描是原版 10 倍的频率，导弹一多就是纯开销。

另外 **FarEngagement 的日志刷屏**也一起关掉了：

- 新增 `[Logging] AstarLog` 开关（默认 `false`）：`SpawnConfig.cs` + `Patches\AstarDiagnostics.cs`，每次 `StartPath` 与 A* 失败不再写盘。
- `UI\EdgeIndicator.cs` 的 `DiagLog()` 原来只判断 `Enabled`，所以把 `DiagnosticOverlay` 设成 false 也照旧每 0.4 秒刷一行；现在改成也判断 `DiagnosticOverlay`，并加 2 秒节流。
- 重新 `dotnet build -c Release` 后 `FarEngagement.dll` 22528 字节。

日志量化结论（子代理实测）：这份日志原本 `StartPath` 占 35.4%、`[Diag]` 占 28.6%，但总 IO 只有 0.1–0.5 ms/s（<0.2% 帧时间）——它是**毛刺放大器**，不是平均帧率杀手。

### 35.3 「进战卡顿」还剩下什么（不是插件能全部消掉的）

- **大船装配本身就是同步的**：`ilspy\RunTime_Manager.cs:520 LoadShipInternal` 在进入战斗时逐个 Instantiate 船体零件。实测 `Player.log`：`[PerfData] 遍历 12418 个零件耗时 363.6ms | SetData(船体) 315.8ms`、`[Load Player Ship] Total elapsed time: 2828 ms`、`Unloading 24352 unused Assets … 204ms`。三船零件数：CVN-81 12420 / IJN Taihō 3652 / USS MIDWAY 3348。
- **缺模组报错**：`Player.log` 里有 366 条 `Load part … failed due to error … [MissingMod]`（缺 9 个模组），每条都带堆栈，拖慢读档也污染日志。
- **会话末 OOM**：上次日志结尾是 Unity 分配器转储（`ALLOC_DEFAULT_THREAD` 峰值 0.83 GB、`48B 桶 Failed 2,362,296`），属于「越打越卡最后崩」的形态，与插件无关。
- A* 网格：`FarEngagement.cfg` 的 `[Bounds] PathfindingBounds` 已按需求改回 `15360`（取消 20 万米大网格），`DiagnosticOverlay = false`。

### 35.4 克隆飞机「被弹回机库」

**先纠正一个前提**：游戏里**没有**「零件 ID 查不到就把飞机收回机库」的逻辑。战斗中 `inHangar = true` 只有一处写入点：`ilspy\Ship_Manager.cs:3391` 的 `OnSquadronRecycle`（中队正常返航降落结束）。
玩家看到的「弹回机库」实际是**出击/起飞被静默拒绝**，飞机一直保持着 `activeSelf == false`（这才是「在机库里」的真正标志，`ilspy\UI_SquadronPanel.cs:496-499`）。

根因链（按可能性）：

1. **跑道请求失败 → `SquadSortie` 静默 `return false`**（`ilspy\Ship_Manager.cs:3336-3341`），连出击 CMD 都不会发。
   - 中队起飞方式是**全队按位与**（`:3226-3246`，初值 `Runway`）；队里只要有一架起降方式不同就可能 AND 成 `0`。
   - `0` 会让 `Runway.Request` 连循环都不进（`ilspy\Runway.cs:174-177`），三个失败标记全保持 `true` → 提示还是「跑道忙」，甚至提示为空。
   - 克隆件拿不到 AircraftData 数据库里的起降方式（`ilspy\Mod_Manager.cs:1180-1183` 里 `aircraftDataDictionary` 查不到就直接 return），`aircraft.txt` 里也没写 `takeOffWay/landingWay` → 只能沿用克隆源预制体的值，和舰上实际跑道不匹配时就永远起飞不了。
   - 之前插件还干过一件坏事：没写 `takeOffWay` 就强制改成 `Runway`，航母上必然拿不到跑道。该强制已删除（`AircraftTypeConfig.cs`）。
2. **战斗读档时克隆件被整架丢弃**：`ilspy\RunTime_Manager.cs:580-586` 里 `LoadPart(...)` 返回 null 就 `continue`。克隆件是 `isModPart = false`、存档不写 `modname`，读档只能靠 `vanillaPartMap` 命中；map 一旦被重建/清空，飞机就从船上消失。
3. **中队机种过滤整队丢弃**：`ilspy\UI_SquadronPanel.cs:687-696` 把机种不符的飞机静默丢掉，一架不剩时 `:699-702` 返回 false，`Ship_Manager.cs:3208-3211` 直接 `continue` 跳过整队。
4. **实例化路径没覆盖**：`CustomInstantiate(isMod: false)` 不会 `SetActive(true)`，克隆模板本身又是关着的 → 走增援/预览等其它路径出来的克隆件天生 inactive，UI 里就显示成「在机库」。

本次修复：

- **新增 `navalsuite\Modules\AirPlus\AircraftDiag.cs`**：
  - `RunwayFallbackPatch`：Postfix 打在 `Ship_Manager.RequestProperRunway` 上。原版返回 null 时，把「该舰实际存在的 `runwayMode` 并集」并进请求再试一次；成功就替换结果并打 `[AirPlus] 跑道放宽：…`。只在原本要失败的场合介入，不会凭空造跑道。
  - 诊断日志：`SquadSortie` 失败原因（起飞/降落方式、备用机、补给剩余、机种）、`InitializeSquadron` 时机、`AddAircraftToSquadron` 逐架明细（机种/起降/在库）、`OnSquadronRecycle`（真正「回机库」的瞬间）。
  - `LoadPartDiagPatch`：`Mod_Manager.LoadPart` 返回 null 时打 `[AirPlus] LoadPart 失败：id=…`；返回对象关着时调 `AircraftActivate.EnsureActive` 点亮。
- **`AircraftCloneService.TickRefresh()` 增加注册自愈**：每 5 秒检查 `CloneIds` 是否都还在 `vanillaPartMap` 里，丢一个就重新 `ApplyAll`。
- **`SquadronTypeFix.Before` 改成按多数派**：混杂队也按占多数的机种登记，不再整队丢弃；被跳过的少数派会打日志说明。
- **配置**：把 `aircraft.txt` 里重复的 `3004.torpedoHeight = 2`（第 188 行）注释掉 —— 后面第 193 行 `= 1000` 本来就覆盖它，注释只去掉启动警告、不改变生效值。

### 35.5 怎么确认修好了（看日志）

进战斗后点出击，`<旧项目根>\BepInEx\LogOutput.log` 里应当出现：

```
[AirPlus] 中队出击：机种=… 跑道=… 起飞方式=… 降落方式=…
[AirPlus] 出击飞机明细：squadId=… 飞机 N 架: 3004(型=TorpedoBomber 起飞=… 降落=… 在库=True) …
[AirPlus] 加入中队：3004 … 跑道=…
```

如果出现 `[AirPlus] 跑道放宽：…`，说明就是起降方式和跑道不匹配（已被放宽救回来）。
如果出现 `[AirPlus] 中队出击失败 squadId=…`，后面那串字段会指出是补给没结束、没有备用机、还是已经出击过。
如果出现 `[AirPlus] LoadPart 失败：id=300x …`，说明克隆件当时不在注册表里（自愈会补，但那份存档的飞机已经丢了，需要重新放置一次）。
如果出现 `[AirPlus] 中队被回收（飞机会被关掉并标记在机库）`，那才是真正意义上的「回机库」，前面的日志会说明是哪一队、什么时候。
## 三十六、编辑器恢复 + 克隆外观对齐（2026-11-03）

### 36.1 编辑器「什么都打不开 / 参数全变 False」的真相：文件头有两个 BOM

现象（PowerShell 5.1 直接运行 `editor.ps1`）：

```
# : The term '﻿#' is not recognized as the name of a cmdlet...
param : The term 'param' is not recognized...
自动补齐失败: ... '<旧项目根>\BepInEx\config\NavalSuite False False False False False False\_autofill.txt'
```

- 文件头字节是 `EF BB BF EF BB BF 23 20` —— **两个 UTF-8 BOM**。
- PS 5.1 读带 BOM 的文件会剥掉**一个** BOM，剩下的 `U+FEFF` 变成一条命令 `"﻿#"`，于是第 1 行报错；
  第 1 行既然成了「语句」，第 7 行的 `param(` 就不再是参数块 → 报 `param` 不是命令；
  参数块失效后 `$Dir` 只能从 `$args` 拼出来，把自己的布尔开关值拼成一串 `False`，于是
  `_autofill.txt` 的路径变成 `...\NavalSuite False False False False False False\_autofill.txt`。
- 产生原因：某次用 `[Text.Encoding]::UTF8.GetString($bytes)`（**不剥 BOM**）读出来再
  `WriteAllText(..., UTF8Encoding($true))`（**又加一个 BOM**）写回去，就叠成两个。
- 修法：只删掉最前面那 3 个字节（保留一个 BOM）：

```powershell
$b = [IO.File]::ReadAllBytes($f)
if ($b.Length -ge 6 -and $b[0] -eq 0xEF -and $b[3] -eq 0xEF) {
    $new = New-Object byte[] ($b.Length - 3)
    [Array]::Copy($b, 3, $new, 0, $b.Length - 3)
    [IO.File]::WriteAllBytes($f, $new)
}
```

修完 `editor.ps1`（104292 字节）三项自测全部通过：

```
-SelfTest  : 中文字段名: 已收录 191 个，表内用到 133 个，缺中文 0 个
-TestSave  : 保存后数据行 232 | 丢失的行 0 | OK
-TestEntry : 类型 17、飞机类型数 6、第一次写入 新增 3 覆盖 0、第二次 新增 0 覆盖 3、OK
```

顺手补了两个缺中文的字段：`explosionRangeMul`=爆炸半径倍率、`pathfindBounds`=寻路网格尺寸。

### 36.2 克隆飞机「模型略微错位」

克隆件是「源机体 + 外观零件」拼出来的：外观模型直接 `Instantiate` 到克隆件下、`localPosition = zero`。
但原版零件的模型锚点通常**不在包围盒中心**，所以两个零件的原点对齐后模型会差一点点。

修法（`AircraftCloneService.AlignVisualToClone`）：用两者 `BoxCollider.center` 的差补偿位移。

```csharp
Vector3 delta = cloneBox.center - visualCenter;   // visualCenter 优先取外观件自己的 BoxCollider.center
if (delta.sqrMagnitude < 0.000001f) return;
visual.transform.localPosition = delta;
```

日志：`[AirPlus] 外观对齐：克隆件包围盒中心 (x,y,z) ，外观模型中心 (x,y,z) ，位移 (x,y,z)`。

- 只补偿位移，不改旋转/缩放：各机体的模型朝向是一致的，偏差来自锚点。
- 外观件没有 BoxCollider 时退化为「渲染器世界包围盒中心转局部坐标」。
- 部署：`NavalSuite.dll` 209408 字节（2026-11-03 22:47:28）。
## 三十七、补给件（克隆 2993~3000，硬编码光环）

### 37.1 需求与实现位置

用户需求（不写配置表、硬编码进插件）：

| 新 ID | 克隆源 | 效果 |
|---|---|---|
| 2998 / 2999 / 3000 | 952 / 1475 / 982 | 每分钟给 5km 内友军回 1000 点生命 |
| 2995 / 2996 / 2997 | 186 / 1238 / 1475 | 每 10 分钟给 5km 内友军回 10% 备弹 |
| 2993 / 2994 | 588 / 589 | 每分钟给 5km 内友军补 1 架损失的飞机 |

实现：`navalsuite\Modules\AirPlus\SupplyAura.cs`（`SupplyAura` + `SupplyAuraInstantiatePatch`）+ `CloneUiCompat.cs`（两处 UI/时机补丁）。

### 37.2 克隆与注册

- `EnsureCloned()` 每 5 秒检查 `Mod_Manager.vanillaPartMap`，缺哪个 ID 就用 `Object.Instantiate(source.gameObject, mm.transform)` 生成一份模板（`clone.name = newId`、`SetActive(false)`）；
- 注册前先把 `vanillaPartList` 里同 Id 的旧项清掉：重复 Id 会让 `UI_InventoryPanel` 的 `partInfoMap.Add` 抛重复键、整个零件库初始化中断；
- `pa.isModPart = false; pa.InstanceId = -1; pa.basePartId = ""; pa.cubeClass = PartClass.Decoration;` 并把自带的 `Aircraft_Rts` / `Part_Hangar` 组件 `DestroyImmediate` 掉（588/589 本身是 Aircraft 类零件，留着会当飞机处理）；
- 另外在 `Mod_Manager.EnsureVanillaPartsCached` 的 Postfix 里立刻补一次（`SupplyAuraPartsCachedPatch`），保证玩家读档前 2993~3000 就已经在 `vanillaPartMap` 里——读档走 `LoadPartAttribute` 先查这张表，命中就不需要 `Resources/Parts/<新ID>` 资源。

### 37.3 光环判定

- 距离：`Game.DISTANCE_RATIO = 2`（1 引擎单位 = 2 米），所以 5 km = **2500 引擎单位**；判定写 `(target.GetWorldCubeCenter() - origin).sqrMagnitude <= RadiusEngine²`；
- 友军：`target.team == owner.team`（原版没有 Alliance 封装，只能比 `team`；Free 模式全为 0）；
- 带补给件的船用 `pa.GetComponentInParent<Ship_Manager>()` 认领，同队同舰多件同效果不叠加（同一波用 `HashSet` 去重）；
- 战舰列表优先 `RunTime_Manager.instance.ships`，退回 `Battle_Manager.Allies + Enemies`。

### 37.4 三种效果

- **回血**：每 60 秒 `ship.hp = Mathf.Min(ship.maxHp, ship.hp + 1000)`。只写字段、不制造真实伤害事件（走 `Damage()` 会弹伤害数字、抖屏、重算浮力）；HP 条每 0.03 秒自动跟随。
- **备弹**：原版只有两种东西真有弹药量——导弹（`LauncherTube.missileCount`）与深弹（`DepthChargeLauncher.MagazineRounds`，私有 setter，用 `AccessTools.PropertySetter` 反射写入）。每 600 秒各补 10% 容量（容量按首次观测到的最大值记录）；玩家舰补完导弹后会重建导弹面板（`UI_MissilePanel.InitializeMissilePanel`），否则发射后销毁的按钮图标不会长回来。
- **补飞机**：`sparePlaneCount` 是派生值（`CountStorage` 只数 `transform.position.y > 0` 的真实飞机），所以补的是实体：从 `aircraftTypeStorage` 里取同机种模板 `Instantiate` → 改名 → `isAlive = true; isRecycled/inHangar/inSquadron = false` → 放在模板上方 6m（保证 y > 0）→ 加回 storage → `RecalculateSquadronSparePlanes()` 并把该队 `resupplyTime = 0`。每艘船每分钟最多 1 架。

### 37.5 其它

- 悬停信息面板补丁（`ClonePartInfoNullSafePatch`）：原版 `UI_PartInfoPanel.InitializePanel` 非 mod 分支一律 `Resources.Load<GameObject>("Parts/" + id)`，克隆件没有这个资源 → `SetPartData(null)` 空引用，鼠标悬停 0.5 秒就报一次。补丁只做「part 为空就跳过 SetPartData」。
- 所有行为日志统一前缀 `[补给]`，进战/放置后按需回传即可定位。
- 舰炮 / 防空炮 / 近防炮 / 鱼雷在原版**没有弹药字段**（只有 `isLoading/loadingTime` 装填状态），要按拟合表做备弹必须自己维护计数器（后续任务）。## 38. 雷达清单导出 / 侦察机视野 / 弹药量（备弹）

### 38.1 雷达 ID 与名字导出
- 产物：`<旧项目根>\data\radar_list.csv`（UTF-8 带 BOM，Excel 直接打开），共 **68 条**雷达（含测距仪、搜索雷达、火控雷达）。
- 列：`id`、`中文名`、`英文名`、`百科匹配`（来自 `_part_index.txt` 的 radar 分类）、`配置role`、`配置rangeAA(m)`、`配置rangeAS(m)`（来自 `radars.txt` 里已有的条目，没有就是空）。
- 生成方式：读 `<游戏>\BepInEx\config\NavalSuite\_part_index.txt` 里 `| radar |` 的行 + `radars.txt` 的 `id.role / rangeAA / rangeAS`，按 id 数字排序。

### 38.2 侦察机视野：非直升机 32km / 直升机 185km
- `radars.txt` 现在有：
  ```
  global.aircraftVisionCapMeters = 185000      # 飞机视野上限（必须 >= 185000，否则 185km 会被收口）
  squadron.Reconnaissance.visionMeters = 32000   # 侦察机（非直升机）32km
  squadron.Reconnaissance.heliVisionMeters = 185000  # 侦察直升机 185km
  global.heliAircraftIds = 217,690,692,879,1005,1323
  ```
- 判定顺序（`navalsuite\Modules\Radar\RadarModule.cs`）：
  1. 中队里有直升机 → 用 `squadron.<机种>.heliVisionMeters`（只对配置过的机种生效，目前是 Reconnaissance）。
  2. 否则用 `squadron.<机种>.visionMeters`。
  3. 最后统一被 `global.aircraftVisionCapMeters` 收口（所以上限必须 >= 185000）。
- 直升机识别：先查 `global.heliAircraftIds`（上面那 6 个 ID：SH-2、Ka-27、直-9C、SA321、CH-53K、「黄蜂」），再按零件翻译名兜底（含「直升」或 `Helicopter` 就算）。判定结果按 ID 缓存，不会每帧查翻译。
- 视野同时作用于**对空/对海**两个传感器（`Vision.Rebuild` 里飞机传感器本来就 air = surface = vision）。
- 注意：视野按中队**当前在编**的飞机判定（`Squadron.planeList`）。停在机库没出击的侦察机中队按 32km，直升机中队出击后才是 185km。

### 38.3 弹药量（备弹）系统 —— 新增 `Modules\Weapons\AmmoMagazine.cs`
- 背景：原版舰炮/防空炮/近防炮/鱼雷**没有弹药字段**（只有导弹 `LauncherTube.missileCount`、深弹 `DepthChargeLauncher.MagazineRounds` 有），所以这套是插件自己加的计数器。
- 容量拟合（硬编码，不写配置表）：`N = N0 × (D/D0)^a × (R/R0)^b`，`D`=口径(mm)，`R`=射速(发/分)：

  | 类型 | N0 | D0 | R0 | a | b | 下限 | 上限 |
  |---|---|---|---|---|---|---|---|
  | 中口径舰炮 | 120 | 127 | 40 | -1.0 | 0.25 | 8 | 4000 |
  | 传统防空炮 | 500 | 35 | 1100 | -0.3 | 0.7 | 20 | 20000 |
  | 近防炮 | 2560 | 30 | 11000 | 0.0 | 0.9 | 100 | 40000 |
  | 重型鱼雷 | 20 | 533 | 1 | -0.5 | 0.0 | 2 | 400 |

- 分类规则：
  - `Weapon_Turrent`：`reloadTime <= 0.2` 按**近防炮**，否则按**舰炮**（射速 = 60/reloadTime）。
  - `Weapon_AntiAirGun`：`isCIWS == true` 按**近防炮**，否则按**传统防空炮**（射速 = rpm）。
  - `Weapon_Torpedo`：射速 = 60/loadTime。
- 消耗点：
  - 舰炮：`Weapon_Turrent.CanFire` 的 Prefix 里，打空直接返回 `false`（任何 AI/玩家路径都开不了火）；`Fire` 成功后（返回 1）扣 1 发。
  - 鱼雷：`Weapon_Torpedo.Fire` Prefix 打空返回 0（相当于没发），成功后扣 1 发。
  - 防空炮/近防炮：`Weapon_AntiAirGun.DamageTarget` 是每帧持续伤害，所以按 `rpm/60 × Time.deltaTime` 折算成小数，攒够 1 发扣 1 发；打空后跳过这帧伤害。
- 回补：只由供应舰光环回补（2995~2997 每 10 分钟给 5km 内友军回 10%）→ `SupplyAura.RestoreAmmo` 里调 `AmmoMagazine.RefillShip(ship, 0.10f)`，按每门武器容量的 10% 向上取整补。
- 开关：`world.txt` 的 `global.ammoMagazineEnabled`（默认 1；改 0 回到原版无限弹药，F5 重载生效）。
- 日志：`[弹药] 弹药量系统：开`、`[弹药] <武器> 打空了（N 发）`、`[弹药] <武器> 没有备弹了，停止开火…`、`[补给] <舰> 备弹恢复：导弹管 a 个、深弹 b 个、火炮/鱼雷 c 门`。
- 诊断：`AmmoMagazine.Describe(ship)` 可以打印「武器 N 门，打空 M 门」，需要排查时在 `Suite` 里挂一下即可。

### 38.4 进游戏验证清单
1. 选一艘带侦察机的航母，放出侦察机：普通侦察机 32km，直升机（SH-2/Ka-27/直-9C/SA321/CH-53K/黄蜂）185km（看雷达小地图边缘/锁定距离）。
2. 打一会儿舰炮/防空炮/鱼雷，日志应出现 `[弹药] … 打空了`，之后那门炮不再开火。
3. 把供应舰（2995/2996/2997）开到 5km 内等 10 分钟，日志出现 `[补给] … 备弹恢复：… 火炮/鱼雷 N 门`。
4. 想回到原版无限弹药：`world.txt` 里 `global.ammoMagazineEnabled = 0`，按 F5。

---

## 三十九、攻击半径语义修正 / 克隆件图标 / 防空导弹清单 / 仓库新数值行（m08194）

### 39.1 「改了攻击半径，半径消失、不能攻击」

根因（`Aircraft_Rts.attackRadius` 的语义一直被表头误导）：

- `ilspy\Aircraft_Rts.cs:132 public float attackRadius = 1000f;` 的单位是**引擎单位**（1 单位 = 2 米，默认 2000 m），不是米。
  判据：同一循环 `Squadron.cs:674/685` 把 `torDeployDistance`/`torRange` 都 `/ Game.DISTANCE_RATIO`，唯独 `:658/:669` 的 `attackRadius` 不除。
- 它不是「射程」，而是**最小接战距离**：`Squadron.cs:1836 IsInAttackRadius` 判的是「目标距离 &lt; 半径」，
  为真时 `:1841-1851 StartAutoAttack` 直接 `ShowMessage("Minimum Range")` 并 `return false`；
  `GetAutoAttackMoveTarget` 则让中队停在 `target + -aimDir * AttackRadius`（所以半径越大＝在越远处开火）。
- 旧代码 `AircraftTypeConfig.cs:201` 把表里写的「米」直接塞进这个引擎单位字段且没有钳制：
  `3003.attackRadius = 6000` 变成 6000 引擎单位 = **12 km 内所有目标都不能攻击**；
  同时 `UI_SquadronAim.cs:415-418` 在 `inAttackRadius == true` 时把 `attackShape`/`arrow` 藏起来、
  `outerCircle.Radius` 12 km 早就跑出屏幕 → 观感就是「半径消失、不能攻击」。
- 战斗机还有第二个坑：扫射终点 `Squadron.cs:1360`
  `num = strafeLength - (AttackRadius - strafeDeployDistance) - strafeLength/3`，
  半径大于 `strafeDeployDistance + 2/3*strafeRange` 时终点落到目标前面 1 km 多，等于扫不到人。

修法（全部已写进插件）：

1. `navalsuite\Modules\AirPlus\AircraftTypeConfig.cs` 的 `ApplyScope`：`attackRadius` 按**米**读入后
   `÷ Game.DISTANCE_RATIO` 换成引擎单位；`ApplyScope` 末尾新增 `ClampAttackRadius(ac)`：
   下限 25（50 m）、上限 12000（24 km），战斗机再按 `strafeDeployDistance + strafeRange*2/3` 封顶；
   钳制发生时打一条 `[AirPlus] <件名> 攻击半径（最小接战距离）A → B 引擎单位 = N m（钳制区间 …）`。
2. `navalsuite\Modules\Radar\RadarModule.cs` 的 `ApplySquadron`：一律从 `sq.OriginalStats.AttackRadius` 起算
   （旧写法在 `BuffedStats` 上反复 `*= mul`，F5 热重载两次 mul=0.5 就只剩 1/4，最后变 0），
   末尾 `Mathf.Clamp(radius, 25f, 12000f)`。
3. `navalsuite\Modules\AirPlus\AircraftCloneService.cs` 远程轰炸机的
   `ac.attackRadius = AirPlusSettings.RemoteAttackRadius` 外包一层 `Mathf.Clamp(..., 25f, 12000f)`
   （这个值本来就是引擎单位，不能再除 2）。
4. 配置表头同步改口径：`navalsuite\Core\Tables.cs` 与
   `<旧项目根>\BepInEx\config\NavalSuite\aircraft.txt`（备份 `.bak_atkradius`）里
   `# attackRadius  攻击半径（米）` → `# attackRadius  最小接战距离（米）：目标进到这个距离以内不能攻击；改大=在更远处开火（原版字段是引擎单位，1=2 米，插件自动换算并钳制）`。
   现有 `3003.attackRadius = 6000` 现在等于 6 km 接战距离（引擎 3000，未触发钳制）。

### 39.2 克隆件显示克隆来源零件的图标

原版图标没有注册表，全是约定路径 `Resources.Load<Sprite>("Images/" + 零件ID)`（mod 件是 AB 里 `"p"+id`），
`PartAttribute` 里也没有 icon 字段，克隆件 ID（2993~3004）在资源里不存在 → 列表是通用占位图、大图/选择界面空白、名字空。

新增 `navalsuite\Modules\AirPlus\CloneIconPatch.cs`：

- `CloneSourceMap`：按 `AirPlusModule.Aircraft` 的 `cloneOf` / `cloneFrom`（补给船 2993~3000 走 `SupplyAura.Defs` 硬编码表）
  解析来源 ID，缓存在 `Dictionary`（含 null 负缓存）；名字用 `TranslationEngine.Instance.Trans["n"+srcId]` +「（克隆）」。
- 三个 Postfix：
  - `UI_PartButton.Bind` → 船坞零件仓库格子 `thumbnail.sprite`（`ilspy\UI_PartButton.cs:140` 之后覆写），
    顺带把空的 `info.partName` 补上（拖拽残影用 `thumbnail.sprite`，自动一致）；
  - `UI_InventoryPanel.LoadPartInfo` → 右侧大图 `partThumbnail`（原版 `:1001` 没有 null 兜底）；
  - `UI_PartInfo.Init` → 原生零件选择界面的 `ThumbnailImage` / `Name`（原版 `:37` 无兜底）。
- 悬停浮窗 `UI_PartInfoPanel` **按需求保持原样**（只显示 id），没有改动。

### 39.3 防空导弹零件列表

导出 `<旧项目根>\data\aa_missile_list.csv`（UTF-8+BOM，16 条 `sam` 类零件），列：
`id, 中文名, 英文名, 型号, 弹头, 射程(km), 速度(m/s), 速度(马赫), 伤害, 过载(G), 拦截率(%), 爆炸半径(m), 弹径(mm), 配置射程(km), 配置速度(m/s), 配置伤害`。

- 数据源：`_part_index.txt` 的 `| sam |` 行 + `_part_defaults.txt` 的 `part.<id>.*` + `weapons.txt` 覆盖值（当前没有 sam 覆盖行，配置列全空）。
- `warheadType` 在 `_part_defaults.txt` 里不存在（由模组加载时从数据表写进组件），所以「弹头」列留空，可一律按 AA 理解。
- 示例：274 M-11 风暴 30km/800、276 ESSM 50km/900、284 HHQ-9 120km/1200、290 SM-6 130km/1000。

### 39.4 船坞零件仓库显示插件新增数值

新增 `navalsuite\Modules\AirPlus\PartExtraInfo.cs`，往**原版属性行列表**里追加（不改悬停浮窗）：

| 行 | 来源 | 适用零件 |
|---|---|---|
| 克隆自 | `aircraft.txt` 的 cloneOf/cloneFrom、`SupplyAura.Defs` | 克隆件 2993~3004 |
| 雷达对空 / 雷达对海 | `radars.txt` 里按零件 ID 配的 `rangeAA` / `rangeAS` | 配过雷达的零件 |
| 最小接战距离 | `Aircraft_Rts.attackRadius × Game.DISTANCE_RATIO` | 飞机 |
| 机种 | `Aircraft_Rts.aircraftType` | 飞机 |
| 机型 / 侦察视野 / 视野上限 | `RadarModule.IsHelicopterId`、`RadarModule.ConfiguredVision`、`AircraftVisionCap` | 飞机（视野按机种配置） |
| 备弹 | `AmmoMagazine.CapacityOfPublic(component)` | 舰炮 / 防空炮 / 近防炮 / 鱼雷 |

两个挂载点：
- `UI_InventoryPanel.LoadPartProperties(GameObject)` Postfix → **船坞零件仓库右侧详情**（`propertyContent` + `partPropertyImage`，原版在这里逐条 `AddPartProperty`）；
- `UI_PartInfo.Init(PartAttribute)` Postfix → 科技树 / 战役的零件选择界面（`PropertyParent` + `PropertyPrefab`）。
- 追加出来的行 GameObject 名统一 `NavalSuiteExtra`，下次刷新先删旧行，不会重复堆积。
- `RadarModule` 为此新增 `public static float ConfiguredVision(string squadronTypeName, bool helicopter)`。

### 39.5 部署与验证

- `NavalSuite.dll` **230912 字节**（`files=50 refs=203 errors=0 warnings=7`），已部署到 `<旧项目根>\BepInEx\plugins\NavalSuite.dll`（22:08）。
- 验证点：
  1. 船坞零件仓库里克隆件（如 3003/3004/2998）有图标、名字带「（克隆）」，右侧详情多出「克隆自 / 最小接战距离 / 侦察视野 / 备弹」等行；
  2. 战斗里放中队攻击：`3003.attackRadius = 6000` 现在应该在 6 km 左右开火（不再提示 Minimum Range、瞄准圈/箭头正常显示）；
  3. 日志出现 `[AirPlus] <件名> 攻击半径（最小接战距离）… 引擎单位 = … m` 说明做了钳制；没出现说明配置值在安全区间；
  4. 防空导弹清单：`<旧项目根>\data\aa_missile_list.csv`。


## 四十、船坞「框选多件后 Delete / X 批量删除」（2026-11-04）

### 40.1 需求

船坞（Dock）里框选/多选零件后，按 Delete 或 X 把选中的零件一次性删掉（用户 m08542）。用户明确：原版 Delete 与 X 都承担删除，所以框选后按任一键即可。

### 40.2 调查结论

- **框选是上一轮就有的**：`ilspy\BuilderMultiTools.cs` 的 `HandleMarquee`（:515）/ `SelectInRect`（:592）/ `Builder_Camera.SelectMany`（:1943），挂载点是 `Builder_Camera.Update()` 的 `:766 BuilderMultiTools.Tick(this)` 与 `OnGUI` 的 `:803 BuilderMultiTools.DrawGUI(this)`。本次不需要新写矩形选择。
- **真正缺的是删除**：`Builder_Camera.KeyUpdate()` 的 `NAGameAction.DeletePart` 分支只删「当前主选那一个」（`DeletePart(selectedObject)`），多选里其余零件纹丝不动。
- **隐藏 bug**：`ilspy\ZigEditor\EditorObjectSelection.cs` 的 `Update()` 一开头（:399）就抢 `KeyCode.Delete`（`_deleteSelectionShortcut`，:44-50），走 `DeleteSelectedObjectsAction.Execute()` 只做 `SetActive(value: false)` + `OnDeleted()` —— 不删真零件、不改存档、不刷新船重。而框选收尾的 `Builder_Camera.ConfirmMultiSelection()`（:4704-4711）会把整批零件塞进这个编辑器选择器，所以**以前框选后按 Delete 是「视觉消失、读档又回来」**（X 键不被它抢，只删主选那一个）。
- X 与 Delete 在按键设置里是**同一个动作** `NAGameAction.DeletePart`：`ilspy\Zig.Keybinding\KeybindManager.cs:1407-1410`（主键 X、副键 Delete），所以只判一次 `GetKeyPressed` 即可覆盖两键，且玩家改键也自动跟随。

### 40.3 实现（都在游戏侧 ilspy，随 Assembly-CSharp.dll 发布）

1. `ilspy\Builder_Camera.cs` 的 `KeyUpdate()` 删除分支最前面加：

```csharp
else if (KeybindManager.GetKeyPressed(NAGameAction.DeletePart))
{
    if (BuilderMultiTools.TryDeleteSelection(this)) { /* 框选多件：已批量删除 */ }
    else if (buildMode == BuildMode.Add) { ...原逻辑... }
    else if (selectedObject != null) { DeletePart(selectedObject); ... }
}
```

放在这里而不是 `Tick()` 里，是因为 `Update()` 的调用顺序是 `:764 KeyUpdate()` → `:765 BuilderUpdate()` → `:766 Tick()`：在 Tick 里轮询时原版已经先删了一件并 `DeselectPart()` 清空选择。

2. `ilspy\BuilderMultiTools.cs` 新增：

- `CollectSelection(Builder_Camera)`：只收集**船根的直接子物体**（`transform.parent == bc.parent`）、`activeInHierarchy`、带 `PartAttribute` 的零件并去重；`MirrorMode` 时把 `PartAttribute.MirroredPart` 一并补进来（`RemovePartCommand.Mirror()` 返回 null，批量路径不会自动带镜像）。
- `DeleteSelectedParts(Builder_Camera)`：先 `bc.DeselectPart()` 还原高亮材质、`bc.CleanupDeletePreviewState()` 清删除预览，再 `RemovePartCommand.WithMultiple(list).Execute(true)`（**整批只占一条 Undo**），随后播 `Audios/Remove`、`bc.RefreshShipInfo()`、`DockBatcher.Reset()`（防合批残影）、`EventManager.TriggerEvent("DeletePart")`。守卫：`parent.childCount <= 1` 拒绝并提示 `You can't delete the last part!`；超出时只删到剩 1 件。
- `TryDeleteSelection(Builder_Camera)`：Add/Delete 模式下不抢键；选中少于 2 件交回原版单删。
- 多选工具面板「当前选中：N 个零件」下面加「删除选中的 N 个零件（X / Delete）」按钮（IMGUI，按键被改绑时也能用）。

3. `ilspy\Builder_Camera.cs` 新增 `public void CleanupDeletePreviewState()`：清 `deletePreviewObject` 与 `continousDeleteObjectList` 的删除预览材质，避免批量删除后残留红色预览或指向已删零件。

4. `ilspy\ZigEditor\EditorObjectSelection.cs`：Delete 快捷键加 `&& !IsDockBuilderActive()` 守卫（船坞里存在 `Builder_Camera.instance` 且 `parent != null` 时让位给 `Builder_Camera`），避免它先把零件 `SetActive(false)` 造成「视觉消失但没真删」。

### 40.4 行为说明

- 框选：Select 模式左键拖矩形（Ctrl 追加），空白处起拖；只选顶层父件，子零件随父件一起删（避免存档里 `parentId` 指向不存在的父件）。
- 删除：框选 ≥2 件后按 X 或 Delete → 一次删光、一条撤销（Ctrl+Z 整批回来）、音效/船重/机库/浮力一起刷新。
- 单件时行为与改前完全一致（原版单删）。
- 批量上限沿用框选的 `MaxBatchSelect = 300`。

### 40.5 部署与验证

- `acsharp_out` 的 `csc @build.rsp` 编译 `errors=0`，`Assembly-CSharp.dll` **4333056 字节**（11/4 22:36:10），已部署到 `<旧项目根>\NavalArt_Data\Managed\Assembly-CSharp.dll`；旧文件备份 `Assembly-CSharp.dll.pre_batchdel.bak`（4331008 字节）。
- 插件本轮未改：`NavalSuite.dll` 仍为 230912 字节。
- DLL 校验：ASCII 扫到 `TryDeleteSelection` / `DeleteSelectedParts` / `CollectSelection` / `CleanupDeletePreviewState` / `IsDockBuilderActive`；UTF-16(offset=1) 扫到 `删除选中的 ` / `已批量删除 ` / `批量删除：`。
- 验证点：
  1. 船坞 Select 模式框选 3~10 个零件 → 面板显示「当前选中：N 个零件」→ 按 X 或 Delete → 一次全删、有删除音、船重立刻下降；
  2. Ctrl+Z 一整批恢复原位（只占一条撤销）；
  3. 只剩 1 件零件时按删除 → 提示 `You can't delete the last part!`；
  4. 多选工具面板上的「删除选中的 N 个零件」按钮同样可用；
  5. 若日志出现 `[MultiTools] 批量删除失败` / `批量删除前…失败`，把整行发来。

## 四十一、倒角模具（零件 2992）：在船体实心块上挖空腔 / 切角

需求来源：m08671（"添加一个零件，专门为id=0倒角(如果允许id=-1,不允许则2992"）、m08694（"指id为0的零件,一个顶点编辑块"）、m08716（"id=0也就是顶点编辑船体701,它在被编辑后变成0"）、m08930（给出了三档算法）。

### 41.1 零件与交互

- 新零件 **2992「倒角模具」**（Cavity Mold）：克隆自顶点编辑船体 `Parts/701`，保留 `VertexEditHull` 组件，`cubeClass = Hull`，可在船坞零件库里搜到，图标/名字复用 701（`CloneSourceMap.Note("2992","701")`）。
- 用法：把 2992 拖到船坞里，进入它的**顶点编辑模式**（原生右侧面板），用顶点编辑面板把 8 个顶点拖成想挖掉的体积（模具本身不参与船体，只是"刀具"）→ 右侧那排按钮里会多出一个**「切下」**按钮（只在当前编辑的是 2992 模具时显示）→ 点一下，插件把它与所有相交的船体块做**精确凸差集**，把每个受影响块拆成若干原生顶点编辑块，然后删掉模具。左下角的浮窗按钮（选中模具时出现）保留作兜底，功能相同。
- 关闭/重启后：拆出来的块都是普通 701 顶点编辑块，能继续拖顶点、等比切分、存档、被其它工具识别。

### 41.2 算法（与需求的对应关系）

用户给的三档算法（简单：扩展模具面把被覆盖船体切成小立方体再删；中等：给切去部分外接立方体→拆成 5/6 立方体→再拆三棱锥 + 斜切三棱锥；复杂：外接立方体后按被切棱与体心面分割）本质是**体素/小方块分割**思路，好处是能用原生 8 顶点块表达，坏处是有阶梯误差。

本实现把它做成**连续版（精确解）**，不产生阶梯误差，但结果仍然是原生 8 顶点块：

1. 船体块 = 凸多面体（8 顶点，面拓扑固定：f1=(A,B,D,C)、f2=(I,II,IV,III)、f3=(B,D,IV,II)、f4=(I,A,C,III)、f5=(B,A,I,II)、f6=(C,D,IV,III)，竖棱 A-I、B-II、D-IV、C-III）。
2. 模具也是凸多面体（6 个半空间）。对模具的每一刀：`片 = 当前剩余 ∩ 该平面外侧`，`当前剩余 = 当前剩余 ∩ 该平面内侧`——这就是"按模具的面把被覆盖的船体切开"的连续形式，切出来的每一片天然是"大小不同的方块/棱柱"，不需要先做体素化。
3. 每片求「顶点 + 面」后映射回原生块：6 个四边面 → 六面体；2 个三角面 + 3 个四边面 → **三棱柱**（C=D、III=IV 退化表示）；4 个三角面 → **四面体 / 三棱锥**（C=D 且 I=II=III=IV）；1 个四边面 + 4 个三角面 → **四棱锥**（I=II=III=IV）。退化表示只是让两个槽位重合，渲染/存档/顶点编辑都正常。
4. 顶点数 > 8（例如斜切一个角得到 10 顶点的凸块）时，先尝试映射成上面四种之一；不行才从顶点 0 扇形四面体化成若干三棱锥——用户说的"中等难度=一个三棱锥 + 一个斜切三棱锥"，在精确解里会直接得到若干四面体块，体积与形状完全等价。
5. 与"5/6 立方体再分割"的对应：模具角点与被切船体块的相对位置决定切片数量；外接立方体那一步在连续解里被"模具的面本身就是切面"取代，所以不需要显式构造外接盒。

离线验证（`geom_test`，用 Unity 桩工程跑同一份 `ConvexGeom.cs`，全部通过）：

- 10³ 立方体内部挖 2×2×2 腔 → **6 块**（200/200/120/120/72/72，合计 784 = 1000-216）；
- 挖角上 5×5×5 立方体 → **3 块**（500/250/125 = 875）；
- 整层贯穿切 2 厚 → **2 块**（400/400）；
- 斜切一角四面体 → 5 个四面体块，合计 833.33 = 1000 - 1000/6；
- 切一半（斜平面）→ **1 个三棱柱块**（500）；
- 模具完全包住船体块 → 整块删除；模具与船体不相交 → 原块原样返回（调用方跳过）。

### 41.3 代码位置

- `navalsuite/Modules/Builder/ConvexGeom.cs`：几何库（半空间、顶点/面提取、四种原生块映射、凸差集分解、体积/有向体积）。
- `navalsuite/Modules/Builder/CavityCut.cs`：零件注册（每 5 秒自愈重注册 + `EnsureVanillaPartsCached` Postfix 即时注册）、左下角 IMGUI 面板与「切下」按钮、`Cut()` 的整批命令（`RemovePartCommand` 旧块 + `AddPartCommand` 新块 + `RemovePartCommand` 模具，一次 `Execute(true)` 只占一条撤销）、启动自检日志 `[倒角] 几何自检通过/失败`。
- 游戏侧三处小补丁：`ilspy/Builder_Camera.cs` 存档分支接受 `"2992"` 写 `<vertexData>`；`ilspy/Builder_Camera.cs:1794` 体积缩放白名单加 `"2992"`；`ilspy/UI_ModifyPanel.cs` 的 `case "701":` 并入 `"2992"`（打开顶点编辑面板）。
- 本地化：`NavalArt_Data/Localization/parts.csv` 追加 `n2992,倒角模具,Cavity Mold`（备份 `parts.csv.bak_cavity`）。

### 41.4 限制与注意

- 目标船体块必须是**凸**的（原版顶点编辑块基本都凸）；凹块（被拖成凹形）不做差集，日志会提示跳过。
- 只处理与模具同一个父节点、且是激活状态的顶点编辑块；自定义组合件（`CustomPart`）内的块不处理。
- 单次最多 400 个目标块 / 600 个结果块，超出会跳过并提示；模具本身始终会被删除。
- 模具体积必须满足顶点编辑块的基本要求（8 个顶点不能退化到体积为 0），否则切出来的东西是空的。
- 拆出来的新块沿用原块的材质/颜色/甲板类型/装甲厚度，名字一律改成 `701`（存档按 `<vertexData>` 读，和原版完全一致）。

### 41.5 部署与验证

- `NavalSuite.dll` **252928 字节**（`<旧项目根>\BepInEx\plugins\NavalSuite.dll`，上一版 250368 备份为 `NavalSuite.dll.pre_panelbtn.bak`，更早的 `NavalSuite.dll.pre_cavity.bak`）；`Assembly-CSharp.dll` **4333056 字节**（旧版备份 `Assembly-CSharp.dll.pre_cavity.bak`）。
- 进游戏后看 BepInEx 日志应有：`[倒角] 模具模块已加载`、`[倒角] 已注册模具零件 2992（源 701，船体类，可顶点编辑）`、`[倒角] 几何自检通过：内部空腔… 切角(立方体)… 斜切一角… 不相交…`、`[倒角] 已在顶点编辑面板加入「切下」按钮（选中 2992 模具时显示）`。
- 船坞验证：零件库搜「倒角模具」→ 放到船体上 → 选中它进入顶点编辑模式 → 右侧按钮排里点「切下」→ 原船体被切开、模具消失；Ctrl+Z 一次整批还原；存档/读档后切口保留。

### 41.6 更正：只切 701，按钮搬到原生面板（m09257）

- 用户指出 **id=0 与 id=701 是两个不同零件**：id=0 是可调节船体（`AdjustableHull`，参数化），id=701 才是顶点编辑船体（`VertexEditHull`，可拖 8 个顶点）。本功能的作用对象始终是 **701 顶点编辑块**，id=0 的 `AdjustableHull` 不参与差集（代码只收集 `VertexEditHull` 组件，id=0 上根本没有这个组件，天然不会被切）。
- 用户反馈「没找到倒角按键」（之前只有左下角自绘浮窗）→ 现在改成在**原生顶点编辑面板**（右侧那排按钮）里克隆一个按钮：`[HarmonyPatch(typeof(UI_VertexEditHullControlPanel), "InitializeVertexEditHullPanel")]` Postfix 里复制原生 `SplitAxisButton` 按钮模板、改名 `NavalSuiteCavityCutButton`、文字改「切下」、位置在模板下方 44 像素；只有当前编辑的块是 2992 模具时才 `SetActive(true)`。左下浮窗按钮保留兜底。


---

## 四十二、倒角触发方式修正 + 0 号可调节船体块转 701（0→701）

### 42.1 用户反馈与真因

- 用户两次反馈「切割没有作用」。查日志（19:07 那次会话）只有自检/加载/注册三行 [倒角]，**没有点击日志、没有按钮显示日志**：
  - 「切下」按钮原来只加在**顶点编辑面板**（UI_VertexEditHullControlPanel）里，而那个面板必须先选中零件、再点修改面板里的「编辑」进入顶点编辑模式才会出现 —— 用户找不到。
  - 更要紧的是：用户测试的船全是 **0 号可调节块**（k.na 统计 id0=169、id701=0），而切割只处理 701 顶点编辑块，所以就算点到按钮，也会因为「没有目标」而什么都不发生。
- 结论：**先把 0 号块转成 701，再切**；同时把按钮放到「选中零件就会出现」的位置。

### 42.2 触发方式（三种，任选）

1. **修改面板按钮**：选中 2992 倒角模具后，右侧修改面板里直接多一个「切下（挖掉模具）」按钮（UI_ModifyPanel.AddInfoForVertexEditHull Postfix，不用进入顶点编辑模式）。
2. **左下浮窗**：船坞里常驻一个小窗「船体倒角 / 0→701」，选中模具时有「切下」，任何时候都有「0→701 转换」按钮。
3. **热键**（需按住 Ctrl，配置项在 BepInEx\config\yourname.navalsuite.cfg 的 [建造] 段）：
   - Ctrl+B = 0→701 转换（转701按键，默认 B）
   - Ctrl+G = 切下（切下按键，默认 G）

### 42.3 0→701 转换算法（
avalsuite\Modules\Builder\ConvertHulls.cs）

- **目标**：有选中的 0 号块就只转选中的；选中的不是 0 号块（或没选中）时转全船所有 0 号块。
- **单块近似**：取 MeshFilter.sharedMesh.bounds（0 号块的椭圆管网格包围盒）→ 8 个角点，按槽位顺序 A,B,C,D 在 +z 面、I,II,III,IV 在 -z 面，用 c.parent.InverseTransformPoint(...) 换到船体父节点空间。
- **去重叠**：按顺序处理，每个新方块依次减去**已经生成的所有块**（ConvexGeom.SubtractBlocks，凸差集），差集结果再 ConvexGeom.Decompose 成若干 8 顶点块（六面体/三棱柱/四面体，退化面用重复顶点表示）。
  - 被前一刀整块覆盖 → 该源块直接删除、不再生成。
  - 单个源块被切碎超过 24 片 → 按体积保留最大的 24 片（「尽可能」去重叠）。
  - 整批超过 800 块 → 停止转换、提交已生成的部分并提示。
  - 快退：先做 AABB 相交判断，不相交的块不调用差集。
- **建块**：Resources.Load<GameObject>("Parts/701") 实例化 → 父节点 c.parent、局部位置/旋转/缩放归零 → 材质/颜色/甲板类型/装甲拷自源 0 号块 → ertexList = 8 角点 → ChangeSymmetryMode(None) → ReAssignListToCube → RebuildMesh → RePositionHullToCenter。
- **一次撤销**：RemovePartCommand(所有源 0 号块) + AddPartCommand(所有新 701 块) 走 UndoRedoExtensions.Execute(IEnumerable<IBuildCommand>, true)，Ctrl+Z 可整批还原。
- 代价：0 号块的椭圆/曲率外形会变成方盒（这是 8 顶点块的表达能力上限）。

### 42.4 文件与部署

- 新增 
avalsuite\Modules\Builder\ConvertHulls.cs。
- 
avalsuite\Modules\Builder\CavityCut.cs：新增 CutHotkey()、FindMold()、AddModifyPanelButton()、ModifyPanelCavityButtonPatch（UI_ModifyPanel.AddInfoForVertexEditHull Postfix）；DrawGui() 改为常驻浮窗（同时显示「切下」与「0→701」）。
- 
avalsuite\Core\Suite.cs：新增配置 [建造] 0转701按键 = B、[建造] 切下按键 = G，Update() 里新增 Ctrl+B / Ctrl+G 热键分支（Builder_Camera.instance != null 时生效）。
- 部署：NavalSuite.dll 263168 字节（19:19:23）。

### 42.5 验证步骤

1. 重启游戏 → 进船坞读一个只有 0 号块的旧图纸。
2. 按 Ctrl+B（或点左下浮窗「0→701」）：控制台应出现 [转换] 0→701 完成：转换 N 个 0 号块，生成 M 个 701 块…，日志同样一行。
3. 选一个 701 块，右侧修改面板应出现「编辑」「顶点 UI」「刷新数据」「数值吸附」等按钮 —— 说明它们已经是顶点编辑块。
4. 从零件库放一个 2992「倒角模具」，摆进船体内部；选中它，左侧浮窗/右侧修改面板都会出现「切下」。
5. 点「切下」（或 Ctrl+G）：日志 [倒角] 点击「切下」… → [倒角] 切下完成：影响 …；船体被挖出空腔，块数变多。
6. Ctrl+Z 检查整批撤销是否一步回退。
## 四十三、回退：去掉 0→701 转换与额外面板，只保留原生修改面板的「切下」

### 43.1 用户决定（m09569）
- 0→701 转换"并不好用"，整份功能删除。
- 左下角常驻浮窗与 `OnGUI` 全部删除，不再有任何插件自绘面板。
- 触发方式只保留：选中 2992「倒角模具」后，游戏原生「修改」面板里出现「切下（挖掉模具）」。

### 43.2 删除清单
- `navalsuite/Modules/Builder/ConvertHulls.cs`：整份删除（0→701 转换、去重叠、Ctrl+B 热键）。
- `navalsuite/Modules/Builder/CavityCut.cs`：删除 `DrawGui`/`FormatSize`/`CutHotkey`/`FindMold`/`OnPanelInit`/`RefreshNativeButton`/`EnsureNativeButton`/`FindButtonTemplate`/`CavityPanelButtonPatch`/`_nativeButton/_nativePanel/_nativeButtonOwner/_nativeShown`/`_titleStyle/_hintStyle`。
- `navalsuite/Core/Suite.cs`：删除 `ConvertHullKey`/`CavityCutKey` 配置项、Ctrl+B/Ctrl+G 热键块、`_lastBuildKeyAt`、`OnGUI()`。

### 43.3 保留的触发链路
`UI_ModifyPanel.AddInfoForVertexEditHull()` 的 HarmonyPostfix（`ModifyPanelCavityButtonPatch`）→ `CavityCut.AddModifyPanelButton(panel)`：只在 `panel.vertexEditHull` 的 `PartAttribute.Id == "2992"` 时，往 `panel.content` 克隆一个原生 `Image_Button`，文字「切下（挖掉模具）」，`onClick` 指向 `CavityCut.CutFromPanel()`。

### 43.4 部署
`NavalSuite.dll` 252416 字节（11/05 19:28:44）。文件内已无 `ConvertHulls`/`DrawGui`/`CutHotkey`/`FindMold`/`OnPanelInit`/`EnsureNativeButton`/`CavityPanelButtonPatch`，仍有 `AddModifyPanelButton`/`ModifyPanelCavityButtonPatch`/`CutFromPanel` 与中文「切下（挖掉模具）」。

### 43.5 验证
1. 进船坞选中 2992 倒角模具，右侧原生修改面板应直接出现「切下（挖掉模具）」；
2. 点它，日志出现 `[倒角] 点击「切下」：模具=… 模具ID=2992 …`，随后 `[倒角] 切下完成：…`；
3. 顶点编辑面板、左下角、热键都不再有任何插件按钮（这是本轮要求的形态）。
## 四十四、修「船坞零件仓库操作被不断刷新回退」

### 44.1 现象与取证
- 现象：在船坞零件仓库里点分类/选零件，界面反复重置。
- 日志 `<旧项目根>\BepInEx\LogOutput.log`（1798 行）：`[AirPlus] 已刷新码头零件库…` **180 次**、`[AirPlus] 鱼雷机 3004 鱼雷已改写…` **1464 次**，`已克隆机型` 只有 4 次 → 克隆没重跑，但「刷新零件库」被反复置位。

### 44.2 根因：注册 ↔ 刷新 的自激循环
1. `UI_InventoryPanel.InitVanillaParts()` 每次初始化仓库都会调用 `Mod_Manager.EnsureVanillaPartsCached()`（`ilspy\UI_InventoryPanel.cs:388`）。
2. 我们的 `CavityPartsCachedPatch`（`EnsureVanillaPartsCached` 的 Postfix）调用 `CavityCut.OnPartsCached()`，原实现是 `EnsureRegistered(force: true)` → **强制删掉已注册的 2992 再重新克隆**，并把 `AircraftCloneService.NeedInventoryRefresh` 置为 true。
3. `AircraftCloneService.TickRefresh()` 看到该标志就 `UI_InventoryPanel.Instance.InitializeInventory() + RefreshInventory()` → 又一次触发第 1 步 → 无限循环，每帧/每几帧重建一次仓库，玩家操作当然被刷回。
4. 每次循环还会跑 `ApplyAll` → `RefreshClones` → 4 架克隆各打一条「鱼雷已改写」，于是 1464 行日志。

### 44.3 修法
- `navalsuite/Modules/Builder/CavityCut.cs`：
  - `OnPartsCached()` 改成 `_nextEnsure = 0f; EnsureRegistered(false);`（只放开 5 秒节流，**不强制**）。
  - `EnsureRegistered()` 开头先取 `map[MoldId]`（用 `map.Contains` 保护），若对象还活着且 `vanillaPartList` 里已有引用就直接 return；缺失时才补进 list；只有**真正新注册**时才置 `NeedInventoryRefresh`。
- `navalsuite/Modules/AirPlus/AircraftCloneService.cs`：`RefreshClones()` 改成 `if (!map.Contains(newId)) continue;` 并判 `pa.gameObject == null`，避免某个克隆没注册成功时 `map[newId]` 抛 `KeyNotFoundException` 打断整轮 `ApplyAll`。

### 44.4 部署与验证
- `NavalSuite.dll` 252416 字节（11/05 19:52:21）。
- 验证：进船坞打开零件仓库，`LogOutput.log` 里 `已刷新码头零件库` 应只在首次注册后出现 1~2 次（不再每几秒刷一条），`鱼雷已改写` 也不应再成百上千行；仓库里的选择/滚动不再被重置。
## 四十五、战术视角接管友舰（F1~F4）+ 删除零件分组 + 框选走原版 gizmo + 攻击指示器只在战术视角

### 45.1 删除船坞零件分组与 Y 键面板（m09763 / m09788）
- 需求：取消分组和分组面板（用户澄清：分组面板 = 船坞里 Y 键那个）。
- `ilspy\BuilderMultiTools.cs` 重写：删除 `PartGroup` 类、`groups`/`activeGroup`/`newGroupName`/`showPanel`、Y/I/O 热键、右键「加入/移出分组」、`DrawPanel`/`DrawPanelWindow`/`DrawGroupRow`、`CreateGroupFromSelection`/`SelectGroup`/`ToggleGroupHidden`/`DeleteGroup`/`NudgeGroup`/`SaveGroupsNow`。
- 删除整份 `ilspy\BuilderGroupSave.cs`（.nsgroups 随船存档），并删掉 4 处调用：`ilspy\Builder_Camera.cs`（`OnShipSaved` / `OnShipLoaded`）、`ilspy\ShipSaveHelper.cs`（`OnShipCopied` / `OnShipDeleted`）。
- 保留：框选（`Tick`/`HandleMarquee`/`SelectInRect`）、悬停零件 ID、右键菜单（复制/删除/选中同 ID/隐藏）、C 复制、批量删除（X/Delete）。
- 旧船存档里的 `.nsgroups` 文件不会再被读取，可以手动删除，不影响船。

### 45.2 框选移动/旋转遵循原版逻辑（m09763）
- 原版 gizmo（ZigEditor 的 Translation/RotationGizmo）本来就支持多对象：`EditorObjectSelection` 的选中集合就是 gizmo 的 `ControlledObjects` 活引用，一次 Ctrl+Z 整批回原位。
- 改法：
  - 框选只收**顶层零件**：`BuilderMultiTools.SelectInRect` 里 `TopLevelUnder(bc, transform)` 上溯到 `bc.parent` 的直接子物体并去重（避免只框到组合件子件时把子件单独拖走）。
  - `ilspy\Builder_Camera.cs` 新增 `AddEditorSelectionForGizmo()`：进入 Move/Rotate 模式时把 `selectedObjects` 全部加进原版选择集（原来只加主选 `selectedObject`）；Move/Rotate 各 2 处调用点（`UpdateEditorGizmo` 与 `ChangeBuildMode`）。
  - 镜像：原版 `PartTranslationRecorder` 只同步主选件的镜像件，`BuilderMultiTools.SyncMirrors()` 在 Translation/RotationGizmo 的 `GizmoDragUpdate` 事件里补齐其余选中件（`localPosition.MirrorXAxis(bc.mirrorAxis)` / `localRotation.MirrorXAxis()`）。
  - 框选起手保护：`IsActiveGizmoReadyForObjectManipulation()` 为真（正在动 gizmo）时不再开始框选，避免抢收尾。
- 原版限制（改不了，只能规避）：组合件子件不能单独移动（拖出父件会被撕开）；Scale 模式只对模组件或 id 不是 0/701/2992 的 Hull 开放；0 号可调节船体的位置由参数重建网格决定。

### 45.3 攻击指示器（FarEngagement）只在战术视角 + 距离修正（m09831）
- 用户澄清：攻击指示器是「扩展地图」插件 FarEngagement 的屏幕边缘指示器。
- `<旧项目根>\BepInEx\plugins\FarEngagement\UI\EdgeIndicator.cs`：
  - `ShowInRtsOnly` 默认值改 `true`（配置 `far.engagement.cfg` 里也设成 `true`）；
  - 距离乘 `Game.DISTANCE_RATIO`（引擎单位 → 真实米，1 单位 = 2 米），所以 `dist / 1000f` 显示的就是真实 km（原来只有一半）。
- 注意：若开 `RespectVision = true`，超出雷达/飞机视野的敌人不会显示指示器；排查时把 `DiagnosticOverlay = true` 看左上角的 `RTS=` 与 `Enemy=` 计数。

### 45.4 战术视角（RTS，按 T 进入）F1~F4 接管友舰（m09763 / m09788）
插件侧新增 `navalsuite\Modules\Tactics\TacticalControl.cs`（模块，`Order = 85`）与 `TacticalPatches.cs`。

用法：
1. 进战术视角，鼠标指向一艘友舰（或左键点它，原版原本不允许选友舰，本插件放开了同阵营友舰的左键选中），按 **F1~F4** 把它绑定到该槽并接管。
2. 接管后：该舰立刻脱离僚机的编队跟随与飞机跟随（`WingmanData.Detached`），右键地面就是原版移动命令（原版 `ShipMoveCommand` 对友舰没有归属限制），镜头会跟过去。
3. 底边中队栏会临时切换成这艘友舰的中队，**数字键 1~0** 完全走原版 `UI_RTSCommandPanel.KeyCodesUpdate` 的逻辑（选中已起飞中队 / 未起飞则选 `SquadCommandProxy`，右键地面起飞并飞过去）。僚机起飞拦截（`WingmanSquadSortiePatch`）对被接管的舰放行。
4. 底栏右侧会多出一列该舰图标，角标显示 **F1~F4**；点击图标等于按对应 F 键。
5. 再按同一 F 键（或点图标）**交还**玩家自己的舰，底栏与数字键恢复原样。
6. 世界图标（原版 `UI_TacImage`）上：被接管的舰显示 `F1~F4` 名字，它们的中队复用原版 1~0 徽章位置显示 `F1~F4`。
7. 战术视角下 F1/F2 原本会直接退出 RTS（`Camera_Cenimatic.KeyUpdate`），已用 Prefix 在 RTS 中拦掉；按 T 仍可正常退出。插件自己的 F3（导出原版数值）/F4（阴影开关）在 RTS 下也会让位。

原版硬限制（插件不绕过）：
- 友舰不能对敌舰下“直接攻击”命令（`RtsUnit_Ship.CanHandleDirectAttack` 对非玩家舰返回 false），但它的中队可以正常移动/空战/投弹/拦截/返航/改高度。
- 底栏中队状态回写只对玩家舰生效，友舰中队的血量/在空数在克隆图标上不刷新（图标只显示舰名与 F 标号）。

### 45.5 本轮改动与部署
- 插件：`navalsuite\Modules\Tactics\TacticalControl.cs`、`navalsuite\Modules\Tactics\TacticalPatches.cs`（新增）；`navalsuite\Modules\Wingman\WingmanManager.cs`（`WingmanData.Detached` + 两处跳过）、`WingmanPatches.cs`（目标同步/油门/起飞放行）；`navalsuite\Core\Suite.cs`（每帧 Tick + RTS 下 F3/F4 让位）。
- 游戏侧：`ilspy\BuilderMultiTools.cs`、`ilspy\Builder_Camera.cs`（`AddEditorSelectionForGizmo`）、`ilspy\ShipSaveHelper.cs`（删分组存档调用）、删除 `ilspy\BuilderGroupSave.cs`。
- 部署：`NavalSuite.dll` 260096 字节（`<旧项目根>\BepInEx\plugins\`，旧版备份 `.pre_tactics.bak`）；`Assembly-CSharp.dll` 4322304 字节（`<旧项目根>\NavalArt_Data\Managed\`，备份 `.pre_m0988.bak`）；`FarEngagement.dll` 22528 字节 + `far.engagement.cfg` `ShowInRtsOnly = true`。
- 验证顺序：① 进战术视角按 F1 选友舰（右侧信息条出现该舰）→ ② 右键地面看它开过去 → ③ 按 1~0 看它的中队起飞/选中 → ④ 再按 F1 交还，数字键回到自己的中队 → ⑤ 退出战术视角确认 F1/F2 不再把视角踢回去。

## 第四十六节 战术视角框选友舰中队、20 中队、船坞 gizmo 与倒角精度、损毁零件维修

### 46.1 需求（m10069）
用户要求：战术视角加框选飞机并设定移动/攻击等行为；新增 11~20 中队，用 `~`+1~0 选定，图标与原来的排成一排（每条船中队成排、不同船成列）；继续修复框选零件没法用原生 UI 移动/旋转/撤销；修复倒角块切割使未切面坐标偏移（精度）；检查 2993~3000 能否对自己和友军生效、维修是否覆盖损毁零件。

### 46.2 战术视角：框选友舰中队并下命令
- 原版门禁只有三处（`ilspy\ZigRTS\RtsCommandManager.cs`）：`:277` 框选、`:559` 左键选中、`:571` 右键友舰返航，全部依赖 `RtsUnit.OwnedByPlayer`。命令分派本身不查归属。
- 新增 `[HarmonyPatch(typeof(RtsUnit_Squadron), "get_OwnedByPlayer")] SquadronOwnedByPlayerPatch`（`navalsuite\Modules\Tactics\TacticalPatches.cs`）：中队 owner 不是玩家舰、但 owner 是 `Ship_Manager` 且 `team == 玩家舰队` 时返回 true。**没有**改 `RtsUnit_Ship.get_OwnedByPlayer`（否则会破坏「左键选友舰」的既有补丁）。
- `TacticalClickAllyPatch` 扩展：左键友舰 = 接管主体；右键友舰 = 把该舰已选中的空中中队 `ClearCommandQueue()` 后 `RTB()`。
- 结果：友舰空中中队可被框选/左键/数字键选中，选中后原版的右键移动、右键敌舰攻击、高度、拉烟、RTB 等命令都能用。
- 限制：联机客户端 `RtsUnit.cs:111 if (!IsLocalUnit) yield break;`，对友舰中队的命令只在主机生效；友军空中中队会多出命令虚线可视化。

### 46.3 中队上限 10→20 与底栏两排
- `ilspy\Game.cs:23` `MaximumSquadronCount = 20`（插件 `TacticalControl.Initialize()` 里再兜底设一次）。船坞存档/读档、`RunTime_Manager` 都按这个值动态处理。
- `ilspy\UI_RTSCommandPanel.cs`：`unitButtons` 12→22，下标布局 `[0..9]` 中队 1~10、`[10..19]` 中队 11~20、`[20]` 原自舰（Tab）、`[21]` 原尾格。`Awake()` 幂等扩容：以第一排按钮为模板克隆 10 个，贴在正上方（`LayoutElement.ignoreLayout`，每次初始化再按第一排实际位置重摆一次）。
- `KeyCodesUpdate`：`1~0` 选 1~10；按住 `~`（BackQuote）再按 `1~0` 选 11~20；`Tab` 仍选自舰；保留双击后聚焦。
- `ilspy\UI_PlayerListPanel.cs`：RTS 且按住 `~` 时不再打开玩家列表（把键让给第二排）。
- `TacticalControl.RefreshIcons()` 的 F1~F4 图标模板从原 `unitButtons[10]` 改成扩容后的自舰格（`Length-2`），避免 F 图标变成 11 号中队。
- 限制：旧存档/老图纸仍是 ≤10 队；20 队存档在未装插件的联机客户端会 `IndexOutOfRange`，建议只在单人/主机使用；第二排与第一排的间距（行高 + 6）需实机看过再微调。

### 46.4 船坞框选：原生 gizmo 移动/旋转/撤销
- 根因（`ilspy\ZigEditor\EditorObjectSelection.cs`）：
  1. 写入只走 `AddObjectToSelection` → `CanSelectObject` → `CanOperate()`，而 `CanOperate()` 含 `!IsActiveGizmoReadyForObjectManipulation()`。框选在鼠标抬起时补登记，指针若压在原 gizmo 上，每次 Add 都静默 false → 集合为空 → gizmo 不出现/拖不动。
  2. 撤销有两套栈：ZigEditor `EditorUndoRedoSystem` 与游戏 `UndoRedoManager` 同帧响应 Ctrl+Z；且原版 `PartTranslationRecorder` 只给主选件记一条命令。
- 修法：
  - `EditorObjectSelection.ForceSetSelection(List<GameObject>)`：原地 `_selectedObjects.Clear()`（保住 `gizmo.ControlledObjects` 活引用）→ 补发旧件 OnDeselected → 逐件直接 Add（绕过 CanSelectObject）→ 补发 OnSelected → 发 `OnSelectionChanged`。
  - `Builder_Camera.ConfirmMultiSelection()` 与 `AddEditorSelectionForGizmo()` 改为 replace 语义调用它，清掉旧件残留。
  - `EditorUndoRedoSystem.Update()`：船坞（`Builder_Camera.instance.parent != null`）直接 return，Ctrl+Z 只走游戏自己的撤销栈。
  - `BuilderMultiTools.EnsureGizmoHook()`：按 gizmo 系统实例挂钩，反射清掉 Translation/Rotation gizmo 上原版 PartTranslationRecorder 的 `GizmoDragStart/Update/End` 回调；拖拽开始对整批件拍 `PartTranslation` 快照，结束时逐件 `PartTranslationCommand.CreateIfChanged` 汇成一条 `UndoRedoManager.ExecuteCommands`（Composite 命令，一次 Ctrl+Z 整批回位）；`GizmoDragUpdate` 里对整批同步镜像件。
  - `TranslationGizmo/RotationGizmo` 的每帧回中条件加 `NumberOfSelectedObjects <= 1`；`Builder_Camera.GetSelectObjectBoxCenter()` 判空；`SelectMany` 先挑带 `PartAttribute` 的件作主选，避免装配体根空引用中断补登记。
- 若反射清回调失败：日志打 `[MultiTools] 清除原版 gizmo 拖拽回调失败…`，退回原版逐件撤销（功能不崩，只是撤销不合并）。

### 46.5 倒角切割精度
- 根因：旧 `SubtractBlocks` 用「由角点拟合平面 + 三平面求交」重算所有顶点，块面不完全共面时未切面的角点会被移动几个毫米到几厘米。
- 新实现（`navalsuite\Modules\Builder\ConvexGeom.cs`）：改为按点裁剪 —— 结果块从被切零件**原始 8 个角点**开始，只用 Sutherland-Hodgman 逐面裁剪；交点按边一次性计算并缓存（`ClipEps = 0.0005`、`MergeEps = 1e-5`），原始角点原样保留、不再重算。未切的面/边/角点坐标与切割前完全一致。
- 离线验证（`geom_test`，`dotnet run --project geomtest.csproj`）9 项全 OK：
  - 1 内部空腔 6 块 784；2 切角 3 块 875；3 贯穿板 2×400；4 角四面体 833.333；5 半棱柱 1 块 500；6 全包 removedWhole；7 不相交返回原块 64。
  - 8 仿射不规则块（矩阵含错切、det=0.7556）`maxCornerErr=0.00E+000`，体积 707.242。
  - 9 非共面外块（C 抬 +0.25、I 沉 -0.2）`maxCornerErr=0.00E+000`，体积 715.167。

### 46.6 补给件 2993~3000：自身/友军生效范围与损毁零件维修
- 生效判定（`navalsuite\Modules\AirPlus\SupplyAura.cs` `ApplyAuras`）：源件已登记 + 激活 + 在船上 + 船活着；目标 = 所有活着的船、`target.team == owner.team`、距离 ≤ 5km。**不排除目标 == 源船，也没有 IsPlayer 过滤** → 自己 ✅、同队友军 ✅、敌人 ❌；同一艘船多件补给不叠加（`touched` 去重）。
- 维修原来**不覆盖损毁零件**：光环只写 `ship.hp`；原版 `Module.UpdateRepair` 只修 `Repairing` 状态且只回到 80%，`Destroyed`（被 `PartAttribute.DestroyPart` 打掉炮塔/鱼雷）永远不恢复。
- 新增 `HealParts(Ship_Manager)`（`HealShip` 里 60s 一次调用）：遍历 `ship.modules`，把 `Destroyed`/`Repairing`/受损零件设为 `Normal`、`leftRepairTime=0`、`selfToughness` 拉回 `maxSelfToughness * 0.8`，并重新启用 `BoxCollider`、`Weapon_Turrent.turret`、被隐藏的鱼雷 GameObject。日志 `[补给] <船名> 修复零件 N 个（其中复活损毁 M 个）`。
- 联机：舰体 HP 由 `Networkhp` 同步；零件状态不是 SyncVar，复活零件只在主机侧有效。

### 46.7 部署与验证
- 构建：插件 `files=54 refs=203 errors=0 warnings=7`、`NavalSuite.dll` **265216 字节**；游戏侧 csc `exit=0`、`Assembly-CSharp.dll` **4327424 字节**。
- 部署（游戏未运行）：`<旧项目根>\BepInEx\plugins\NavalSuite.dll`（备份 `NavalSuite.dll.pre_m10069.bak`）、`<旧项目根>\NavalArt_Data\Managed\Assembly-CSharp.dll`（备份 `Assembly-CSharp.dll.pre_m10069.bak`）。
- 验证清单：
  1. 船坞框选 ≥2 个零件 → 移动/旋转模式拖 gizmo，整批一起动；Ctrl+Z 一次整批回原位；日志出现 `[MultiTools] 整批 gizmo 变换已合并为一条撤销`。
  2. 倒角：拿 2992 模具切几个 701 块，检查没有被切到的面/边是否还和原来完全重合（不再整体偏移）。
  3. 战术视角：框选敌我混编区域应只选中玩家舰与同队友舰中队；选中友舰中队后右键地面/敌舰应能移动/攻击，右键友舰应返航。
  4. 底栏中队图标应为两排 10 格；`1~0` 选第一排，`~`+`1~0` 选第二排；`Tab` 仍选自舰；F1~F4 仍标在舰船图标上且不会跳到 11 号中队。
  5. 带 2998/2999/3000 补给件的船靠近受损/损毁友军，60s 后日志出现 `[补给] … 修复零件 N 个（其中复活损毁 M 个）`，损毁炮塔应恢复开火。

## 四十七、船坞「画线填充」工具（2026-11-07）

### 47.1 需求
用户（m10286）："增加一个画线确定起点终点，填入间隔自动填充某种零件的工具"。
澄清结果：模板 = 船坞里当前点选的零件；起点/终点手动填坐标（不靠鼠标画线）；旋转完全沿用模板。

### 47.2 用法
1. 在船坞里点选一个已摆好的零件（它既是模板，也是「取坐标」的来源）。
2. 面板默认在屏幕左上，可拖动标题栏；「收起」后折叠成一个小按钮。
   - 「选中件坐标→起点 / →终点」：把模板当前的舰体局部坐标填进对应行。
   - 起点 X/Y/Z、终点 X/Y/Z：手动输入，坐标系与零件 Inspector 里的 Position 一致（相对船体根节点）。
   - 间隔：与坐标同单位，必须 > 0；「包含终点」勾上时，终点不在间隔网格上会额外在终点补一个。
   - 「生成」：沿直线等距复制；单次最多 400 个，预计数量实时显示。

### 47.3 实现
- 新文件 `navalsuite\Modules\Builder\LineFillTool.cs`（`internal static class LineFillTool`）：
  - `DrawGui()`：只在 `Builder_Camera.instance != null && parent != null`（船坞）里画 `GUI.Window`；用 `Font.CreateDynamicFontFromOSFont("Microsoft YaHei"…)` 保证中文不出方块。
  - `TryGenerate()`：解析坐标/间隔 → `BuildPoints()` 生成等距点（`Mathf.FloorToInt(len / spacing) + 1`，可选补终点）→ 逐点 `UnityEngine.Object.Instantiate(模板)` → 立即 `SetActive(false)` → `SetParent(bc.parent, false)`、`localPosition = 点`、`rotation = 模板世界旋转`、`localScale = 模板缩放` → `PartAttribute.InstanceId = -1` + `bc.RegisterPartInstance(...)` 分配新实例号 → `new AddPartCommand(clone)`。
  - 整批 `UndoRedoManager.instance.ExecuteCommands(commands, true)`：CompositeBuildCommand，一条撤销（Ctrl+Z 一次全撤）；异常时 `DestroyImmediate` 回滚已建件。
  - 生成后 `bc.RefreshShipInfo()`、`DockBatcher.Reset()`、播放 `Audios/Place`，控制台与日志打印 `[画线填充] 沿直线填充 N 个…`。
- `navalsuite\Core\Suite.cs`：`Awake` 里 `LineFillTool.Init()`；新增 `private void OnGUI()` 调 `LineFillTool.DrawGui()`（第 43 节删掉的浮窗没有恢复，这是工具面板本身）。

### 47.4 两个关键坑（已处理）
- **选中高亮材质**：原版选中零件会把渲染器材质换成 `Materials/preview`，直接克隆会让所有填充件带上预览高亮材质。所以生成前先 `bc.DeselectPart()` 恢复真实材质，`finally` 里再 `bc.SelectPart(模板)` 把选择还原。
- **撤销路径**：直接调 `UndoRedoManager`，不经 `UndoRedoExtensions.Execute`，避免镜像模式下自动补 BreakMirror/镜像命令；因此**镜像模式下不会自动补镜像件**（面板底部有提示）。

### 47.5 部署与验证
- 构建：`files=55 refs=203 errors=0 warnings=7`，`NavalSuite.dll` **271872 字节**；部署到 `<旧项目根>\BepInEx\plugins\NavalSuite.dll`（旧版备份 `NavalSuite.dll.pre_linefill.bak`）。本轮只改插件，未动 `Assembly-CSharp.dll`。
- 验证：
  1. 船坞里点一个零件 → 面板显示「模板：名称 (ID …)」。
  2. 点「选中件坐标→起点」，终点手填成起点 + (20,0,0)、间隔 2，点「生成」→ 沿 x 轴等距出现 11 个零件，外观/朝向与原零件一致（不是预览高亮材质）。
  3. Ctrl+Z 一次全部消失，Ctrl+Y 恢复。
  4. 换一个不同旋转的零件测试：所有填充件保持模板旋转。

## 第四十八节 画线填充：甲板飞机生成修复（m10397）

### 48.1 问题与取证
- 用户报「生成不了放在甲板上的飞机」。`<旧项目根>\BepInEx\LogOutput.log` 里 `[画线填充]` 只有先前的 701 船体成功记录（`沿直线填充 11 个（701，间隔 15.5）`），**没有任何飞机相关的成功/失败日志** → 两种可能：① 模板解析失败（旧版这些失败只广播到控制台、不写日志）；② 生成过程中原生崩溃（BepInEx 日志不再写入）。
- `<用户目录>\AppData\LocalLow\RZEntertainment\NavalArt\Player.log`（928 行）里 380 行是那条 701 成功日志，之后零件数 375→364（材质共享日志），402 行起是 `Memory Statistics:` 崩溃转储，**没有托管异常** → 更倾向「克隆已放置的飞机实例导致原生崩溃」。
- 飞机与普通零件的差异：`Aircraft_Rts` 带 `Boid_Entity`/Animator 等运行时组件，`inHangar`/`assignedDockSquadron`/`aircraftIndex` 参与存档与中队，直接 `Instantiate` 已放置实例会把不该复制的东西一起复制。

### 48.2 改动（`navalsuite\Modules\Builder\LineFillTool.cs` 重写 + `Suite.cs` 一处）
1. **延迟生成**：面板「生成」只置 `_pendingGenerate = true`，由 `LineFillTool.Tick()`（`Suite.Update` 每帧调用，位于 0.5s 性能块之后）真正执行 → 不在 IMGUI 回调里做 `Instantiate`/撤销/`RefreshShipInfo`。
2. **模板解析增强**：
   - 新增「模板ID」文本框：选中零件时自动填入（选中变化才覆盖），可手改；留空则用当前选中的零件。
   - ID 模式：先用 `Resources.Load<GameObject>("Parts/" + id)` 判断是否原版；不是原版则遍历 `Mod_Manager.instance.modPartDictionary` 按 `ModPart.id` 找模组名（`abName`）。
3. **飞机分支 `GenerateFromPrefab`**（`Aircraft_Rts != null` 或只有 ID 时走这条）：
   - `Mod_Manager.instance.LoadPart(isMod, id, modName)` 取预制体 → `Mod_Manager.CustomInstantiate(prefab, isMod)` 实例化（与 `Builder_Camera.PlacePart` 同一条原版路径）。
   - 设置 parent = `bc.parent`、`localPosition = 点`、`rotation = 模板旋转`、`localScale = 模板缩放`。
   - `CopyAppearance`：`pa.ChangeMaterial(new Material(bc.dockMat))`；拷 `color`（`ChangeColor(color, true)`）、`armor`、`deckType`、`isLight`、`specularLevel`；若双方都有 `VertexEditHull`/`AdjustableHull` 则 `CopyHull`/`Clone` + `RebuildMesh`（ID 模式下生成船体也能保持形状）。
   - `Aircraft_Rts` 上强制 `inHangar = false; assignedDockSquadron = null; inSquadron = false;`，再 `CopyFoldStatus(模板)`、`SetTrailColor(模板.trailColorString)` → 落舰即为一架可指派的甲板飞机，不会带模板的中队引用。
   - `pa.InstanceId = -1` + `bc.RegisterPartInstance(pa)` + `new AddPartCommand(go)`，整批 `UndoRedoManager.instance.ExecuteCommands(commands, true)`（一条撤销）。
4. **非飞机仍走 `GenerateByClone`**：保留原来的「先 `DeselectPart()` 去掉 `Materials/preview` 高亮材质、克隆完再 `SelectPart` 还原」与一条撤销路径。
5. **生成后**：`bc.RefreshShipInfo()`、`DockBatcher.Reset()`、播放 `Audios/Place`；若有飞机则 `UI_SquadronPanel.Instance.UpdateAircraftIndex()` 重排 `aircraftIndex`（存档按 index 去重，避免读档丢件）。
6. **全流程日志**：开始打 `[画线填充] 开始生成：ID=… mod=… 飞机=True/False 来源=选中件/零件ID 模式=预制体/克隆实例 数量=… 间隔=… 起点=(…) 终点=(…)`；每个失败分支都有 `LogWarning`（模板无效原因、预制体加载失败、生成异常）；成功后 `沿直线填充 N 个（ID，间隔 …，含飞机 M 架）`。

### 48.3 为什么不能直接克隆飞机
- `AddPartCommand` 在构造时就快照 `assignedDockSquadron` 与 `aircraftActivedInHanger`；克隆件会带着模板的中队引用，`Do()` 会把克隆件塞回原中队。
- 已放置飞机带运行时组件与 Animator 状态，`Instantiate` 复制后交给船坞/中队逻辑容易原生崩溃（06:15 的 `Memory Statistics` 转储）。
- 飞机贴图不是材质实例：`Aircraft_Rts.Awake()` 里 `InitializeTextures()` 按 `PartAttribute.color` 生成，所以从预制体起件后 `ChangeColor` 即可得到正确外观。

### 48.4 部署与验证
- 构建：`files=55 refs=203 errors=0 warnings=7`，`NavalSuite.dll` **277504 字节**；部署到 `<旧项目根>\BepInEx\plugins\NavalSuite.dll`（旧版备份 `NavalSuite.dll.pre_aircraftfill.bak`）；本轮未动 `Assembly-CSharp.dll`。
- 验证：
  1. 船坞里点选甲板上一架飞机 → 面板显示「当前选中：…（飞机）」，模板ID 自动填入。
  2. 填好起点/终点/间隔 → 点「生成」→ 日志出现 `[画线填充] 开始生成：… 模式=预制体` 与 `沿直线填充 N 个（…，含飞机 M 架）`。
  3. 甲板上出现同型飞机；打开中队面板能看到并正常指派/起飞。
  4. Ctrl+Z 一次全部消失（整批一条撤销）。
  5. 若仍失败：日志里会有一行 `[画线填充] 模板无效：…` / `加载预制体失败：…` / `从预制体生成失败: <异常>`，把该行发回来即可继续定位。
- 补充：面板的「模板ID」也允许**不选中零件**直接按 ID 生成（飞机、原版件、模组件都支持；模组件按 `modPartDictionary` 反查模组名）。

## 第四十九节 原生雷达视野/火控、demo 数据链兼容、飞机弹药解耦与火箭弹（m10524 / m10661 / m10682 / m10755 / m10855）

这一节把「视野/锁定/攻击判定」从 Harmony 拦截改成游戏原生代码读接触状态，并接上另一个人做的 FA18 demo（数据链 + 空基导弹），同时把飞机挂载的弹药与飞机本身解耦、新增火箭弹。

### 49.1 原生视野：目视只决定剪影，雷达只决定 UI

新增两个原生字段（`ilspy\Ship_Manager.cs`，`infoPanelUI` 字段后面）：

- `public bool playerVisualContact = true;` —— 玩家阵营能不能看见这条船的**剪影**；
- `public bool playerRadarContact = true;` —— 玩家阵营的**雷达**上有没有这条船，决定血条/名称/距离/攻击指示器等 UI；
- `public void SetPlayerContacts(bool visual, bool radar)`（`SetVisibleByPlayer` 后面）：
  - `visual` 变化时写字段，并 `lod.ForceHide = !visual`（原生 `ShipAdvancedLOD` 只关 Renderer，不动 Collider/AI/物理），同时把本舰 `aircraftTransform` 下的甲板飞机一起 `Aircraft_Rts.SetVisibleByPlayer(...)`；
  - `radar` 变化时写字段并调 `infoPanelUI.SetRadarVisible(radar)`。

原生 UI 各自读字段（不再用补丁压 alpha / 关渲染器）：

| 位置 | 改法 |
| --- | --- |
| `ilspy\UI_OthershipInfo.cs` | 新增 `radarVisible` 字段 + `SetRadarVisible(bool)` + `RadarVisible` 属性；`SetPosition()` 末尾 `if (!radarVisible) canvasGroup.alpha = 0f;` |
| `ilspy\UI_PartHPVisualizer.cs` | `LateUpdate()` 里 `key.owner != null && !owner.playerRadarContact` → 标签 `SetActive(false)` 并 `continue` |
| `ilspy\UI_EnemyInfo.cs` | `Start()` 补 `CanvasGroup`；`Update()` 先按 `target.GetComponentInParent<Ship_Manager>().playerRadarContact` 决定 alpha，不可见直接 return |
| `ilspy\UI_Radar.cs` | `UpdateRadar()` 的雷达点：`value.uiDot.SetActive(ship.Activated && (本队 || ship.playerRadarContact))` |

插件侧（`navalsuite\Modules\Radar\Vision.cs`，整份重写为原生字段驱动）：

- 每 0.25 秒重建「每阵营传感器表」（`RadarModule.GetRanges` + 派出中队的 `RadarModule.SquadronVision`）与「目视观察点表」（只取舰船位置），然后逐船 `ship.SetPlayerContacts(visual, radar)`；
- `visual = 友军 || 距本队任意舰船 ≤ global.visualRangeMeters`；
- `radar = 友军 || !visionAffectsUI || 传感器发现 || demo 数据链共享`；
- 视野关闭时一键 `RestoreAllContacts()` + 清空原生接触注册表；
- `Install()` / `Reassert()` 保留空实现以兼容 `Suite.cs:79 / :246` 的调用点；
- 删掉了旧的 `VisionVisuals.cs`（逐 Renderer 隐藏）、`OthershipInfoVision.cs`、`EnemyInfoVision.cs`、`LockVision.cs` 四个 Harmony 拦截文件（已从 `navalsuite\build.rsp` 移除），`AircraftVision.cs`（AI 侧）保留。

`radars.txt` 新增/确认的全局键：

```
global.visionEnabled = 1
global.visionAffectsUI = 1
global.visionAffectsAI = 1
global.visionAffectsLock = 1            # 可缺省，SetDefault 会补
global.bareVisionMeters = 10000
global.visualRangeMeters = 30000        # 新增：目视剪影距离（米，0=不限制）
global.limitWeaponRange = 0
global.datalinkCompat = 1               # 新增：demo 数据链共享的目标算我方雷达接触
global.datalinkPushContacts = 1         # 新增：反向把我们的雷达接触写回 demo
global.wingmanUseDatalink = 1           # 新增：玩家没锁定时僚机可用数据链目标
```

`VisionApi`（给别的插件反射用）改为直接读原生字段：`CanSee(team, ship)` 返回 `ship.playerRadarContact`，新增 `HasVisualContact(ship)` 返回 `ship.playerVisualContact`，`CanSeePosition` 保留。

### 49.2 原生雷达火控：锁定/自动防空/敌人 AI 都读原生接触表

游戏侧新增 `ilspy\NavalRadarContacts.cs`（`public static class NavalRadarContacts`）：

- 双缓冲、按阵营的 `HashSet<Ship_Manager>` / `HashSet<Squadron>`；
- `Begin() / AddShip(int team, Ship_Manager) / AddAir(int team, Squadron) / Commit() / Reset()`；
- `ShipKnown(team, ship)` / `AirKnown(team, squadron)`：**`Enabled == false` 或数据超过 `MaxAge = 0.8f` 时全部放行**（fail-open，插件 absent 时行为等同原版）；友军恒 true。

原生门控点（全部只加一行判定，不改原逻辑）：

| 文件 | 方法 | 门控 |
| --- | --- | --- |
| `ilspy\Weapon_Camera.cs` | `TickLockTarget` | 候选循环 `if (!NavalRadarContacts.ShipKnown(..., ships[i])) continue;` |
| | `LockShip` | 开头不可见 → 原版 `No Target Found` 提示 + 点击音 + return |
| | `LockSquadron` | 开头 `if (!NavalRadarContacts.AirKnown(player.team, squadron)) return;` |
| `ilspy\OtherWeapon_Manager.cs` | `AntiFlyObjectUpdate` | 反机条件加 `&& NavalRadarContacts.AirKnown(shipManager.team, squadron)` |
| `ilspy\Enemy_Manager.cs` | `BestTargetFrom` | 候选加 `&& NavalRadarContacts.ShipKnown(selfShip.team, candidateTarget)` |
| `ilspy\SquadronCommandAI.cs` | `UpdateShipTargets` | `enemyShips` 收集加 `&& NavalRadarContacts.ShipKnown(squadronOwner.Team, s)` |

插件侧新增 `navalsuite\Modules\Radar\NativeContacts.cs`（反射写注册表，`Assembly-CSharp` 里没有 `NavalRadarContacts` 时整段空转并只打一次 Info）：

- 每 0.25 秒由 `Vision.Tick()` 在 `ApplyPlayerContacts` 之后调 `Publish(rt)`；
- `restrict = visionAffectsLock && visionAffectsAI && visionAffectsUI`，为 false 时全放行；
- 舰船：`友军 || 数据链共享 || IsSpotted(...)`；中队：`友军 || 数据链共享 || IsPosSpotted(..., air: true)`。

### 49.3 demo（FA18_Demo_For_Friends）数据链 + 空基导弹兼容

demo 的 ACS 只多一行 `PartMissileLockSystem.Ensure()`，逻辑都在它替换版的 `NAModToolCore.dll` 里。因此我们**不加载 demo 程序集做编译依赖**，全部运行时反射：

- `ilspy\NavalDemoCompat.cs`：`RunTime_Manager.Awake()` 里 `instance = this;` 之后调 `NavalDemoCompat.EnsureDemoSystems()`，反射找 `PartMissileLockSystem.Ensure` 并调用（demo 自己的 NMTC 也有 `[RuntimeInitializeOnLoadMethod]` 引导，这里只是补一道，保证「我们的 ACS + demo 的 NMTC」组合可用）；
- `navalsuite\Modules\Radar\DatalinkBridge.cs`（新增）：
  - 反射 `PartFleetDatalink`（`Online / SharedContacts / ActiveLinks`、`ChooseShipTarget(Vector3)`、`ChooseAirTarget(Vector3)`）与 `PartMissileLockSystem`（静态 `RadarTargets : List<Component>`、`FindSharedRadarShip()`、`GetLockedTarget()`）；
  - 每 0.25 秒刷新 `_sharedShips / _sharedAir`：读 demo 的 `RadarTargets` + 问 `ChooseShipTarget / ChooseAirTarget / FindSharedRadarShip / GetLockedTarget`；
  - `IsSharedShip / IsSharedAir` 供 `Vision` 与 `NativeContacts` 当作「雷达接触」；
  - `global.datalinkPushContacts = 1` 时把本插件雷达看到的敌舰反向 Add 进 demo 的 `RadarTargets`（上限 64 个，消失时移除，避免它 HUD 留幽灵目标）；
  - 30 秒一条 `[数据链] demo 在线=… 共享舰 N / 共享空中 M / 反向推送 K`；
  - demo 未装：只打一次 `[数据链] 没有发现 demo 的 PartFleetDatalink（未安装 FA18 demo）…`，零副作用；
- 僚机（`navalsuite\Modules\Wingman\WingmanManager.cs` 的 `Apply()`）：玩家 `lockShip` 为空时，`global.wingmanUseDatalink = 1` 会调 `DatalinkBridge.WingmanTarget(玩家阵营, 玩家位置)` 取最近的共享敌舰作为僚机目标，首次日志 `[僚机] 玩家未锁定，改用 demo 数据链共享目标：<名>`。

**安装顺序建议**：先装 demo（它会备份原 DLL 为 `*.orig_demo` 并替换 `Assembly-CSharp.dll` / `NAModToolCore.dll`），再把我们的 `Assembly-CSharp.dll` 覆盖回去（我们的 ACS 已包含 demo 需要的那一行反射引导），`NAModToolCore.dll` 保留 demo 的扩展版。两份 ACS 不能同时生效；数据链/空基导弹靠的是 demo 的 NMTC。

### 49.4 飞机弹药解耦、火箭弹、B/TB/DB 合并（m10755 / m10855）

游戏侧（ACS）：

- `ilspy\AirWeapon_Bomb.cs` 新增 `public float attackRange;`（引擎单位；>0 表示这是火箭）、`public float rocketSpeed;`（0=默认 250）、`public int salvo = 1;`，默认 0/0/1 时行为与旧炸弹完全一致；
- `ilspy\Mod_Manager.cs` 的 `ImportVanillaPartData`：原「按机种把整个 `airWeapons` 数组强转成单一类型」→ 改为机种只写非挂点字段，挂点逐个 `is AirWeapon_Torpedo / is AirWeapon_Bomb / is AirWeapon_MachineGun` 赋值，混挂不再抛 `InvalidCastException`；
- `ilspy\Aircraft_Rts.cs` Fighter 分支的机枪强转改为 `is` 匹配；
- `ilspy\Squadron.cs`：
  - `ReInitilizeSquadronAirWeapon` 去掉「每命中一个挂点就 AddRange 整个数组」的重复添加，逐挂点去重收集；攻击机族任意挂点都收，Fighter 只收机枪；
  - 新增 `HasRocketWeapon / HasTorpedoWeapon / HasBombWeapon / GetRocketAttackRange`；
  - `ReleaseWeapon` 按**每个挂点实际挂的组件**分派：鱼雷挂点发 `CmdFireTorpedo`、火箭挂点走新增的 `ReleaseRocket`（齐射、按 `salvo`、速度 `rocketSpeed`、带提前量/散布，复用原 `CmdFireBomb` 网络通道，不新增 RPC）、炸弹挂点走原投弹逻辑；
  - 火箭机的 `TickAttackDeploying / GetAutoAttackMoveTarget / GetBoidTarget` 都会停在火箭射程外缘，不再飞到目标头顶；
  - `CheckAttackSatisfaction` 的「必须低空」只对纯鱼雷机生效；
  - TB 预判点 `FirstOrDefault` 防空引用；
- `ilspy\SquadronAIHelper.cs`：新增 `IsAttackerType` / `IsSameSquadronFamily`；接战距离按火箭射程放大；攻击高度 火箭=Middle、鱼雷=Low、炸弹=High；攻击方向 鱼雷侧向、其余正面；
- `ilspy\UI_SquadronPanel.cs`（装机校验 + 追加按钮）与 `ilspy\UI_AirstrikeCustomMode.cs`（可选机种）改用族判定 → **B/DB/TB 可混编互装**，旧存档里 TB/DB 编队也能装任意攻击机。

插件侧（`navalsuite\Modules\AirPlus\`）：

- `AmmoCatalog.cs`：解析 `config\NavalSuite\ammo.txt`（`ammo.<ID>.kind=bomb|torpedo|rocket|mg` + name/damage/penetration/bulletType/count/speed/caliber/height/attackRange(米)/salvo）与 `aircraft.txt` 的 `<零件ID>.hardpoint.<n> = <弹药ID>`，以及二级菜单写入的 `loadouts.txt`（优先级：预设 < aircraft 直写 < loadouts）；
- `ApplyLoadout`：`InitializeAircraft` Postfix（Priority.Low，排在机种配置之后）逐挂点改写；跨类挂载用「销毁旧 AirWeapon 子类 + 同 GameObject 添加目标子类」实现（挂点位置/模型不变）；`attackRange` 米 ÷ `Game.DISTANCE_RATIO` 写引擎单位；
- `DemoAmmoCatalog.cs`：反射 `PartAircraftProxy`，把 demo 的空基反舰（asm）/空空（aam）/反潜（asw）/制导鱼雷（gtorpedo）列为只读弹药条目 `demo.<kind>.<aircraftId>`，选中时只写 proxy 字段（不建原生 AirWeapon、不碰 demo 的 Runner）；demo 未装零副作用；
- `AmmoLoadoutMenu.cs`：原生挂点按钮 `UI_LoadoutBtn.InitialzeLoadoutBtn` Postfix 挂左键 → IMGUI「挂载弹药」二级菜单（窗口 190020，来源列显示 原版/demo），选择后立即 `ApplyLoadout` + 持久化 + 刷新中队面板；demo 飞机没有原生挂点时由 `UI_SquadronPanel.LoadAircraftInformation` 兜底自动弹；
- `Core\Tables.cs`：新增 `ammo` / `loadouts` 两张表与中文表头，`aircraft.txt` 表头补【挂点弹药】说明；`editor.ps1` 顶部注释与字段中文名。

`ammo.txt` 首次运行自动生成（表头带全部字段说明），默认内容已包含 `ammo.bomb / ammo.torpedo / ammo.ffar`；`ammo.ffar.attackRange = 7400`（米，≈3700 引擎单位）、`count = 57`、`salvo = 4`，与用户对 693/1477 的修改一致（693 是 4 挂点×57=228 发、1477 是 5×57=285 发）。

### 49.5 部署与验证

- `Assembly-CSharp.dll` **4,334,592 字节**（2026-11-08 13:03:07），备份 `Assembly-CSharp.dll.pre_nativevision.bak`；
- `NavalSuite.dll` **308,224 字节**（2026-11-08 13:08:36），备份 `NavalSuite.dll.pre_nativevision.bak`；
- 符号校验：ACS 有 `NavalRadarContacts / NavalDemoCompat / playerRadarContact / playerVisualContact / SetPlayerContacts / ShipKnown / AirKnown`；插件有 `DatalinkBridge / NativeContacts / HasVisualContact / WingmanTarget / AmmoCatalog / DemoAmmoCatalog / AmmoLoadoutMenu`；
- 冒烟顺序：
  1. 进船坞/战斗，确认日志出现 `[Vision] 心跳（原生字段）… 目视 30km`；拉起视野后敌舰远处只剩雷达 UI（血条/距离/地图点）或直接消失，船体剪影按 30km 目视半径决定；
  2. 锁敌：雷达没发现的敌舰应提示 `No Target Found`；发现后可正常锁定；
  3. 装 demo 时看 `[数据链] 已接上 demo…`、`[数据链] demo 在线=…`；不装则看一次 Info 后无动静；
  4. 机库选攻击机（B/DB/TB 任意）→ 点挂点按钮 → 选 `ammo.ffar` → 出击看火箭齐射（射程约 7.4km、每挂点 57 发、每次齐射 4 发）；
  5. 选中/demo 飞机：挂载菜单应显示「demo」来源的空基导弹条目；
  6. F5 重载后 `loadouts.txt` 的选择仍在；`ammo.txt`、`loadouts.txt` 已生成且中文表头正常。

已知风险：`visionAffectsAI = 0` 时为了让 AI 不受限，会整体放行接触表（锁定也随之不受限）；火箭齐射发数大（228/285 发）对帧率和联机带宽有峰值；跨类挂载视觉仍是原挂点模型；demo 整机只有一套弹药映射；demo 类型在启动前未加载时需要重启游戏才能接上。

## 第五十节 游戏版本号后追加插件版本（m11117）

### 50.1 需求
用户（m11117）："在游戏版本后添加插件版本，写V0.1-nevsis(1)，除非我需要不要改变版号"。
→ 只做「显示」，不动 BepInEx 插件版本（`Suite.Version` 仍是 2.0.0），也不改游戏 build 号（多人版本校验仍用原值）。

### 50.2 显示位置
- 主菜单角落：`Menu_Manager.InitializeMenu()` 里的 `versionCode.text = trans["VersionCode"] + " (" + NAVersionControl.GetBuildNumber() + ")"`，追加后变成
  `…  (build)  V0.1-nevsis(1)`。
- 启动画面：`Video_Manager.Start()` 的 `versionText.text = "Version: " + versionData.buildNumber`，同样在后面追加。
- 两处都幂等（文本里已有 `nevsis` 就不再追加），F5 热重载后也不会重复。

### 50.3 实现
- 新文件 `navalsuite\Modules\Ui\VersionTag.cs`：
  - `VersionTag.PlugVer = "V0.1-nevsis(1)"` —— **以后改版号只改这一行**；`Suite.Version` 保持 2.0.0 不动。
  - `Append(text)`：非空且不含 `nevsis` 时返回 `text + "  " + PlugVer`。
  - 两个 Postfix：`[HarmonyPatch(typeof(Menu_Manager), "InitializeMenu")]`、`[HarmonyPatch(typeof(Video_Manager), "Start")]`。
  - `VersionTagModule : ISuiteModule`（Order 950）：初始化/F5 时扫描场景里已存在的 `Menu_Manager`/`Video_Manager` 补齐一次（防补丁挂上之前界面已经初始化过）。
  - 日志：`[版本] 插件版本显示已启用：V0.1-nevsis(1)`；失败只打 Warning，不影响其它模块。

### 50.4 部署
- 插件构建 `files=57 refs=203 errors=0 warnings=7`，`NavalSuite.dll` **309,760 字节**，已部署 `<旧项目根>\BepInEx\plugins\NavalSuite.dll`（备份 `NavalSuite.dll.pre_verstag.bak`）。
- 本轮不需要重编 `Assembly-CSharp.dll`，游戏侧 DLL 保持 4,334,592 字节（13:10:01）。
- 校验：DLL 内 ASCII 可扫到 `VersionTag`/`MenuVersionTagPatch`/`VideoVersionTagPatch`/`VersionTagModule`；`V0.1-nevsis(1)` 与「插件版本显示已启用」在 UTF-16 offset 1 命中。

### 50.5 验证
1. 启动游戏，主菜单版本号后面应出现 `V0.1-nevsis(1)`；启动画面 `Version: …` 后面同样出现。
2. 日志有 `[版本] 插件版本显示已启用：V0.1-nevsis(1)`。
3. 进多人/大厅时版本兼容判断仍用游戏 build 号，不受影响。
4. 用 F5 重载插件后版本文本不重复（幂等）。

## 第五十一节 群友测试包（整体打包，m11167）

### 51.1 需求
用户（m11167）："参考他人的打包实例，整体打包，我发给群友测试，记得添加修改和测试项目"。
→ 仿照 `<旧项目根>\demo\FA18_Demo_For_Friends.zip` 的结构（`gamepatch\` + 安装/卸载 bat + 说明/清单），做成一份可直接发给群友的一键包，并附**更新日志**与**测试清单**。

### 51.2 产物
- 打包目录：`<旧项目根>\dist\NavalSuite_测试包_V0.1-nevsis(1)\`
- 分发压缩包：`<旧项目根>\dist\NavalSuite_测试包_V0.1-nevsis(1).zip`（重新打包后的尺寸与 SHA256 以实际文件为准：`certutil -hashfile NavalSuite_测试包_V0.1-nevsis(1).zip SHA256`。README 在包内，写死哈希会与重新打包后的文件自相矛盾，故不固定值）
- 包内结构：
  ```
  gamepatch\Assembly-CSharp.dll            4,334,592 B（我们的补丁版，2026-11-08 13:10:01）
  BepInEx\plugins\NavalSuite.dll           309,760 B（V0.1-nevsis(1)）
  BepInEx\plugins\FarEngagement.dll         22,528 B（边缘指示器修正版）
  config-example\NavalSuite\*.txt          9 个示例配置，仅在首次安装时复制
  tools\add-l10n.ps1 + l10n-lines.txt      安装时给 parts.csv 追加 13 条新零件名（幂等）
  tools\install.ps1                        安装脚本本体（install.bat 调用；含 BepInEx 检测/下载）
  bepinex.zip                              可选：离线用 BepInEx 5 zip（放包根即优先使用）
  install.bat / 安装.bat                   一键安装（注册表找 Steam 库，失败可粘贴路径或传参）
  uninstall.bat / 卸载.bat                 按备份恢复
  安装说明.txt / 操作说明.txt               UTF-8 BOM，双击即可看
  更新日志.md / 测试清单.md                 修改项与逐项测试步骤
  README.md                                插件完整文档（含历史各节）
  ```

### 51.3 安装脚本行为（已用假游戏目录实测）
- 实现位置：`install.bat` 是薄壳（`chcp 65001` → `powershell -NoProfile -ExecutionPolicy Bypass -File tools\install.ps1`），逻辑全在 `tools\install.ps1`；兼容 PS 5.1（原生命令 stderr 不再触发 NativeCommandError 中止）。
- 找游戏：Steam 注册表（HKCU/HKLM `Software\Valve\Steam`）→ 解析各库 `steamapps\libraryfolders.vdf` → 常见 Steam 库路径 → 手动粘贴（最多 3 次）→ 命令行参数 `install.bat <游戏目录>`。
- 检查 `NavalArt.exe` 存在、`BepInEx\plugins` 存在、游戏未运行。
- **只在首次安装时**备份（以 `Assembly-CSharp.dll.orig_navalsuite` 是否存在判定）：
  - `NavalArt_Data\Managed\Assembly-CSharp.dll.orig_navalsuite`
  - `BepInEx\plugins\NavalSuite.dll.orig_navalsuite`、`FarEngagement.dll.orig_navalsuite`（若原本存在）
- 复制 `gamepatch\Assembly-CSharp.dll` 与两个插件。
- `BepInEx\config\NavalSuite` 不存在时才复制 `config-example\NavalSuite\*.txt`（避免覆盖测试者自己的配置）。
- 调 `tools\add-l10n.ps1`：给 `NavalArt_Data\Localization\parts.csv` 追加缺失的 `n2992`~`n3004` 行（UTF-8 BOM，先备份 `.orig_navalsuite`，重复运行不重复追加）。
- `uninstall.bat`：按备份恢复 ACS/两个插件；没有备份的插件则删除；`parts.csv` 备份不自动还原（避免覆盖测试者后续改动）。

### 51.4 相对 demo 包的差异
- 不覆盖 `NAModToolCore.dll`（本包不需要替换它）；如果测试者要用 demo，先装 demo 再装本包，demo 的扩展版 NMTC 保留。
- 没有 `Mods\` 内容：本插件不需要额外 mod 文件，2992~3004 等零件由插件在运行时克隆注册。
- 多了 `tools\`（本地化追加）与 `测试清单.md`。

### 51.5 验证
- 假目录实测：首次安装 → 备份/复制/配置/本地化追加正常（13 条）；重复安装 → 不重复追加、不覆盖首份备份；卸载 → ACS 恢复原文、插件删除、`parts.csv` 保持已追加内容。
- 包内 `install.bat`/`uninstall.bat` 内容全 ASCII（cmd 按 ANSI 解析 bat，中文路径会乱码，所以脚本本身不写中文、目录名用 `config-example`/`tools`）。
- 中文说明文档写成 UTF-8 BOM，记事本双击可正常显示。
## 第五十二节 安装脚本：BepInEx 检测 + 缺失自动下载（m00448）

### 52.1 需求
用户（m00448）："安装脚本写检测是否有bepin，没有从github自动获取"。
→ 群友机器不一定装过 BepInEx；测试包安装器要能自己检查，缺了就装 BepInEx 5（x64）。

### 52.2 实现
- `install.bat` 改为薄壳：`chcp 65001` → `powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0tools\install.ps1" %*`，失败打印 exit code 后 pause。
- `tools\install.ps1`（UTF-8 BOM + CRLF，PS 5.1 / 7 均可解析）：
  - 参数：`-GameDir`（兼容旧用法）、`-BepInExZip`、`-BepInExVersion`、`-BepInExUrl`、`-BepInExMirror`。
  - 检测：`BepInEx\core\BepInEx.dll` → 读 FileVersion 显示「已安装」；`BepInEx\core\BepInEx.Core.dll` → 判为 BepInEx 6，提示不兼容后 exit 1；两者都无 → 自动安装。
  - 版本选择：GitHub API `/releases?per_page=100` 取最新非 draft/prerelease 的 `v5.*`，资产名匹配 `^BepInEx_win_x64_.*\.zip$`；API 不可用时回退内置 v5.4.23.6。
  - 下载：本地 zip 优先（`-BepInExZip` → `$env:NAVALSUITE_BEPINEX_ZIP` → 包根 `bepinex.zip` / `BepInEx.zip`）；否则按「直连 → ghfast.top → ghproxy.net → gh-proxy.com」逐个试，最多 3 轮重试；curl 全失败后再用 .NET HttpClient 兜底；仍失败打印手动指引并允许粘贴 zip 路径。
  - 安装：`tar -xf` 解包（回退 ZipFile）→ 备份可能被覆盖的 `winhttp.dll` / `doorstop_config.ini` / `.doorstop_version` / `changelog.txt` 为 `*.pre_navalsuite_bepinex` → 复制到游戏目录 → 建 `BepInEx\plugins` → 校验 `BepInEx\core\BepInEx.dll` → 写 `BepInEx\_installed_by_navalsuite.txt`。
  - 卸载：`uninstall.bat` 只还原本包文件，不删自动装的 BepInEx（提示里有手删说明）。
- 文档同步：`安装说明.txt`（前置条件改为自动检测/下载 + 离线兜底）、`更新日志.md`（新增第 6 条）、`测试清单.md`（安装检查新增 4 项）、本节。

### 52.3 两个坑
- **PS 5.1 的 NativeCommandError**：`$ErrorActionPreference = 'Stop'` 下，原生程序写 stderr（如 `curl: (22) ... 504`）会被当成终止错误，脚本只试第一个地址就中止。修法：`Invoke-Native` 包一层（临时把 EA 设 Continue、`2>&1` 收输出、finally 恢复），用返回码判断成败。
- **GitHub 镜像不稳定**：实测直连 504、ghfast.top / gh-proxy.com 间歇 500/504、ghps.cc 返回 376 字节错误页；必须多地址 + 多轮重试，且解包前校验 zip 结构（`BepInEx/core/BepInEx.dll`）才算成功。

### 52.4 实测（假游戏目录 `_t_ns_install\`）
- TEST1 本地 zip：安装成功（core 18 文件、winhttp.dll 26,624 B、`.doorstop_version` 4.6.0、marker、plugins 两个 DLL、ACS 首次备份、9 个示例配置、parts.csv +13 行）。
- TEST2 重跑：识别已安装 5.4.23.6，不重复备份、不重复追加 l10n（"part names already present"）。
- TEST4 伪造 `BepInEx\core\BepInEx.Core.dll`：判定 BepInEx 6 不兼容，exit 1。
- TEST5 联网下载：API 502 时回退内置版本，直连 504 后 ghfast.top 下到 642,076 B → 装好。
- TEST6 `install.bat` 薄壳 + 四路全 504：打印手动指引，exit 1（无崩溃）。
- TEST7 卸载：ACS 还原为原文、插件删除、BepInEx 保留。
- TEST8 重试逻辑：同一网络稍后恢复，第一轮内 ghfast.top 失败、gh-proxy.com 成功（642,076 B）→ 说明多地址回退有效。
- TEST9 全失败路径（`-BepInExUrl` 指向不可达地址）：3 轮重试 + HttpClient 兜底后进入手动指引分支，无崩溃。

### 52.5 发布前验证
1. `tools\install.ps1` 在「无 BepInEx」与「已装 BepInEx 5」两种假目录都通过；`-GameDir` 与双击 安装.bat 行为一致。
2. zip 内 `tools\install.ps1` 首 3 字节 EF BB BF、CRLF 行尾；`install.bat` 全 ASCII。
3. 重新打包后 `certutil -hashfile <zip> SHA256` 记到发布说明（不写进包内 README）。

## 第五十三节 原生飞机弹药体系（m11671：去重 / 同国家挂载 / 四种攻击模组 / 取消 B·TB·DB 图标）

### 53.1 需求（用户原文，m11671）
> 对照翻译文件"<旧项目根>\NavalArt_Data\Localization\parts.csv"剔除重复飞机,提取所有b/tb/db挂载,让同国家飞机均可挂载,先禁用配置表飞机,配置表飞机武器作为单独类型存在,取消b/tb/db图标,确立炸弹(原版是db的采用db攻击模组,b采用b攻击模组)/鱼雷/火箭弹(采用b攻击模组)/导弹(从fa18demo中兼容得来,采用fa18攻击模组),这些都要写成原生修改

拆成七件事：① 剔除重复飞机（配置表克隆机 3001-3004，其中 3003 与原生 733 麦道 F-4C 同名）；② 提取原版所有 B/TB/DB 挂载作为可复用弹药；③ 同国家飞机都能挂同国家弹药；④ 默认禁用配置表克隆机；⑤ 配置表飞机的武器改成独立弹药条目；⑥ 取消 B/TB/DB 机种图标；⑦ 炸弹（B 用轰炸机模组、DB 用俯冲轰炸模组）/鱼雷/火箭（轰炸机模组）/导弹（demo FA18 模组）四类攻击模组全部做进**游戏原生程序集**，而不是 Harmony 拦截。

### 53.2 游戏侧（Assembly-CSharp.dll，原生新增）

**新增文件**（都在 `ilspy\`，由 `acsharp_out\build.rsp` 编译进 `Assembly-CSharp.dll`）：

1. `ilspy\AirWeapon_Missile.cs` —— 原生导弹挂点类型 `public class AirWeapon_Missile : AirWeapon`。字段全部 `[System.NonSerialized]`（不改变 Unity 序列化布局，这是闪退事故的教训）：`missileName / damage / penetration / speed / range / attackRange / count / salvo / bulletType / ammoId`，`ToString()` 输出「名称/伤害/穿深/速度/射程」。
2. `ilspy\NavalAirAmmo.cs` —— 弹药目录与挂载应用（`NavalAmmoKind{Bomb,Torpedo,Rocket,Missile}`、`NavalAttackProfile{None,Bomber,DiveBomber,TorpedoBomber,Rocket,Missile}`、`NavalAmmoDef`、`static class NavalAirAmmo`）：
   - 解析 `ammo.txt`：`ammo.<弹药ID>.<字段> = 值`，字段 `kind / profile / name / nation / damage / penetration / bulletType / count / salvo / speed / caliber / range / height / attackRange`。`range / height / attackRange` 在配置里写**米**，载入时除以 `Game.DISTANCE_RATIO`（=2）换成引擎单位。
   - 解析 `loadouts.txt`：同时支持紧凑格式 `<飞机零件ID> = <弹药ID>,<弹药ID>,...` 与旧格式 `<飞机零件ID>.hardpoint.<序号> = <弹药ID>`（序号允许不连续，空洞保留为空挂点）。
   - `OnAircraftAwake(Aircraft_Rts)`（由 `Aircraft_Rts.Awake()` 末尾调用）：① 先 `RegisterVanillaWeapons` 把原版 B/TB/DB 挂点登记为 `vanilla.<kind>.<名称>` 弹药条目并记下默认挂载（实现「提取所有 b/tb/db 挂载」）；② 再 `ApplyToAircraft` 按 `loadouts.txt` 换装。
   - `ApplyToAircraft`：只处理非机枪挂点；`NationCompatible` 规则见 53.4；换装用 `host.AddComponent(typeof(AirWeapon_Bomb/AirWeapon_Torpedo/AirWeapon_Missile))` + `DestroyImmediate(旧组件)`，保留挂点位置/模型/折叠显隐（`HideOnAircraftWingFolded`），并写回 `aircraft.airWeapons[i]`。
   - `ProfileOf(AirWeapon[], AircraftType)` 决定攻击模组：导弹 > 火箭 > 鱼雷 > 炸弹；炸弹再按机种分 B（`Bomber`）与 DB（`DiveBomber`）。另有 `MaxStandoffRange / KindOf / Find / CompatibleFor / ExportVanillaLoadouts / GetShownLoadout / Reset / NoteDemoLaunch / NormalizeId`（`Find` 会去掉 `ammo.` 前缀再查，避免 `loadouts` 里写 `ammo.ffar` 查不到）。
3. `ilspy\NavalDemoMissile.cs` —— demo（FA18_Demo_For_Friends）空基导弹桥：`Available` + `TryLaunch(Aircraft_Rts, Ship_Manager, AirWeapon_Missile)`，反射扫 `PartAircraftMissileRunner`（`Instance`/`s_instance`、`TryStartAutoAttack`）与 `PartAircraftProxy`（`missileLaunchDistance`）。demo 缺席时只打一条日志并返回 false → 自动退化为高速直射弹，**不是硬前置**。

**原生修改点**（保持原版结构，只改分派条件）：

- `ilspy\Aircraft_Rts.cs`：`Awake()` 末尾加 `NavalAirAmmo.OnAircraftAwake(this);`。
- `ilspy\Squadron.cs`：
  - `ReInitilizeSquadronAirWeapon()` 开头对每架飞机 `NavalAirAmmo.ApplyToAircraft(plane)`；挂点收集门禁从「按机种过滤」改为「机枪只给战斗机；其余非机枪挂点一律收集」→ 战斗机也能带炸弹/鱼雷，攻击机之间可互换。
  - `HasRocketWeapon()` → `HasAnyStandoffWeapon()`、`GetRocketAttackRange()` → `GetStandoffRange()`（含新增 `HasMissileWeapon()`、`GetMissileAttackRange()`、`GetStandoffRange()`），导弹与火箭都算防区外武器。
  - `TickAttackDeploying()`：`NavalAirAmmo.Enabled` 时按 `ProfileOf` 覆盖站位——导弹/火箭在防区外（`GetStandoffRange()` 外缘）齐射、鱼雷按 TB 站位、炸弹按 B/DB 直接压到目标上空；释放门禁改为「战斗机只有纯机枪（Profile=None）才走扫射」，战斗机挂炸弹/鱼雷也会进入投放流程。
  - `ReleaseWeapon()`：新增 `hasMissile` 分支 → `ReleaseMissile(plane, weapon)`：优先 `NavalDemoMissile.TryLaunch(...)`（走 demo 的 FA18 攻击模组），失败按瞄准点 `DelayFireBomb(...)` 齐射回退（不新增 RPC，天然联机可用）。
- `ilspy\SquadronAIHelper.cs`：`GetAttackAltitude` 改为按实际挂载：导弹 → High；火箭/炸弹 → High（火箭按需求采用 B 轰炸机模组：高空接近、防区外齐射）；鱼雷 → Low。`GetAttackDir`：鱼雷且无防区外武器 → 侧向 `-right`，其余正面 `-forward`；接战距离 `num = Mathf.Max(5000, GetStandoffRange()*2)`。
- `ilspy\UI_AirplaneTypeTip.cs`：`InitializeTip()` 开头——`NavalAirAmmo.HideLegacyTypeIcons` 且类型为 Bomber/DiveBomber/TorpedoBomber 时清空 `typeText`、`bg.enabled=false`、tip 置空并 return（**取消 B/TB/DB 图标**；F/R/DM 图标保留）。
- `acsharp_out\build.rsp` 追加三个新文件（`NavalAirAmmo.cs`、`AirWeapon_Missile.cs`、`NavalDemoMissile.cs`）。

### 53.3 插件侧（NavalSuite.dll）

- 新增 `navalsuite\Modules\AirPlus\NavalAmmoBridge.cs`（纯反射，无编译期依赖）：解析 `NavalAirAmmo` 类型，反射 `Enabled / LoadCatalog(string) / LoadLoadouts(string) / Revision / ExportVanillaLoadouts()`；`Initialize()` 时读配置目录的 `ammo.txt` 全文 → `LoadCatalog`、`loadouts.txt` 全文 → `LoadLoadouts`，成功后置 `Enabled=true`，日志形如：
  `[弹药] 原生弹药系统已启用：弹药 5 条、挂载 2 行、Revision=2`
  类型不存在只打一条 Info（`[弹药] 原生弹药系统尚未就绪，本次跳过（NavalAirAmmo 不存在…）`）；`OnReload()`（F5）会重新载入。`loadouts.txt` 不存在时用 `ExportVanillaLoadouts()` 生成模板（内容即原版扫描出的挂载）。
- `AirPlusModule.cs`：`Initialize()` 调 `NavalAmmoBridge.Initialize()`、`OnReload()` 调 `Reload()`；`SeedAircraft()` 增加默认键 `global.enableClonedAircraft = 0`。
- `AircraftCloneService.cs`：`global.enableClonedAircraft=0` 时 `ApplyAll()` 跳过 `ApplyClones/RefreshClones`，日志「跳过生成 N 架配置表克隆机（武器数值见 ammo.txt）」；`SelfHealRegistration()` 首行直接 return（否则禁用时每 5 秒反复 ApplyAll）。basePartId 修正 / 远程轰炸机 / 隐藏零件 / 装甲覆盖路径保持不变。把值改回 1 并 F5 可恢复克隆机。
- `editor.ps1`：表树从 9 个节点扩到 11 个，新增「弹药目录（ammo.txt · 原生弹药）」与「飞机挂载（loadouts.txt · 挂点→弹药）」两页，含中文字段说明、缺表自动生成示例、紧凑行原样回写；仍是 UTF-8 with BOM。
- `Core\Tables.cs`：补两张表的表头文案（ammo 的 kind 支持 missile、加 nation；loadouts 说明两种写法）。

### 53.4 规则细节

- **同国家通用挂载**：弹药条目可用 `ammo.<id>.nation = USA`（缺省 `Others`）。`NationCompatible` = 弹药国家为 `Others` → 任何国家都能挂；否则零件 `PartAttribute.nation` 必须与弹药国家相同。因此「美国飞机都能挂美国弹药」，跨国家仍受限。
- **配置表飞机的武器独立成弹药**：`3001`（1000kt B-43 核弹）→ `ammo.nuke`（damage 1,165,000,000 / HE / count 1）；`3002`（FAB-5000）→ `ammo.fab5000`（damage 68,800 / AP / penetration 305 / count 1）。克隆机本身默认不生成，这些弹药作为可挂载类型保留，在编辑器的「弹药目录」里可改数值，在「飞机挂载」里指派。
- **四类攻击模组**：炸弹（B 机种 → `Bomber` 高空水平投弹；DB 机种 → `DiveBomber` 俯冲投弹）、鱼雷（掠海侧向进入 + 入水检查）、火箭（`attackRange > 0` 的炸弹类，按 B 模组高空防区外齐射，`salvo` 控制齐射数）、导弹（`AirWeapon_Missile`，优先 demo FA18 模组，缺席退化为直射弹）。
- **ammo.txt 现有条目**：`ammo.bomb`、`ammo.torpedo`、`ammo.ffar`（FFAR 火箭，damage 200 / SAP / count 57 / attackRange 7400 米 / salvo 4）、`ammo.nuke`、`ammo.fab5000`；注释里给了 `ammo.asm.*`（missile）示例。demo 在线时插件还会自动登记 `demo.asm.<飞机ID>` 等条目。
- **loadouts.txt 现有内容**：`881.hardpoint.5 = ammo.ffar`、`693.hardpoint.2 = ammo.ffar`（旧格式，原生解析器直接支持，无需转换）。

### 53.5 部署与验证（本次实测）

- 游戏侧：`acsharp_out` 编译 `exit=0` → `Assembly-CSharp.dll` **4,351,488 字节 2026/11/8 18:59:43** → 部署到 `<旧项目根>\NavalArt_Data\Managed\`（备份 `Assembly-CSharp.dll.pre_airammo.bak` = 4,334,592，17:47:35）。
- 插件侧：`build.ps1` → `files=58 refs=203 errors=0 warnings=7`，`NavalSuite.dll` **318,976 字节** → 部署到 `<旧项目根>\BepInEx\plugins\`（备份 `NavalSuite.dll.pre_airammo.bak` = 309,760）。
- 单次启动冒烟（55 秒，之后手动关闭；未反复启动）：
  - 进程存活，`Player.log` 中 `corrupted=0`、`Crash!!!=0`；
  - `LogOutput.log` 关键行：`[弹药] 原生弹药系统已启用：弹药 5 条、挂载 2 行、Revision=2`；`[AirPlus] 已加载，克隆机型 已关闭（global.enableClonedAircraft=0，3001-3004 等配置表克隆机不生成）；隐藏零件 4 个`；`[AirPlus] global.enableClonedAircraft=0，跳过生成 4 架配置表克隆机（武器数值见 ammo.txt）`；
  - 仍然存在一条既有警告（与本改动无关，历史遗留）：`SquadronInitLogPatch -> HarmonyException: Ambiguous match (class=Squadron, methodname=InitializeSquadron)`。
- 游戏内验证清单：
  1. 机库不再出现 3001-3004；`aircraft.txt` 会自动多出 `global.enableClonedAircraft = 0`。
  2. 中队面板里 B/TB/DB 的机种图标消失（F/R/DM 保留）。
  3. 战斗机可以挂炸弹/鱼雷/火箭并真的投放；B 机种挂火箭会在高空防区外齐射。
  4. 编辑器的「弹药目录」「飞机挂载」两页可增删条目并保存（F5 生效）。
  5. 装 demo 时挂 `demo.asm.<ID>` 弹药走 demo 的 FA18 攻击模组；卸掉 demo 后同一飞机退化为高速直射弹，不报错。

### 53.6 已知限制
1. 火箭弹视觉仍沿用原版 `AerialBomb` 模型（没有新的火箭弹体模型）。
2. 大齐射（例如 228/285 发）在联机下网络峰值较高，建议单人/主机使用。
3. 导弹在 demo 缺席时是「高速直射炸弹」，没有制导。
4. `attackRange` 在 `ammo.txt` 里写米，但 `AirWeapon_Bomb.attackRange` 字段本身是引擎单位——直接改代码时要注意换算（`NavalAirAmmo` 已代做）。
5. 20 中队、克隆机甲板读档等旧限制不变。

---

## 五十四、配置表 UI 拆分：飞机本体 / 弹药 / 挂载编辑器（m11936）

### 54.1 需求
用户原文（m11936）：

> 优化配置表ui,将飞机本体和飞机弹药的编辑拆分开

原来的「飞机」页把飞机本体参数（机种、速度、血量、攻击半径、克隆关系、投放参数）和挂点弹药（`<ID>.hardpoint.<n>`、`loadouts.txt`）混在一起，字段提示也只有克隆/投放那几项，实际挂载要手写配置文件。

### 54.2 改动（`navalsuite\editor.ps1`，2,395 → 3,005 行）
1. **表名拆分**
   - `aircraft` → 「飞机本体（克隆/性能/投放）」
   - `ammo` → 「弹药目录（ammo.txt · 弹药定义）」
   - `loadouts` → 「飞机挂载（挂点→弹药 · 挂载编辑器）」
2. **工具条新增「挂载编辑器…」**（`$btnMount`，点击 `Show-LoadoutEditor`），这是编辑挂载的主入口：
   - 左列：搜索框、机种下拉（全部/战斗机 F/轰炸机 B/鱼雷机 TB/俯冲轰炸机 DB/侦察机 R）、飞机列表框、**滑动条按飞机编号滑动选择**（TrackBar 与列表联动）。
   - 列表每行：`◆N` 表示已配置 N 个挂点、`○` 表示未配置，后面是 `ID · 名称 [机种]`。`◆/○` 由 `Get-AllLoadouts` 一次读完整份 `loadouts.txt` 得出（不逐行读盘）。
   - 右侧：当前飞机标题、「挂载：未配置（继承 aircraft.txt 里的默认挂载）」或已配摘要、10 行「挂点 0~9」下拉。下拉项 = `（保持原版 / 不配置）` + `ammo.txt` 里每条弹药的 `ammo.<id> · 名称 · 类型`，选中后右侧显示该弹药的伤害/每挂点数量/齐射/攻击距离摘要。
   - 底部：「保存这架」「清空挂载」「复制到同机种全部飞机」「关闭」+ 状态行。
   - 保存写 `<飞机ID>.hardpoint.<序号> = ammo.<弹药ID>    # 由「挂载编辑器」写入`；首次保存前把 `loadouts.txt` 备份为 `loadouts.txt.bak_mount_<yyyyMMdd_HHmmss>`；未配置的挂点不写行（继承原版）。
   - 「复制到同机种全部飞机」按 `_part_defaults.txt` 反推的机种（或 `aircraft.txt` 的 `aircraftType`）批量写同名挂载。
3. **页面提示**：飞机页只提示「本体参数，挂点与弹药请用工具条「挂载编辑器…」」；飞机详情多一行「挂载已拆到独立的「飞机挂载」页」；挂载页提示「选飞机编号 → 逐个挂点选弹药，保存自动写入 …」；弹药页提示「这里定义弹药本身」。
4. **兼容两种 loadouts 写法**：紧凑行 `<飞机ID> = ammo.a,ammo.b` 与逐挂点 `<飞机ID>.hardpoint.<n> = ammo.x`（挂点序号允许空洞），读取/写回都支持。
5. `[switch]$MountTest`：自动化 GUI 冒烟开关（1500ms 后打印诊断 + 截图到 `<旧项目根>\dist\_mount_ui_test.png` 并关闭对话框，exit 0），便于无人值守回归。

### 54.3 实测
- `ParseFile` 解析 0 错误。
- 临时配置副本上函数级测试：弹药目录 `bomb/torpedo/ffar/nuke/fab5000`、`Save-LoadoutSlots 881 @{0='ammo.ffar';2='ammo.torpedo'}` → 写回 2 行、读回一致、清空归零。
- `-SelfTest` exit 0（各表分节、25271 条原版数值、自动补齐 dry-run 正常；「缺中文 11 个」是既有基线）。
- `-Probe` exit 0（飞机 6 类：轰炸机 26/俯冲 53/战斗机 45/侦察机 35/鱼雷机 29/未分类 2）。
- `-MountTest` exit 0：189 架、189 行、挂点下拉 6 项；截图（1030×700）确认滑动条/提示/按钮不再互相遮挡。
- 已部署到 `<旧项目根>\editor.ps1`（139,213 字节，旧版备份 `editor.ps1.bak_mount`）。

### 54.4 用法
1. 打开 `<旧项目根>\editor.ps1`（或测试包里的编辑器）。
2. 「飞机本体」页改机种/性能/克隆参数；「弹药目录」页定义/调整弹药（`ammo.<id>.kind = bomb|torpedo|rocket|missile` 等）。
3. 工具条 **挂载编辑器…** → 搜索或滑动条选飞机编号 → 给挂点 0~9 选弹药 →「保存这架」（或「复制到同机种全部飞机」）。
4. 游戏内 `F5` 重载配置即生效；清空挂载会恢复继承原版挂载。

## 五十五、新版本（<游戏目录> 0.20.4）插件化移植（m11897，阶段一）

### 55.1 需求原文（m11897）
"<游戏目录>"是新版本,校验和清理多余文件,包括多余调试日志,尽可能以插件的形式移植到新版本,解析fa18demo(以下简称fa18)的数据链,我要思考它的雷达系统和飞机和本插件的兼容度(以后简称suilt),多个插件均已suilt打头,新增a中队类型,新增船坞内挂载编辑器,选取挂载,然后通过选择飞机编号(允许滑动选择)配置

### 55.2 清理与备份（不动任何原版资源）
- 新版本原来是「官方 0.20.4 + fa18 demo 套件」：`Assembly-CSharp.dll` 是 demo 的 4,980,736（含 demo 那一行 `PartMissileLockSystem.Ensure()`）、`NAModToolCore.dll` 是 demo 扩版 165,888、`Mods\fa18final` 已装。
- 备份目录 `<旧项目根>\demo\zeigames_backup\`：
  - `Assembly-CSharp.dll.orig_demo`（新版本**原版** ACS 4,980,736）
  - `NAModToolCore.dll.orig_demo`（官方 17,920）
  - `plugins_stale\NavalSuite.dll`（309,760）、`FarEngagement.dll`（22,528）
- 已从新版本目录移除的：`Managed\Assembly-CSharp.dll.orig_demo`、`Managed\NAModToolCore.dll.orig_demo`（demo 安装残留）、`BepInEx\plugins` 里旧版 NavalSuite / FarEngagement。
- 新版本已装 BepInEx 5.4.x（`winhttp.dll` + `doorstop_config.ini` + `BepInEx\core`），来源是本机测试包安装样本。

### 55.3 移植策略：零 ACS 修改，全部插件化
旧版 `<旧项目根>` 的 ACS 是被我们重建过的（加了 `playerVisualContact/playerRadarContact`、`NavalRadarContacts`、`AirWeapon_Missile`、`NavalAirAmmo` 等）。新版要保持原版 DLL，因此新增兼容层，同一份插件源码在新旧两版都能跑：

1. `navalsuite\Core\GameCompat.cs`（新文件）
   - 接触状态：有原生字段就直接写；没有就 `ConditionalWeakTable<Ship_Manager, ContactState>` 存，并用原版 `SetVisibleByPlayer` 控剪影。
   - 炮塔射程：新版 `Weapon_Turrent.maxRange` 是只读属性（getter = `IsUsingHighArcTrajectory() ? highArcMaxRange : lowArcRange`），兼容层改写这两个底层字段。
   - 零件外观：新版走 `PartAttribute.CopyAppearanceFieldsFrom`（没有 `ChangeMaterial/ChangeColor`），旧版仍走原方法。
   - 船坞合批：新版**没有 `DockBatcher` 类型**，兼容层做成空操作并只提示一次。
   - 火箭参数：旧版写 `AirWeapon_Bomb.attackRange/rocketSpeed/salvo` 字段（原生逻辑继续读），新版同时写 `ConditionalWeakTable`，供插件侧逻辑读。
2. `navalsuite\Modules\Radar\NativeGatePatch.cs`（新文件）：新版没有原生门控时，用 Harmony 补丁接管
   - `UI_OthershipInfo.LateUpdate`（头顶血条/名称/距离）
   - `UI_PartHPVisualizer.LateUpdate`（零件血条）
   - `UI_Radar.UpdateRadar`（雷达小点）
   - `Weapon_Camera.LockShip / LockSquadron / TickLockTarget`（锁定）
   - `Enemy_Manager.BestTargetFrom`（AI 选目标）
   旧版 `GameCompat.HasNativeContacts == true` 时这些补丁全部直接放行，不重复门控。
3. 武器覆盖表里的 `maxRange` 改走 `GameCompat.SetTurretMaxRange`，不再走反射找字段。

### 55.4 编译与启动验证（本轮）
- 新版引用编译：`build.ps1 -ManagedDir '<游戏目录>\NavalArt_Data\Managed' -CoreDir '<游戏目录>\BepInEx\core'` → `files=60 refs=203 errors=0 warnings=7`，`NavalSuite.dll` **326,656 字节**。
- 旧版引用编译：同尺寸、`errors=0`（同一份源码）。
- 部署：`<旧项目根>\BepInEx\plugins\NavalSuite.dll` 与 `<游戏目录>\BepInEx\plugins\NavalSuite.dll` 都是 326,656（旧版备份 `NavalSuite.dll.pre_zeigames_compat.bak`）。
- 新版单次启动（50 秒后主动关闭）：进程存活、`Player.log` 无 `corrupted`/`Crash!!!`、BepInEx `补丁类成功 96/97`（唯一失败仍是历史遗留的 `SquadronInitLogPatch` 二义性）、`maxRange` 反射警告 0 条。

### 55.5 尚未完成（按 m11897 的余下事项）
- 新版没有原生弹药体系（`NavalAirAmmo/AirWeapon_Missile` 只存在于旧版 ACS）→ 新版里火箭/导弹的释放逻辑必须由插件 `Prefix` 接管 `Squadron.ReleaseWeapon / TickAttackDeploying`，本轮只完成「数据可用」。
- `suilt` 前缀的多插件拆分。
- 新增 A 中队类型（新版 `AircraftType` 枚举未变，只能在插件层做配置 + UI 标签 + 攻击剖面）。
- 船坞内挂载编辑器（按飞机编号滑动选择、逐挂点配置）。
- fa18 数据链（`PartFleetDatalink`/`PartMissileLockSystem`）与新版的兼容评估与接入。

## 五十六、新版 ZeiGames 阶段二：A 中队 / 新版火箭导弹 / 船坞挂载编辑器 / suilt 命名（m11897 / m12323）

### 56.1 新版（0.20.4）为什么必须改插件侧
新版 `Assembly-CSharp.dll` 是全新构建（Unity 2021.3.34f1，4,980,736 字节），原版**没有**我们在旧版 ACS 里加过的东西：

| 旧版 ACS 有的 | 新版 | 我们的做法 |
| --- | --- | --- |
| `Ship_Manager.playerVisualContact / playerRadarContact / SetPlayerContacts` | 没有 | `Core/GameCompat.cs` 用 `ConditionalWeakTable` 存接触状态，配 `Modules/Radar/NativeGatePatch.cs` 六个 Harmony 门控（血量面板 / 零件血量 / 雷达点 / 锁定舰 / 锁定中队 / AI 选目标），旧版有原生字段时自动让行 |
| `AirWeapon_Bomb.attackRange / rocketSpeed / salvo` | 没有 | `GameCompat.RocketInfo`（CWT）+ `SetRocket/SetMissile`；旧版仍然双写原生字段，两版行为一致 |
| `Squadron.HasRocketWeapon / GetRocketAttackRange / ReleaseWeapon 的火箭分支` | 没有 | `Modules/AirPlus/AirAttackRuntime.cs` 用 Postfix/Prefix 在插件侧接管投放（`ReleaseWeapon` Prefix + `TickAttackDeploying` Postfix） |
| `PartAttribute.ChangeMaterial / ChangeColor` | 没有 | `GameCompat.ApplyAppearance` → 新版用 `CopyAppearanceFieldsFrom` |
| `Weapon_Turrent.maxRange` 可写字段 | 只读属性（`IsUsingHighArcTrajectory ? highArcMaxRange : lowArcRange`） | `GameCompat.Get/SetTurretMaxRange`；`WeaponsModule` 的 `maxRange` 覆盖也改走它 |
| `DockBatcher` | 类型不存在 | `GameCompat.ResetDockBatcher / SetDockBatchMinParts` 空操作（只打一条 Info） |

### 56.2 A 中队（攻击机中队合并）
- 需求：新增 A 中队类型（B/TB/DB 混编，攻击剖面按挂载决定）。
- 实现：`Modules/AirPlus/AttackSquadron.cs`
  - `AttackSquadron.IsAttacker(AircraftType)`：Bomber / TorpedoBomber / DiveBomber 视为同一族。
  - `UI_SquadronPanel.ProcessDockSquadron` 的 **Postfix**：原版先按「同机种」入队，之后我们按 `loadAircraftIndex` 把「机种不同但属于攻击机族、且还没入队」的飞机补进 `aircraftList`（顺带 `SetTrailColor`、`assignedDockSquadron`），并修正返回值。
  - 开关：`world.txt` 的 `global.attackSquadronMerge`（默认 `true`）。
- 重要坑：新版对 `ProcessDockSquadron` 挂 **Prefix 会直接 `HarmonyException: IL Compile Error`**（旧版同写法没事，连原本可用的 `ProcessDockSquadronTypePatch` 也失败）→ 只能 Postfix。
- 实测：新版启动 `补丁类成功 99/100`，唯一失败仍是历史遗留的 `SquadronInitLogPatch -> Ambiguous match`（不影响功能）。

### 56.3 新版火箭弹 / 导弹投放（插件侧）
- `AmmoCatalog` 新增 `AmmoKind.Missile`（ammo.txt 里 `kind = missile`），兼容 B/DB/TB 挂点：
  - 参数写进 `RocketInfo`：`AttackRange / Speed / Salvo / Damage / Penetration / BulletType / AmmoId / IsMissile`。
- `AirAttackRuntime.NewVerAirAttack.TryRelease(Squadron)`：
  - 取 `attackShipTarget`（没有则 `manualAttackPosition`），算全挂点最大 `AttackRange`，超距不投。
  - 每架飞机每个挂点：导弹按 `salvo` 齐射（延迟 0.15s/发，默认速度 600），火箭按 `bomb.count` 连投（延迟 0.04s/发，默认速度 250，散布 ±18/±8），统一走 `Squadron.DelayFireBomb(...)`。
  - 投放完置 `weaponFired = true`、`CmdToggleAirWeaponDisplay(false)`、`squadronPathFinder.StartPath()`（与原版一致）。
  - 旧版 ACS（`GameCompat.NativeRocketSupport == true`）自动让行，仍用原生火箭逻辑。

### 56.4 船坞内挂载编辑器（F8）
- `Modules/AirPlus/DockLoadoutEditor.cs`，IMGUI 窗口 `19527`，只在船坞（`Builder_Camera.instance.parent != null`）显示，**F8** 开关。
- 左侧：搜索框 + 飞机列表（原版全部 `PartClass.Aircraft` 零件 + `aircraft.txt` 里配置过的 ID，名称走 `TranslationEngine`），中间/顶部滑动条可按飞机编号滑动选择；右侧：「挂点 0~9」10 个下拉，点开是自绘弹药菜单（`KindLabel · 名称 (伤害/穿深)`）。
- 保存直接写 `loadouts.txt` 的 `<飞机ID>.hardpoint.<序号> = ammo.<弹药ID>`（同时清掉该机旧行），状态栏提示“F5 生效”；另有「清空挂载」「复制到同机种全部飞机」。
- 与配置表编辑器里的「挂载编辑器…」共用同一份 `loadouts.txt`，两处等价。

### 56.5 插件命名 suilt
- `Core/Suite.cs`：`[BepInPlugin("suilt.navalsuite", "suilt.NavalSuite", Version)]`；日志、配置目录名不变（`NavalSuite` 配置目录保留，避免迁移）。
- 新版部署为 `BepInEx\plugins\suilt.NavalSuite.dll`，旧版仍为 `NavalSuite.dll`；版本显示仍 `V0.1-nevsis(1)`（只改这一行即可换版号）。

### 56.6 部署与验证（本轮实测）
- 编译：`files=63 refs=203 errors=0 warnings=7`，`out\NavalSuite.dll` **336,384 字节**（新旧两个引用目录都 0 错误）。
- 部署：
  - 旧版 `<旧项目根>\BepInEx\plugins\NavalSuite.dll`
  - 新版 `<游戏目录>\BepInEx\plugins\suilt.NavalSuite.dll`
- 新版启动实测（单次）：`Loading [suilt.NavalSuite 2.0.0]`、`补丁类成功 99/100`、模块 8 个、`world=42` 条（含 `attackSquadronMerge`）、`[补给] 已克隆 8 个补给件`、`[倒角] 几何自检通过`、`[雷达] 条目 74 个…目视剪影 30km`、`[版本] V0.1-nevsis(1)`、无 corrupted / crash。
- 游戏内验证清单：
  1. 进船坞按 **F8**，滑动条换飞机，给挂点选弹药 → 保存 → 看 `loadouts.txt` 是否写入。
  2. 造一架 B 和一架 TB，进中队面板（Y），看能否放进同一个中队（A 中队）。
  3. 带火箭挂点（`ammo.txt` 里 `attackRange` > 0 的 bomb）的飞机出击，看是否在射程外齐射。
  4. 带 `kind = missile` 的挂点，看是否长距离齐射（demo 在线时优先走 demo 的导弹模组）。

### 56.7 已知限制
- A 中队只是放行混编，**中队图标/机种标签仍是 B/TB/DB 原版三套**（没有单独的「A」图标），因为 `AircraftType` 枚举是原生的、改它会影响存档。
- 新版导弹没有制导（除非 demo 的 `PartAircraftMissileRunner` 在线），视觉仍是原版炸弹模型。
- `SquadronInitLogPatch` 的 Ambiguous match、新版 `ProcessDockSquadronTypePatch` 的 IL Compile Error 属已知无害警告。
## 五十七、原版飞机弹药提取 + 源码改动迁移核对（m12554）

### 57.1 需求
> 通过直接改游戏源码的内容你迁移了吗,同样的,从游戏原本的飞机配置中提取各种弹药

### 57.2 原版飞机弹药提取（已实现）
- 新增 `navalsuite\Modules\AirPlus\VanillaAmmo.cs`：从 `_part_defaults.txt` 读出所有带 `aircraftType` 的原版飞机（本次 188 架），逐架 `Mod_Manager.LoadPart(false, id, "")` 取预制体读 `Aircraft_Rts.airWeapons`，按「类型+名称+数值」去重后生成弹药条目，并把每架飞机的原版挂点写成默认挂载。
- 写入方式全部用 `SetDefault`：只补缺、不覆盖玩家改过的行；`ammo.txt` 里生成 `ammo.va.bomb.N` / `ammo.va.torp.N`（名称沿用游戏里的 `bombName`/`torpedoName`，数值为原版 damage/penetration/bulletType/count、鱼雷 speed/caliber/range/height），`loadouts.txt` 里生成 `<飞机ID>.hardpoint.<n> = ammo.va.*`。
- 分帧执行（每 0.5s 处理 4 架），入口 `VanillaAmmo.Tick()` 挂在 `Core\Suite.cs` 的 `Update()` 性能块里（`PartDefaults.Tick()` 之后）。
- 实测（新版）：`[Ammo] 已从原版飞机配置提取 79 种弹药、237 个默认挂点（新条目 79 条）`；`ammo.txt` 4,319 → 41,212 字节，`loadouts.txt` 1,022 → 30,429 字节；启动不崩（`corrupted=0 / Crash=0`）。
- 旧版同样在跑（`[Ammo] 准备从原版飞机配置提取弹药：188 架飞机`，进程存活、无崩溃）。

### 57.3 旧版「直接改 ACS」的内容 → 插件化迁移状态
已迁移（新版纯插件、零 ACS 修改）：
- 舰船目视/雷达接触字段 → `Core\GameCompat.cs` + `Modules\Radar\NativeGatePatch.cs`；
- 雷达门控（其它舰信息面板、零件血条、雷达点、锁定、AI 选目标）→ `NativeGatePatch`；
- 炮塔 `maxRange` 只读属性 → `GameCompat.SetTurretMaxRange`（写 `lowArcRange`/`highArcMaxRange`）；
- 零件外观复制（`ChangeMaterial`/`ChangeColor` 已不存在）→ `GameCompat.ApplyAppearance`（新版 `CopyAppearanceFieldsFrom`）；
- 船坞合批器不存在 → `GameCompat.ResetDockBatcher` 空操作；
- 火箭/导弹参数与释放（旧版 ACS 的 `AirWeapon_Bomb` 三字段 + `ReleaseRocket`）→ `GameCompat.RocketInfo`（CWT 存参数）+ `Modules\AirPlus\AirAttackRuntime.cs`（Prefix `Squadron.ReleaseWeapon` / Postfix `TickAttackDeploying`）；
- 20 中队上限 → `TacticalControl.Initialize()` 直接写 `Game.MaximumSquadronCount`；
- 补给/维修、倒角切下按钮、画线填充、数据链桥、弹药目录/挂载编辑器均为插件实现（旧版也走同一套）。

仍只存在于旧版 ACS（新版尚未做插件等价物，属已知缺口）：
1. `ilspy\BuilderMultiTools.cs`：框选、悬停 ID、右键菜单、批量删除、镜像同步、gizmo 整批撤销（新版 `ZigEditor` 类型带命名空间，需按新版签名重写）；
2. `ilspy\ZigEditor\EditorObjectSelection.cs` / `EditorUndoRedoSystem.cs` / `TranslationGizmo.cs` / `RotationGizmo.cs` 的多选/gizmo/撤销改造；
3. `UI_RTSCommandPanel` 的 20 中队按钮扩容与 `~`+1~0 选择、底栏两排图标（新版只设了上限，UI 仍 12 个按钮）；
4. `UI_AirplaneTypeTip` 隐藏 B/TB/DB 图标（新版仍显示）；
5. `SquadronAIHelper.GetAttackAltitude` 的导弹/火箭高空剖面；
6. `Squadron.ReInitilizeSquadronAirWeapon` 收集门禁放宽（战斗机挂炸弹/鱼雷时仍会被原版过滤）；
7. `NavalDemoMissile` 的 demo 空基导弹发射接管（新版插件导弹只走 `DelayFireBomb` 回退）；
8. 2992 倒角模具的存档/缩放白名单、`parts.csv` 的 `n2992`~`n3004` 本地化补丁（数据侧）。

### 57.4 部署
- 双版本编译：`files=64 refs=203 errors=0 warnings=7`，`out\NavalSuite.dll` 340,480 字节；
- 新版 `<游戏目录>\BepInEx\plugins\suilt.NavalSuite.dll`、旧版 `<旧项目根>\BepInEx\plugins\NavalSuite.dll` 均已部署；
- 新版冒烟：存活、`补丁类成功 99/100`（唯一失败仍是历史 `SquadronInitLogPatch` 的 Ambiguous match）、无 corrupted/crash。

## 五十八、新版 ZeiGames 阶段三：把旧版 ACS 的 8 项能力全部插件化（m12646）

### 58.1 需求

用户原文（m12646）："全部补完" —— 把第五十七节列出的 8 项「只存在于旧版 ACS」的能力，在新版本 `<游戏目录>` 用插件全部补上（新版保持零 ACS 修改）。

### 58.2 八项逐项落地

1. **取消 B / TB / DB 机种图标**（`Modules\AirPlus\AirMountPatches.cs` · `LegacyTypeIconPatch`）
   `UI_AirplaneTypeTip.InitializeTip` Postfix：机种为 Bomber / DiveBomber / TorpedoBomber 时清空 `typeText`、`bg.enabled = false`、tooltip 置空。弹药与机种已解耦，图标不再代表武器。
2. **火箭/导弹高空攻击剖面**（同文件 · `StandoffAltitudePatch`）
   `SquadronAIHelper.GetAttackAltitude` Postfix：只要队里有火箭/导弹挂点就强制 `PathFindingAltitude.High`（新版原版只有 TB=Low、其余 High）。
3. **挂点收集放宽**（同文件 · `CollectAllAirWeaponsPatch`）
   `Squadron.ReInitilizeSquadronAirWeapon` Postfix：重建 `airWeapons` 为「全队所有非空挂点（去重）」，机枪只在战斗机队收集。修掉原版「按机种过滤 + AddRange 重复添加」两个问题，战斗机挂炸弹/鱼雷也能投放。
4. **fa18 demo 空基导弹发射接管**（`Modules\AirPlus\AirAttackRuntime.cs` · `DemoMissileApi`）
   导弹挂点优先反射调用 demo 的 `PartAircraftMissileRunner.Instance.TryStartAutoAttack(proxy, target)`；成功则不再打直线弹，失败/未装 demo 自动回退。demo 未装只解析一次后永久跳过。
5. **2992 倒角模具：体积缩放**（`Modules\Builder\Cavity2992Patches.cs` · `CanVolumeScale2992Patch`）
   新版 `Builder_Camera.CanVolumeScale` 的白名单不含 2992 → Postfix 放行。
6. **2992：存档 / 读档**（同文件 · `Save2992VertexDataPatch`）
   新版 `SaveSinglePart` 只给 701 写 `<vertexData>`；Postfix 给 2992 补同样 24 个顶点属性 + `sym`。读档沿用原版 `RunTime_Manager.LoadSinglePartXml` 的解析，无需改。
7. **2992：修改面板（顶点编辑 + 切下）**（同文件 · `Cavity2992Panel.Tick()`）
   新版 `UI_ModifyPanel.InitializePanel` 体量过大，Harmony Postfix 会 IL Compile Error，改为每帧检测：选中 2992 且面板 `part.Id == "2992"`、`vertexEditHull == null` 时，反射设置 `vertexEditHull` 并调用面板自带的 `BeginPartTypeGroup()` / `AddInfoForVertexEditHull()`。
8. **新版 20 中队 UI + 底栏两排 + `~`+1~0**（`Modules\Tactics\RtsSquadronUi.cs`，队友 rts-squadron-ui 交付）
   `UI_RTSCommandPanel.Awake` Postfix 把 `unitButtons` 12→22（`[0..9]`=中队1-10、`[10..19]`=第二排、原自舰/尾格移到 `[20]/[21]`）；`InitializeRTSCommandPanel` Prefix 整体替换（防监听累积、找回空中中队、写 `playerShipUnit`）；`KeyCodesUpdate` Prefix 只接管按住 `~` 时的 1~0；`UI_PlayerListPanel.ProcessToggle` 拦 `~`；`Tick()` 每 30 帧重排/自愈。
9. **新版多选/批量删除/框选**（`Modules\Builder\BuilderMultiSelect.cs`，队友 builder-multiselect 交付）
   调查发现新版 stock ACS 已原生具备 Shift 框选、X/Delete 批量删除（一条撤销）、整批 gizmo + 一条撤销 + 镜像同步；唯一缺口是「不按修饰键直接左键拖框」。模块只在越过 `distanceThreshold` 后反射 `BuilderBoxSelector.Begin(起点)` 播种原版框选手势，其余全部复用原版；另补右键菜单（复制/删除/选中同 ID/隐藏）。旧版自动让行。
10. **本地化**：新版本 `NavalArt_Data\Localization\parts.csv` 追加 `n2992`~`n3004` 共 13 行（备份 `.bak_navalsuite`，UTF-8 BOM 保持）。

### 58.3 接线（`Core\Suite.cs`）

- `Update()`：`TacticalControl.Tick()` 后接 `RtsSquadronUi.Tick()`；`LineFillTool.Tick()` 后接 `BuilderMultiSelect.Tick()`（**必须每帧**）与 `Cavity2992Panel.Tick()`。
- `OnGUI()`：`DockLoadoutEditor.DrawGui()` 后接 `BuilderMultiSelect.DrawGui()`。
- 旧版隔离：所有新版专用补丁用 `GameCompat.NativeRocketSupport` 判断（旧版=true 时 `Prepare()` 返回 false 静默不挂或 Tick 直接让行）。

### 58.4 编译、部署与冒烟

- 双版本 `build.ps1`：`files=68 refs=203 errors=0 warnings=7`，两版产物均 **364,544 字节**。
- 部署：新版 `<游戏目录>\BepInEx\plugins\suilt.NavalSuite.dll`、旧版 `<旧项目根>\BepInEx\plugins\NavalSuite.dll`（均备份 `.pre_allgaps.bak`）。
- 冒烟（各 50 秒后主动结束）：
  - 新版：进程存活、`corrupted=0`、`Crash!!!=0`、`补丁类成功 108/109`（唯一失败仍是历史 `SquadronInitLogPatch -> Ambiguous match`）。
  - 旧版：进程存活、无崩溃、`补丁类成功 108/109`（`CanVolumeScale2992Patch` 因 `Prepare()` 已不再尝试），日志出现 `[多选框选] 旧版 ACS：引擎侧已实现多选工具，本模块让行。`

### 58.5 还需实机验证（自动化只能到「启动不崩、补丁挂上」）

1. 新版机库里 B/TB/DB 图标是否消失、混挂后攻击剖面是否正确（高空接近、防区外齐射）。
2. 带 demo 时导弹是否走 `PartAircraftMissileRunner`（日志 `[空袭] 已把导弹发射交给 fa18 demo 模组`）。
3. 2992：能否缩放、存档后重新读档顶点是否保持、原生修改面板是否出现「切下」。
4. 新版战术视角：底栏第二排 10 个中队按钮、`~`+1~0、换船后图标不串。
5. 新版船坞：不按修饰键左键拖框、Ctrl 追加、X 批量删除后一次 Ctrl+Z、T 多选拖 gizmo 一条撤销、M 镜像跟随、右键菜单 4 项。
## 五十九、船坞「合并外表面 + 导出白模」（m12903）

### 59.1 需求

用户原文（m12903）："增加一个合并外表面，然后导出白模，使之能够在其他编辑器中添加材质的功能"

### 59.2 做法

- 新增 `navalsuite\Modules\Builder\WhiteModelExport.cs`（船坞显示，`F10` 开关；收起时左侧留「白模导出」小按钮）。
- 收集船根节点（`Builder_Camera.instance.parent`）下所有**可见** `MeshRenderer`（默认跳过未激活、跳过无网格；不可读网格计入「跳过」计数）。
- 顶点 / 法线 / UV 全部变换到**船体局部坐标**（`船根.worldToLocalMatrix * 渲染器.localToWorldMatrix`）。
- 可选**顶点焊接**：位置量化到 0.1mm，同位置只保留一个顶点（白模导出明显减小体积，也方便外部编辑器选边）。
- 输出标准 **OBJ**：`v` / `vn` / `vt` / `o` / `usemtl` / `f`，可按零件分组（默认开，组名 `part_<零件ID>_<序号>`）；可选附带纯白 `newmtl white` 的 `.mtl`。
- 分块写盘（`StreamWriter` 依次写 v/vn/vt/f 段），避免几十万顶点时整份字符串复制导致内存峰值翻倍。

### 59.3 面板选项

| 选项 | 默认 | 说明 |
|---|---|---|
| 输出文件 | `<旧项目根>\data\ship_whitemodel.obj` | 自动补 `.obj` 后缀，自动建目录 |
| 焊接重复顶点 | 开 | 白模推荐开；需要硬边/精确保留原拓扑时关掉 |
| 翻转面朝向 | 关 | 导入后法线朝内时勾选重导（或编辑器里 Recalculate Outside） |
| 附带白色 MTL | 开 | 生成同名 .mtl（Kd 0.8 白） |
| 按米导出（×2） | 开 | 引擎 1 单位 = 2 米；关掉则按引擎单位导出 |
| 按零件分组（o 命名） | 开 | 方便在 Blender 里按零件选面/赋材质 |
| 包含未激活零件 | 关 | 默认只导出画面上可见的零件 |
| 近似去掉内部零件 | 关 | 包围盒被更大零件完全包住就丢弃；零件 > 3000 时自动跳过以免卡顿 |

另有「预检（不写文件）」按钮：只统计可导出零件数、顶点数、预计体积；「打开所在文件夹」直接开资源管理器。

### 59.4 关键实现点

- **只导出、不改场景**：不会像 `F9` 网格合并那样隐藏原渲染器；导出后可继续编辑。
- **延迟到 Tick**：按钮只置 `_pendingExport`，真正读网格/写文件在 `Suite.Update()` 里执行（不在 IMGUI 回调里做重活）。
- **旧版/新版通用**：只引用两版都存在的 `Builder_Camera`、`PartAttribute`、`MeshRenderer`、`Game.DISTANCE_RATIO`，无 ACS 依赖。
- **不可读网格**：`mesh.vertices` 抛异常时跳过并计数（日志前 3 个会打名字），面板状态里显示「跳过不可读 N 个」。
- OBJ 索引用 `v/vt/vn` 三索引同号（我们每个顶点都写 vt/vn，缺失 UV 填 0,0）。
- 状态与日志关键字：`[白模导出]`，成功后控制台也会广播一行「已导出 N 个零件 / 顶点 M / 三角形 K」。

### 59.5 编译、部署与验证

- 双版本 `build.ps1`：`files=69 refs=203 errors=0 warnings=7`，两版产物均 **375,296 字节**。
- 部署：新版 `<游戏目录>\BepInEx\plugins\suilt.NavalSuite.dll`、旧版 `<旧项目根>\BepInEx\plugins\NavalSuite.dll`。
- 冒烟（各 45 秒）：两版均存活、`corrupted=0`、`Crash!!!=0`、`补丁类成功 108/109`（唯一失败仍是历史 `SquadronInitLogPatch`）；日志出现 `[白模导出] 白模导出工具已加载…`。

### 59.6 仍需实机验证

1. 船坞按 `F10` → 面板出现；点「预检」应显示零件数/顶点数（不是 0）。
2. 点「导出白模」→ 目标路径生成 `.obj` + `.mtl`；用 Blender（File → Import → Wavefront (.obj)）打开检查形状。
3. 大船（几千至一万零件）导出耗时与内存；若日志出现大量「不可读网格」，说明该船部分零件的 Mesh 未开 Read/Write，需要改为按 Renderer 烘焙（后续可加）。
4. 若模型发黑/朝内：勾「翻转面朝向」重导，或在 Blender 里 `Recalculate Outside`。
## 第六十节 脆弱拦截原生化 + 删除旧版本 + 清理缓存（m12960）

### 60.1 需求

用户原文（m12960）："把各种拦截，复制改成原生代码实现的稳定版本，确认旧版本完成迁移后删除旧版本，清理缓存数据"。
经确认：原生化的范围 = **只把 6 类脆弱补丁**（视野/雷达门控、2992 倒角、机种图标、火箭/导弹投放、攻击高度、挂点收集、demo 导弹）改成新版 ACS 源码实现；删除范围 = **只删旧游戏本体与旧插件**，`demo` / `data` / `dist` / `README.md` / `editor.ps1` / `tools` / `BepInEx\config` 全部保留。

### 60.2 新版 ACS 可重建基线

- 反编译：`<本地目录>\tools\ilspycmd.cmd` 反编译 `<游戏目录>\NavalArt_Data\Managed\Assembly-CSharp.dll` → `ilspy_new`（2312 个 .cs）。
- 重建工程 `acsharp_new`：`build.rsp` 引用 Managed 下除 Assembly-CSharp 外全部 dll，csc 编译。
- 反编译产物只有可访问性问题：`SerializeSyncVars`/`DeserializeSyncVars` 改 `protected override`；`NARoomManager.RequestRoomContextMessage/RoomContextMessage`、`LevelManager.ObjectiveStateInfo` 及 `Mirror\GeneratedNetworkCode.cs` 对应读写方法改 `internal`；`UserCode_RpcInitLevel…` 改 `private`。修完 **0 错误**。

### 60.3 六类原生实现（`ilspy_new`）

1. **视野/雷达门控**：`Ship_Manager` 新增 `[NonSerialized] playerVisualContact/playerRadarContact` 与 `SetPlayerContacts(bool,bool)`（写字段 + `lod.ForceHide` + 飞机可见性 + `infoPanelUI.SetRadarVisible`）；`UI_OthershipInfo` 增加 `radarVisible/SetRadarVisible` 并在 `SetPosition` 强制 alpha=0；`UI_PartHPVisualizer`、`UI_Radar` 按接触字段隐藏。
2. **2992 倒角**：`Builder_Camera.CanVolumeScale` 放行 2992、`SaveSinglePart` 给 2992 写 `<vertexData>`、`UI_ModifyPanel.InitializePanel` 让 2992 走 701 分支（顶点编辑 + 切下）。
3. **机种图标**：`UI_AirplaneTypeTip.InitializeTip` 对 B/TB/DB 清空文字、隐藏背景、清空 tooltip。
4. **火箭/导弹投放**：`AirWeapon_Bomb` 增加 `[NonSerialized] attackRange/rocketSpeed/salvo/isMissile`；`Squadron` 新增 `HasStandoffWeapon/HasMissileWeapon/GetStandoffRange/ReleaseStandoff`，`ReleaseWeapon` 优先走防区外齐射、`TickAttackDeploying` 覆盖站位；`SquadronAIHelper.GetAttackAltitude` 有防区外武器时用 High。
5. **挂点收集**：`Squadron.ReInitilizeSquadronAirWeapon` 改为「机枪只给战斗机，其余挂点全收」并去重。
6. **demo 空基导弹**：新增 `NavalDemoLauncher`（纯反射 `PartAircraftMissileRunner.TryStartAutoAttack`），`ReleaseStandoff` 里导弹优先交给 demo，失败回退直线弹。

对应插件补丁全部让行：`AirMountPatches`/`Cavity2992Patches`/`AirAttackRuntime` 关闭；`BuilderMultiSelect`/`RtsSquadronUi` 改用新的 `GameCompat.IsNewEngine`（探测 `Builder_Camera.CanVolumeScale`）判定，仅新版启用。

### 60.4 编译、部署、冒烟

- 新版 ACS：`acsharp_new\Assembly-CSharp.dll` **4,999,680 B**；备份旧重建版 `Assembly-CSharp.dll.prev_rebuild.bak`。
- 插件：双版本 `files=69 refs=203 errors=0 warnings=7`，**374,784 B**；新版 `BepInEx\plugins\suilt.NavalSuite.dll`。
- 新版冒烟：进程存活、`corrupted=0`、`Crash!!!=0`、`补丁类成功 108/109`（唯一失败仍是历史 `SquadronInitLogPatch`）。

### 60.5 删除旧版本与清理

- 归档到 `<旧项目根>\demo\old_version_backup\`：旧 `Assembly-CSharp.dll`（4,351,488）、旧 `NavalSuite.dll`（374,784）、`FarEngagement.dll`。
- 删除：`<旧项目根>\NavalArt_Data`、`MonoBleedingEdge`、`NavalArt.exe`、`UnityPlayer.dll`、`UnityCrashHandler64.exe`、`winhttp.dll`、`doorstop_config.ini`、`BepInEx\core`、`BepInEx\plugins`、`BepInEx\cache`、`BepInEx\patchers`、`BepInEx\_navalsuite_disabled`、旧启动说明。
- **保留**（数据清单）：`data`、`demo`、`dist`、`README.md`、`editor.ps1`、`tools`、`BepInEx\config`（含 Editorial 配置与百科数据产物）。
- `editor.ps1` 默认 `-Dir` 改为 `<游戏目录>\BepInEx\config\NavalSuite`（已同步部署到 `<旧项目根>\editor.ps1`，解析 0 错误）；`tools\fix-demo-overwrite.ps1` 的默认 Managed 与源 DLL 改为新版 `ZeiGames` 与 `acsharp_new`。

### 60.6 仍需实机验证

1. 新版里被原生化的部分：敌舰剪影/血条/雷达点按接触显示、2992 缩放与存读档与「切下」、B/TB/DB 图标是否消失、火箭/导弹防区外齐射、带 demo 时导弹是否交给 demo。
2. 新版战术视角 20 中队两排与 `~`+1~0、船坞平拖框选/批量删除/整批 gizmo 撤销。
3. 旧版本已删除，若需回退：用 `<旧项目根>\demo\old_version_backup` 里的 DLL + 重新安装旧游戏本体（旧 ACS 源码仍在 `acsharp_out` / `ilspy`）。
---

## 六十一、原版零件数据 / MOD 零件数据分离与打包（m13141）

### 61.1 需求

用户（m13141，原文）：

> 区分一下原版零件数据和MOD零件数据，打包时不要打包MOD零件数据

### 61.2 数据分类规则

- **原版**：零件 ID `0..1578`（`_part_defaults.txt` 里出现过的原版 id 全部落在该区间）。
- **插件生成**：`2992..3004`（倒角模具 2992、补给/维修件 2993~3000、配置表克隆机 3001~3004）。
- **模组**：其余所有 ID（`2110`、`7920`、`85748`、`114644`、`1000013`、`472014207` 等）。

### 61.3 分离工具 `<旧项目根>\tools\split_part_data.ps1`

- 切分 `_part_defaults.txt` / `_part_index.txt` / `_part_values.txt` / `part_index.csv` 到
  `<旧项目根>\data\part_data\{原版,模组,插件生成}\`（各文件保留表头注释）。
- 汇总 MOD 零件 ID（配置表覆盖行 + `weapon_module_parts.csv` 中「来源≠原版」）→
  `<旧项目根>\data\part_data\mod_part_ids.txt`（本次 **430 个 ID**，含中文名）。
- 生成**只含原版**的配置副本 → `<旧项目根>\dist\_vanilla-config\NavalSuite\`（11 个 txt；
  `weapons.txt` 去掉 53 行模组行、`radars.txt` 去掉 136 行模组行）。
- 本次输出：`_part_index.txt` 原版 1575 / 插件 13；`_part_defaults.txt` 原版 25199 / 插件 72；
  `part_index.csv` 原版 671；`_part_values.txt` 原版 349。

### 61.4 编辑器里的来源区分

`editor.ps1` 工具条新增「来源统计 / 导出原版」：

- 逐表统计「原版 / 插件生成 / 模组」行数并弹窗汇总；
- 确定后自动调用 `split_part_data.ps1`，导出只含原版的配置副本（打包用）；
- `-SelfTest` 与 `-Probe` 均通过（解析 0 错误）。

### 61.5 测试包重打包（只含原版数据）

`<旧项目根>\tools\pack_test_package.ps1` 生成
`<旧项目根>\dist\NavalSuite_测试包_V0.1-nevsis(1).zip`：

- 大小 **2,164,133 字节**，SHA256 `9EB71CC963F2196377208CFEFC2EF28250A092E324385D08A3182D8463AB301A`；
- `gamepatch\Assembly-CSharp.dll` = 4,999,680（新版 0.20.4 原生改造版）；
- `BepInEx\plugins\suilt.NavalSuite.dll` = 374,784；`FarEngagement.dll` = 22,528；
- `config-example\NavalSuite\` = 11 个 txt，**全部为原版数据（无 MOD 覆盖行）**；
- `tools\install.ps1` 已把插件名改为 `suilt.NavalSuite.dll`；安装参数支持游戏目录：
  `install.bat "<游戏目录>"`。

### 61.6 说明与限制

- 打包内容不含 `data\part_data\` 里的 MOD 清单与 MOD 行，群友装包后即使本地有 MOD，也不会被我们的示例配置覆盖数值。
- `ammo.txt` 里 `ammo.va.*` 是从**原版飞机挂点**提取的弹药（属原版数据），一并保留。
- 编辑器「来源统计」按 ID 区间判定；若未来官方新增原版零件 ID > 1578，需要同步调整 `Get-IdClass` 的上界与脚本里的分类阈值。

---

## 六十二、游戏内挂载编辑器 v2：飞机网格 + 3D 预览 + 刷涂（m13228）

### 62.1 需求

用户（m13228，原文）：

> 让机库里的飞机也能被预览,挂载编辑器按飞机匹配挂点数量,以网格的方式列出各编号飞机,不同飞机处于不同网格中,允许以滑动(刷)的形式配置挂载,用不同颜色区分不同挂载

补充确认：改的是**游戏内船坞 F8 挂载编辑器**；预览要点是「甲板上的飞机本来能看，机库里的看不到」；
刷涂采用**跨飞机刷同一个挂点序号**。

### 62.2 界面布局

`DockLoadoutEditor`（重建，约 780 行）窗口 1060×660：

- 顶部：搜索框、当前刷涂状态、关闭按钮；下面一排弹药调色板（按弹药上色，点一下选中要刷的弹药）。
- 左侧：3D 预览（可拖动旋转）、选中飞机信息、刷涂挂点序号选择、「选中飞机挂点列表」（逐个下拉选弹药）、「机库里已有的飞机」快捷跳转。
- 右侧：**飞机网格**，每架飞机一个格子（4 列），格子里是它自己的挂点方块。

### 62.3 关键实现

1. **按飞机匹配挂点数**：懒加载 `Mod_Manager.LoadPart(false, id, "")` 取 `Aircraft_Rts.airWeapons.Length`，
   每帧最多读 1 架（避免打开面板卡顿），上限 24 个方块；未知时显示「读取挂点中…」。
2. **3D 预览**：离屏相机（layer 30）+ `RenderTexture(384×256)`，实例化飞机**预制体**并放到远处
   （y=-20000），用 `bounds` 自动取景；拖动预览区旋转。**机库里未激活的飞机也能看**，因为预览走预制体，
   与场景里那架是否 `activeSelf` 无关。
3. **刷涂**：选弹药 + 选「刷点 N」→ 在右侧格子上按住左键横向刷过，经过的飞机该挂点即记录到 `_pending`，
   **松手时一次性写入 `loadouts.txt`**（`hardpoint.N`），并刷新缓存与状态提示。
4. **颜色区分**：弹药 ID 哈希 → HSV 色（同一种弹药全局同色），方块用 12×18 的小色块绘制；
   未配置为深灰。格子被选中时标题高亮。
5. **机库飞机列表**：扫描玩家舰 `aircraftTransform` 子物体里的 `Aircraft_Rts`（`inHangar=true`），
   每 5 秒刷新，最多列 12 架，点击跳到该编号。

### 62.4 编译部署与验证

- `files=69 refs=203 errors=0 warnings=7`，`NavalSuite.dll` **383,488 字节**；
- 部署 `<游戏目录>\BepInEx\plugins\suilt.NavalSuite.dll`（旧版备份 `.pre_loadoutv2.bak`）；
- 启动冒烟：存活、`corrupted=0`、`Crash!!!=0`、补丁 108/109（仅既有 `SquadronInitLogPatch`）。

### 62.5 已知限制

- 预览显示的是**预制体外观**，不反映该架飞机当前挂载的武器模型（挂载以颜色方块表示）。
- 预览实例只用于画面，关闭面板/离开船坞会销毁；不会保存进存档。
- 机库列表依赖场景里有玩家舰；纯船坞编辑时列表为空（仍可在网格里直接选飞机）。
- 首次打开网格时挂点数是逐帧读出来的，若立刻滚到底部可能短暂显示「读取挂点中…」。

---

## 第六十三节：配置表编辑器随包安装 + 按舰挂载 + 额外存档（m13265）

### 63.1 需求（用户原文）

> 把整个配置表编辑器也打包进游戏吧,另外,这个飞机挂载编辑器只对单个舰船有效(同样,只编辑当前舰船已有的飞机),连同插件添加的零件一起打包到额外存档中,如果可以,在游戏本身na存档中添加只插件读取,对原版无义的字段用于确认是否引导额外存档

拆成四件事：编辑器随包装进游戏；挂载编辑器按单舰；插件零件 + 挂载另存为额外存档；原生存档里加一个原版会忽略、只我们读的标记。

### 63.2 配置表编辑器随包安装

- `editor.ps1` 的 `-Dir` 默认值改为空并在启动时解析：`<脚本目录>\BepInEx\config\NavalSuite` → `<游戏目录>\...` → `<旧项目根>\...`，所以放进游戏根目录就能直接双击运行。
- 测试包新增 `editor\editor.ps1`、`editor\配置表编辑器.cmd`、`editor\tools\split_part_data.ps1`；安装脚本新增第 4 步（`[4/5] 配置表编辑器（可选）`）把它们复制到游戏根目录（`editor.ps1`、`配置表编辑器.cmd`、`tools\split_part_data.ps1`）。
- 原来的 4 步安装改为 5 步：`[1/5] 检查安装包文件` / `[2/5] 备份原文件` / `[3/5] 安装游戏补丁与插件` / `[4/5] 配置表编辑器` / `[5/5] 示例配置与本地化`。
- 编辑器源文件保持 **UTF-8 with BOM**（PS 5.1 读中文必需），随包复制时也保留 BOM。

### 63.3 挂载编辑器改为「只对当前舰船」

`Modules\AirPlus\DockLoadoutEditor.cs` 重写为 v3：

- 飞机列表来自 `ExtraSave.PlanesOf(Builder_Camera.instance)`：`bc.parent.GetComponentsInChildren<Aircraft_Rts>(true)`，即**本舰甲板 + 机库里未放出的全部飞机**，按 `aircraftIndex` 排序；不再列出全世界所有飞机编号。
- 每架一个格子：`#序号 · 零件ID / 名称 [机库]`，格子内按该实例真实 `airWeapons.Length` 画挂点方块（颜色 = 弹药哈希色）。
- 挂载读写走「本舰」数据：`ExtraSave.LoadoutOf(ac)` / `ExtraSave.SetSlot(ac, slot, ammoId)`，改完立即 `AmmoCatalog.ApplyMap(ac, map)` 作用到该实例；不再写全局 `loadouts.txt`。
- 刷涂：选弹药 + 选挂点序号 → 在格子上按住左键横向划过 → 经过的飞机依次 `SetSlot`；松手调用 `ExtraSave.SaveForCurrentShip(bc)`（同步写入额外存档）。
- 顶部「写入本舰额外存档」按钮可手动落盘；保留左侧 3D 预览（离屏相机 + 预制体，机库飞机也能看）与弹药调色/弹窗。

### 63.4 额外存档与标记

新增 `Modules\AirPlus\ExtraSave.cs`：

- 额外存档路径：与 `.sav` 同目录、同名 + `.navalsuite.xml`（如 `我的船.navalsuite.xml`）。
- 内容：
  - `<pluginParts>`：本舰用到的插件零件（2992~3004，或 `aircraft.txt` 里配了 `cloneOf/cloneFrom` 的克隆机）的 `id/base/cloneOf/visual/aircraftType`；
  - `<aircraft><plane index id><hardpoint n ammo/></plane></aircraft>`：本舰每架飞机的逐挂点弹药。
- 写：`[HarmonyPatch(typeof(Builder_Camera),"SaveShip")]` Postfix —— 保存成功后写额外文件，并把标记塞进原生 XML。
- 标记：`<ship>` 下追加 `<navalsuite version="1" extra="<文件名>" plugin="suilt.NavalSuite"/>`。原版 `LoadShip` 的 `<ship>` 子节点只处理 `part` / `squadron`，其它元素一律忽略，因此**对原版无意义且不报错**；插件靠它确认「是否引导额外存档」。
- 读：`[HarmonyPatch(typeof(Builder_Camera),"LoadShip")]` Postfix —— 有标记或额外文件存在时，按 `<plane index id>` 先匹配 `aircraftIndex`、再按零件 ID 匹配本舰飞机，把挂点写回实例并 `AmmoCatalog.ApplyMap`。
- 兼容：原版客户端拿走 `.sav` 仍能正常读船（只是没有挂载）；原版再另存会丢掉标记（它不懂这个元素），但我们的 SaveShip Postfix 每次保存都会重新写回；即使只有额外文件、没有标记，插件也会恢复挂载。

### 63.5 编译 / 安装演练 / 冒烟

- 编译：`files=70 refs=203 errors=0 warnings=7`，`out\NavalSuite.dll` **387,072 字节**；部署 `<游戏目录>\BepInEx\plugins\suilt.NavalSuite.dll`。
- 安装演练（伪造游戏目录 + 新包）：`tools\install.ps1 -GameDir <假目录>` → exit 0，`editor.ps1` / `配置表编辑器.cmd` / `tools\split_part_data.ps1` / `suilt.NavalSuite.dll` / 11 个原版配置全部到位。
- 游戏目录内的编辑器：`<假游戏目录>\editor.ps1 -Probe` → exit 0，自动找到同目录 `BepInEx\config\NavalSuite`，11 个表节点正常。
- 启动冒烟：存活、`corrupted=0`、`Crash!!!=0`、`补丁类成功 110/111`（唯一失败仍是历史 `SquadronInitLogPatch`）。
- 打包含 `editor\` 目录，zip 重新生成（哈希见交付消息）。

### 63.6 待实机验证 / 限制

- 逐架挂载是否在**重进游戏、重新读船**后恢复（需要一次存船 → 退出 → 读船的实测）。
- 机库飞机预览与刷涂的交互手感；挂点数很多的机型（>12）时格子换行是否正常。
- 插件零件快照目前只记录 ID 与来源字段（几何/顶点数据仍由原生 `<part>` 的 `<vertexData>` 与配置表提供）；换机器时仍需带同一份插件配置。
- 原版另存会丢标记，但额外文件独立存在，插件仍会恢复；如果原版另存后额外文件被删，挂载会退回 `loadouts.txt` 的全局默认值。
## 第六十四节：自动导出 MOD 零件 + 清理配置里的 MOD 内容（m13476）

### 64.1 需求

> 新增一个自动导出mod零件,删除原有配置文件中mod内容

两件事：
1. **自动导出 MOD 零件**：把 MOD 零件的原始数值从「原版零件数据」里分离出来，单独存一个文件；
2. **删除现有配置里的 MOD 内容**：把 `BepInEx\config\NavalSuite\*.txt` 里属于 MOD 零件的行导出备份后删除，
   避免卸载 MOD 之后这些覆盖行还留在配置里、影响别的零件/别的存档。

### 64.2 自动导出 MOD 零件数值（插件侧）

文件：`navalsuite\Modules\Data\PartDefaults.cs`

- 新增常量与判定：
  - `ModFileName = "_mod_part_defaults.txt"`
  - `VanillaMaxId = 1578`、`PluginMinId = 2992`、`PluginMaxId = 3004`
  - `internal static bool IsModId(string id)`：`id <= 1578` 或 `2992..3004` 之外 → MOD 零件
  - `internal static string ModPathOf(string tableDir)`
  - `SeparateMod` 读 `world.txt` 的 `global.separateModParts`（默认 `true`）
- `Save()` 重写：原版 + 插件生成的数值照旧写 `_part_defaults.txt`；属于 MOD 零件的行单独写 `_mod_part_defaults.txt`，
  两个文件都带表头与「条数 / 零件数」。日志：
  - `[PartDefaults] 已导出原版数值 N 项（其中模组 M 项已分离）`
  - `[PartDefaults] 模组零件已单独导出: K 个零件 / M 项 → ...\_mod_part_defaults.txt`
- 扫描范围扩展（关键）：`CollectIds()` 原来只读 `_part_index.txt`（只含原版 + 插件生成件），现在再并入
  `Mod_Manager.instance.modPartDictionary` / `modPartMap` 里已加载 MOD 零件的 `id`（纯数字 ID），日志
  `[PartDefaults] 零件清单额外包含 N 个 MOD 零件（数值将单独导出）`。
- 加载兜底：MOD 零件不能用 `LoadPartAttribute(false, id, null, out err)` 读，`LoadVanilla` 在返回 null 且
  `IsModId(id)` 时改调 `LoadPartAttribute(true, id, modName, out err)`，`modName` 从 `modPartDictionary` 的 `ModPart.abName` 找。
- `AirPlusModule.SeedWorld()` 新增默认项：
  `World.SetDefault("global", "separateModParts", "true", "模组零件数值分离：自动导出到 _mod_part_defaults.txt，不混进原版零件数据（0=混在一起）")`
- 首次扫描实测（`<游戏目录>`，已装 fa18 demo 的 `Mods\fa18final`）：
  - `扫描完成: 成功 1568 / 失败 21`（失败是历史基线：96 等零件本身加载抛 NullReference）
  - `已导出原版数值 27506 项（其中模组 24 项已分离）`
  - `模组零件已单独导出: 1 个零件 / 24 项`（`part.58314.*`，含 `takeOffWay = Runway`、`takeoffRun`、`strafeRange` 等）
  - `_part_defaults.txt` 760,004 字节 / 27,482 项（**不含** `part.58314.*`，已核对）；`_mod_part_defaults.txt` 1,070 字节

### 64.3 一次性导出/清理现有配置里的 MOD 内容（脚本）

文件：`<旧项目根>\tools\export_mod_parts.ps1`（UTF-8 with BOM，`ParseFile` 0 错误）

- 参数：`-ConfigDir`（默认 `<游戏目录>\BepInEx\config\NavalSuite`）、`-OutDir`（默认 `<旧项目根>\data\mod_parts`）、
  `-Csv`（默认 `<旧项目根>\data\weapon_module_parts.csv`）、`-VanillaMax 1578`、`-PluginMin 2992`、`-PluginMax 3004`、`[switch]$Apply`。
- 分类规则与 `split_part_data.ps1` 完全一致：`0..1578` 原版、`2992..3004` 插件生成、其余数字 ID = MOD。
- MOD ID 来源：① CSV 里 `来源 != 原版` 的 `ID`；② 配置表里出现的数字 ID（正则 `^\s*(?:#\s*)?(?:part\.)?(\d{1,10})\s*[\.=]`）。
- 行为：
  1. 预览模式（默认）：只列统计，不动文件；
  2. `-Apply`：先把**整个配置目录**备份到 `<OutDir>\backup_<yyyyMMdd_HHmmss>`，再逐文件删掉 MOD 行（保留 UTF-8 BOM）；
  3. 无论哪种模式都导出：每个涉及的 txt → `<OutDir>\<原文件名>.mod.txt`，以及 `mod_part_ids.txt`、`report.txt`。
- **注释行不动**：`#` 开头的 MOD 说明/示例行保留（例如 `loadouts.txt` 里 `# 58314.hardpoint.0 = demo.asm.58314`、
  `parts.txt` 里 `# 940019.name = 齐射火控雷达`），只删除真正生效的数据行。
- 实测（真实配置，dry-run）：`CSV: 1113 行`、MOD 零件 ID **428 个**、待删除 **189 行** =
  `radars.txt` 136 行 / `weapons.txt` 53 行（大表行数从 314 / 336 降到 178 / 283）；
- `-Apply` 执行结果：`已备份原配置 → data\mod_parts\backup_20261108_231727`、`已删除模组内容：2 个文件 / 189 行`。
- 清理后复跑预览：`现有配置里没有模组零件内容，无需清理。`（428 → 420 个 ID，其余只出现在注释行里）
- 清理后编辑器 `-Probe` exit 0，11 张表节点与飞机字段正常（`radars.txt` 7,261 字节 / `weapons.txt` 8,012 字节）。

### 64.4 编辑器按钮：导出 MOD 并清理配置

`navalsuite\editor.ps1`（146,598 字节，UTF-8 with BOM）：

- 工具条新增 `$btnCleanMod = New-Object Windows.Forms.ToolStripButton('导出 MOD 并清理配置')`
  （提示：把配置表里所有 MOD 零件行导出到 `data\mod_parts`，先备份整目录，再从现用配置里删除这些行）
- 新增 `Show-CleanModDialog`：先弹确认框（说明备份与分类规则），再调用
  `<游戏目录>\tools\export_mod_parts.ps1 -ConfigDir <当前配置目录> -OutDir <游戏目录>\data\mod_parts -Apply`，
  把脚本输出末尾 22 行贴进完成提示框，点「确定」直接触发 F5 重新载入配置表。
- 同时给 `world.txt` 的新开关补了中文名：`separateModParts`（模组零件数值分离）、`enableClonedAircraft`、
  `attackSquadronMerge`、`datalinkCompat`、`datalinkPushContacts`、`heliAircraftIds`、`heliVisionMeters`、
  `visualRangeMeters`、`wingmanUseDatalink`、`ammoMagazineEnabled`。`-SelfTest` exit 0，缺中文 25 个（原 35，剩数字键名等既有基线）。
- **BOM 坑复现**：编辑工具写回后若丢 BOM，PS 5.1 按 ANSI 读中文会 `ParserError`；本轮又踩一次
  （`哈希文本中不允许包含重复的键` 之外的解析错误必须靠重新写 BOM 解决），每次改完都要
  `[IO.File]::WriteAllText(path, text, UTF8Encoding($true))` 再 `ParseFile` 复核。

### 64.5 部署与验证

- 插件：`navalsuite\out\NavalSuite.dll` **390,144 字节**（`files=70 refs=203 errors=0 warnings=7`）→
  `<游戏目录>\BepInEx\plugins\suilt.NavalSuite.dll`（备份 `.pre_modsplit.bak` = 387,072）
- 游戏补丁：`Assembly-CSharp.dll` 仍是 **4,999,680**（原生化版，未改动）
- 启动冒烟（70 秒后主动关闭）：进程存活、`补丁类成功 110/111`（唯一失败仍是历史遗留
  `SquadronInitLogPatch -> Ambiguous match`）、日志出现 64.2 的三条 `[PartDefaults]` 记录；
  MOD 零件 24 项确实落到 `_mod_part_defaults.txt`，主文件零 MOD 行。
- 清理前的扫描备份 `_part_defaults.txt.bak_rescan*`（4 份，约 3 MB）已删除，只留正式文件。

### 64.6 打包

- `<旧项目根>\tools\pack_test_package.ps1` 增加：把 `tools\export_mod_parts.ps1` 打进包的 `tools\` 与 `editor\tools\`；
- `<旧项目根>\tools\install_template.ps1` 的第 4 步（配置表编辑器）安装时把它复制到 `<游戏目录>\tools\export_mod_parts.ps1`，
  这样编辑器按钮在正式安装环境下也能直接找到脚本。

### 64.7 已知限制

1. 插件只导出**当前已加载**的 MOD 零件（没装/没加载的 MOD 无从扫描）；装回 MOD 后按 F3 或删掉
   `_part_defaults.txt` 重启即可重新分离。
2. `export_mod_parts.ps1` 的 ID 清单依赖 `weapon_module_parts.csv` + 配置里出现的 ID；CSV 过期时以配置行扫描为准。
3. 清理是**不可逆**的写操作，务必保留 `backup_<时间>` 目录；配置目录里的 `#` 注释行不会被删。
4. 原版数值文件本轮重新扫描后由 25,271 项变为 27,506 项（包含更多原版零件的字段），编辑器「原版值」列随之更完整；
   这是扫描基线变化，不是数据损坏。
## 第六十五节：导入彩模（带材质的 OBJ）+ 材质进额外存档（m13719）

### 65.1 需求

用户原话（m13719）：

> 导入的材质也放进额外存档中

游戏里原本没有「导入材质」的入口（本地化里有 `Material,材质` 字样，但 `Assembly-CSharp` 里没有任何实现），
用户进一步澄清（自定义回答，原文）：

> 做一下导入材质的接口，先前做了船坞合并外观面导出白模的功能，这一步在它的基础上加载通过建模软件返回的画上了材质的彩模

即：**在「合并外表面 / 导出白模」（F10）的基础上，做「导入彩模」（F11）——把 Blender 等建模软件里画好材质
的 OBJ 导回船坞显示，并把导入的模型 + 材质 + 贴图一起写进额外存档，读船时自动恢复。**

### 65.2 做法

新增插件侧工具 `navalsuite\Modules\Builder\ColoredModel.cs`（约 1,000 行，`internal static class ColoredModel`）：

| 部分 | 实现 |
| --- | --- |
| 面板 | F11 开关（只在船坞 `Builder_Camera.instance.parent != null` 时生效），窗口 19530「导入彩模（带材质的 OBJ · F11）」，收起时左侧留「导入彩模」小按钮 |
| 文件选择 | 游戏内**没有** StandaloneFileBrowser（`Managed` 里也没有该 DLL）→ 自绘 IMGUI 浏览器（窗口 19531，620x520），可切目录、只列 `*.obj` |
| OBJ 解析 | `v / vn / vt / f / o / g / usemtl / mtllib`，多边形按扇三角化，索引支持负数，缺 UV/法线可容忍 |
| MTL 解析 | `newmtl / Kd / Ks / Ns / d / Tr / map_Kd / map_Ks / map_Bump(bump)`，跳过 `-bm` 等选项参数 |
| 材质 | `Shader.Find("Standard")` → 退化 `Legacy Shaders/Diffuse` → `Sprites/Default`；`_Color`、`_Glossiness = sqrt(Ns/1000)`、`_Metallic = 0`；贴图用 `Texture2D.LoadImage`，失败只告警 |
| 网格 | 每个材质一个子物体 `mat_<材质名>`，顶点按「面角」复制（不焊接），`Mesh.indexFormat = UInt32`，缺法线时 `RecalculateNormals()`，上限 400 万顶点 |
| 坐标系 | 与白模导出配对：勾「按米」时位置 ÷ `Game.DISTANCE_RATIO`（=2）；勾「Blender 坐标轴」时 (x,y,z) → (x,z,-y) |
| 跟随 | 彩模根放**场景根**（不挂到 `bc.parent`，不参与原版存船/物理），每帧复制船体根的位置/旋转/缩放；离开船坞或换船自动卸载 |
| 隐藏原船体 | 运行时把 `bc.parent` 下全部 `MeshRenderer.enabled = false`（记录后恢复），不写进存档 |

额外存档（`navalsuite\Modules\AirPlus\ExtraSave.cs` 接线）：

- 写：`ExtraSave.WriteExtra` 在 `<navalsuite>` 里追加 `<coloredModel file="…" source="…" meters="1" axis="1" flip="0" hideShip="1" submeshes="N" verts="N" tris="N"/>`，
  并把 OBJ（统一存成 `model.obj`）、MTL、`map_*` 引用到的贴图复制到 `<舰名>.navalsuite_files\colormodel\`。
- 读：`ExtraSave.ApplyExtra` 读到 `<coloredModel>` 后按 `file` 相对路径还原选项并自动 `ImportFromPath(..., true)`；
  即使该船没有任何挂载配置，只要存档里有 `<coloredModel>` 也会恢复彩模。

### 65.3 用法

1. 船坞里 F10 → 「合并外表面 / 导出白模」→ 导出 OBJ（建议勾「按米」）。
2. 用 Blender 等导入该 OBJ（单位米、Y 轴向上），展 UV、画材质、贴贴图。
3. 导出 OBJ（勾选「材质/MTL」，把 MTL 与贴图放在 OBJ 同目录）。
4. 回游戏船坞，按 F11 → 「浏览…」选中 OBJ → 按需要勾：
   - **按米（白模×2，导入÷2）**：白模是按米导出的就勾上；
   - **Blender 坐标轴**：Blender 导出默认 Z 向上、Y 向前，勾上自动转成 Unity 的 Y 向上；
   - **翻转法线**：模型看起来“里外翻”时勾；
   - **隐藏原船体**：只看彩模时勾。
5. 点「导入并显示」，面板下方显示材质数/顶点数/三角形数/贴图张数（找不到的贴图会单独计数）。
6. 正常存船：额外存档会写出 `<coloredModel>` 并复制模型与贴图；退出重进读船后自动恢复（原版存档里仍只多一个被忽略的 `<navalsuite>` 标记元素）。
7. 「卸载彩模」「显示原船体」可随时清掉，卸载不会动存档文件。

### 65.4 编译部署与冒烟

- 编译（新版引用）：`files=71 refs=203 errors=0 warnings=7`，`out\NavalSuite.dll` **407,040 字节**。
- 部署：`<旧项目根>\BepInEx\plugins\suilt.NavalSuite.dll` → `<游戏目录>\BepInEx\plugins\suilt.NavalSuite.dll`（备份 `suilt.NavalSuite.dll.pre_colormodel.bak` = 390,144）；
  游戏侧 `Assembly-CSharp.dll` 仍是原生改造版 4,999,680。
- 启动冒烟（55 秒）：进程存活，`Player.log` 无 `corrupted` / `Crash!!!`；
  `[彩模导入] 彩模导入工具已加载：船坞里按 F11 打开面板，把建模软件里画好材质的 OBJ 导回游戏。`；
  `[NavalSuite] 补丁类成功 110/111 个，失败 1 个；已挂钩方法 97 个`（唯一失败仍是历史遗留 `SquadronInitLogPatch -> Ambiguous match`）。

### 65.5 解析器离线验证

- 样例：`<旧项目根>\data\colormodel_sample\`（`sample.obj` 581 B / `sample.mtl` 238 B / `sample.png` 622 B，两个材质 `red` 与贴图材质 `checker`）。
- 用 net8 控制台宿主（`<旧项目根>\dist\_cmtest\`，反射调用 `ColoredModel.LoadObj`）跑出：
  `subscribe=2`、`mat=red verts=0 tris=0`（该材质后面没有面，导入时会被跳过）、`mat=checker verts=24 tris=24`、
  `mtls=2 (red, checker)`、`mtlDir=<旧项目根>\data\colormodel_sample` → 解析、MTL 分组、材质解析都正确。
- 注意：在 PowerShell 5.1 宿主里 `Assembly.LoadFrom` 调插件会报 `找不到方法:"System.String[] System.String.Split(Char, System.StringSplitOptions)"`，
  这是 PS 宿主的 netstandard 门面解析问题（Cecil 确认 IL 调的是 `String::Split(Char[], StringSplitOptions)`，net8 宿主正常），**不是插件 bug**；
  以后离线验证插件静态方法请用 `dotnet run` 的 net8 控制台。

### 65.6 已知限制

1. 只支持 **OBJ + MTL**；FBX/GLTF 不认。四边及以上面按扇形三角化，复杂凹多边形可能变形。
2. 彩模是**外观层**：不参与物理、碰撞、战斗与零件选中，也不会变成可编辑的零件；它的用途是建模往返预览、截图、对比。
3. 贴图必须是 Unity 的 `Texture2D.LoadImage` 能解的格式（PNG/JPG/TGA 等）；解不了的只告警并用 MTL 的 Kd 纯色。
4. 顶点不焊接，同面角复制 → 文件与显存占用偏大；超过 400 万顶点会中止导入。
5. 「隐藏原船体」只是运行时开关，不写存档；彩模本身与选项才写额外存档。
6. 额外存档引用的是 `<舰名>.navalsuite_files` 目录里的相对文件，换机器/发给别人时要把 `.sav`、`.navalsuite.xml`、
   `.navalsuite_files` 一起复制，否则读船时只提示缺文件、不恢复彩模。
7. 存船后若手动删了额外存档或 `.navalsuite_files`，原版存档里的 `<navalsuite>` 标记仍在（原版忽略），插件会打警告跳过恢复。

## 六十六、多 DLL 拆分与「不修改游戏程序集」的发行方式（m13903）

### 66.1 需求原文（m13903）

> 调整插件,让强相关功能位于同一dll中,弱相关位于不同dll中,打包时找个方法直接在原版csp内插入而不是需要复制新的进去(一方面我需要为不同插件建立多个版本,另一方面携带游戏源码的不便于发行,在readme开头写入声明,类似"<旧项目根>\demo\审计报告_FA18_Demo.md",版本号V0.2-nevsis(2)

### 66.2 决策：不做源码级 IL 注入，改成「运行时注入」

需求里「直接在原版 csp 内插入」有两种做法：

1. **离线把代码写进游戏程序集**（Cecil 注入 IL）。等于继续分发改过的 `Assembly-CSharp.dll`，只是不再随包附带源码 —— 仍然违反「便于发行 / 多插件多版本」的初衷，且注入点一旦随游戏更新偏移就会失效。
2. **运行时用 Harmony 注入**。分发包只有插件 dll，游戏程序集一个字节都不动；卸载即恢复原状；不同插件可以各自发版。

选 **2**。为此把之前「原生改造 ACS」的六类改动全部回退成插件侧补丁：

- 原版 ACS 恢复到 demo 原版（4,980,736 B，SHA256 `D132FD6FE292509718F8DA9DF0C0BAB79098570D4D63FC90711296EC36B9E3CA`）；
- `AirMountPatches` / `Cavity2992Patches` 的让行开关改回「原版 ACS 上启用」；
- 视野/雷达门控、2992 模具、机种图标、火箭导弹投放、挂点收集等全部由插件补丁承担（`AirMountPatches`、`Cavity2992Patches`、`AirAttackRuntime`、`NativeGatePatch` 等）。

### 66.3 8 个程序集怎么分

| 程序集 | 大小 (B) | SHA256 |
| --- | --- | --- |
| `suilt.NavalSuite.dll` | 47,616 | 6BA521AB1DB35444B0F4256A71BCF37E6ECB4E0456C7E10B0A58D295116C252F |
| `suilt.NavalSuite.Core.dll` | 129,536 | 5619D6F00097BA5A76F72D7FD2433148594DC36E23A8937C10323F7A4338E18A |
| `suilt.NavalSuite.Radar.dll` | 40,960 | 38183AF8378D31B3BB2704C480F141C022F8D3768B8E52836DA93BD477899712 |
| `suilt.NavalSuite.Weapons.dll` | 32,768 | 1903F570B92B39F6936F04F18FC22C5354B1B33BD80106D5AD380B5C598EB8CB |
| `suilt.NavalSuite.Air.dll` | 228,352 | D28E5063646B3FEDE58E2656C465F4A0BF3760AB6E25DB1C438ECE8452BA141A |
| `suilt.NavalSuite.Builder.dll` | 111,104 | EE261B7216983941D111953A63299A5E66E04CF74EAF426293C9F3C01CF0C68D |
| `suilt.NavalSuite.Tactics.dll` | 50,688 | A945478A6E983B801862444F2AF30A42466846A4020DEDD7D9B6A775D3858CE9 |
| `suilt.NavalSuite.Perf.dll` | 32,768 | 60F657F5AEAFF713A4533311F08A8FF13A4F6C3720F1CC8C99E6E884C252F921 |

编译顺序：Core → Radar → Weapons → Air / Builder → Perf → Tactics → 入口。`build.ps1` 已改成多目标（每个目标一个 rsp、`/r:` 已编出的 dll），不再扫全部源码出单文件。

### 66.4 为拆分解耦而改的代码

- `Core\Suite.cs` 从 `MonoBehaviour` 改成 `static class Suite`：只管 `Instance / Log / Harmony / TableDir / Verbose / Modules`、跨程序集发现模块与补丁、帧统计、`EnsureAssembliesLoaded()`、`ReloadAll()`、`LogSummary()`。
- 新增 `Bootstrap\Plugin.cs`：`SuitePlugin : BaseUnityPlugin`，负责原 `Suite` 里的配置项、热键与全部 Tick/OnGUI；每个 Tick 包在 `Safe(() => ..., 名字)` 里，单个模块抛异常不会拖垮整帧。
- 新增 `Core\ExtraSaveHooks.cs`（`IExtraSaveExtension` + `Register/WriteAll/ReadAll`）：切断 `Air → Builder`（额外存档 → 彩模）的编译期依赖。
- 新增 `Core\VanillaPartCache.cs`、`Core\PartSourceRegistry.cs`：切断 `Builder → Air`（倒角模具 → 克隆机服务）的依赖。
- `AmmoMagazine.Init/OnReload` 移进 `WeaponsModule`，`Suite.ReloadAll()` 不再硬引用 Weapons。
- 每个程序集加 `AssemblyInfo.cs` 的 `[assembly: InternalsVisibleTo]`，对应上表依赖方向。
- **坑**：BepInEx 只自动加载带 `[BepInPlugin]` 的 dll；第一次部署时只发现 5 个模块（Perf、Tactics 缺席，补丁 88/89）。原因是这两个程序集只在 Update/OnGUI 里被引用，Awake 扫描时还没进 AppDomain。→ 加 `Suite.EnsureAssembliesLoaded()`：扫 `BepInEx\plugins\suilt.NavalSuite*.dll`，对未加载的名字 `Assembly.LoadFrom`。

### 66.5 编译与冒烟

`build.ps1` 输出（新版引用）：

```
Core 84,992 / Radar 40,448 / Weapons 32,768 / Air 142,848
Builder 87,552 / Perf 24,064 / Tactics 50,688 / 入口 12,800
OK -> 8 assemblies, 476,160 bytes total
```

部署 8 个 dll 到 `<游戏目录>\BepInEx\plugins\` 后启动冒烟：

- 存活，`Player.log` 无 `corrupted` / `Crash!!!`；
- `[NavalSuite] 补丁类成功 110/111 个，失败 1 个；已挂钩方法 99 个`（唯一失败是历史遗留 `SquadronInitLogPatch -> Ambiguous match`）；
- 模块 8 个全部列出（武器/导弹/僚机/AirPlus/雷达/渲染/战术视角/版本）；
- `[版本] 插件版本显示已启用：V0.2-nevsis(2)`；
- 弹药 84 条、原版零件数值 27,482 项、补给件 8 个、倒角几何自检与白模/彩模日志均正常。

### 66.6 打包与安装脚本

- `tools\pack_test_package.ps1`：版本号改 `V0.2-nevsis(2)`；删掉 `gamepatch\Assembly-CSharp.dll`；改为复制 `out\suilt.NavalSuite*.dll` 共 8 个（数量不等于 8 直接报错）；安装脚本直接读模板、不再做插件改名（否则会出现 `suilt.suilt.NavalSuite.dll`）。
- `tools\install_template.ps1`：`[1/5]` 按 `suilt.NavalSuite*.dll` 校验；`[2/5]` 不再备份 ACS，若发现 `Assembly-CSharp.dll.orig_navalsuite` 且当前 ACS 大小正好是 4,999,680（旧的改造版）就还原成原版；`[3/5]` 逐个复制 8 个 dll；结尾提示「游戏程序集未改动」与 `V0.2-nevsis(2)`。
- **坑**：编辑工具写脚本会丢 UTF-8 BOM，PowerShell 5.1 按 ANSI 读 → 中文包名变成 `NavalSuite_娴嬭瘯鍖卂V0.2...zip`。修法是每次改完把 BOM 补回（`[IO.File]::WriteAllBytes($f, [byte[]](0xEF,0xBB,0xBF) + $bytes)`）再打包。

最终产物：`<旧项目根>\dist\NavalSuite_测试包_V0.2-nevsis(2).zip`，**436,424 字节**，SHA256 `8B8E0BE6BFBD96E5F7A5B17A6D336F0D76536BCC5A414D0E3042CBFDE89858D1`；包内 38 项，**无 `gamepatch`**，8 个插件 dll + FarEngagement + 11 个只含原版数据的配置 + 编辑器 + 脚本 + 文档。

### 66.7 安装演练（假游戏目录）

用 `<旧项目根>\dist\_install_test3`（伪造 `NavalArt.exe`、`NavalArt_Data\Managed\Assembly-CSharp.dll` 为原版、`BepInEx\core` 放 BepInEx/0Harmony）：

- `install.ps1 -GameDir <假目录>` 退出码 0；
- 安装前后 `Assembly-CSharp.dll` SHA256 完全一致（`D132FD6F…36B9E3CA`）→ **确认不碰游戏程序集**；
- 8 个 dll + `FarEngagement.dll` 到位，`editor.ps1` / `配置表编辑器.cmd` 在游戏根目录，配置目录写入 11 个原版 txt；
- 装后 `editor.ps1 -Probe` 正常列出 11 个表节点。

### 66.8 已知限制

- 8 个 dll 必须**一起**安装/升级；缺模块 dll 时对应功能不加载（入口会照常启动，只是少功能）。
- 模块 dll 依赖入口 `Awake` 里的预加载；若把 `suilt.NavalSuite*.dll` 改名，预加载匹配规则会失效。
- BepInEx 会**递归**扫描 `BepInEx\plugins\`，备份/旧版本目录不要放在里面（曾导致 `Skipping [suilt.NavalSuite 2.0.0] because a newer version exists`）。
- 旧的「原生改造版 ACS」不再需要；若你的游戏里还留着 4,999,680 B 的那个文件，安装器会自动还原。

---

## 六十七、版本号规则（m14252）

### 67.1 格式

```
V<版本号>-<作者>(<该作者第几次修改>)
```

以 `V0.2-nevsis(2)` 为例：

| 段 | 含义 | 本例取值 |
| --- | --- | --- |
| `V0.2` | 版本号：对外的功能版本 | 0.2 版 |
| `nevsis` | 作者标识（小写、无空格，同一作者固定不变） | nevsis |
| `(2)` | **该作者**对本套件的第几次修改 / 发布 | 第 2 次 |

- 括号里是作者自己的累计次数，不是全局构建号；换一个作者就从 `(1)` 重新算。
- 版本号与次数各自独立：`0.2` 的第 3 次修改 = `V0.2-nevsis(3)`；功能升到 `0.3` 时次数继续累加 = `V0.3-nevsis(4)`，再升到 `0.3.1` = `V0.3.1-nevsis(5)`。
- 作者标识全小写，避免文件名、压缩包、日志里的大小写差异。

### 67.2 本次、上一版取值

| 版本 | 含义 |
| --- | --- |
| `V0.3.1-nevsis(5)` | 0.3.1 版 · 作者 nevsis · 第 5 次修改 |
| `V0.4-nevsis(6)` | 0.4 版 · 作者 nevsis · 第 6 次修改 |
| V0.5-nevsis(7) | 0.5 版 · 作者 nevsis · 第 7 次修改 |
| `V0.6-nevsis(8)` | 0.6 版 · 作者 nevsis · 第 8 次修改 |
| `V0.6.1-nevsis(9)` | 0.6.1 版 · 作者 nevsis · 第 9 次修改 |
| `V0.7-nevsis(10)` | 0.7 版 · 作者 nevsis · 第 10 次修改 |
| `V0.7.1-nevsis(11)` | 0.7.1 版 · 作者 nevsis · 第 11 次修改 |
| `V0.8-nevsis(12)` | 0.8 版 · 作者 nevsis · 第 12 次修改 |
| V0.9-nevsis(13) | 0.9 版 · 作者 nevsis · 第 13 次修改 |
| V0.9.1-nevsis(14) | 0.9.1 版 · 作者 nevsis · 第 14 次修改 |
| V1.0-nevsis(15) | 1.0 版 · 作者 nevsis · 第 15 次修改 |
| V1.0.1-nevsis(16) | 1.0.1 版 · 作者 nevsis · 第 16 次修改 |
| V1.0.2-nevsis(17) | 1.0.2 版 · 作者 nevsis · 第 17 次修改 |
| V1.0.3-nevsis(18) | 1.0.3 版 · 作者 nevsis · 第 18 次修改 |
| V0.12-nevsis(19) | 0.12 测试版 · 作者 nevsis · 第 19 次修改 |
| V0.13-nevsis(20) | 0.13 测试版 · 作者 nevsis · 第 20 次修改 |
| V0.14-nevsis(21) | 0.14 测试版 · 作者 nevsis · 第 21 次修改 |
| V0.15-nevsis(22) | 0.15 测试版 · 作者 nevsis · 第 22 次修改 |
| V0.16-nevsis(23) | 0.16 测试版 · 作者 nevsis · 第 23 次修改 |
| V0.17-nevsis(24) | 0.17 测试版 · 作者 nevsis · 第 24 次修改 |
| V0.18-nevsis(25) | 0.18 测试版 · 作者 nevsis · 第 25 次修改（当前） |
| `V0.1-nevsis(1)` | 0.1 版 · 作者 nevsis · 第 1 次修改（上一版） |

> **版号规则（m21940）**：本项目仍是测试版，版本号沿用 V0.<次版本>-nevsis(<次数>)。V1.0-nevsis(15)～V1.1-nevsis(19) 那几版误用了 1.x 号段，已作废；当前版 V0.12-nevsis(19) 是这批工作的合并发行。次版本不必连续（ .9.1 之后可以直接是  .12），次数每次改动 +1。

### 67.3 改版号要一起改的位置

| 位置 | 当前值 | 说明 |
| --- | --- | --- |
| `navalsuite\Modules\Ui\VersionTag.cs` 的 `PlugVer` | `V0.18-nevsis(25)` | 游戏主菜单显示的版本行 |
| `navalsuite\Core\Suite.cs` 的 `Suite.Version` | `0.18.25` | `[BepInPlugin]` 的版本，`System.Version` 只收数字，BepInEx 用它判断新旧 |
| `<旧项目根>\tools\pack_test_package.ps1` 的 `$ver` | `V0.18-nevsis(25)` | 包名、安装说明、更新日志 |
| `navalsuite\README.md` 的声明与附录 A 标题 | `V1.0-nevsis(29)` | — |
| `<旧项目根>\dist\SHA256.txt` | 打包时自动生成 | 含包与 8 个 dll 哈希 |

`Suite.Version` 的换算：`0.2` 版第 2 次修改 → `2.0.2`（第一段 = 次版本数字、第二段固定 `0`、第三段 = 修改次数）。它只用于 BepInEx 排序，不展示给玩家。

### 67.4 递增约定

- 只改配置 / 文案 / 脚本、不影响代码行为 → 次数 +1（`(2)` → `(3)`），版本号不变；
- 加功能但不破坏存档与配置 → 次版本 +0.1、次数 +1（`V0.2-nevsis(3)` → `V0.3-nevsis(4)`）；
- 破坏兼容（存档格式、配置键改名、程序集拆分变更）→ 主版本 +1，并在 README 对应章节写迁移说明；
- 每次发版都要同步第六十七、附录 A 与 `dist\SHA256.txt`。

---
## 八十七、启动器「程序集接口」：往游戏程序集注入 NaSApi 门面（m22483）

### 87.1 需求原文（m22483，verbatim）

> 我说你可以在启动器中对CSP进行修改，开放大量原游戏没有接口，插件在接口上进行修改，插件所用的库也可以集成在启动器包里

### 87.2 走过的弯路：直接改可见性会让游戏启动崩溃

第一版的做法是把原版类型的私有/内部成员**批量改成 public**（类型 201 处、字段 7520 处、方法 8679 处）。补丁本身能写出来、Cecil 回读也正常，但一启动游戏就崩：

```
The file 'E:/NavalArt.ZeiGames/NavalArt_Data/level0' is corrupted! Remove it and launch unity again!
[Position out of bounds!]
Crash!!!
```

二分排查（每组都是替换 dll 后启动 45~50 秒看进程是否存活）：

| 变体 | 结果 |
|---|---|
| Cecil 纯读写不修改（roundtrip） | 存活 |
| 只改类型可见性（201 处） | 存活（两次） |
| 只改字段可见性（7520 处） | 存活 |
| 只改方法可见性（8679 处） | 存活 |
| 类型 + 方法 | 存活 |
| **类型 + 字段** | **崩溃** |
| **全量（类型+字段+方法+属性+事件）** | **崩溃** |

结论：**「类型可见性」和「字段可见性」同时改就会激活这个崩溃**，单独任一项都正常。这个组合在 Unity 侧没有给出任何托管异常，只在读 `level0` 时报数据损坏，属于原版引擎/序列化层的隐性约束，不宜继续硬碰。

### 87.3 最终方案：新增门面类型，原版成员一个都不动

启动器**不修改任何原版成员的可见性**，而是往 `Assembly-CSharp.dll` 里**追加一个公开静态类型** `NaSApi.Api`：

```csharp
namespace NaSApi {
    public static class Api {
        public static Dictionary<Ship_Manager, UI_Radar.RadarDot> Get_UI_Radar_radarDotMap(UI_Radar self);
        public static void Set_UI_Radar_radarDotMap(UI_Radar self, Dictionary<Ship_Manager, UI_Radar.RadarDot> value);
        // ... 每个成员都是一对 Get_/Set_
    }
}
```

- 门面方法和目标成员在**同一个程序集**里，IL 直接 `ldarg.0` + `ldfld`/`stfld`，完全没有可见性障碍，也不需要反射。
- 只是**新增**类型，不改原有元数据里的可见性位，因此不会触发 87.2 那个崩溃。
- 实测：追加类型 + 一个真实取值方法后，游戏正常启动（`add-type+accessor ALIVE`）；门面里 16 个成员（32 个方法）也同样正常启动。

当前门面覆盖的成员（等级 2 全量，18 项里能对上 16 项）：

| 类型 | 字段 | 用途 |
|---|---|---|
| `UI_Radar` | `radarDotMap` | 雷达小点显隐、按阵营过滤 |
| `UI_OthershipInfo` | `shipManager` / `canvasGroup` | 头顶信息板（血量/名称/距离）门控 |
| `UI_PartHPVisualizer` | `partHPLabelMap` | 零件血条显隐 |
| `Mod_Manager` | `vanillaPartMap` / `vanillaPartList` | 原版零件缓存（RGB 灯块、克隆件） |
| `Weapon_Turrent` | `lowArcRange` / `highArcMaxRange` | 炮塔射界调整 |
| `Squadron` | `aimDir` | 编队朝向 |
| `Aircraft_Rts` | `thisAnimator` / `currentPitch` | 飞机姿态 |
| `AI_Manager` | `ship` | AI 归属舰 |
| `UI_MissilePanel` | `missileBtnList` | 导弹面板按钮 |
| `SquadronCommandAI` | `squadronOwner` | 编队归属 |
| `Builder_Camera` | `boxSelector` / `usingEditor` | 框选、是否在编辑器 |
| `DepthChargeLauncher` | `MagazineRounds` | 深弹弹药量 |

### 87.4 启动器「程序集接口」页

新增第 8 个页签（在「性能 / 引擎」之后）：

- **状态行**：`原版（未修改）` / `已注入 NaSApi 门面（有备份）` / `找不到程序集` / `未知状态`
- **等级**：1 = 前 12 项常用成员；2 = 全部；3 = 与 2 相同（留给以后加属性/方法门面）
- **按钮**：检测状态 / 注入接口（写程序集）/ 还原原版程序集 / 查看补丁记录 / 打开程序集目录 / 清空输出
- 备份文件：`NavalArt_Data\Managed\Assembly-CSharp.dll.nasorig`（首次注入时创建，后续不覆盖）
- 记录文件：`BepInEx\config\NaSFoundation\csp_patch.txt`（时间、等级、前后 SHA256、成员数、还原说明）
- 游戏在运行时拒绝写入，避免写一半崩溃。

命令行（给脚本/排查用）：

```
NaSLauncher.exe csp-status  <游戏目录>
NaSLauncher.exe csp-patch   <游戏目录> [1|2|3]
NaSLauncher.exe csp-restore <游戏目录>
```

### 87.5 插件侧怎么用：CspApi（一次绑定，之后直连）

新增 `navalsuite\Core\CspApi.cs`：

- `Init()` 找 `NaSApi.Api`（先 `Type.GetType("NaSApi.Api, Assembly-CSharp")`，找不到再遍历已加载程序集找 `Assembly-CSharp`）。
- 用 `Delegate.CreateDelegate(typeof(T), MethodInfo)` 把 `Get_类型_字段` 绑成强类型委托，**只做一次**：

```csharp
internal delegate Dictionary<Ship_Manager, UI_Radar.RadarDot> GetRadarDotMapDel(UI_Radar self);
internal static GetRadarDotMapDel GetRadarDotMap;
```

- 没打过补丁的游戏里这些委托是 `null`，调用方自动退回原来的 `FieldRef` 反射路径，功能不退化。
- 已经改接到门面的热路径：`OthershipInfoGatePatch`（`shipManager`/`canvasGroup`）、`PartHpGatePatch`（`partHPLabelMap`）、`RadarDotGatePatch`（`radarDotMap`）——这三个原来每帧 `FieldInfo.GetValue`，现在每帧只是委托调用。

启动日志（打过补丁时）：

```
[接口] 已接入启动器注入的 NaSApi 门面：6 个访问器改为直连（不再每帧反射）。
```

没打补丁时这一行不出现，功能保持原样。

### 87.6 安装脚本兼容

`install.ps1` 以前只认「原版程序集」。现在会先读 `BepInEx\config\NaSFoundation\csp_patch.txt` 里的「补丁后 SHA256」，若与当前 `Assembly-CSharp.dll` 一致，就打印：

```
检测到启动器注入过接口门面（NaSApi.Api），保留现状：安装不会覆盖游戏程序集
```

否则仍按老逻辑（还原旧的 `.orig_navalsuite`、或保持原样）。

### 87.7 实测记录

| 项目 | 结果 |
|---|---|
| CLI 注入（暂存副本） | `ok types=16 fields=16 methods=16 props=2 events=32 size=4980736->4983296 sha=8A05B0A8…FF2F1` |
| 同一输入重复注入 | 哈希完全一致（确定性） |
| 注入后启动游戏 | 存活、响应正常；`Player.log` 无托管异常 |
| 冒烟 | `[版本] V0.17-nevsis(24)`、`补丁类成功 108/122 个（跳过 14）、已挂钩方法 96`、`加载完成 10/10` |
| 插件接入 | `[接口] 已接入启动器注入的 NaSApi 门面：6 个访问器改为直连` |
| 还原 | `csp-restore` 把 `.nasorig` 覆盖回去后与内置原版哈希一致，游戏正常启动 |

### 87.8 限制与注意

- **必须完全退出游戏**再注入/还原（启动器会拦）。
- 注入后 `Assembly-CSharp.dll` 的哈希会变（本机 4,980,736 → 4,983,296 字节），任何按原版哈希校验的外部工具都会报差异；`SHA256.txt` 里的 `D132FD6F…` 是**原版**参照值，不要拿它去比打过补丁的文件。
- 门面只覆盖**字段**；私有方法、只读属性的写入仍走反射。要扩到方法，需要按签名逐个生成包装（目前在 `CspPatcher.ApiFields` 表里加字段即可，方法是后续项）。
- 原版更新（换版本）后 `.nasorig` 会是旧版程序集，`csp-restore` 会退回旧版；换版本时请先删掉 `.nasorig` 再重新注入。
- 本机当前状态：游戏程序集**已注入**门面（8A05B0A8…），启动器「程序集接口」页点「还原原版程序集」即可回到原版。
- 版本：插件 `V0.17-nevsis(24)`（`Suite.Version = 0.16.23`），启动器 `V0.4-nevsis(4)`。

## 八十八、启动器改用注册表查找关联程序 / 工坊地址固定为 842780（m22873）

### 88.1 需求原文（m22873，verbatim）

> 采用everything相同的注册表查找方法查找关联程序，navalart的创意工坊是https://steamcommunity.com/app/842780/workshop/

### 88.2 之前为什么漏掉 Visual Studio

老版本只做「按固定目录递归找 exe」：

```
%ProgramFiles(x86)%\Microsoft Visual Studio\...\devenv.exe
%ProgramFiles%\Microsoft Visual Studio\...
```

本机 VS 装在 `<本地目录>\VisualStudio\`，所以一直显示「未找到」，只能手工「指定路径…」。这和 Everything 的差别在于：Everything 查的是**系统自己的登记表**，而不是猜目录。

### 88.3 现在用的四套注册表查找

| 来源 | 注册表位置 | 用途 |
|---|---|---|
| **App Paths** | `HKLM/HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\<exe>`（含 `WOW6432Node`，64/32 位视图都查） | 读默认值或 `Path`，拿到程序真实 exe |
| **Uninstall** | `HKLM/HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*`（含 `WOW6432Node`） | 按 `DisplayName` 关键字取 `InstallLocation`（最多下探 3 层找 exe）或 `DisplayIcon` |
| **文件关联** | `HKCR\.ext` → ProgID → `<ProgID>\shell\open\command` | 例如 `.blend` 关联到 Blender |
| **Steam** | `HKCU\Software\Valve\Steam\SteamPath`、`HKLM\SOFTWARE\Valve\Steam\InstallPath` | 工坊/库路径 |

另外补了三个专用来源：

- **vswhere**：`%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe -latest -property installationPath`（VS Installer 自己维护，最可靠）
- **npm 全局目录**：`%APPDATA%\npm\<cmd>`、`%LOCALAPPDATA%\Programs\<cmd>`、`%USERPROFILE%\.local\bin\<cmd>`（codex / claude 常见落点）
- **注册表值清洗**：`"C:\a\b.exe,0"`、`"C:\a\b.exe" --flag`、带引号路径都能取出干净的 exe

每个工具的查找顺序统一为：**手工指定 → App Paths → Uninstall → 文件关联 → 专用来源 → PATH → 目录兜底**，命中即停。

### 88.4 实测（本机）

| 工具 | 结果 | 来源 |
|---|---|---|
| Visual Studio | ✅ `<本地目录>\VisualStudio\bin\common7\ide\devenv.exe` | App Paths / Uninstall |
| VS Code | ✅ `<本地目录>\Microsoft VS Code\Code.exe` | App Paths |
| DeepSeek Harness | ✅ `<工具目录>` | 目录 |
| GitHub Copilot | ✅ `<用户目录>\.vscode\extensions\github.copilot-chat-0.45.1` | 扩展目录 |
| Git | ✅ `<系统目录>\Git\bin\git.exe` | App Paths（以前只能找到 `cmd\git.exe`） |
| Blender | ✅ `<本地目录>\blender.exe` | 目录 / App Paths |
| Codex CLI / Claude Code / dnSpy / ILSpy | 未找到 | 本机确实没装（`where.exe` 全部查不到、注册表无 App Paths、`%APPDATA%\npm` 不存在） |

也就是说：**之前「未找到」的 Visual Studio 现在能自动认出来了**；剩下 4 个是机器上真的没有，装上就会自动出现（或用「指定路径…」）。

### 88.5 创意工坊地址固定为 842780

- 配置默认值 `WorkshopAppId = "842780"`（`LauncherConfig`），老配置文件里为空时也会走这个默认。
- 「创意工坊」页顶部直接显示 `https://steamcommunity.com/app/842780/workshop/`，「在浏览器打开工坊」按这个拼 URL。
- 「扫描本地工坊内容」用 `SteamPath` + `libraryfolders.vdf` 找到 `steamapps\workshop\content\842780`，条数、`.namod`、大小与之前一致；页面提示改成了固定地址 + 注册表来源说明。

### 88.6 版本与限制

- 插件 `V0.17-nevsis(24)`（`Suite.Version = 0.16.23`），启动器 `V0.5-nevsis(5)`。
- 冒烟：`[版本] V0.17-nevsis(24)`、`补丁类成功 108/122 个（跳过 14）、已挂钩方法 96`、`[接口] 已接入启动器注入的 NaSApi 门面：6 个访问器改为直连`、`加载完成 10/10`。
- 限制：
  - 只读注册表，**不写**任何注册表键。
  - 便携版程序（解压即用、没登记 App Paths/Uninstall）仍然只能靠目录兜底或手工指定。
  - `Uninstall` 里有同名条目时按遍历顺序取第一个能落到真实 exe 的，可能不是你以为的那一版；要精确就在「指定路径…」里定死。
  - 工坊扫描依赖 Steam 已安装且 `libraryfolders.vdf` 可读；没装 Steam 只影响工坊页，不影响 mod 加载。

## 附录 A · 发行清单（V1.0-nevsis(29)）

插件程序集（`navalsuite\out\`，安装到 `BepInEx\plugins\`）：

| 程序集 | 大小 (B) | SHA256 |
| --- | --- | --- |
| `suilt.NavalSuite.dll` | 48,128 | E8C9D333ADD80D22D531A5DC5AAB4040FAF22DA7598E05E99EAC8C9F4634ADAF |
| `suilt.NavalSuite.Core.dll` | 130,560 | 82A66F4C90FADCA7B3DA80CCD369743086F2EE7F8A5DF2CBFA05864C7544BF42 |
| `suilt.NavalSuite.Radar.dll` | 40,960 | C3499A99AC3034BBC857B3DC58D6117136C0CEEEEBF59772C538E353F35474EF |
| `suilt.NavalSuite.Weapons.dll` | 32,768 | F65687CC85ACCE1943BD171BFA975DADDC1D3B4A7302745DB0DA9C3502B582D1 |
| `suilt.NavalSuite.Air.dll` | 228,352 | 09524C273E425C7F9F51000AA65A7AE5AFD22D793A0EFF602678692EBE959086 |
| `suilt.NavalSuite.Builder.dll` | 111,104 | A26A7A6F63EBEDC2795C4ECC961F9A00E7668B42EF903ACEF92C758C5CCB9845 |
| `suilt.NavalSuite.Tactics.dll` | 50,688 | D61B82F6DFA099A390300EDB7FEC80824F6FAABE29A74689B1251635177A484F |
| `suilt.NavalSuite.Perf.dll` | 32,768 | 104342C9328A0869B1B582ABC67282872F5F2A93D1BBDA6E313470008FE9FE97 |
| `suilt.RgbLight.dll`（独立插件） | 20,992 | F686534053BAECABC6FB924C1CAFB52F1696D0E25477EF4D9AD035E90F6AFB82 |
测试包：

| 文件 | 大小 (B) | SHA256 |
| --- | --- | --- |
| `NavalSuite_测试包_V0.18-nevsis(25).zip` | 约 600 KB | 以打包输出 / 同目录 `SHA256.txt` 为准（包内含本 README，每次重打包哈希都会变） |

对照：游戏原版 `Assembly-CSharp.dll`（本套件不再修改，仅供核对）= 4,980,736 B，SHA256 `D132FD6FE292509718F8DA9DF0C0BAB79098570D4D63FC90711296EC36B9E3CA`。

## 第六十八节：白模加密 / 弹药分色去重 / 挂载改机种 / 性能与 fa18 兼容（m14572）

### 68.1 需求原文（用户 m14572）

> 白模默认导出到下载，只导出船体(详见本地化文件),排除体积小于1的船体，加一个模型加密，禁止网络上传和打包，列出尚未实现的功能，优化一下进入游戏卡顿和战斗卡顿的问题,飞机弹药按照类型(ap灰,he黄,sap红,鱼雷蓝,火箭弹紫,导弹绿分色,用几个不同明度的标记,按分类排序,另外,有几个只是名称不同的去重名字里具有 x几 的几个,解决刷挂载没法选择后面的弹药的问题,解决刷挂载没法改变飞机类型的问题,读取fa18中各个逻辑,指出他们都做了什么

### 68.2 白模导出（`Modules\Builder\WhiteModelExport.cs`）

| 项 | 改动 |
| --- | --- |
| 默认路径 | 改为当前用户「下载」目录（`Environment.SpecialFolder.UserProfile` + `Downloads`），不存在则自动创建；失败退回临时目录。文件名 `ship_whitemodel.obj`（加密时 `.nsobj`） |
| 只导出船体 | 新增 `FilterReason(MeshRenderer)`：`PartAttribute.cubeClass == PartClass.Hull` 才导出（与本地化 `parts.csv` 里「船体 / Hull / 大型船体 / 顶点编辑船体」对应） |
| 排除小体积 | 新增「排除体积小于」复选框 + 数值（默认 1），判定 `PartAttribute.volume < 值`（`volume` 是原版零件字段） |
| 模型加密 | 默认开启。导出为 `.nsobj`：魔数 `NSOBJ1` + 版本 + 16 字节随机盐 + 明文长度 + FNV1a 校验 + XXTEA 密文（纯托管实现，`Core\ModelCrypto.cs`） |
| 禁止上传/打包 | 明文 OBJ 头部写「请勿上传到网络、请勿随插件/存档包二次分发」；`.nsobj` 用普通建模软件/网盘预览都打不开，只能由本插件导入 |
| 面板 | 窗口高度 372 → 486，新增「只导出船体 / 排除体积小于 / 模型加密」三行与灰色说明；「默认路径」按钮同改 |

说明：加密是**防误传**，不是密码学意义上的强保护（密钥在插件里，逆向后可解）；「禁止打包」靠格式不可读 + 声明，无法从技术上阻止别人把 `.nsobj` 塞进自己的包。

### 68.3 彩模导入读加密模型（`Modules\Builder\ColoredModel.cs`）

- 文件浏览器同时列 `*.obj` 与 `*.nsobj`；选中 `.nsobj` 由 `ModelCrypto.ReadAllLines` 解密后再解析 OBJ/MTL。
- 额外存档里的模型文件：源是加密文件时存成 `model.nsobj`（保留密文），否则 `model.obj`；MTL/贴图照常同目录复制。

### 68.4 弹药分色 / 排序 / 去重（`Modules\AirPlus\DockLoadoutEditor.cs`）

- **分色**：AP 灰（饱和 0）、HE 黄（色相 0.13）、SAP 红（色相 0，饱和 0.82）、鱼雷蓝（0.58）、火箭紫（0.78）、导弹绿（0.33）；同类再按 id 哈希取 4 档明度（0.60 / 0.73 / 0.86 / 0.99）区分不同型号。图例直接画在调色板上。
- **排序**：`CatKey` = 炸弹 AP 10 / HE 11 / SAP 12 / 其它炸弹 13 / 火箭 20 / 导弹 30 / 鱼雷 40 / 机枪 50 / 其它 90，同分类再按名称排序。
- **去重**：`DedupeKey = 类型|去掉末尾「x几」的名称|伤害|穿深|弹种|速度`；名称只差数量后缀（`x2` / `×4` / `*5`）且数值相同的条目合并，保留「每挂点数量」更大的那条。
- **分页**：调色板从「只画前 10 个」改为每页 12 个 + `◀ 第 x/y 页 ▶`，解决「选不到后面的弹药」。

### 68.5 挂载编辑器改飞机类型（`Modules\AirPlus\ExtraSave.cs` / `DockLoadoutEditor.cs`）

- 左列新增「机种」行：B / DB / TB / F / R / DM 六个按钮，点击后写 `Aircraft_Rts.aircraftType` 并记进 `ConditionalWeakTable` 覆盖表。
- 存船时 `<plane>` 节点多一个 `type` 属性（如 `<plane index="3" id="881" type="Bomber">`），读船时 `ApplyExtra` 还原。
- 注意：这只改**单架飞机**的机种字段；中队类型仍由 `DockSquadron.squadronType` 决定（出战时原版按中队机种筛选），要整队变需要在中队面板里改。

### 68.6 性能（启动 / 战斗）

| 问题 | 处理 |
| --- | --- |
| 每次进游戏都重新 `LoadPart` 185 架飞机提取原版弹药（开场卡顿主因） | `VanillaAmmo` 增加持久标记 `_vanilla_ammo_done.txt`：内容为「飞机数 + `_part_defaults.txt` 大小/时间」签名；签名一致则第二次启动直接跳过（日志 `[Ammo] 原版弹药已提取过（N 架），本次启动跳过重复扫描`）。删掉该文件即可强制重扫 |
| `ShipCombiner.Tick()` 每帧 `FindObjectsOfType<PartAttribute>()` | 改为 0.5s 检查一次（`_nextCountCheck`） |
| 其它 | 复查后确认 `Vision` 0.25s、`RenderPerf` 1s、`CavityCut` 5s、`SupplyAura` 1s、`BuilderPerf` 0.1s 均已节流；`BuilderMultiSelect` 必须每帧，未动 |

### 68.7 fa18 demo 兼容修复（依据 `<旧项目根>\data\fa18_logic_report.md`）

报告结论：demo 只改了 1 处 ACS IL（`RunTime_Manager.Awake` 首字节 `call PartMissileLockSystem::Ensure`）并引用 `NAModToolCore`（165,888 B，官方 17,920 B 的超集，新增约 38 个玩法类型，纯反射）。据此修了插件三处：

| 文件 | 问题 | 修复 |
| --- | --- | --- |
| `Modules\AirPlus\AirAttackRuntime.cs` | `DemoMissileApi` 用 `BindingFlags.Public` 反射 demo 的 `TryStartAutoAttack`（demo 里是 private）→ 永远 false，从没真正交给 demo 发射 | 加 `BindingFlags.NonPublic`（`Instance` 属性同样加） |
| `Modules\Radar\DatalinkBridge.cs` | 反射 `PartFleetDatalink.ChooseShipTarget/ChooseAirTarget`、`PartMissileLockSystem.FindSharedRadarShip/GetLockedTarget` 全是 private static → 全为 null | 常量 `S` 改为 `Public | NonPublic | Static`；另新增读 `PartMissileLockSystem.RadarContacts`（Medium 波段舰船只进这张表，不进 RadarTargets） |
| `Modules\Radar\DatalinkBridge.cs` | `PushOurContacts` 用 `_pushed` 去重，demo 每 5~6 秒清空 `RadarTargets` 后不会重推 | 改为「`_pushed` 命中但表里没有 → 重新塞回去」 |

另：报告建议 demo 在线时不要写 `OtherWeapon_Manager.missileAntiAircraft/missileAntiMissile`、不要清 `missileAMTube` —— 复查插件只把玩家舰的这两个布尔**复制给僚机**（`WingmanManager.cs:116/117/170/171`），不清管、不置 launched，无需改动。

### 68.8 版本号

- `V0.3-nevsis(4)`（0.3 版 · 作者 nevsis · 第 4 次修改），BepInEx 排序版本 `3.0.4`。
- 同步位置：`Modules\Ui\VersionTag.cs` 的 `PlugVer`、`Core\Suite.cs` 的 `Version`、`tools\pack_test_package.ps1` 的 `$ver`、README 声明与附录 A、`dist\SHA256.txt`。

### 68.9 编译 / 部署 / 冒烟

- 8 个程序集：Core 89,088 / Radar 40,448 / Weapons 32,768 / Air 147,968 / Builder 90,624 / Perf 24,064 / Tactics 50,688 / 入口 12,800，合计 **488,448 B**，`errors=0`。
- 部署到 `<游戏目录>\BepInEx\plugins\`（旧版备份 `<旧项目根>\demo\old_version_backup\_backup_m14572\`）；游戏程序集未改（仍为 demo 版 4,980,736 B）。
- 两次启动冒烟（各 55~75 秒后主动关闭）：均存活、`corrupted=0`、`Crash!!!=0`、`补丁类成功 110/111`（唯一失败仍是历史 `SquadronInitLogPatch -> Ambiguous match`）；第一次提取并写出 `_vanilla_ammo_done.txt`，第二次日志出现「原版弹药已提取过（185 架）…跳过重复扫描」。

### 68.10 未做 / 待实机验证

- 未实现清单见 `<旧项目根>\data\尚未实现功能.md`。
- 需实机确认：F10 导出到「下载」并生成 `.nsobj`、F11 能导入 `.nsobj` 并显示材质、挂载编辑器调色板翻页与颜色、改机种后出战行为、以及 demo 飞机发射导弹是否真的走 demo（战斗中看 `[空袭]` / `[数据链]` 日志）。

## 六十九、灯射线光效与 RGB 灯块（独立插件 suilt.RgbLight，m14961）

### 69.1 需求原文

> 为各种灯添加射线光效,添加一个rgb块(不写入配置表,顺延299x往前),让它发出它的颜色对应光效，让它作为一个独立插件，这个块写入原版存档

拆成三件事：① 给游戏里已有的灯（探照灯/甲板灯/航行灯等）加可视化光柱；② 新增一个「RGB 灯块」零件，ID 取 299x 段前面的 **2991**，不写进配置表（不占用 aircraft/weapons 等表），颜色跟随玩家涂装；③ 该零件以原版 `<part id="2991">` 形式写进原版 `.sav`，不需要额外存档也能读回来。

### 69.2 独立插件

独立于 NavalSuite 的 8 个程序集，单独源码树、单独 GUID、单独版本号：

| 项目 | 值 |
| --- | --- |
| 源码 | `<开发工作区>\suilt_rgb\`（`Plugin.cs` / `RgbBlock.cs` / `LightBeams.cs` / `Gfx.cs` / `build.ps1`） |
| 产物 | `suilt.RgbLight.dll`（19,456 字节） |
| 程序集 / GUID / 版本 | `suilt.RgbLight` / `suilt.rgblight` / `1.0.0` |
| 部署 | `<游戏目录>\BepInEx\plugins\suilt.RgbLight.dll` |
| 编译 | `cd suilt_rgb; powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1` |

配置项（`BepInEx\config\suilt.rgblight.cfg`）：

| 键 | 默认 | 说明 |
| --- | --- | --- |
| `general/enabled` | true | 插件总开关 |
| `beams/enabled` | true | 灯射线光效总开关 |
| `beams/intensity` | 0.6 | 光柱/光晕亮度（0~2） |
| `beams/lengthScale` | 1 | 光柱长度倍率（0.2~5） |
| `beams/maxBeams` | 240 | 同时存在的最大光柱数 |
| `rgbblock/enabled` | true | 是否注册 RGB 灯块零件 |
| `rgbblock/partId` | 2991 | 灯块零件 ID（改这里就不再是 2991） |

### 69.3 RGB 灯块 2991

- **注册方式**：反射取 `Mod_Manager` 的私有 `vanillaPartMap` / `vanillaPartList`，从原版方块零件（依次尝试 `5` / `6` / `1` / `701` / `33`）克隆一份 → 改名 `2991` → 重置为 `isModPart=false`、`cubeClass=PartClass.Decoration`（装饰类，避免算进船体/浮力）、`price=0`、`armor=0`、`isLight=true`、白色 → 写进 `vanillaPartMap` 并刷新零件仓库。
- **为什么这样能写进原版存档**：原版 `SaveSinglePart` 把「在 `vanillaPartMap` 里查得到的件」当原版件，`id` 直接用物体名写成 `<part id="2991">`；`lights` 的 `isLight` 会在 `<color hex="...">` 末尾写 `!`，读档时 `DockLoadSinglePart` 看到 `!` 就自动恢复 `isLight`。所以存船后 `.sav` 里就是普通原版零件，不需要额外文件。
- **发光**：挂 `RgbBlockLight`（点光，range 20、强度 1.6、不投影）+ `RgbBlockHalo`（小球加法光晕）+ 每 0.25s 把 `Light.color` 与光晕颜色同步成 `PartAttribute.color` 的 `RgbBlockFx`。改涂装颜色 → 灯与光晕立即跟着变。
- **本地化**：运行时 `TranslationEngine.Instance.Trans.AddWord("n2991", "RGB 灯块")`，不改 `parts.csv`。
- **找它**：零件仓库「装饰」分类里，名称为「RGB 灯块」。

### 69.4 灯射线光效

- 对**已经在船上**的灯（`PartAttribute.isLight` 或挂有 `Light` 的零件）自动附加光柱：
  - `Light.type == Spot` → 锥形光柱（顶点 alpha 1 → 末端 0，双面、加法混合）；
  - `Light.type == Point` → 球形光晕；
  - `isLight` 但没有 `Light` 的灯 → 自动补一盏 Spot 灯再挂光柱。
- 长度 = `clamp(range*2, 6, 160) * lengthScale`，锥半径 = `长度 * tan(spotAngle/2)`，再乘 `intensity`；颜色每 0.25s 从 `Part.color`（灯零件）或 `Light.color` 同步，开关跟 `Light.enabled`。
- **只给船上的灯加**：判定 = `PartAttribute.owner` 非空，或 `GetComponentInParent<Ship_Manager>()` 非空，或祖先链里有 `Builder_Camera.instance.parent`（船坞）→ 零件仓库里的 3D 预览不会发光。
- 扫描节流：每 2.5 秒一次 `FindObjectsOfType<Light>()`，每次最多补 16 个，总数不超过 `beams/maxBeams`（240）。

### 69.5 编译 / 部署 / 冒烟

- 编译：`files=4 refs=203 errors=0 warnings=0`，`suilt.RgbLight.dll` 19,456 字节。
- 部署：`<游戏目录>\BepInEx\plugins\suilt.RgbLight.dll`。
- 启动冒烟（60 秒后主动关闭）：进程存活、`Player.log` `corrupted=0` / `Crash!!!=0`；BepInEx 日志：
  - `Loading [suilt.RgbLight 1.0.0]`
  - `[灯效] 补丁完成。`
  - `[灯效] suilt.RgbLight 1.0.0 已加载：光效开、射线光效开、RGB 灯块 2991`
  - `[灯效] 已注册 RGB 灯块零件 2991（克隆自 5，装饰类、发光件；存船时按原版 <part id="2991"> 写入 .sav）`
- NavalSuite 同时加载正常（`补丁类成功 110/111`，唯一失败仍是历史遗留的 `SquadronInitLogPatch`）。

### 69.6 实机验证步骤

1. 进船坞 → 零件仓库「装饰」→ 找到「RGB 灯块」→ 摆到船上。
2. 选中它改颜色（涂装色板），灯块本体、周围光晕、光柱应立刻变同色。
3. 放一盏原版探照灯（如 `n33`），应出现与灯同向的锥形光柱；白天的甲板灯可能被原版 `PortLight` 按昼夜关掉，光柱也跟着关。
4. 存船 → 退出到主菜单 → 重新读船：2991 应原样回来并继续发光（原版 `.sav` 里的 `<part id="2991">`，`<color hex="...!">` 带感叹号）。
5. 战斗场景里看探照灯/航行灯是否也有光柱（战斗船是从存档实例化的，判定走 `Ship_Manager` 祖先）。

### 69.7 已知限制

- 光柱是不受光的加法透明片，没有体积光/阴影，强逆光或雾里观感偏"贴片"；`beams/intensity` 可调。
- 灯块是装饰类零件，不加装甲、不承重、不参与浮力；`2991` 未占用其它功能 ID。
- 光柱只在有 `Light`/`isLight` 的零件上生成；纯自发光贴图但无 `Light` 的件会补一盏 Spot 灯（可能比原版亮）。
- 灯块颜色用 `PartAttribute.color`；如果某个涂装槽不写回 `color`，需要移动一下零件触发外观刷新。

### 69.8 打包与版本

- 测试包现在含 **9 个插件 dll**：NavalSuite 8 个 + `suilt.RgbLight.dll`；安装脚本按 `suilt.*.dll` 通配安装，不替换游戏程序集。
- 版本号按第六十七节规则递增：当时为 **V0.3-nevsis(4)**（0.3 版 · 作者 nevsis · 第 4 次修改；BepInEx 排序版本 `3.0.4`），独立灯效插件自身为 `1.0.0`；本版为 `V0.3.1-nevsis(5)` / `3.1.5`。

---

## 第七十节：白模面合并 / ASM 与 AAM / fa18 适配 / 模型导入（m15181）

### 70.1 需求原文（用户 m15181）

> 导出白模面合并是需要的,不然导出太大了,加密主要是防止非法提取他人存档,这个白膜只能有一个功能就是在其他编辑器里上材质,完成模型导入和拆分飞机弹药模型,尝试适配fa18的雷达和飞机系统(只加入fa18有效,没加走现在这个针对原版的)(视野按三波段做,干扰弹复制几个深弹投掷器的模型,数量为深弹*8,导弹适配挂载,火控雷达,aam和asm发射适配数据链)(我尚未知道它实现多少内容,这些是我猜到的适配点),飞机弹药分asm和aam两份(绿的深浅不同),

### 70.2 白模导出：面合并（`Modules\Builder\WhiteModelExport.cs`）

| 项 | 实现 |
| --- | --- |
| 全局去重 | 位置 / 法线 / UV 三张 `Dictionary<QKey,int>` 分别量化去重（位置 `*10000`、法线 `*10000`、UV `*10000`），面写 `v/vt/vn` 三段各自索引；不再「每个 MeshRenderer 一套局部焊接」 |
| 面去重与退化 | 三顶点索引重复（`ia==ib||ib==ic||ia==ic`）的三角形直接丢弃并计数 |
| 共面合并 | 同零件内用有向边表找「共享边方向相反」的相邻三角，且法线点积 `> 0.9999` → 合并为四边形 `f a c b d`，计数到「合并成四边形」 |
| 开关 | 面板新增「合并共面三角面（导出体积更小，仅用于上材质）」，默认开；`weld = _weld || _mergeFaces` |
| 头部与状态 | OBJ 头注释增加 `norms= / uvs= / merge= / quads=`；状态行显示「顶点（法线 N、UV N）/ 面（输入三角 N，合并成四边形 N，退化丢弃 N）」 |
| 定位 | 白模只用于「在别的编辑器里上材质」，所以宁可牺牲可编辑性换体积；加密白模 `.nsobj` 只用于防止直接提取他人存档 |

### 70.3 飞机弹药分 ASM / AAM 两份（`Modules\AirPlus\AmmoCatalog.cs`、`DockLoadoutEditor.cs`）

- `AmmoKind` 新增 `Aam`；`missile` 仍表示**反舰导弹 ASM**（旧配置完全兼容），`aam` 表示**空空导弹**；`ammo.txt` 也可写 `kind = anti_ship` / `anti_air`。
- 兼容规则：战斗机（F）可挂 `MachineGun / Aam / Missile`；攻击机（B/DB/TB）可挂 `Bomb / Rocket / Missile / Torpedo`；侦察机仍只挂机枪。
- 挂载编辑器颜色：**ASM 深绿**（hue 0.36 / 饱和 0.90 / 明度 0.40-0.70），**AAM 浅绿**（hue 0.30 / 饱和 0.55 / 明度 0.80-1.00）；分类标签 `ASM` / `AAM`，`KindSortKey` ASM 25 / AAM 26。
- 图例：灰=AP 黄=HE 红=SAP 蓝=鱼雷 紫=火箭 深绿=ASM 浅绿=AAM（明度区分同类）。

### 70.4 fa18 适配（装了 fa18 才启用，没装走原版补丁）

| 你的猜测 | 实际实现 |
| --- | --- |
| 三波段视野 | `Fa18Adapter` 按 10km / 5km / 1km × `PartElectronicWarfare.GetShipRadarGain` 判定；`Fa18VisionBridge` 把中波段结果注册到 Core 的 `Fa18Bridge`，雷达 `CanSee` 命中即算「看到」 |
| 火控雷达 | 导弹发射前 `Fa18Adapter.TryLock(target)` 写 fa18 的锁定目标字段，再由 fa18 的制导接管 |
| ASM / AAM 发射 | `FeedLaunch` 有舰船目标时走 `PartAircraftMissileRunner.TryStartAutoAttack`（退化 `TryLaunchSquadron(false)`）；没有目标时走 AAM 分支（`PartAircraftAamRunner` 自动接管） |
| 导弹适配挂载 | `AmmoCatalog.ApplyMap` 每次换装后调 `Fa18Adapter.ApplyLoadoutToProxy`，把 ASM/AAM 的数量、射程、速度、伤害、穿深写进 `PartAircraftProxy` |
| 干扰弹 | 热键 **B** 放一轮干扰弹：容量 = 每座深弹发射器备弹 × 8；每座发射器建 8 个纯视觉挂点模型（只复制 mesh，不复制武器组件）；同时接管 fa18 的诱骗弹池 |
| 数据链 | 每 0.5s 把插件可见的敌舰（最多 64）反向写回 fa18 的 `RadarTargets` / `RadarContacts`（demo 清表后 0.5s 重推），并把中波段舰船纳入共享目标 |
| 未装 fa18 | 所有 `Fa18Adapter` 调用空转，走原来的原版补丁路径（火箭/导弹 `AirAttackRuntime`、`DemoMissileApi` 等） |

### 70.5 模型导入与「机身 / 弹药模型拆分」（F7）

- 面板：船坞里按 **F7** 打开（`AircraftModelImport`，窗口 id 19532 / 19533）；可搜索飞机、选机身 OBJ、为某个弹药 ID 选模型 OBJ，自绘文件浏览器。
- 配置 `BepInEx\config\NavalSuite\models.txt`：
  - `aircraft.<飞机零件ID>.airframe = <模型目录>`
  - `weapon.<弹药ID> = <模型目录>`
  - `aircraft.<ID>.axis / .flip / .yaw / .scale`（坐标轴、翻转、朝向、缩放覆盖）
- 导入时把 OBJ/MTL/贴图规范化复制进 `TableDir\models\<飞机ID>\airframe.obj` 与 `models\weapons\weapon_<弹药ID>\<弹药ID>.obj`，并把 `models.txt` 改写成相对路径。
- 运行时：机身模型挂 `NavalSuite 机身模型` 子物体，隐藏原机身渲染器（保留挂点武器子物体）；每个挂点按当前挂载（`ExtraSave.LoadoutOf`）挂 `NavalSuite 弹药模型` 并隐藏该挂点的原武器渲染；每 20 帧压制被游戏重新打开的渲染器、每 30 帧检测挂载变化重挂；资源按「路径 + 轴 + 翻转 + 大小 + mtime」缓存并引用计数共享。
- 限制：只认 OBJ（+MTL/贴图），不认 FBX/GLTF；>200 万顶点的模型跳过；自动拟合依赖原机包围盒，可用 `.scale` 覆盖。

### 70.6 编译 / 部署 / 冒烟

- 编译 8 个程序集：`Core 89,600 / Radar 40,448 / Weapons 32,768 / Air 205,824 / Builder 93,184 / Perf 24,064 / Tactics 50,688 / 入口 14,336`，合计 **550,400 B**，`errors=0`。
- 部署：`<游戏目录>\BepInEx\plugins\suilt.NavalSuite*.dll`（8 个），`suilt.RgbLight.dll` 不变。
- 冒烟：进程存活、`Player.log` 无 `Crash`；`补丁类成功 112/113 个，失败 1 个；已挂钩方法 101 个`（唯一失败仍是历史 `SquadronInitLogPatch -> Ambiguous match`）；`[fa18适配] 已接上 fa18 demo：火控=True 飞机代理=True 导弹runner=True 数据链=True 电子战=True`。

### 70.7 热键与待实机验证

| 热键 | 功能 |
| --- | --- |
| F5 | 重载配置表 |
| F7 | 飞机模型导入（机身 / 弹药拆分） |
| F8 | 船坞挂载编辑器 |
| F10 | 合并外表面 / 导出白模（默认导出到「下载」，可加密 `.nsobj`） |
| F11 | 导入彩模（OBJ / `.nsobj`） |
| B | fa18 干扰弹（容量 = 深弹备弹 × 8） |

待实机验证：白模面合并后的体积与 Blender 导入效果；挂载编辑器里 ASM/AAM 深浅绿与筛选；fa18 三波段视野、锁定、ASM/AAM 发射与干扰弹；F7 模型导入后机身/弹药替换与切换挂载是否即时换模型；存船读船后备份额外存档是否恢复。

### 70.8 版本与打包

- 本版 **V0.3.1-nevsis(5)**（0.3.1 版 · 作者 nevsis · 第 5 次修改；BepInEx 排序版本 `3.1.5`）。
- 测试包 `NavalSuite_测试包_V0.3.1-nevsis(5).zip`：9 个 dll（NavalSuite 8 + RgbLight）+ 可选 FarEngagement + 仅原版配置 + 编辑器 + 文档；安装脚本按 `suilt.*.dll` 通配，不替换游戏程序集。

---

---

## 第七十一节：干扰弹发射器 / fa18 数据链雷达字段进配置表（m15474）

### 71.1 需求原文（用户 m15474）

> 为配置表添加干扰弹发射器编辑,也添加对fa18数据链系统对应的雷达等字段编辑

### 71.2 两张新表

| 文件 | 内容 | 谁读 |
| --- | --- | --- |
| `chaff.txt` | 干扰弹发射器：总开关、每轮发数、外观挂点数量、默认备弹轮数、额外发射器零件 ID、投弹热键；`launcher.<零件ID>.rounds/.chaff/.rack` 单独配 | `Modules\AirPlus\Fa18Tuning.cs` |
| `datalink.txt` | fa18 数据链/雷达：三波段基准距离（10/5/1 km）、是否乘雷达增益、中波段是否算「看见」、是否推送 `RadarTargets`/`RadarContacts`、推送上限、刷新与日志间隔、ASM/AAM 最小发射距离 | 同上 |

- 两张表由插件首次启动时**自动生成默认值**（`Fa18Tuning.SeedDefaults`：只补缺，不覆盖玩家改过的行），装完直接进 `BepInEx\config\NavalSuite\` 就能看到；编辑器里打开也有可改字段。
- 改完按 **F5** 重载：`Suite.ReloadAll()` + `Fa18Tuning.Reload()`，并把 `chaff.txt` 的 `global.deployKey` 应用到热键（留空则用 BepInEx 配置里的 `hotkeys.deployChaff`）。

### 71.3 插件侧改动

- 新增 `Modules\AirPlus\Fa18Tuning.cs`：静态参数读写 + `launcher.<ID>.*` 解析 + `LongBand/MediumBand/ShortBand(gain)`。
- 改 `Modules\AirPlus\Fa18Adapter.cs` 17 处：数据链总开关、刷新/日志间隔、三波段距离、推送上限与两个推送开关、ASM/AAM 最小发射距离改由配置表驱动；`ChaffCapacity` 增加 `CustomLauncherCapacity`（把 `launcherIds` 与 `launcher.<ID>.*` 里的零件也算成发射器）；`EnsureChaffVisuals` 尊重 `global.visuals` 与每座 `rack`。
- 改 `Modules\AirPlus\Fa18VisionBridge.cs`：只有 `Fa18Adapter.Available && Fa18Tuning.MediumBandGivesVision` 时才把三波段判定注册给 `Core\Fa18Bridge`，关掉后走原版视野。
- `Core\Tables.cs` 注册 `chaff`/`datalink` 两张表与表头说明；`Bootstrap\Plugin.cs` 初始化与 F5 时调 `Fa18Tuning.Reload()`，并新增 `ApplyChaffKeyFromTable()`。

### 71.4 编辑器

- `navalsuite\editor.ps1` 表树新增两个节点：`干扰弹发射器（chaff.txt · fa18）`、`fa18 数据链 / 雷达（datalink.txt）`；`-Probe` 显示 **13 个表节点**（原 11 + 2），两表行数与文件一致（chaff 7 行 / datalink 13 行）。
- 文件缺失时 `Ensure-Fa18Tables` 写一份纯注释模板（不会改游戏数值）；新建条目按 `DocFieldsSpec` 给出字段模板，中文名见 `FieldZh`。
- 键名 `launcher.<零件ID>.rounds` 在表格里显示为「零件 ID = launcher.<零件ID>、字段 = rounds」，保存时原样写回（`Split-Entry` 用最后一个点分段）。

### 71.5 版本与验证

- 版本 **V0.4-nevsis(6)**（0.4 版 · 作者 nevsis · 第 6 次修改；BepInEx 排序版本 `4.0.6`）。
- 编译：8 个程序集 `errors=0`，`Core 94,208 / Radar 40,448 / Weapons 32,768 / Air 212,480 / Builder 93,184 / Perf 24,064 / Tactics 50,688 / 入口 14,848` = **562,688 B**。
- 部署 + 冒烟（62 秒后主动关）：存活、`补丁类成功 112/113 个，失败 1 个；已挂钩方法 101 个`（唯一失败仍是历史 `SquadronInitLogPatch -> Ambiguous match`）、`[版本] 插件版本显示已启用：V0.4-nevsis(6)`、`[fa18配置] 已读取：三波段 10000/5000/1000 米，干扰弹 每轮 ×8，自定义发射器 0 种`；启动后 `chaff.txt`（2,171 B）与 `datalink.txt`（2,983 B）已自动写出默认值。
- 编辑器：`-SelfTest` exit 0；`-Probe` 13 个表节点，两表行数 7 / 13。

### 71.6 待实机验证

1. 进游戏 F5 后日志应出现 `[fa18配置] 已读取…`；改 `datalink.txt` 的 `global.bandMediumMeters` 再 F5，三波段命中距离应变化。
2. 把 `global.deployKey` 改成别的键，F5 后按新键能放干扰弹（日志「干扰弹热键按配置表改为 X」）。
3. `launcher.<深弹零件ID>.rounds = 3` 后，总干扰弹量应变 3 倍（`干扰弹已发射：…（剩余 X / 容量 Y）`）。
4. 编辑器两张表里改一行 → 保存 → 重新打开确认写回。

---

## 第七十二节：全局功能开关 features.txt（m15734）

### 72.1 需求原文（用户 m15734）

> 为插件所有功能都添加开关

### 72.2 做法

新增一张总开关表 `BepInEx\config\NavalSuite\features.txt`，所有功能一项一行：

```
<功能名>.enabled = 1/0      1 = 开，0 = 关
```

- 首次启动由插件自动写入全部 31 项（默认全开），缺行 = 默认开，删掉某行等于恢复默认。
- 层级：子功能挂在模块下面，父模块关掉时子功能一并失效（例：`module.airplus.enabled = 0` → 弹药、挂载编辑器、模型导入、fa18、干扰弹全部不工作）。
- 共 9 个模块级 + 22 个细分功能：

| 类别 | 键 | 管什么 |
| --- | --- | --- |
| 模块 | `module.weapons` | 武器数值覆盖（weapons.txt） |
| 模块 | `module.missiles` | 导弹机制（missiles.txt） |
| 模块 | `module.radar` | 雷达与视野（radars.txt） |
| 模块 | `module.wingman` | 僚机指挥与 AI（ai.txt） |
| 模块 | `module.airplus` | 空中增强（弹药/挂载/克隆机/fa18/模型导入） |
| 模块 | `module.builder` | 船坞工具（倒角/画线/框选/白模/彩模） |
| 模块 | `module.tactics` | 战术视角（F1~F4、20 中队、A 中队） |
| 模块 | `module.perf` | 性能工具（渲染/合批/统计） |
| 模块 | `module.ui` | 界面增强（版本号等） |
| 细分 | `vision` | 雷达视野与接触门控 |
| 细分 | `datalink` | fa18 数据链桥（没装 fa18 不生效） |
| 细分 | `ammo` | 弹药目录与换装 |
| 细分 | `loadoutEditor` | 挂载编辑器 F8 |
| 细分 | `modelImport` | 飞机/弹药模型导入 F7 |
| 细分 | `whiteModel` | 白模导出 F10 |
| 细分 | `coloredModel` | 彩模导入 F11 |
| 细分 | `cavity` | 倒角模具 2992 |
| 细分 | `lineFill` | 画线填充 |
| 细分 | `multiSelect` | 框选与批量 |
| 细分 | `shipCombine` | 船体合批 |
| 细分 | `perf.render` | 渲染优化 |
| 细分 | `perf.builder` | 船坞性能统计 |
| 细分 | `aircraftClone` | 配置表克隆机 |
| 细分 | `ammoExtract` | 原版挂点提取（VanillaAmmo） |
| 细分 | `supply` | 补给与维修件 |
| 细分 | `squadron20` | 20 中队底栏 |
| 细分 | `attackSquadron` | A 中队混编 |
| 细分 | `rtsControl` | 战术视角接管 F1~F4 |
| 细分 | `partData` | 原版零件数值扫描 |
| 细分 | `versionTag` | 主菜单版本号 |
| 细分 | `fa18.chaff` | fa18 干扰弹（默认 B） |

### 72.3 生效方式

| 改完做什么 | 效果 |
| --- | --- |
| 按 **F5** | 重读 `features.txt`：Tick、界面、加载逻辑立刻按新开关工作 |
| 重启游戏 | 补丁类是否挂钩也按新开关（关掉的功能不会往原版方法上挂补丁） |

启动日志会打印 `补丁类成功 X/Y 个，失败 N 个，按功能开关跳过 K 个；已挂钩方法 M 个` 和
`功能开关：开 31 项 / 关 0 项（features.txt，F5 重读）`；被关掉的模块另有一行
`[功能开关] 跳过模块 渲染优化（module.perf.enabled = 0）`。

### 72.4 插件改动

- 新增 `Core\FeatureGate.cs`：31 项定义 + 父子层级 + 缓存 + `Reload()` + `SeedDefaults()` + `FeatureOf(Type)`（把补丁类/模块类映射到功能键）。
- `Core\Tables.cs` 注册 `features` 表并写表头说明。
- `Core\Suite.cs`：`InitializeModules()` 跳过关闭的模块；`PatchEverything()` 在挂钩前按 `FeatureOf` 跳过关闭功能的补丁类，并在统计行里报跳过数量。
- `Bootstrap\Plugin.cs`：Awake 里 `FeatureGate.Init()`；各模块 `Init` 改成 `InitIf(功能键, …)`；`Update` 的 21 个 Tick 改成 `TickIf`；`OnGUI` 的 6 个面板改成 `GuiIf`；F5 里加 `FeatureGate.Reload()`。

### 72.5 编辑器

`navalsuite\editor.ps1` 表树最上面新增 **功能开关（features.txt）** 页（第 14 张表，`-Probe` 显示 14 个节点）；文件不存在时 `Ensure-FeaturesTable` 写一份全开的模板；字段 `enabled` 显示为「开关（1 = 开 / 0 = 关）」。文件 160,030 B（BOM），`-SelfTest` exit 0。

### 72.6 编译、部署与冒烟

- 编译：8 个程序集 `errors=0`，`Core 102,400 / Radar 40,448 / Weapons 32,768 / Air 212,480 / Builder 93,184 / Perf 24,064 / Tactics 50,688 / 入口 15,872` = **571,904 B**。
- 部署后冒烟 1（全开）：存活、`补丁类成功 112/113，失败 1，按功能开关跳过 0；已挂钩方法 101`、`功能开关：开 31 项 / 关 0 项`、`V0.5-nevsis(7)`、`crash=0`、`corrupted=0`；`features.txt` 已自动生成（4,076 B / 50 行 / 31 个键）。
- 部署后冒烟 2（把 `whiteModel` 与 `module.perf` 改成 0）：存活、`补丁类成功 104/113，失败 1，按功能开关跳过 8 个；已挂钩方法 96`、`功能开关：开 26 项 / 关 5 项`、`[功能开关] 跳过模块 渲染优化（module.perf.enabled = 0）`、`crash=0`；测完已把两项改回 1。

### 72.7 版本与打包

- 版本 **V0.5-nevsis(7)**（0.5 版 · 作者 nevsis · 第 7 次修改；BepInEx 排序版本 `5.0.7`）。
- 同步处：`Modules\Ui\VersionTag.cs` 的 `PlugVer`、`Core\Suite.cs` 的 `Version`、`<旧项目根>\tools\pack_test_package.ps1` 的 `$ver`、`<旧项目根>\tools\install_template.ps1` 结尾提示、README 声明与附录 A、`dist\SHA256.txt`。
- 独立插件 `suilt.RgbLight.dll` 不受影响（它自己的开关在 BepInEx 配置 `general.enabled`）。

### 72.8 注意事项

1. `module.*` 关掉时，其子功能即使写 1 也不生效（层级关系见 72.2）。
2. 已经挂上的补丁不会因为 F5 被摘掉，也不会因为打开开关而补挂——这类改动需要重启游戏。
3. 核心功能（配置表加载、模块发现、版本号依赖的 `module.ui` 等）不设开关，避免把插件关成半残。
4. 关掉某个模块后，它读取的配置表仍会在启动时生成/加载（表本身不删），只是功能不跑。

## 第七十三节：fa18 火控雷达门控 / 原创挂载与机种持久化 / 战斗性能守门（m15817）

### 73.1 需求原文

> 让fs18信息链系统只有具有火控雷达生效，飞机弹药配置仍不好使（游戏没有任何此功能，需要完全原创，包括对弹药，攻击模组，飞机类型的修改），战斗中fps过低，即使没有撞上性能瓶颈，应该是对硬件利用率太低，我需要保持流畅的情况下最大化硬件性能利用

拆成三块：① 信息链加「火控雷达」前置；② 把飞机挂载/机种做成真正生效的原创系统（原版只读 prefab，玩家改的配置战斗里全丢）；③ 战斗主线程预算，把插件对帧时间的影响压到可控范围。

### 73.2 fa18 信息链前置：舰上必须有火控雷达

新文件 `Core\FireControlRadar.cs`，配置在 `datalink.txt`：

| 键 | 默认 | 说明 |
| --- | --- | --- |
| `global.requireFireControlRadar` | `1` | `1` = 玩家舰必须装火控雷达才启用信息链；`0` = 不看雷达（旧行为） |
| `global.fireControlRadarIds` | 空 | 逗号分隔零件 ID；填了只认这些 ID，忽略名字 |
| `global.fireControlKeywords` | `火控,fire control,fcr,gfcs,射击指挥仪` | 按零件本地化名匹配（不区分大小写） |

- 原版 `PartAttribute` 没有雷达/火控字段，只能按本地化名判定；默认关键字覆盖游戏里 `n279 美国AN/SPG-62火控雷达`、`n453 英国910式`、`n509~n512 Mark8/13/22/25`、`n708 苏联Fut-B`、`n774 德国FuMO 231`、`n1622 Mark 37 火控指挥仪` 等 17 件。
- 判定逻辑：找 `RunTime_Manager.instance.ships` 里 `IsPlayer && isAlive` 的舰，遍历 `ship.attributeList`，跳过已摧毁（`pa.module.status == Destroyed`）的零件；玩家舰 2 秒重算一次，玩家态 0.5 秒缓存。
- 状态变化日志：`[火控雷达] 玩家舰「名」检测到 N 座火控雷达 → fa18 信息链启用` / `[火控雷达] …没有火控雷达 → fa18 信息链关闭（装上带“火控/Fire Control/FCR”字样的雷达后自动生效）`。
- 门控落点：`DatalinkBridge.Enabled`、`Fa18Adapter` 的推送（`PushOurContacts`）、`SpottedByBand`、`TryGetBandRange`、`Fa18VisionBridge` 的「中波段算视野」。没雷达时三波段视野与数据链推送一起停，干扰弹/火控锁定接口仍可用（它们不依赖信息链）。
- 雷达被摧毁或玩家换船，下一轮判定自动跟随。

### 73.3 原创挂载与机种：写进原版 `<part>`，战斗读档直接恢复

根因（反编译确认）：战斗读档走 `RunTime_Manager.LoadShipInternal`，对每个 `<part>` 只解析原版子节点（position/rotation/color/armor/data/vertexData…），**没有弹药与机种数据**；而插件原来的挂载表 `ExtraSave._inst` 是实例级 `ConditionalWeakTable`，战斗里是全新实例，数据全丢 → 永远回落到 prefab 默认。

做法（新文件 `Modules\AirPlus\PlaneLoadoutPersistence.cs`）：

1. **写**：`Builder_Camera.SaveSinglePart` Postfix，若该 Transform 上（含子物体）有 `Aircraft_Rts`，把本舰机种与挂载写成 `<part>` 的自定义属性 —— `navalsuite.planeType="Bomber"`、`navalsuite.hardpoints="0:asm1;1:aam2"`。原版读档忽略未知属性，旧存档没有这两个属性也照常工作。
2. **读**：`RunTime_Manager.LoadShipInternal` Postfix，解析 `saveData`，按文档顺序把 `<part>` 与 `parent` 下已实例化子物体按 `name == id` 对齐（游标只前进，跳过 728 这类未实例化的件），命中就 `ExtraSave.StoreForInstance(ac, map, type)` —— 写入实例级挂载表 + 机种覆盖，后续 `InitializeAircraft` 与中队重建都会读到。
- 优先级：本舰存档 > `loadouts.txt`（全局默认）> prefab。`AmmoCatalog.IsKindCompatible` 改用 `ExtraSave.EffectiveType(ac)`，改机种后能挂的弹种立即跟着变。
- `AircraftTypeConfig.ApplyTypeBeforeInit` 开头若本舰有机种覆盖则直接返回，不再被 `aircraft.txt` 覆盖。
- 日志：`[原创挂载] 存船时已把飞机挂载与机种写进原版 <part> 属性…`、`[原创挂载] 战斗读档：已按原生存档恢复 N 架飞机的挂载/机种（共匹配 M 架）`。

### 73.4 战斗侧四处修正（让配置真的能打出去）

1. **Fighter 强转崩溃**：`Aircraft_Rts.InitializeAircraft` 在 `aircraftType == Fighter` 分支把每个 `airWeapons[i]` 强转成 `AirWeapon_MachineGun`；只要挂了炸弹/导弹就会 `InvalidCastException` 并中断初始化。补丁 `PlaneTypeInitGuardPatch`：Prefix（低优先级）临时把机种换成 `DiveBomber` 跳过该分支，Postfix（高优先级）恢复生效机种。
2. **机枪收集**：`Squadron.ReInitilizeSquadronAirWeapon` 只在「中队机种 = Fighter」时收机枪；改为「中队机种 = Fighter **或** 任一架飞机生效机种 = Fighter」。
3. **弹种兼容**：`IsKindCompatible` 用生效机种（见 73.3）。
4. **混挂兜底投放**：原版 `Squadron.ReleaseWeapon` 按「中队机种 + 飞机机种」双过滤（鱼雷机才投鱼雷、轰炸机才投炸弹），混挂/改机种后挂点被跳过。新增 `NewVerAirAttack.TryMixedRelease`：原版一个都没投出去时，对机种不匹配的飞机按自己的挂载自己投 —— 鱼雷走 `CmdFireTorpedo`，炸弹按 `bomb.count` 走 `DelayFireBomb`（火箭/导弹仍走原有 `TryRelease`）。日志：`[原创挂载] 混挂兜底已启用：机种与中队不匹配的飞机也会按挂载投放炸弹/鱼雷`。

### 73.5 战斗性能：主线程预算守门

新文件 `Core\PerfGuard.cs` + `Bootstrap\Plugin.cs` 接线：

- 每个 Tick 包在预算里：`Safe` 统计该 Tick 的历史平均耗时（`Stopwatch`，只统计 Update 帧内，`_recording` 标志排除 Awake 的 Init 开销），`TickIf` 在 `本帧已用 + 该项历史均值 > 预算` 时直接跳过（记 `Skip`）。
- 预算来自 BepInEx 配置 `general.frameBudgetMs`，默认 **3.5 ms/帧**，`0` = 不限；F5 重载后立即生效。
- 必须每帧跑的交互类（`TacticalControl` / `RtsSquadronUi` / `LineFillTool` / `BuilderMultiSelect` / `Cavity2992Panel`）用 `TickAlways` 不受预算限制，避免操作手感变卡。
- 每 20 秒输出一次：`[性能守门] 插件主线程均值 X ms/帧（预算 3.5ms，本帧 Y ms）Top: …`（总均值 < 1ms 不打日志）；F9 时额外打印累计峰值 Top5。

### 73.6 编译 / 部署 / 冒烟

- `navalsuite\build.ps1`：8 个程序集，`errors=0`，`Core 109,056 / Radar 40,448 / Weapons 32,768 / Air 218,624 / Builder 93,184 / Perf 24,064 / Tactics 50,688 / 入口 16,384`，合计 **585,216 B**；`suilt.RgbLight.dll` 19,456 B 不变。
- 部署到 `<游戏目录>\BepInEx\plugins\`（旧版备份 `<旧项目根>\demo\old_version_backup\_backup_m15817_20261114_174034`）。
- 冒烟（55~80 秒后主动结束进程，共 3 轮）：启动存活、`补丁类成功 115/116 个，失败 1 个，按功能开关跳过 0 个；已挂钩方法 102 个`（唯一失败仍是历史遗留 `SquadronInitLogPatch -> Ambiguous match`，与本版无关）；`[火控雷达] 判定方式：需要火控雷达…`、`[火控雷达] 还没找到玩家舰，fa18 信息链暂时关闭`、`[fa18配置] … 信息链前置：火控雷达必需`、`[版本] 插件版本显示已启用：V0.6-nevsis(8)`、`Crash!!! 0`。
- `[性能守门]` 实测：常规帧插件总耗时 3.95~4.28 ms（其中首次启动 87.61ms/帧来自 `VanillaAmmo` 一次性 `LoadPart` 提取弹药，写 `_vanilla_ammo_done.txt` 后不再发生）；`RenderPerf`/`Fa18VisionBridge` 的首帧解析会进一次报告窗口，属冷启动噪声。
- `[原创挂载]` 日志未出现属预期：冒烟只到主菜单，没进船坞存船/战斗读档。

### 73.7 版本

**V0.6-nevsis(8)**（0.6 版 · 作者 nevsis · 第 8 次修改；BepInEx 排序版本 `6.0.8`）。

同步处：`Modules\Ui\VersionTag.cs` 的 `PlugVer`、`Core\Suite.cs` 的 `Version`、`tools\pack_test_package.ps1` 的 `$ver`、`tools\install_template.ps1` 结尾提示、README 声明与附录 A、`dist\SHA256.txt`。

### 73.8 待实机验证与已知限制

1. 船坞里改某架飞机的机种与挂点弹药 → 存船 → 退出重进 → 进战斗，看日志 `[原创挂载] 战斗读档：已按原生存档恢复…` 与飞机实际弹种/机种。
2. 同一艘船：装火控雷达进战斗 → `[火控雷达] 检测到 N 座…→ 启用`，拆掉雷达再进 → 关闭、三波段视野消失。
3. 战斗中看 `[性能守门]` 均值能否稳定在预算内；如果嫌插件让帧数掉，把 `general.frameBudgetMs` 调到 2.0~3.0；想要更足的功能就调高。
4. 限制：战斗实例按「`<part>` 文档顺序 + 零件 id」对齐，若存档里有大量未实例化零件（728 等）仍能跳过，但顺序被人为改动的存档可能对不上；原版存档不认这两个自定义属性，用别的存档工具编辑时要注意保留；混挂兜底的投放弹道用原版 `DelayFireBomb` 近似，落点精度不如原生分支。

## 第七十四节：读档时中队机种被飞机原始类型修正（m16435）

### 74.1 需求原文（用户 m16435）

> 加载存档时，中队类型会受飞机原始类型修正导致配置飞机类型无法正常工作

### 74.2 根因：过滤发生在「恢复机种」之前

船坞读一条船的顺序是这样（全部是原版代码）：

1. `Builder_Camera.LoadShip` 逐个零件调用 `DockLoadSinglePart`（`Builder_Camera.cs:5227`）。飞机在这里被实例化，物体名 = 零件 ID。
2. 接着读中队：`Builder_Camera.LoadSquadronAsDockSquadron`（`Builder_Camera.cs:5168`），中队机种从存档属性 `squadronType` 读出来（写的时候在 `Builder_Camera.cs:4480`，读在 :5174），和飞机本身没有关系。
3. 读完后 `UI_SquadronPanel.Instance.FinishedLoadSquadrons()`（`UI_SquadronPanel.cs:646`）对每个中队执行 `ProcessDockSquadron` 编队。

问题出在第 3 步的过滤器（`UI_SquadronPanel.cs:668`，判断在 :688）：

```csharp
if (aircraftRtsList[num2].aircraftType != s.squadronType
    && s.squadronType != Aircraft_Rts.AircraftType.AirDemonstration)
    flag = true;   // 机种不符 → 这架飞机被踢出中队
```

而 `Aircraft_Rts.aircraftType` 是 prefab 上的字段，**原版存档不保存它**。插件原来的恢复点在 `ExtraSaveLoadPatch`（`Builder_Camera.LoadShip` 的 Postfix），也就是第 3 步**之后**才把配置机种写回飞机 —— 此时编队已经过滤完了，改机种等于白改。

所以「配置飞机类型不起作用」不是字段没写进去，而是**写得太晚**：过滤器用的仍是 prefab 的原始机种。

### 74.3 做法：提前恢复 + 过滤时放行 + 老存档兜底

**① 在过滤之前把机种/挂载恢复好**（`PlaneLoadoutPersistence.cs`）

- 新补丁 `[HarmonyPatch(typeof(Builder_Camera), "DockLoadSinglePart")] PlaneDockLoadRestorePatch`，Postfix 拿到当前读的 `<part>` 元素和它挂到的 `parent`。
- `ApplyDockLoad(part, parent)` 从 `<part>` 上读 `id`、`navalsuite.planeType`、`navalsuite.hardpoints`（这两个属性是 73.3 里存船时写进去的），在 `parent` 子物体里按 id 找飞机，直接 `ExtraSave.StoreForInstance(ac, map, type)`：`_types` 和 `_inst` 当场生效，并顺手 `ApplyStored` 把弹药换成配置值。
- 位置就在第 1 步，比第 3 步早，所以过滤器看到的已经是配置机种。首次成功会打日志：
  `[原创挂载] 船坞读档：已按 <part> 属性还原飞机挂载/机种（在中队机种过滤之前，配置的机种不会再被原始类型顶掉）`

**② 中队过滤器容错**（同文件，`PlaneDockSquadronTypeFilterPatch`）

- `UI_SquadronPanel.ProcessDockSquadron` 的 Prefix：先对传入的飞机列表 `ApplyTypes`（把 `_types` 里的覆盖机种写回 `aircraftType`）。
- 然后对「有配置机种、但和这个中队的 `squadronType` 不一样」的飞机：**临时**把它的 `aircraftType` 改成中队机种，让原版那句比较通过、飞机留在中队里；把这些飞机记进 `TempTypes`。日志：
  `[原创挂载] 中队「名」机种 Fighter 与 2 架飞机的配置机种不同（如 Bomber）：已按配置保留在中队里`
- Postfix 再把 `TempTypes` 里的飞机逐个 `ExtraSave.ReapplyType` 恢复成玩家配置的机种 —— 临时值只活过一次过滤，不会污染后面的战斗逻辑。

**③ 老存档兜底**（`ExtraSave.cs`）

- 73.3 的 `<part>` 属性是 m15817 之后才写的；更早的船只有同目录 `<舰名>.navalsuite.xml`。
- `ReprocessDockSquadrons()`：额外存档加载完之后，对「存档里记录应有机数 > 当前实际机数」的中队（`loadAircraftIndex.Length > aircraftList.Count`）重新跑一次 `ProcessDockSquadron`，日志：
  `[额外存档] 读档后已修复 N 个被「飞机原始类型」过滤过的中队（m16435）`
- 为配合它，`ExtraSave` 新增 `ReapplyType(Aircraft_Rts)`（读 `TypeOf` → 写回 `aircraftType`，静默）。

优先级没变，仍是：**本舰存档 > `loadouts.txt`/`aircraft.txt` 全局配置 > prefab 原值**。

### 74.4 编译 / 部署 / 冒烟

- `navalsuite\build.ps1`（8 个程序集，errors=0，warnings 7）：`Air 221,184 / Builder 93,184 / Core 109,056 / 主 16,384 / Perf 24,064 / Radar 40,448 / Tactics 50,688 / Weapons 32,768`，合计 **587,776 B**。
- 部署：备份旧 dll 到 `<旧项目根>\demo\old_version_backup\_backup_m16435_20261114_181936`，8 个 `suilt.NavalSuite*.dll` 复制进 `<游戏目录>\BepInEx\plugins\`；`suilt.RgbLight.dll` 19,456 B 未动。
- 冒烟（启动 60 秒后主动结束，`ALIVE=True`）：
  - `[版本] 插件版本显示已启用：V0.6.1-nevsis(9)`
  - `[NavalSuite] 补丁类成功 117/118 个，失败 1 个，按功能开关跳过 0 个；已挂钩方法 103 个`
  - 唯一失败仍是历史遗留 `SquadronInitLogPatch -> HarmonyException: Ambiguous match`（与方法重载有关，与本版改动无关；该补丁只负责打一行日志）
  - `[火控雷达] 判定方式：需要火控雷达…`、`[fa18配置] …信息链前置：火控雷达必需`、`[火控雷达] 还没找到玩家舰，fa18 信息链暂时关闭`、`Crash!!! 0`
- 比上一版多 2 个补丁类（`PlaneDockLoadRestorePatch`、`PlaneDockSquadronTypeFilterPatch`）、多 1 个挂钩方法（117/118、103 个）。

### 74.5 实机验证步骤

1. 进船坞，按 **F8** 打开挂载编辑器，选一架飞机，在左侧「机种」行改类型（比如改成 `B` 轰炸机）。
2. 把它编进中队（中队机种可以和飞机机种不同，这正是本版要支持的情况）。
3. 存船 → 退出 → 重进读船。日志应出现：
   - `[原创挂载] 船坞读档：已按 <part> 属性还原飞机挂载/机种…`
   - 若机种与中队不一致：`[原创挂载] 中队「…」机种 … 与 N 架飞机的配置机种不同…已按配置保留在中队里`
4. 用**旧存档**（m15817 之前存的、只有 `.navalsuite.xml` 的船）再读一次，日志应出现 `读档后已修复 N 个被「飞机原始类型」过滤过的中队`，且原来掉出中队的飞机回到中队里。
5. 出击，看机种图标/攻击行为是否按配置走；混挂（炸弹/鱼雷挂在不匹配机种上）仍有 73.4 的兜底投放。

### 74.6 版本与限制

- 版本：**V0.6.1-nevsis(9)**（0.6.1 版 · 作者 nevsis · 第 9 次修改），BepInEx 排序版本 `6.1.9`。按第六十七节规则「修 bug、不破坏存档格式 → 次版本 +0.1、次数 +1」。
- 限制：
  - 没有配置机种的飞机仍按原版规则过滤（本版只放行「玩家明确改过机种」的飞机，避免破坏原版编队行为）。
  - 中队面板/统计仍以中队 `squadronType` 为准（这是原版设计），本版只保证飞机不被踢出、配置机种不被顶掉。
  - 船坞「创建中队」面板的六个机种按钮仍是原版入口，本版没有改它的交互。
  - 老存档兜底依赖 `<舰名>.navalsuite.xml` 存在；如果只有原生存档、没有额外存档，则只能恢复新存档里已有的 `<part>` 属性。

## 第七十五节：船坞框选增强与悬浮 ID 回归（m17170）

### 75.1 需求原文（用户 m17170）

> 修正框选（原版已有，但功能较差，对比着修改），悬浮id等船坞功能在新版本失效的问题

### 75.2 悬浮 ID 为什么失效

旧版这套船坞小工具是**直接写进 Assembly-CSharp.dll 的原生补丁**（参考反编译 `ilspy\BuilderMultiTools.cs`，33,686 字节）：悬停 ID、C 键复制、「已选 N 件」提示都在里面。从 V0.2 起改成「原版 ACS + 运行时 Harmony 补丁」后，只把框选与右键菜单搬到了 `Modules\Builder\BuilderMultiSelect.cs`，其余几项没搬，所以功能看起来「失效」了。本节把它们补回来，并且不修改游戏程序集。

### 75.3 悬停零件 ID（回归）

- 鼠标在船坞里悬停零件，右下角 20 像素处显示黑底浮窗：
  - 第一行 `ID <零件ID>`；
  - 第二行零件名称（`TranslationEngine.Instance.Trans["n" + id]`，模组件走 `Mod_Manager.instance.GetModPartName(id)`）；
  - 模组件再加一行 `[MOD] <模组名>`。
- 射线长度 20000、只认 `GetComponentInParent<PartAttribute>()`；右键菜单打开时、指针在 UI 上、在 gizmo 上、输入框聚焦时都不画。
- 浮窗贴边处理：靠近屏幕右/下边缘时自动往上/左挪，不会跑出屏幕。

### 75.4 框选增强（比原版好用）

- 原版只在「选择」模式下按住多选修饰键才出框，且 `BuilderBoxSelector` 只对 `parent` 的**直接子物体、且带 `BoxCollider`** 的零件按世界 AABB 判相交 → 细长、镂空、没有碰撞体的件经常框不中。
- 本版：
  1. **直接左键拖拽就能框**（Select / Move / Rotate / Scale 四种模式都行），不用按修饰键；
  2. **Esc 取消**当前框选并恢复框选前的选区；
  3. **补充命中**：框选结束后再按每个候选件的 `Renderer` 世界包围盒做一次「8 角投影到屏幕、与框选矩形相交」判定，把原版按 BoxCollider 漏掉的零件补进选区（日志：`框选补充命中：原版按 BoxCollider 判定漏掉的 N 个零件也已加入选区`）；
  4. 左下角显示 `已选 N 个零件（X / Delete 批量删除，T / R / U 整批 gizmo）`。
- 框选仍然复用原版 `BuilderBoxSelector.Begin/Tick/Finish`，所以与游戏的撤销、gizmo、批量操作完全兼容。

### 75.5 C 键复制（回归）

- 选中一个零件后按 `C`：复制一个同款并切到放置模式（等价于右键菜单里的「复制零件」）。
- 会先查游戏自己的按键绑定（反射 `KeybindManager.GetPrimary/GetSecondary` 遍历 `NAGameAction`）：如果裸 `C` 已被游戏占用，就自动让行不抢键。

### 75.6 编译 / 部署 / 冒烟

- `navalsuite\build.ps1`：`0 错误`，8 个程序集合计 **593,408 字节**；Builder 由 93,184 增至 **98,816**，Air 221,184 / Core 109,056 / Radar 40,448 / Weapons 32,768 / Tactics 50,688 / Perf 24,064 / 入口 16,384。
- 版本 **V0.7-nevsis(10)**（0.7 版 · 作者 nevsis · 第 10 次修改），`Suite.Version = 7.0.10`；8 个 dll 与 `mod.info` 的版本号已同步为 0.7。
- 部署：`BepInEx\NaSMods\navalsuite.*` 8 个 mod（旧目录备份在 `<旧项目根>\demo\old_version_backup\_backup_m17170_*`）。
- 启动冒烟 75 秒：`ALIVE=True`、`crash=0`、`missing=0`；`补丁类成功 117/118 个，失败 1 个，按功能开关跳过 0 个；已挂钩方法 104 个`（唯一失败仍是历史遗留 `SquadronInitLogPatch -> Ambiguous match`）、`加载完成：成功 10 / 跳过 0 / 共 10`、`[版本] 插件版本显示已启用：V0.7-nevsis(10)`。

### 75.7 待实机验证

1. 进船坞把鼠标停在零件上：应看到 `ID xxx` + 名称，模组件多一行 `[MOD] 名称`；
2. 找细长件（桅杆、栏杆、天线）平拖框选：日志出现「框选补充命中」，选区包含它们；
3. 框选途中按 Esc：选框消失、选区恢复原样；
4. 选中零件按 C：出现复制件并跟随鼠标放置；若游戏把 C 占了则不会触发；
5. 多选两件以上时左下角出现「已选 N 个零件」。

## 第七十六节：框选选中飞机（原版 bug 修复，m17403）

### 76.1 需求原文

> 修复框选不能选择飞机的问题（这是个原版bug），事实上原版框选除了必按shift没啥不足

### 76.2 原版为什么框选不到飞机

`ilspy_new\BuilderBoxSelector.cs` 的 `CollectHits(Transform shipRoot, Camera camera, Vector3 start, Vector3 end)`（第 95 行起）只遍历 `shipRoot` 的**直接子物体**，并且要求该物体：

1. `gameObject.activeInHierarchy`；
2. 自身有 `PartAttribute`；
3. 自身有 `BoxCollider`；
4. `GeometryUtility.TestPlanesAABB(frustumPlanes, component2.bounds)` 命中框选视锥。

飞机实例 `Aircraft_Rts` 在船坞里通常挂在挂架 / 机库节点下面（不是 `shipRoot` 的直接子物体），碰撞体也常常在子模型上、或者整个飞机压根没有 BoxCollider，于是上面 1~4 一条都过不去，框选永远选不到飞机。地面零件因为自带 BoxCollider 所以正常，这就是「原版框选除了必按 shift 没啥不足」里唯一的缺口。

### 76.3 修复做法（全部在 `Modules\Builder\BuilderMultiSelect.cs`）

1. **原版 Shift 框选也要补**：`Tick()` 每帧调 `TrackNativeGesture(bc)`，读原版 `BuilderBoxSelector.IsGestureActive` 与 `StartMousePosition` 记录起止点；松开后若拖拽距离超过原版阈值，就把框内漏掉的飞机按屏幕包围盒并进同一个 `BuilderSelection`。这条路径不依赖我们的「平拖播种」，所以 Shift 框选和平拖框选都能选到飞机。
2. **平拖框选补**：原有 `CheckSeedFinished` 在播种手势结束后调用同一个 `MergeExtraHits`。
3. **`MergeExtraHits` 增加飞机兜底扫描**：在遍历 `parent` 直接子物体之外，再 `parent.GetComponentsInChildren<Aircraft_Rts>(true)` 扫一遍，取 `PartAttribute` 所在物体（没有就取 `Aircraft_Rts` 自身），跳过未激活、已在选区、已处理过的物体，用 Renderer 世界包围盒 8 角投屏判断是否与框选矩形相交。
4. **去重与日志**：`HashSet<GameObject> seen` 同时给「直接子物体扫描」和「飞机扫描」去重，最终一次 `BuilderSelection.AddRange(extra, true)`；首次命中时日志：
   `[多选框选] 框选补充命中：原版按 BoxCollider 判定漏掉的 N 个零件/飞机也已加入选区（其中飞机 M 架）（细长/镂空/无碰撞体的件）。`

不改原版 `BuilderBoxSelector`、不改选区类、不碰撤销栈：补充命中仍然走原版 `BuilderSelection`，所以批量移动 / 删除 / 整批 gizmo / 镜像同步的行为和原版完全一致。

### 76.4 编译 / 部署 / 冒烟

- `navalsuite\build.ps1`：`Core 109,056 / Radar 40,448 / Weapons 32,768 / Air 221,184 / Builder 99,840 / Perf 24,064 / Tactics 50,688 / 入口 16,384`，`OK -> 8 assemblies, 594,432 bytes total`，errors=0。
- 版本 **V0.7.1-nevsis(11)**（0.7.1 版 · 作者 nevsis · 第 11 次修改），`Suite.Version = 7.1.11`；`nasfoundation\mods\navalsuite.*` 的 `mod.info` 与游戏 `BepInEx\NaSMods` 已同步为 0.7.1。
- 启动冒烟 65 秒：`ALIVE=True`、`补丁类成功 117/118 个，失败 1 个，按功能开关跳过 0 个；已挂钩方法 104 个`（唯一失败仍是历史遗留 `SquadronInitLogPatch -> Ambiguous match`）、`加载完成：成功 10 / 跳过 0 / 共 10`、`[版本] 插件版本显示已启用：V0.7.1-nevsis(11)`、crash=0。

### 76.5 实机验证步骤

1. 进船坞，Shift + 左键拖框 / 直接左键拖框，把框拖到飞机上（机库里的飞机也算）松手；
2. 预期：飞机和地面零件一起变成选中色；
3. 按 X / Delete 整批删除，或 T / R / U 整批移动，飞机跟着一起动；
4. 日志搜索 `框选补充命中`，应出现「其中飞机 N 架」。

### 76.6 版本

- 本版：**V0.7.1-nevsis(11)**，`Suite.Version = 7.1.11`（修 bug、不改存档格式 → 次版本不变、第三段 +0.1、修改次数 +1）。
- 同步位置：`Modules\Ui\VersionTag.cs` 的 `PlugVer`、`Core\Suite.cs` 的 `Version`、`tools\pack_test_package.ps1` 的 `$ver`、`tools\install_template.ps1` 结尾提示、README 声明与附录 A、`dist\SHA256.txt`。

## 第七十七节：船坞工具面板（原版 UI 风格，m17581）

### 77.1 需求原文

> 面板尽可能使用原版ui，将这堆船坞功能单开一个面板在船坞中

### 77.2 做法：不自己画皮，直接借原版预制体

原版的船坞面板都是场景里的 `UI_*Panel` 组件（`UI_BasePanel` 管 `CanvasGroup`），不是 Resources 预制体；`UI_ModifyPanel` 则公开了三个模板字段：`Image_text`（标题/文本行模板）、`Image_Button`（按钮模板）、`Image_Toggle`。原版自己的 `InstantiatePanelButton()`（`UI_ModifyPanel.cs:2495`）就是 `Instantiate(Image_Button)` 后挂到 `content` 下。

新面板 `DockToolPanel` 照抄这条路径：

- 挂在 `UI_ModifyPanel.Instance.transform.parent`（同一个 Canvas），不新建 Canvas、不改原版布局；
- 背景 Image 取原版面板的 sprite（只把颜色压暗成 `(0.055, 0.065, 0.085, 0.93)`）；
- 标题、文本行克隆 `Image_text`，按钮克隆 `Image_Button`——字体、描边、悬停色、九宫格圆角全部是原版资源；
- 布局用 `VerticalLayoutGroup + ContentSizeFitter`（宽 236，左侧中部，离屏边 16）；
- 克隆不到模板时才用自建 `Image + Button + Text` 兜底，字体优先取原版 Text 的 font。

面板内容（每行一个按钮，与原快捷键等价）：

| 行 | 行为 |
| --- | --- |
| 悬停 ID：开/关 | 切 `BuilderMultiSelect.ShowHoverId`（关时立刻清掉浮窗） |
| 已选数量：开/关 | 切 `BuilderMultiSelect.ShowSelectionCount` |
| 白模导出（F10） | `WhiteModelExport.OpenWindow()` |
| 导入彩模（F11） | `ColoredModel.OpenWindow()` |
| 画线填充 | `LineFillTool.OpenWindow()` |
| 飞机/弹药模型导入（F7） | `AircraftModelImport.OpenWindow()` |
| 收起面板（F6） | 隐藏面板，F6 再展开 |

- 面板只负责「打开/切换」，真正的导出/导入逻辑仍在原工具里，快捷键全部保留。
- `F6` 收起/展开；离开船坞自动销毁面板，重新进船坞自动重建；`UI_ModifyPanel` 未就绪时每秒重试一次。
- 面板挂在主程序集（`Bootstrap\DockToolPanel.cs`），因为它要同时调用 Builder 与 Air 的 internal 工具类（主程序集有全部 IVT）。
- 该面板跟随 `multiSelect` 功能开关（关掉多选模块时面板也不会出现）。

### 77.3 同时补的两个开关

`BuilderMultiSelect` 新增 `ShowHoverId` / `ShowSelectionCount` 两个静态属性（默认开）：`UpdateHover` 与 `DrawSelectionCount` 开头判开关，因此面板可以单独关掉悬停 ID 或「已选 N 件」提示，而不影响框选本身。

### 77.4 编译 / 部署 / 冒烟

- `navalsuite\build.ps1`：`Core 109,056 / Radar 40,448 / Weapons 32,768 / Air 221,696 / Builder 100,352 / Perf 24,064 / Tactics 50,688 / 入口 23,040`，`OK -> 8 assemblies, 602,112 bytes total`，errors=0。
- 版本 **V0.8-nevsis(12)**（0.8 版 · 作者 nevsis · 第 12 次修改），`Suite.Version = 8.0.12`；`nasfoundation\mods\navalsuite.*` 与游戏 `BepInEx\NaSMods` 已同步 0.8。
- 启动冒烟 75 秒：`ALIVE=True`、`扫描到 10 个 mod`、`加载完成：成功 10 / 跳过 0 / 共 10`、`补丁冲突检查：没有多个 mod 修改同一个方法`、`[版本] 插件版本显示已启用：V0.8-nevsis(12)`、`补丁类成功 117/118 个，失败 1 个，按功能开关跳过 0 个；已挂钩方法 104 个`（唯一失败仍是历史遗留 `SquadronInitLogPatch -> Ambiguous match`）、crash=0。
- 冒烟只到主菜单，未进船坞，所以日志里还没有 `[船坞工具] 船坞工具面板已打开…` 这一行——面板的首次构建留给实机验证。

### 77.5 实机验证步骤

1. 进船坞，屏幕左侧中部应出现「船坞工具」面板（原版按钮样式），日志出现 `[船坞工具] 船坞工具面板已打开：用原版 Image_Button / Image_text 预制体搭的独立面板…`；
2. 点「悬停 ID」两次，鼠标悬停零件时 ID 浮窗应消失/恢复；「已选数量」同理；
3. 点「白模导出（F10）」应直接展开原有白模窗口，F10 快捷键行为不变；彩模/画线/模型导入同理；
4. 按 F6 收起，再按 F6 展开；离开船坞再进船坞，面板应重新出现；
5. 如果面板与原版左侧信息面板或自绘窗口重叠，记录位置回来调 `anchoredPosition`（当前 `(16, 0)`，左中）。

### 77.6 限制

- 面板位置、间距是按 1920×1080 估的，其他分辨率/UI 缩放下可能需要微调坐标或宽度；
- 原版 `Image_Button` / `Image_text` 若有结构变化（游戏更新），克隆会退到自建控件兜底，样式会变成朴素深色按钮，功能不受影响；
- 面板是 UGUI，不参与 `PerfGuard` 的 IMGUI 主线程统计；每帧开销只有几行文本刷新。

---

## 第七十八节：船坞「工具」面板改用原版界面 / 机库飞机可预览 / 工具窗口随浮层隐藏（m17848）

### 78.1 需求原文（用户 m17848）

> 好吧，原版已有悬浮id，ui并不遵循原版，各按钮仍旧排开，它应该和船坞中选择，建造，删除等按钮采用相同面板逻辑，现在在船坞中打开设置，机库等仍会显示按钮，开发者工具不知道为什么不显示，仍旧不能预览机库中飞机

### 78.2 上一版面板哪里不对

第七十七节那版面板虽然把功能收进了一个窗口，但它是**自己用 VerticalLayoutGroup 拼的竖排文字按钮**，和原版船坞的图标按钮面板完全不是一套观感；而且它只在船坞里画 IMGUI，和原版工具栏（`Image_BuildTool`）没有任何联动，打开设置/编队/机库时插件窗口仍然浮在上面。这一节把面板整个重做，改成「原版工具栏里多一个按钮 + 原版建造工具面板的克隆」的做法。

### 78.3 新面板：长在原版工具栏里的「工具」

- **入口**：克隆原版工具栏的 `Button_BuildTools`（60×60、`CornerPanelRadius_12px_Fill` 底、图标 + 下方 12 号字标签），插在「建造工具」右边，标签写成「工具」，name 改成 `Button_NavalSuiteTools`，删掉原版的热键角标 `Image_Key`。点击它或按 F6 都能收/开面板。
- **面板本体**：直接克隆 `Builder_Camera.instance.multiSelectWindow`（即原版的「建造工具」面板 `Image_BuildTools`，223.9×204、`CornerPanelRadius_12px_Fill`），保留原版的 `Text_Title`、`Image_Logo`、`Button_Close`，把内容区换成一个 `GridLayoutGroup`（4 列、单元格 62×52、4px 间距），里面放 7 个克隆自原版图标按钮模板（`Button_Mirror` / `Button_Left` 一类）的按钮：白模、彩模、线填充、机模、已选数、开发者条、收起。
- **位置**：挂在工具栏同一父物体（`HideGroup1`）下，锚点 (1,1)，`anchoredPosition=(-470,-186)`、尺寸 286×178，正好贴在原版「建造工具」面板左边，不挡左侧信息面板和右侧设置面板。
- **两个坑（这一节花时间最多的地方）**：
  1. 克隆出来的每个 `Text` 上都带着原版的 `UguiAutoTranslation` + `TranslationInfo`（自动翻译组件）。它会按原 key 把文字重新写回，所以日志里回读明明是「白模/彩模/…」、画面上却全是「镜像」，标题也变回「建造工具」。修法：克隆后遍历所有 `MonoBehaviour`，类型名等于 `UguiAutoTranslation` / `TranslationInfo` 的一律 `enabled=false` 并 `Destroy`，再写文案。
  2. 工具栏按钮上还有 `UI_ZigButton.tip`（悬停提示文字）。克隆体继承了「建造工具」这个 tip，鼠标移上去提示还是错的。修法：给克隆体的 `UI_ZigButton` 直接写 `tip = 工具/按钮名`、`needTranslation = false`。

### 78.4 机库里的飞机也能预览了

原版「编队」面板中间那块预览框，选中飞机时走 `UI_SquadronPanel.LoadAircraftInformation` → `Camera_Aircraft.InitializeAircraftCamera` 直接对着飞机本体拍。但机库里的飞机是 `activeInHierarchy = false` 的（放在机库里没放出来），Unity 根本不渲染未激活物体，所以预览框永远是空的，原版只能弹一个 `hangarAircraftMask` 遮罩提示。

新文件 `navalsuite\Modules\AirPlus\HangarPreview.cs` 的做法：`LoadAircraftInformation` 的 Postfix 里判断，如果这架飞机未激活，就 `Instantiate` 一份**只看不动**的预览体——脱父、抬到原位上方 300 米（避免和船体重叠）、剥掉 `Aircraft_Rts` / `PartAttribute` / 所有 `Collider` / `Rigidbody`、音频静音、整棵树设到 17 层（原版预览层），然后把 `aircraftCam.ship` 指到这份克隆体、关掉遮罩。`UnloadAirCraftInformation` 的 Prefix 负责销毁克隆体。因为 `Destroy` 要到帧末才生效，克隆体先 `SetActive(false)`，由一个一帧后才点亮它的 `HangarPreviewDriver` 负责显示。全程不碰存档、不碰战斗侧数据。

### 78.5 工具窗口跟着原版浮层一起隐藏

- 新增 `navalsuite\Core\DockModal.cs`：`DockModal.Open()` 统一判断原版的编队 / 航空器 / 仓库面板是否打开（`UI_SquadronPanel.Instance.opened`、`UI_AircraftPanel.Instance.opened`、`UI_InventoryPanel.Instance.opened`）。右侧「设置」面板在船坞里默认就是打开的，不能作为判定，否则面板永远不显示——这一点第七十七节踩过。
- 白模导出、导入彩模、画线填充、飞机/弹药模型导入四个工具窗口的 `DrawGui()` 开头统一改成：功能没开就直接 return；原版浮层打开也直接 return。
- 顺手删掉了「白模导出 / 导入彩模」两个常驻在左侧信息面板上的小按钮（各 128×26），以及画线填充的小按钮：功能统一从「工具」面板进，不再在船坞里摆一排按钮。
- 各工具的默认状态：白模/彩模/线填充/机模都默认收起（`LineFillTool._visible` 也从默认开改成默认关），要用时从「工具」面板点开；窗口默认位置从左边挪到 x=300，避免盖住原版信息面板。

### 78.6 悬停 ID 与开发者工具条

- 悬停 ID 默认关闭（`BuilderMultiSelect._showHoverId = false`）：原版本身就有悬浮提示，插件这份只作为可选项保留在「工具」面板的「已选数」旁边（当前面板里只放「已选数」开关，悬停 ID 可在配置文件里重新打开）。
- 「开发者条」按钮：找 `Zig_DeveloperCanvas`（在 DontDestroyOnLoad 场景里，不在船坞场景根下），`SetActive(true)`、把 CanvasGroup 的 alpha 拉满、反射调用它的 `SetToolbarExpanded(true)`，把最上面那排 `Build: 1926` 圆形图标展开。

### 78.7 给测试用的按钮位置导出（Ctrl+F12）

调试时最烦的是「知道按钮叫什么、不知道它在屏幕哪」。新增 `navalsuite\Bootstrap\DockUiDump.cs`：**Ctrl+F12** 时遍历当前场景 + DontDestroyOnLoad 里所有 `Button`，把窗口坐标写进游戏根目录的 `ui_positions.txt`（`name / winX / winY / winW / winH / screenX / screenY`），同时把 UI 层级打进日志。注意 Unity 的 `WorldToScreenPoint` 是左下原点，窗口坐标要 `y = Screen.height - (screenY + h)` 换算。普通 F12 仍然留给 `RenderPerf` 的渲染统计。

### 78.8 编译 / 部署 / 冒烟

- 编译：`Core 109,056 / Radar 40,448 / Weapons 32,768 / Air 223,232 / Builder 100,352 / Perf 24,064 / Tactics 50,688 / 主 34,304`，合计 **614,912 B**，errors=0。
- 部署（NaSFoundation 形态）：8 个 dll 同步到 `BepInEx\NaSMods\navalsuite.*`；`BepInEx\plugins` 只有 `NaSFoundation.dll`。
- 冒烟日志：`[版本] 插件版本显示已启用：V0.9-nevsis(13)`、`加载完成：成功 10 / 跳过 0 / 共 10`、`补丁类成功 119/120 个，失败 1 个，按功能开关跳过 0 个；已挂钩方法 105 个`（唯一失败仍是历史的 `SquadronInitLogPatch -> Ambiguous match`）、`[机库预览] 机库里的飞机是未激活状态…`、crash 0。
- 实机验证（截图逐项看过）：
  1. 工具栏「建造工具」右边出现「工具」按钮，悬停提示是「工具」（不再是「建造工具」）；
  2. 点「工具」/F6 打开面板，标题「船坞工具」、7 个图标按钮文字全部正确，图标各不相同；
  3. 点「白模」能打开白模导出窗口，窗口不再压住左侧信息面板；
  4. 打开「编队」后：插件面板、白模窗口全部自动隐藏，只剩原版界面；
  5. 编队面板里点机库中的 F6F，预览框出现完整飞机模型（原版这里是空的）；
  6. Ctrl+F12 生成的 `ui_positions.txt` 可以直接拿窗口坐标点中「工具」按钮。

### 78.9 版本与同步

- 版本 **V0.9-nevsis(13)**：`Modules\Ui\VersionTag.cs` 的 `PlugVer`、`Core\Suite.cs` 的 `Suite.Version = "9.0.13"`、`pack_test_package.ps1` 的 `$ver`、`install_template.ps1` 结尾提示、README 声明与附录 A、`dist\SHA256.txt` 全部同步。
- 限制：面板是用场景里现成的原版预制体克隆的，如果哪天游戏把这几个面板换成别的结构（`Image_BuildTools` 改名、图标按钮模板没有 `Image` 子物体），脚本会退化成日志里的「找不到模板」，需要按新结构再对一次；悬停 ID 目前只保留配置开关，没在面板里放按钮。

## 第七十九节：运行时 UI 探针（测试工具）与快速战斗实测（m18788）

### 79.1 需求原文（用户 m18788）

> 你其实可以写个专门的工具在游戏运行时读取按钮和元素位置方便你测试，如果测试战斗，用快速战斗模式，测试舰船就用这条企业就可以，敌舰随便找个什么，距离设置近，敌舰设置成靶船

### 79.2 运行时 UI 探针（`Bootstrap\UiProbe.cs`）

之前测试靠「F12 导出一次层级 + 自己按截图换算坐标」，慢而且容易点空。这一版把调试用的 `DockUiDump` 换成一个常驻探针：

| 操作 | 作用 |
| --- | --- |
| `Ctrl+F10`（或 `Ctrl+F12`） | 开关探针 |
| 打开时 | 把所有 `Button` 的窗口坐标写进 `<游戏根>\ui_positions.txt` |
| 鼠标悬停 | 屏幕左上角出现半透明信息框：元素名、文字、窗口矩形、**可点击的中心坐标**、完整层级路径 |
| 悬停元素变化 | 往 `LogOutput.log` 打一行 `[UI探针] 名字 窗口 x y w h 点这里(cx, cy) [组件] 文字「…」 path=…` |

实现要点：

- `EventSystem.current.RaycastAll` 命中鼠标下的 UI 元素，再用 `RectTransform.GetWorldCorners` + `RectTransformUtility.WorldToScreenPoint` 求窗口坐标；**Unity 的屏幕坐标是左下原点**，写文件/显示时统一换算成左上原点（`winY = Screen.height - (bl.y + h)`），和 Windows 鼠标坐标一致，可以直接喂给自动化脚本。
- 日志按「元素路径 + 0.5 秒」节流，战斗里战术面板每帧都在动，不节流会刷屏。
- `ui_positions.txt` 每行 `名字 winX winY winW winH screenX screenY`，窗口坐标在前，可直接用来点。
- 保留了 `Ctrl+F11` 开关原版编队/机库面板（测试飞机、挂载比点「航空器」按钮稳）。

### 79.3 快速战斗实测（企业 vs 靶船）

配置：主菜单 → 开始战斗 → 快速战斗；天气晴朗、12:00、距离「近」、敌舰 `CVN-81 田所号`（难度=靶船）、无友舰；开始后约 20 秒完成主机同步。

战斗内观察：

- 右侧「电子战 EW」面板：`Fleet Gain 7.60`、三波段 `LONG 76.0 km / MEDIUM 38.0 km / SHORT 7.6 km`、`Datalink 数据链: 0 links · 1 contacts · Online`、`Status: Normal`、干扰弹 `9/9`——说明 fa18 信息链在火控雷达存在时正常上线。
- 日志 `[火控雷达] 玩家舰「Enterprise」检测到 20 座火控雷达 → fa18 信息链启用`、`[fa18适配] 状态：雷达目标 1 / 舰船接触 1 gain=7.6 数据链在线=是(共享1) 干扰弹 9/0 有效=是`——门控与数据链都按预期工作。
- 未进战斗前（主菜单）日志是 `[火控雷达] 还没找到玩家舰，fa18 信息链暂时关闭`，符合「只在玩家舰装火控雷达时生效」。
- 探针在战斗内可用：`[UI探针] UI_TacImage(Clone) 窗口 x930 y583 … path=Canvas/LowerLayer/Panel_Tac/UI_TacImage(Clone)` 等，能把战斗 HUD 元素也读出来。

### 79.4 性能（同一场战斗的 `[性能守门]`）

- 稳态：`插件主线程均值 3.87 ~ 4.70 ms/帧（预算 3.5ms）`，Top 项 `RenderPerf 4.16 ~ 4.39 ms`、`DatalinkBridge 0.01 ~ 0.09 ms`、`BuilderMultiSelect 0.01 ms`。
- 首帧/首接触尖峰：`均值 81.94ms`（`VanillaAmmo 69.24ms` + `AircraftModelImport 7.85ms`，首次提取原版弹药，写标记后不再出现）；`均值 60.22ms`（`Vision 31.91ms` + `Fa18Adapter 17.67ms`，首帧接触/反射初始化）。
- 游戏自带 FPS 计数在战斗内约 22（这一场是航母对靶船、远景大船体 + 满编飞机，插件本身只占约 4ms）。

### 79.5 编译 / 部署 / 冒烟

- `navalsuite\build.ps1`：`Core 109,056 / Radar 40,448 / Weapons 32,768 / Air 223,232 / Builder 100,352 / Perf 24,064 / Tactics 50,688 / 主 34,304`，`OK -> 8 assemblies, 614,912 bytes total`，errors=0。
- 部署到 `BepInEx\NaSMods\navalsuite.{base,radar,weapons,air,builder,perf,tactics,entry}` 后冒烟：`[版本] 插件版本显示已启用：V0.9.1-nevsis(14)`、`加载完成：成功 10 / 跳过 0 / 共 10`、`补丁类成功 119/120 个，失败 1 个，按功能开关跳过 0 个；已挂钩方法 105 个`（唯一失败仍是历史的 `SquadronInitLogPatch -> Ambiguous match`）。
- 探针实测：船坞里悬停「工具」按钮显示 `Button_ New 窗口 x213 y69 w60 h60 点这里(243,99) Canvas/HideGroup1/Image_BuildTool/Button_ New`；`ui_positions.txt` 成功写出并被自动化点击验证（`Button_NavalSuiteTools 481 9 60 60`）。

### 79.6 使用注意

- 用 PowerShell `SendKeys` 发 `Ctrl+F10/F12` 这种「修饰键 + 功能键」组合，游戏侧经常收不到；测试脚本改用 `user32!keybd_event` 依次按下 Ctrl、F10、抬起，才稳定触发。玩家手动按不受影响。
- `F10` 在 Windows 上会被当作「激活菜单栏」，组合键建议用 `Ctrl+F10`；探针里同时接受 `Ctrl+F12`。
- 战斗里鼠标被游戏锁在屏幕中心（自由视角模式），探针显示的是中心坐标；要读战斗 HUD 的具体按钮，先按 `Alt`/释放鼠标或回到船坞/编队面板。

### 79.7 版本

- 版本 **V0.9.1-nevsis(14)**：`Modules\Ui\VersionTag.cs` 的 `PlugVer`、`Core\Suite.cs` 的 `Suite.Version = "9.1.14"`、`pack_test_package.ps1` 的 `$ver`、`install_template.ps1` 结尾提示、README 声明与附录 A、`dist\SHA256.txt` 全部同步。

## 第八十节：所有面板改原版风格 / 原版 UI 组件进启动器开发库（m18976）

### 80.1 需求原文（m18976）

> 所有面板都原版风格，原版面板ui组件集成到启动器库中

拆成两件事：

1. 插件里所有自己画的面板（白模导出、导入彩模、画线填充、飞机模型导入、挂载编辑器）都换成游戏原版的样式；
2. 把「原版面板 UI 组件」做成可复用的东西，放进 NaSLauncher 的「开发库」，让写 mod 的人也能直接拿去做原版风面板。

### 80.2 原版 UI 组件库（`navalsuite\Core\VanillaUi.cs`，随启动器开发库发行）

原版的面板不是 Resources 预制体，而是船坞场景里现成的 uGUI 对象，所以组件库的做法是**运行时克隆游戏自己的预制体**，
这样字体、圆角、底色、描边、悬停高亮、橙色按下色不用抄，天然一致：

| 角色 | 克隆来源 |
| --- | --- |
| 面板 | `Builder_Camera.instance.multiSelectWindow`（就是右上「建造工具」面板 `Image_BuildTools`） |
| 按钮 | `UI_ModifyPanel.Instance.Image_Button` |
| 文本 | `UI_ModifyPanel.Instance.Image_text` |
| 开关 | `UI_ModifyPanel.Instance.Image_Toggle` |
| 输入框 | `multiSelectWindow` 里的 `InputField` |

对外接口（同一个程序集内 `internal` 直接用）：

```csharp
VanillaUi.Panel p = VanillaUi.CreatePanel("我的面板", 320f, 120f, 420f, 260f, delegate { /* 关闭回调 */ });
VanillaUi.Label(p, 12f, 30f, 396f, 22f, "原版字体与配色", 13);
VanillaUi.Toggle(p, 12f, 60f, 260f, 24f, "开关", true, delegate (bool on) { });
VanillaUi.Input(p, 12f, 92f, 240f, 26f, "文本", delegate (string v) { });
VanillaUi.Button(p, 12f, 130f, 140f, 30f, "按钮", delegate { });
VanillaUi.Close(p);
```

两个必须处理的坑（都在组件库里自动做了）：

- 原版文本/按钮上挂着 `UguiAutoTranslation` + `TranslationInfo` 自动翻译组件，克隆后会把我们写的中文按原 key 改回去
  （表现是标题/按钮突然变回「建造工具」「镜像」）→ `DestroyAutoTranslation` 逐个禁用并销毁；
- 原版按钮上的 `UI_ZigButton.tip` 是「建造工具」，悬停提示会不对 → `SetTip` 直接改 `tip` 并置 `needTranslation = false`。

### 80.3 三个面板完全 uGUI 化

| 面板 | 之前 | 现在 |
| --- | --- | --- |
| 白模导出（面板按钮 / F10） | `GUI.Window` + GUILayout | `VanillaUi` 面板 520×486，全部原版控件 |
| 导入彩模（面板按钮 / F11） | 同上 | `VanillaUi` 面板 520×400（文件浏览对话框仍是 IMGUI） |
| 画线填充（面板按钮） | 同上 | `VanillaUi` 面板 420×372 |

面板位置按 1920×1080 左上原点给，`VanillaUi.Place` 内部换算成锚点 `(0,1)` 的 `anchoredPosition`；这些面板同样受
`DockModal.Open()` 门控，打开编队/航空器/仓库时自动隐藏。

### 80.4 两个复杂面板：保留 IMGUI，套原版配色皮肤

飞机模型导入（F7，`AircraftModelImport.cs` 约 1900 行，动态飞机/弹药列表 + 文件浏览器）与挂载编辑器
（F8，`DockLoadoutEditor.cs`，动态挂点/弹药菜单）是**数据驱动的长列表**，逐条改成 uGUI 风险与工时不划算，
因此改为套「原版配色皮肤」`navalsuite\Core\VanillaSkin.cs`：

- `(GUISkin)Object.Instantiate(GUI.skin)`，字体取 `UI_ModifyPanel.Instance.Image_text` 的 `Text.font`；
- 运行时生成 1×1 贴图做底：窗口 `(0.075,0.085,0.10,0.98)`、按钮 `(0.16,0.18,0.21)`、悬停 `(0.24,0.27,0.31)`、
  按下 `(0.85,0.55,0.12)`（原版橙）、输入框 `(0.11,0.12,0.14)`；
- 用法：`GUISkin old = GUI.skin; GUI.skin = VanillaSkin.Skin; … GUI.skin = old;`（不再直接改 `GUI.skin.font`）。

### 80.5 启动器「开发库」集成（NaSLauncher V0.2-nevsis(2)）

- 「开发库」页新增分类**原版 UI 组件**，三项：
  `VanillaUi.cs`、`VanillaSkin.cs`、`原版UI组件说明.md`（来源 `BepInEx\NaSDev\ui\`，随框架包发行）；
- 「安装开发库」会把它们复制到 `BepInEx\NaSDev\refs\`（源码条目版本列显示「源码」，不是「无法读取」）；
- 「生成模板工程」现在会：
  1. 把 `ui\VanillaUi.cs`、`ui\VanillaSkin.cs`、`ui\原版UI组件说明.md` 复制进模板；
  2. 生成 `UiExample.cs`（F9 开关一个原版风面板，演示 Label/Toggle/Input/Button）；
  3. `build.ps1` 一次编译 `MyMod.cs + UiExample.cs + ui\*.cs`，引用里加了
     `UnityEngine.UI.dll`、`UnityEngine.UIModule.dll`、`UnityEngine.TextRenderingModule.dll`、
     `UnityEngine.IMGUIModule.dll`、`UnityEngine.InputLegacyModule.dll`。

实测：生成模板 → 运行 `build.ps1` → `MyMod.dll` 14,848 B 编译成功（仅两条未使用字段的警告）。

### 80.6 编译与实机验证

- 编译：`OK -> 8 assemblies, 629,760 bytes total`
  （Core 118,272 / Radar 40,448 / Weapons 32,768 / Air 223,232 / Builder 105,984 / Perf 24,064 / Tactics 50,688 / 主 34,304）；
  框架 `NaSFoundation.dll` 28,672 B（1.2.0）；启动器 `NaSLauncher.exe` 51,712 B。
- 日志：`[原版UI] 原版 UI 组件库就绪：面板=Image_BuildTools 按钮=Image_Button 文本=Text 开关=Image_Toggle 输入框=InputField`。
- 实机截图确认：工具栏「工具」→ 面板 →「线填充 / 白模 / 彩模」三个窗口都是原版圆角面板 + 原版按钮/输入框/复选框；
  F7 飞机模型导入、F8 挂载编辑器为深色原版配色 IMGUI 窗口；打开编队面板时这些窗口全部自动隐藏。
- 启动器反射验证：`ScanDevLibs()` 共 27 项，含三项「原版 UI 组件」。

### 80.7 版本

- 插件 **V1.0-nevsis(15)**，`Suite.Version = "10.0.15"`；
- NaSFoundation **1.2.0**（新增 `BepInEx\NaSDev\ui\` 原版 UI 源码与说明）；
- NaSLauncher **V0.2-nevsis(2)**（开发库分类 + 模板带 ui\ 与示例）。

### 80.8 已知限制

- F7 / F8 仍是 IMGUI，只是配色/字体与原版一致，控件形状不是原版 uGUI；
- `VanillaUi` 克隆的是船坞里的实例，主菜单阶段 `UI_ModifyPanel.Instance` 为空，必须等进船坞再建面板；
- 面板标题栏宽度有限（约 160px），标题请控制在 8 个汉字以内，长说明放到正文行；
- 组合控件（开关/输入框）沿用原版预制体的内部排版，个别宽度下文字与勾选框的间距与原版面板不完全相同。

## 第八十一节：面板尺寸按原版字号与间距重排（m19466）

### 81.1 需求原文（用户 m19466）

> 调整ui到合适的大小（文字大小和间距与原版相同，在此基础上设计ui大小）

### 81.2 先量原版，再定尺寸

从游戏自己的 UI 组件里读出真实数值（日志 `[原版UI] 模板 …`）：

| 模板 | 尺寸 | 字号 |
| --- | --- | --- |
| 面板 `Image_BuildTools` | 224 × 204 | 标题 15 |
| 标题 `Text_Title` | 160 × 30 | 15，居中 |
| 关闭按钮 `Button_Close` | 30 × 30 | — |
| 正文 `UI_ModifyPanel.Image_text` | 高 30 | 15 |
| 按钮 `UI_ModifyPanel.Image_Button` | 高 37 | 14，左对齐 |
| 开关 `UI_ModifyPanel.Image_Toggle` | 100 × 37 | 14 |
| 输入框 `InputField` | 92 × 30 | 14 |

### 81.3 改了什么

- `Core\VanillaUi.cs`：按钮文字统一 14 号、开关文字 14 号；按钮克隆后把「底板」和「文字」两个子物体拉满整个按钮（`StretchButton`），所以按钮底盘现在跟原版一样是一整块圆角矩形，文字居中，不再是「一排字 + 右侧小图标」。
- 画线填充：面板 460 × 470；正文 15 号、行高 30；输入框 30 高；按钮 37 高；行距 42（30 + 12 间隔），全部按上表推导。
- 白模导出：面板 590 × 620；所有开关 37 高、间距 42；按钮行 37 高；两段灰色提示改 14 号、行高 22。
- 导入彩模：面板 540 × 470，与白模并排（白模 300..890，彩模 910..1450），开关/按钮同规格。
- 船坞「工具」面板下移到右下（`anchoredPosition = (-470, -640)`），避免与彩模面板、右侧「设置」面板重叠。

### 81.4 实测

- 编译 `OK -> 8 assemblies, 632,832 bytes total`（Core 119,808 / Builder 105,984 / 主 35,840）。
- 实机截图：三个面板字号与行距一致、无重叠；白模与彩模可以同时打开并排显示；「生成 / 收起 / 导入并显示」等按钮为整块原版圆角底盘。

### 81.5 版本

`V1.0.1-nevsis(16)`，`Suite.Version = "10.1.16"`；组件 mod 版本 1.0.1。

### 81.6 限制

- F7 机模、F8 挂载编辑器仍是 IMGUI + 原版配色（动态长列表），字号按 14 号对齐但控件形状不是 uGUI。
- 面板标题栏宽度仍约 160px，标题建议 ≤ 8 个汉字。

## 第八十二节：外部工具联动 / 后台自动测试通道 / 信息链统一与光照修复（m19680、m20878）

### 82.1 需求原文

- m19680（verbatim）：「给启动器加关联vitual studio，vscode，deepseek harness，codex，claudecode，github copilot，github，git，dnspy，ilspy，blender等建模，代码和ai工具等，导出模型不再生成文件，而是发出请求直接在相应建模软件打开模型填充外表面材质（启动器对导出模型插件兼容），配置表编辑器可以在启动器打开（启动器对配置表编辑器兼容），修复fa18信息链在无火控雷达时出现的问题，将信息链ui统一，有些飞机类型图标没移除成功，解决rgb存档失效问题，探照灯缺少光效问题，调整光效让战斗中的夜晚更黑」
- m20878（verbatim）：「给你读取元素那部分加个键盘鼠标操作注入，在不影响我前台正常游玩其他游戏的情况下在后台独立完成测试(如有需要提示我回来测试或者辅助完成某些操作)」

### 82.2 启动器「外部工具」页

| 项目 | 说明 |
|---|---|
| 页签 | NaSLauncher 新增第 6 页「外部工具」（共 7 页） |
| 工具 | Visual Studio、VS Code、DeepSeek Harness、Codex、Claude Code、GitHub Copilot、GitHub、Git、dnSpy、ILSpy、Blender 共 11 项 |
| 检测 | 注册表/常见安装路径/PATH 递归查找；找不到可「指定路径…」，选择结果保存在 `NaSLauncher.tools.ini` |
| 写入游戏 | 「写入游戏 tools.txt」把路径写进 `<游戏>\BepInEx\config\NavalSuite\tools.txt`（`<键>.path = …`、`editor.path`、`modelExportDir`） |
| 配置表编辑器 | 「配置表编辑器」按钮用 `powershell -File editor.ps1` 直接打开随包安装的编辑器（兼容随包目录与启动器同目录） |
| 导出目录 | 打开/创建 `BepInEx\config\NavalSuite\export` |

本机识别结果：VS Code（`<本地目录>\Microsoft VS Code\bin\code.cmd`）、DeepSeek Harness（`<工具目录>`）、GitHub Copilot（`…\.vscode\extensions\github.copilot-chat-0.45.1`）、GitHub、Git（`<系统目录>\Git\cmd\git.exe`）、Blender（`<本地目录>\blender.exe`）就绪；VS / Codex / Claude / dnSpy / ILSpy 未安装，可用「指定路径…」补。

### 82.3 白模导出 → 直接进 Blender 并铺外表面材质

- 新增 `navalsuite\Modules\Builder\BlenderBridge.cs`：导出白模成功后，读取 `tools.txt` 的 `blender.path`，生成 `navalsuite_import.py`（用 `bpy.ops.wm.obj_import`，旧版 Blender 回退 `import_scene.obj`；导入后新建 Principled BSDF 灰白材质赋给所有网格、清空选择并对准模型），然后 `Process.Start(blender, "--python 脚本 -- 白模.obj")` 直接把模型打开在 Blender 里。
- 白模面板新增「在 Blender 打开」开关（默认开）；加密的 `.nsobj` 不送（Blender 读不了），仍只写文件。
- 未装 Blender 时：照旧只导出文件，并在状态行提示去启动器「外部工具」页指定路径。

### 82.4 fa18 信息链统一（含无火控雷达时）

- 新增 `navalsuite\Modules\AirPlus\InfoChainHud.cs`：左上角统一面板「信息链 · FA18」，一行说明火控雷达（已就绪 N 座 / 未安装 + 怎么装）、三波段、数据链、接触数、舰队增益、干扰弹。
- 没有火控雷达时**不再显示 0.0 km / No Radar 这类假数据**：面板直接写「火控雷达：未安装」并给出提示，数据链显示离线。
- 隐藏 fa18 自带的绿色「电子战 EW」面板：它其实是 `PartMissileLockSystem.OnGUI` 用 IMGUI 画的（不是 uGUI Canvas），新增 `Fa18EwHudPatch` 在 `OnGUI` 前拦截，信息链只保留本插件这一块；vanilla 战斗 HUD（武器/推进/舰名/小地图）完全不动。
- 副作用：fa18 原本的导弹 LOCK 括号也画在同一个 OnGUI 里，会一起不画；信息链面板仍然给出接触数与波段，锁定目标由游戏自己的锁定框显示。

### 82.5 其余四项修复

| 问题 | 处理 |
|---|---|
| 飞机类型图标没移除干净 | `LegacyTypeIconPatch` 改为对 B/DB/TB 直接 `SetActive(false)` 整条隐藏，其它机种恢复 active |
| RGB 存档失效 | `RgbBlock` 新增 `Mod_Manager.LoadPart` Prefix：读到 2991 时先 `EnsureRegistered()`，保证读档早于缓存重建时也能找到灯块 |
| 探照灯缺光效 | `LightBeams` 新增兜底：只对「`isLight` 且没有 Light 组件、名字含探照/searchlight」的零件补点光 + 光晕，上限 16 座（上一版全量补光会成片爆光，已收回） |
| 夜晚更黑 | 新增 `Core\NightDimmer.cs`：Postfix `TOD_Sky.UpdateAmbient`，夜里把环境光/天空/地面/反射按系数压暗；`Plugin` 新增配置 `general.nightDarkness`（默认 0.55，1 = 原版） |

### 82.6 后台自动测试通道（键盘鼠标注入）

- 新增 `navalsuite\Bootstrap\AutoPilot.cs` + `Core\InjectedKeys.cs`。
- 鼠标：不走 Windows 消息，直接给游戏 `EventSystem` 灌 `PointerEventData`，执行 pointerDown/Up/Click/Enter/Drag —— 窗口在后台、鼠标在别的游戏里也照样点得动。
- 键盘：只挂进插件热键总线（F5/F6/F9/F12/B 等），不产生系统按键，不会串到你前台程序。
- 通道：外部脚本写 `<游戏>\BepInEx\config\NavalSuite\ui_auto.txt`，游戏每 0.5 秒检查并按顺序执行；结果写 `ui_auto_out.txt`，完成写 `ui_auto_done.txt`。
- 命令：`click <按钮名>`、`clickpos x y`、`hover x y`、`drag x1 y1 x2 y2 [步数]`、`key F12`、`wait 秒`、`dump`（写 ui_tree.txt / ui_positions.txt）、`shot 名字`（存 `NavalSuite\shots\`）、`log 文字`。
- 实测：把记事本切到前台，自动完成「打开船坞 → 点工具 → 导出层级 → 截图 → 关闭面板」，`ok=9 fail=0`；随后又自动完成「开始战斗 → 快速战斗 → 选敌舰 → 开战 → 截图」，`ok=15 fail=0`。
- 边界：游戏原生按键（WASD、空格开火、鼠标转视角）无法后台注入，这些步骤需要真人操作；其它 UI 流程可全自动。

### 82.7 编译 / 部署 / 版本

- 插件：`OK -> 8 assemblies, 656,384 bytes total`（Core 121,344 / Radar 40,448 / Weapons 32,768 / Air 230,912 / Builder 111,104 / Perf 24,064 / Tactics 50,688 / 主 45,056）。
- 灯光插件：`suilt.RgbLight.dll` 20,480 B；启动器：`NaSLauncher.exe` 60,928 B。
- 冒烟（自动跑）：`[版本] V1.0.2-nevsis(17)`、`补丁类成功 121/122 个，失败 1 个，按功能开关跳过 0 个；已挂钩方法 107 个`（唯一失败仍是历史 `SquadronInitLogPatch -> Ambiguous match`）、`加载完成：成功 10 / 跳过 0 / 共 10`、无 crash。
- 版号：`V1.0.2-nevsis(17)`，`Suite.Version = "10.1.17"`；框架 1.2.0、启动器 `V0.2-nevsis(2)` 不变。

### 82.8 待实机验证

1. 启动器「外部工具」页：11 项识别、指定路径、写 tools.txt、打开配置表编辑器。
2. 白模导出 → 勾「在 Blender 打开」→ Blender 自动加载模型并铺灰白材质。
3. 战斗里信息链面板数值与 fa18 一致；拆掉火控雷达后应显示「未安装」而不是 0.0 km；fa18 绿色 EW 面板不再出现。
4. 夜间战斗亮度（`general.nightDarkness` 调 0.7 ~ 1.0 可回退），以及装了探照灯的舰在夜里的光柱。
5. 船坞/战斗里飞机类型图标（B/DB/TB）整条不显示；RGB 灯块存船→读档后仍在。

## 第八十三节：RGB 灯块读档修复 / 船坞工具面板可拖动 / 不再干扰建造工具（m21288）

### 83.1 需求原文

> rgb块存档加载没修好，船坞工具这个ui没法移动，而且会影响建造工具

三个问题都在实机里复现并逐项修好，本节记录根因和验证过程。

### 83.2 RGB 灯块「存档没保存」的真实原因

存档侧一直是好的：`ShipSaves\Nanchang.na` 里能搜到 4 处 `<part id="2991">`，`Builder_Camera.SaveSinglePart`（`ilspy_new\Builder_Camera.cs:4573`）把 `temp.name` 当 id 写入，发光件还会在 `<color hex="RRGGBB!">` 后面加感叹号。

坏在读档：

- `Builder_Camera.DockLoadSinglePart`（`ilspy_new\Builder_Camera.cs:5227`）→ `Mod_Manager.LoadPart(isMod, id, modName)` → `Mod_Manager.CustomInstantiate(go, isMod)`（`ilspy_new\Mod_Manager.cs:2190`）。
- 我们对非 mod 部件的 `CustomInstantiate` 就是 `Object.Instantiate(original, parent)`，**不会** `SetActive(true)`。
- 我们注册进 `vanillaPartMap` 的 2991 原型本身是 `SetActive(false)` 的场景对象（原版克隆件的规矩），于是每一块读档出来的 RGB 灯块都是 inactive：不渲染、不发光、不参与统计，看上去就像「存档里没有」。

修法（`suilt_rgb\RgbBlock.cs` 文件末尾）：

```csharp
[HarmonyPatch(typeof(Mod_Manager), "CustomInstantiate")]
internal static class RgbBlockInstantiatePatch {
    private static void Postfix(GameObject __result) {
        if (__result == null || __result.activeSelf) return;
        PartAttribute pa = __result.GetComponent<PartAttribute>();
        if (pa == null || pa.Id != RgbBlock.Id) return;
        __result.SetActive(true);
        RgbBlock.SetupBlock(pa);
        // 首次打日志：读档时发现 RGB 灯块实例是未激活的…
    }
}
```

`SetupBlock` 自带「已经加过 `RgbBlockLight` 就跳过」的判断，和 `PartAttribute.Awake` 里的调用不会重复加灯。

实测（读回 Nanchang）：日志出现

```
[灯效] 读档时发现 RGB 灯块实例是未激活的（原版把预制体状态一起复制了），已重新激活；之后每块灯都会正常亮起
```

船体上能直接看到红、绿两块发光灯块，部件数 `(756)/1000` → `(760)/1004`（4 块灯回来了）。

### 83.3 船坞工具面板可以拖动

新增 `navalsuite\Bootstrap\PanelDrag.cs`（`MonoBehaviour`，实现 `IBeginDragHandler / IDragHandler / IEndDragHandler`）：

- `OnBeginDrag` 记录 `RectTransform.anchoredPosition` 与按下的局部点（`RectTransformUtility.ScreenPointToLocalPointInRectangle`）；
- `OnDrag` 用位移算新位置，再 `Clamp()` 到父矩形内（`margin=8`，上边界留 `60px` 保证标题栏抓得到）；
- 松手写文件。

`DockToolPanel` 侧：

- 面板根加 `PanelDrag`，`OnMoved = SavePos`，保存到 `<BepInEx\config\NavalSuite>\dock_panel_pos.txt`（内容 `x,y`，例如 `-870,-375`）；
- 建面板时 `LoadPos()` 读回，读不到才用默认 `(-470,-640)`；
- 把 `Text_Title` 的 `Text` 与 `Image_Logo` 的 `Image` 设成 `raycastTarget = false`，让拖动事件冒到面板根——按住标题也能拖。

实测：`drag 1300 665 900 400` 后面板移到屏幕中间，`dock_panel_pos.txt` 写入 `-870,-375`；重进船坞位置保持。

### 83.4 「会影响建造工具」的真凶：持久监听器

复现：打开建造工具面板 → 点我们的「工具」按钮 → 建造工具面板**被关掉**，再点它的「镜像」按钮就报「这里没有 UI」。

原因：我们的按钮是 `Instantiate` 原版 `Button_BuildTools` / `Button_Mirror` 来的，按钮上挂的是 Inspector 里的**持久监听**（UnityEvent persistent listener，序列化数据），`onClick.RemoveAllListeners()` 只清运行时 `AddListener` 加的那些，清不掉持久监听 —— 所以点我们的按钮会顺带执行原版 `Builder_Camera.MultiSelectWindowToggle()`（`ilspy_new\Builder_Camera.cs:6593`），把建造工具面板关掉。

修法（`DockToolPanel.ClearPersistentClicks`）：

```csharp
private static readonly FieldInfo OnClickField =
    typeof(Button).GetField("m_OnClick", BindingFlags.Instance | BindingFlags.NonPublic);

private static void ClearPersistentClicks(Button button) {
    if (button == null) return;
    if (OnClickField != null) {
        OnClickField.SetValue(button, new Button.ButtonClickedEvent());  // 连持久监听一起清掉
        return;
    }
    button.onClick.RemoveAllListeners();
}
```

三处克隆按钮（工具栏「工具」、面板关闭按钮、每个工具按钮）全部改走 `ClearPersistentClicks` 再 `AddListener`。

实测：打开工具面板后建造工具面板保持展开，点「镜像」照常生效；点面板里的「白模」只打开白模导出面板，镜像状态不变。

### 83.5 顺手清掉的日志噪音

`InfoChainHud.Tick()` 里那套「每 2 秒扫 uGUI Text 找 fa18 EW 面板」的兜底删了（EW 实际是 IMGUI，已由第八十二节的 `Fa18EwHudPatch` 接管 `PartMissileLockSystem.OnGUI`）。删掉的方法：`TryHideFa18EwPanel` / `TryHideEwByText` / `FindPanelAncestor` / `LooksLikeEwPanel` / `DescribeCandidates`，字段 `_hiddenEw`。日志里不再每 2 秒刷「还没找到 fa18 的 EW 面板…」。

### 83.6 编译与验证

编译：

```
OK -> 8 assemblies, 656,896 bytes total
  Core 121,344 / Radar 40,448 / Weapons 32,768 / Air 228,864
  Builder 111,104 / Perf 24,064 / Tactics 50,688 / 主 47,616
rgblight: 20,992 bytes
```

后台自动测试（`AutoPilot`，游戏在后台，前台是记事本）：

| 步骤 | 命令 | 结果 |
| --- | --- | --- |
| 进船坞 | `click Button_Dock` + `wait 16` | ok |
| 读档 | — | RGB 灯块重新激活日志 + 红绿灯块可见 |
| 打开工具面板 | `clickpos 511 39` | 建造工具面板**仍在** |
| 拖动 | `drag 1300 665 900 400 25` | 面板移到中部，位置写入文件 |
| 打开白模 | `clickpos 809 451` | 原版风白模面板出现，建造工具不受影响 |

### 83.7 版本与本版哈希

- 版本 **V1.0.3-nevsis(18)**，`Suite.Version = "10.1.18"`；框架 1.2.0、启动器 `V0.2-nevsis(2)` 不变。
- 新增文件：`navalsuite\Bootstrap\PanelDrag.cs`、`<config>\NavalSuite\dock_panel_pos.txt`（运行时生成）。

| 程序集 | 大小 (B) | SHA256 |
| --- | --- | --- |
| `suilt.NavalSuite.dll` | 48,128 | E8C9D333ADD80D22D531A5DC5AAB4040FAF22DA7598E05E99EAC8C9F4634ADAF |
| `suilt.NavalSuite.Core.dll` | 130,560 | 82A66F4C90FADCA7B3DA80CCD369743086F2EE7F8A5DF2CBFA05864C7544BF42 |
| `suilt.NavalSuite.Radar.dll` | 40,960 | C3499A99AC3034BBC857B3DC58D6117136C0CEEEEBF59772C538E353F35474EF |
| `suilt.NavalSuite.Weapons.dll` | 32,768 | F65687CC85ACCE1943BD171BFA975DADDC1D3B4A7302745DB0DA9C3502B582D1 |
| `suilt.NavalSuite.Air.dll` | 228,352 | 09524C273E425C7F9F51000AA65A7AE5AFD22D793A0EFF602678692EBE959086 |
| `suilt.NavalSuite.Builder.dll` | 111,104 | A26A7A6F63EBEDC2795C4ECC961F9A00E7668B42EF903ACEF92C758C5CCB9845 |
| `suilt.NavalSuite.Tactics.dll` | 50,688 | D61B82F6DFA099A390300EDB7FEC80824F6FAABE29A74689B1251635177A484F |
| `suilt.NavalSuite.Perf.dll` | 32,768 | 104342C9328A0869B1B582ABC67282872F5F2A93D1BBDA6E313470008FE9FE97 |
| `suilt.RgbLight.dll` | 20,992 | 614F4FFD397B5FED11C8FD2D87AFE0C512FD496D5B822C1B72C03439C139558C |

冒烟：`[版本] V1.0.3-nevsis(18)`、`补丁类成功 121/122 个，失败 1 个，按功能开关跳过 0 个；已挂钩方法 107 个`（唯一失败仍是历史 `SquadronInitLogPatch -> Ambiguous match`）、`加载完成：成功 10 / 跳过 0 / 共 10`、无 crash。

### 83.8 限制

- 面板位置只在拖动结束时落盘；同一帧里被窗口尺寸变化挤回界内时不会重复写。
- 拖动限定在父矩形（`HideGroup1`）内，跨分辨率不会跑到屏幕外。
- RGB 灯块这次补的是「读档实例激活」，灯的颜色/开关仍由原版 `<color hex="RRGGBB!">` 与零件属性决定；如果存档里写的是白色，读回来就是白色。
- 白模导出后的 Blender 联动、启动器「外部工具」等第八十二节的功能本次未改动。
# 第八十四节 · 减少拦截与反射，尽量走游戏原生接口（m21622）

## 84.1 需求原文

> 检查代码，减少拦截，监听等方法的使用，尽量采用原生的底层代码

拆开是三件事：

1. **少拦截**：能不改原版方法的就别 Patch；确实要改的，最好只在关掉的功能上不挂钩（而不是挂着再每帧判开关）。
2. **少监听**：不要往 UnityEvent（`Button.onClick`、`onValueChanged`）里塞一堆监听器，尤其是克隆原版控件时——原版的持久监听器删不干净。
3. **少反射**：游戏里本来就是 `public` 的字段/方法，直接写 `x.y = v`、`x.M()`，不要 `AccessTools.Field(...).SetValue(...)`。

## 84.2 本轮改了什么

### 84.2.1 去掉多余反射（字段本来就 public）

| 文件 | 原来 | 现在 |
| --- | --- | --- |
| `navalsuite\Modules\AirPlus\AirMountPatches.cs` | `AccessTools.Field(..., "typeText")` 再 `SetValue` | `__instance.typeText.text = ""` |
| 同上 | `AccessTools.Field(..., "bg")` | `__instance.bg.enabled = false` |
| 同上（挂点收集） | 反射写 `airWeapons` | `__instance.airWeapons = list.ToArray()` |
| `navalsuite\Modules\AirPlus\AttackSquadron.cs` | 4 个 `FieldInfo`（`loadAircraftIndex` / `trailColorArray` / `aircraftList` / `squadronType`） | 直接读写 `squad.loadAircraftIndex` 等 |
| `navalsuite\Modules\Radar\NativeGatePatch.cs` | `AccessTools.Field(..., "lockShip")` | `__instance.lockShip` |
| 同上（雷达小点） | `GetNestedType("RadarDot")` + 两个 `FieldInfo` | `entry.Value as UI_Radar.RadarDot` 后用 `dot.uiDot`（`UI_Radar.RadarDot` 本身是 public 嵌套类） |
| `navalsuite\Modules\Weapons\WeaponsModule.cs` | `FieldRef.Set(inst, "loadTime"/"MuzzleSpeed")` | `inst.loadTime = …`、`inst.MuzzleSpeed = …`（两者都是 public 字段） |

### 84.2.2 关掉的功能「连补丁都不挂」：`[SuiteGate]`

以前的做法是补丁照样挂钩，进函数再 `if (!开关) return;`——白挂一层。现在给补丁类加标注，`FeatureGate.FeatureOf()` 在挂载前就按标注读 `features.txt`，开关为 0 的类**整个跳过**：

```csharp
[SuiteGate("perf.uiCache")]
[HarmonyPatch(typeof(UIText), "set_text")]
internal static class TextSetTextPatch { … }
```

新增两个**默认关闭**的开关（写在 `features.txt`，F5 重读）：

| 开关 | 默认 | 覆盖的补丁 |
| --- | --- | --- |
| `perf.uiCache` | 关 | `UiCachePatches.cs` 的 9 个：UGUI/TMP `set_text`、`Slider/Scrollbar.set_value`、`Image.set_fillAmount/set_sprite`、`Graphic.set_color`、`Toggle.set_isOn`、`LayoutRebuilder.ForceRebuildLayoutImmediate` |
| `diag.aircraft` | 关 | `AircraftDiag.cs` 的 5 个纯日志补丁：`SquadSortieFailLogPatch`、`SquadronInitLogPatch`、`AddAircraftLogPatch`、`SquadronRecycleLogPatch`、`DockLoadAircraftLogPatch` |

留着没加门的功能性补丁：`RunwayFallbackPatch`（跑道兜底）、`LoadPartDiagPatch`（读档里补激活未激活零件）、`DockAircraftHangarFixPatch`（存档前修机库标记）。

顺带解决了一个长期红字：`SquadronInitLogPatch -> Ambiguous match`（`InitializeSquadron` 有重载）现在默认不挂了，冒烟里「失败 0 个」。

### 84.2.3 不再往 UnityEvent 里塞监听：`NativeClick`

新建 `navalsuite\Core\NativeClick.cs`：一个只实现 `IPointerClickHandler` 的组件，由 EventSystem 直接派发点击，回调放在 `Action OnClick` 里。同时把「清持久监听」的逻辑收进来：

```csharp
internal static void ClearPersistent(Button button)   // 反射把 m_OnClick 换成空事件
internal static NativeClick Attach(GameObject go, Action onClick)
```

替换掉的 `onClick.AddListener` 共 4 处：

- `navalsuite\Bootstrap\DockToolPanel.cs`：工具栏「工具」按钮、面板关闭按钮、面板里 7 个工具按钮。
- `navalsuite\Core\VanillaUi.cs`：面板关闭按钮、通用 `Button(...)`。

这里同时修掉一个**潜在 bug**：`VanillaUi.Button` 原来只调 `onClick.RemoveAllListeners()`，而 UnityEvent 的 `RemoveAllListeners()` 删不掉 Inspector 里的持久监听器——从原版 `Image_Button` 克隆出来的按钮，点下去可能还会执行原版对应的动作。现在统一走 `NativeClick.ClearPersistent()` 换成空事件。

保留的监听器（都是游戏原生 API，不是我们自己加壳）：

- `Toggle.onValueChanged` / `InputField.onValueChanged`（`VanillaUi` 里开关和输入框，Unity 没有更底层的公开替代）。
- `TacticalControl.cs` 的 `manager.OnUnitRegisterEvent.AddListener(...)`（原版自己的单位注册事件）。
- `TacticalControl.cs`、`CavityCut.cs` 里创建按钮时先 `onClick = new ButtonClickedEvent()` 再挂回调——这本来就是干净写法，未改。

## 84.3 数量变化（同一台机器、同一份配置）

| 指标 | 第八十三节（V1.0.3） | 本节（V1.1） |
| --- | --- | --- |
| 补丁类尝试挂载 | 122 个 | 122 个 |
| 实际挂钩 | 121 个 | **108 个**（跳过 14 个） |
| 失败 | 1 个（`SquadronInitLogPatch` Ambiguous match） | **0 个** |
| 已挂钩方法 | 107 个 | **96 个** |
| 运行期判开关的补丁 | 14 个 | 0 个（没挂就不跑） |

日志原文（`<游戏目录>\BepInEx\LogOutput.log`）：

```
[版本] 插件版本显示已启用：V0.12-nevsis(19)
[NavalSuite] 补丁类成功 108/122 个，失败 0 个，按功能开关跳过 14 个；已挂钩方法 96 个
[NavalSuite] 功能开关：开 31 项 / 关 2 项（features.txt，F5 重读）
```

`features.txt` 里自动补上两行：

```
perf.uiCache.enabled = 0
diag.aircraft.enabled = 0
```

## 84.4 实机验证

用后台自动测试通道（`AutoPilot`）在船坞里点了一遍，全部通过：

| 动作 | 结果 |
| --- | --- |
| 点工具栏「工具」按钮 | 面板展开（走 `NativeClick`，不再是 UnityEvent） |
| 面板位置 | 恢复上次拖到的位置（`dock_panel_pos.txt` = `-870,-375`） |
| 点「白模」 | 打开原版风「白模导出」面板 |
| 点「收起」 | 工具面板收起，白模面板保持 |
| 点白模面板右上关闭 | 面板关闭（`VanillaUi` 也走 `NativeClick`） |
| 原版「建造工具」面板 | 全程不受影响（镜像/平面等按钮状态不变） |
| RGB 灯块 | 读档后红色/绿色灯块正常显示（第八十三节的修复未回退） |

## 84.5 还没改成原生调用的地方（确实没有公开接口）

| 目标 | 现状 | 原因 |
| --- | --- | --- |
| `UI_Radar.radarDotMap` | 反射读 `Dictionary` | 字段是 `private`，没有公开遍历接口 |
| `UI_OthershipInfo.shipManager` / `canvasGroup` | 反射 | 都是 `private` |
| `UI_PartHPVisualizer.partHPLabelMap` | 反射 | `private` 字典 |
| `Squadron.DelayReturning` | 反射取 `MethodInfo` 再 `Invoke` | `private IEnumerator` |
| `DepthChargeLauncher.MagazineRounds` | 反射 set | `get` public、`set` private |
| `Squadron.aimDir` | `FieldRef.GetVec` | `private` |
| 配置文件覆盖（`loadouts.txt` 等） | `FieldRef`（带缓存 + 只警告一次） | 字段名要能被配置表驱动，编译期不知道 |

这些位置都带缓存（`FieldRef` / 静态 `FieldInfo`），不是每帧反射。

## 84.6 编译、版本与冒烟

- `navalsuite\build.ps1`：`OK -> 8 assemblies, 656,896 bytes total`
  - `suilt.NavalSuite.Core` 122,368 / `Radar` 40,448 / `Weapons` 32,768 / `Air` 228,352 / `Builder` 111,104 / `Perf` 24,064 / `Tactics` 50,688 / `suilt.NavalSuite` 47,104
- 版本：`V0.12-nevsis(19)`，`Suite.Version = "11.0.19"`
- 冒烟：`[NaSFoundation] 加载完成：成功 10 / 跳过 0 / 共 10；已注册服务 fa18.isolation.lock`，进程 Responding，无异常堆栈

## 84.7 限制

1. `perf.uiCache` 默认关掉后，UI 频繁刷新的界面（战斗 HUD、仓库大列表）会比第八十三节多一点 UGUI 重建开销；如果某台机器掉帧，把 `features.txt` 里 `perf.uiCache.enabled` 改回 `1` 即可（F5 生效，但补丁要重启游戏才会重新挂载）。
2. `diag.aircraft` 关掉后看不到「飞机为什么没起飞 / 读档丢了几架」的日志；排查问题时再打开。
3. 本文的挂钩数对比只对「同一版本、同一份 features.txt」有意义；开了 `perf.uiCache`/`diag.aircraft` 后会回到 122/107。

## 八十五、渲染器增强：高/极高画质档位的阴影、光照与精度（m21994）

### 85.1 需求原文

> 调整渲染器，充分利用硬件性能，增加渲染精度，光照，阴影等(主要提高几个高等级画质等级的渲染)

### 85.2 原版画质是怎么来的

游戏没有「低/中/高/极高」这种一键预设，只有 `SettingNew_Manager.ApplySettings()` 里逐项写设置：

| 项目 | 原版写法 |
| --- | --- |
| 阴影 | `QualitySettings.shadows` / `shadowResolution` / `shadowCascades` |
| 环境光遮蔽 | `Game.AOQuality` + `AmplifyOcclusionEffect.RebuildAfterQualityChange()` |
| 抗锯齿 | `QualitySettings.antiAliasing`（DeviceSettings 里 3 = 8x）+ FXAA 开关 |
| 船坞阴影 | `Builder_Camera.ChangeShadow(bool)`（把场景里第一个 Light 的 shadows 设 Soft/None） |
| 天空 | `TOD_Sky.Instance.SkyQuality / CloudQuality / MeshQuality / StarQuality` |
| 海洋 | `Ocean.Instance.Grid.resolution`（MESH_RESOLUTION）+ `Spectrum.fourierSize`（FOURIER_SIZE）+ `spectrumType` |
| 光源上限 | `LightingQuality.SetLevel(0~3)` → `QualitySettings.pixelLightCount`（4/4/4/8） |

`LightingQuality` 是游戏自己的「光照等级」（0~3，默认 2），本机 `DeviceSettings.json` 里是 `"LightingQuality": 3`，也就是**极高**。

所以「提高高等级画质」= 在游戏已有的光照等级之上，把真正的渲染参数（阴影距离/分辨率/级联、像素灯数、MSAA、各向异性、LOD、纹理不降级、海洋频谱、天空云精度、后处理 AA/AO/Bloom、主光源软阴影强度）都推到该档位的上限。

### 85.3 实现：`RenderQualityBoost`（不挂补丁、不加监听）

新增 `navalsuite\Modules\Perf\RenderQualityBoost.cs`（`internal static class`），按「尽量减少拦截」的原则：**没有一个 Harmony 补丁，也没有一个 UnityEvent 监听**，只用一个 1 秒节流的 `Tick` 直接调 Unity / 游戏自己的公开 API，并且只在「场景变了 / 档位变了 / 关键参数被别人改回去了」时才重新贴一遍（两次之间至少隔 3 秒，避免每帧互相覆盖）。

档位来源：`LightingQuality.CurrentLevel`（读不到就退 `QualitySettings.GetQualityLevel()`），显存小于 2GB 时封顶「高」、小于 1GB 完全不介入。

| | 高（LightingQuality 2） | 极高（LightingQuality 3） |
| --- | --- | --- |
| 阴影距离 | 300 m | 420 m |
| 阴影分辨率 | VeryHigh，4 级联，StableFit | 同左 |
| 主光源 | 软阴影，强度 ≥ 0.7 | 软阴影，强度 ≥ 0.85，bias ≤ 0.02，normalBias ≥ 0.3 |
| 像素灯 | 8 | 16 |
| MSAA | 4x | 8x |
| 各向异性 | 强制开启 | 强制开启 |
| LOD | 2.0× | 2.6× |
| 纹理 | `masterTextureLimit = 0`（不降分辨率） | 同左 |
| 相机 | `allowHDR` / `allowMSAA`，远裁剪 4000 m | 远裁剪 6000 m |
| 后处理 | AA + AO | AA + AO + Bloom |
| 天空 | 云 High | 天空 PerPixel + 云 High |
| 海洋 | 网格 Medium + 频谱 HIGH_128 + UNIFIED | 同左 |

船坞（场景 `Dock`）里**不抢阴影**：原版「船坞画质」下拉就是用 `ChangeShadow` 控这个，抢了会跟设置面板互相打架。船坞里只做像素灯、MSAA、各向异性、LOD、相机、后期、天空这些不影响原版开关的项。

开关与档位记在 `PlayerPrefs`（`NavalSuite.RenderBoost` / `NavalSuite.RenderMode`），关掉时 `Restore()` 会把快照里的原始质量项还原回去。功能开关是 `features.txt` 里的 `render.boost`。

### 85.4 面板入口

`船坞工具` 面板新增第 8 个按钮「画质 关 / 高 / 极高 / 跟随」，点一下开关，文字实时跟着变；它插在「开发者条」和「收起」之间，图标沿用原版的 `StandartIcon_26`。

### 85.5 实机验证

环境：本机 `LightingQuality = 3`，1920×1080。

- 主菜单 / 战斗 / 船坞三处日志分别打出：
  - `[画质] 渲染增强已应用（极高）：阴影 420m / VeryHigh / 4 级，像素灯 16，MSAA 8x，各向异性 强制，LOD 2.6×，海洋频谱 HIGH_128，天空云 High。`
  - `[画质] 渲染增强已应用（极高 · 船坞）：像素灯 16，MSAA 8x，各向异性 强制，LOD 2.6×，海洋频谱 HIGH_128，天空云 High。`
- 船坞（截图 `rq1.png` / `rq2.png`）：面板 8 个按钮，「画质 极高」显示正确。
- 试航（截图 `rt1.png`）：海面波纹细节明显更密，甲板与舰岛有柔和阴影与高光，RGB 灯块正常，战斗 HUD 正常。
- 性能（`[性能守门]`）：首次贴参数一次性 `RenderQualityBoost 16.15ms`（枚举相机 / 后期 / 光源），之后 `RenderQualityBoost` 归零；插件主线程稳态 `2.66 / 3.67 / 4.26 ms/帧`（预算 3.5 ms），战斗内大头仍是 `RenderPerf` 自己的材质统计。

### 85.6 版本

- 插件版本 `V0.13-nevsis(20)`，`Suite.Version = "0.13.20"`。
- 编译：`OK -> 8 assemblies, 664,576 bytes total`（Core 122,368 / Radar 40,448 / Weapons 32,768 / Air 228,352 / Builder 111,104 / Perf 31,232 / Tactics 50,688 / 主 47,616）。
- 冒烟：`补丁类成功 108/122 个，失败 0 个，按功能开关跳过 14 个；已挂钩方法 96 个`；`加载完成：成功 10 / 跳过 0 / 共 10`。

### 85.7 限制

1. 这是「在游戏自己的光照等级之上加料」，不是替换渲染管线；原版没有的东西（比如实时 GI、光线追踪）不会凭空出现。
2. 极高档的 8x MSAA + 420 m 阴影 + 16 盏像素灯对中低端显卡压力不小；掉帧就在面板里点一下「画质」关掉，或把游戏里的「光照质量」从极高调低，插件会跟着降。
3. 船坞阴影仍归原版「船坞画质」管，插件只提升主光源的软阴影强度；想让船坞也有阴影，把原版设置里的船坞画质调高。
4. 关闭开关的还原走的是贴参数前的快照，只覆盖插件改过的那些项；如果中途在原版设置里又改过画质，重启游戏后以游戏内设置为准。

## 八十六、引擎接口开放：多线程、GPU 实例化与启动器开关（m22294）

### 86.1 需求原文

> 如果缺少接口，在启动器上新增对接口的开放，使游戏尽可能脱离对unity调用，更加多线程化，渲染更加GPU化以提升性能，增加对硬件性能的充分利用

### 86.2 先把边界说清楚

游戏本体是 Unity 内置管线（Built-in RP）编译好的商业程序集，不用反编译替换 `Assembly-CSharp.dll` 就**换不了渲染管线**（不能塞 SRP、不能上 Compute Shader 管线）。本套件一贯不改游戏程序集，所以这里做的是三件在插件层能真正做到的事：

1. **把插件自己的计算搬到线程池**（多线程化）——Unity 的 `Transform`/`Renderer`/`Material` 只能在主线程访问，但顶点焊接、两两包围盒判定、批量距离排序这些都是纯数值运算，可以先在主线程把数据拷成数组，再并行算。
2. **让共用材质走 GPU 实例化**——原版零件的材质是关着 `Material.enableInstancing` 的，同一份材质被几百个零件共用时，Unity 只能逐个提交绘制；打开后由 GPU 自己合批。
3. **把这些接口开放到启动器**——不用记文件路径和键名，启动器里勾选、填数字、点保存即可。

### 86.3 插件侧：`ParallelWork`（perf.mt）

新增 `navalsuite\Core\ParallelWork.cs`：

- `For(count, body)`：普通并行 for，规模小于 256 时仍然串行（线程调度开销大于收益）。
- `ForPairs(count, body, result)`：给 O(n²) 两两判定用，规模小于 400 时串行。
- `Run(a, b)`：两个互不依赖的任务并行跑。
- 内部 `Parallel.For` 抛异常时自动退回单线程重算一遍，不会把结果算坏。
- 每累计 200 批打一条日志：`[性能] 多线程已累计处理 N 批大循环（perf.mt；features.txt 可关）。`

**第一处落地**：`WhiteModelExport.DropEnclosed()`——「近似去掉内部零件」原来是 3000 件 = 900 万次 Bounds 比较的全串行循环（导出白模时明显卡一下）。现在先把每件的 `bounds` 取出来（主线程，Unity API），再交给线程池两两判定，最后主线程按标记组结果。

关掉 `perf.mt` 就直接走原来的单线程循环，行为与改造前完全一致。

### 86.4 插件侧：`GpuInstancing`（perf.gpuInstancing）

新增 `navalsuite\Modules\Perf\GpuInstancing.cs`：每 6 秒扫一次场景内的 `Renderer`，统计「被 2 个以上渲染器共用」的材质，把这些材质（且尚未开启的）设 `Material.enableInstancing = true`；着色器不支持时捕获异常计入「已跳过」，不刷屏。首次与数量明显变化时打一条：

```
[GPU实例化] 共用材质 36 份，已开启 GPU 实例化 15 份；零件多时能明显减少绘制提交。
```

它和 `RenderPerf` 已有的「材质共享」不冲突：`RenderPerf` 只处理船体零件，这里是全场扫描（拉烟、飞机、场景道具一起算），并且不挂钩任何游戏方法。

### 86.5 启动器侧：新增「性能 / 引擎」页

`nasfoundation\launcher\NaSLauncher.cs` 新增第 8 个页签：

- 7 个开关（直接读写 `BepInEx\config\NavalSuite\features.txt`）：
  `module.perf`、`render.boost`、`perf.render`、`perf.mt`、`perf.gpuInstancing`、`perf.uiCache`、`diag.aircraft`
- 2 个数值（读写 `BepInEx\config\suilt.navalsuite.cfg` 的 `[general]`）：`frameBudgetMs`、`nightDarkness`
- 按钮：读取游戏配置 / 保存到游戏配置 / 全部开启（诊断除外）/ 打开 features.txt / 打开插件配置目录
- 保存时只改对应键的值，保留原有的注释和行序；缺失的开关会补上并写明「启动器写入」。

启动器版本 `V0.3-nevsis(3)`（新增页签属于界面改动）。

### 86.6 验证

- 编译：`OK -> 8 assemblies, 667,648 bytes total`（Core 123,904 / Perf 32,768 / 主 47,616）；启动器 `files=1 errors=0 warnings=0 -> NaSLauncher.exe 67,072 B`。
- 冒烟（0.13 → 0.14）：
  `[版本] 插件版本显示已启用：V0.17-nevsis(24)`；`补丁类成功 108/122 个，失败 0 个，按功能开关跳过 14 个；已挂钩方法 96 个`（没有新增任何补丁）；`功能开关：开 34 项 / 关 2 项`；`加载完成：成功 10 / 跳过 0 / 共 10`。
- GPU 实例化实机生效：主菜单即打出「共用材质 36 份，已开启 15 份」。
- 启动器实机截图：新页签 7 个勾选框状态与插件默认一致（`perf.uiCache`、`diag.aircraft` 未勾），数值框读到 3.5 / 0.55；点「保存到游戏配置」后 `features.txt` 里出现
  `perf.mt.enabled = 1`、`perf.gpuInstancing.enabled = 1` 两行。

### 86.7 限制

1. **不能替换渲染管线**：这是运行时补丁的边界。想真正 GPU 化（SRP/Compute/光线追踪）只能重做游戏，不在本套件能力范围内。
2. `ParallelWork` 只处理纯数值循环；任何需要 `Transform`/`Renderer` 的代码仍然在主线程，这是 Unity 的硬限制，不是没做。
3. `GpuInstancing` 只对「材质被多个渲染器共用」的对象有效；独一无二的材质开了也没收益，所以会被跳过。
4. 多线程与实例化都是「按需可关」的：掉帧或出现异常时，在启动器里取消勾选保存，重启游戏即回到改造前的行为。

## 第八十九节 · 把「对原游戏的修改」搬进启动器：门面 + 钩子总线（m22995）

### 89.1 需求原文

> 注意所有对原游戏的修改都应该在启动器包里，插件在启动器基础上调用这些接口

之前启动器只做了「新增 NaSApi.Api 门面读写私有字段」，但插件里仍有 96 处 Harmony 挂钩是插件自己去改游戏方法。这一节把「改游戏」这件事整体挪到启动器：启动器改程序集，插件只调用接口。

### 89.2 启动器新增：NaSApi.Hooks 进入点钩子总线

注入到 `Assembly-CSharp.dll` 的两个类型：

| 类型 | 内容 | 谁用 |
|---|---|---|
| `NaSApi.Api` | 18 项字段读写访问器（等级 1 只开 12 项），同程序集 IL 直接摸 private 字段 | 插件 / 第三方 mod |
| `NaSApi.Hooks` | `Register(int id, Delegate cb)` / `Fire(int id, object self)`，内部是 `Delegate[] Enter = new Delegate[16]` | 启动器注入 IL，插件只 Register |

启动器在下面这些游戏方法的**入口**插三行 IL（`ldc.i4 id` + `ldarg.0` + `call NaSApi.Hooks::Fire`）：

| id | 游戏方法 | 说明 |
|---|---|---|
| 1 | `Camera_Battle.Update` | 战斗相机，每帧 |
| 2 | `UI_BattleCanvas.Update` | 战斗 HUD 画布 |
| 3 | `Ship_Manager.Update` | 每艘舰的逐帧逻辑 |
| 4 | `Camera_Follow.Update` | 跟随相机 |

### 89.3 插件新增：Core\CspHooks.cs

`CspHooks.Init()` 在 `Suite.PatchEverything()` 之后调用，找到 `NaSApi.Hooks` 就 `Register(1..8, 回调)`，然后在回调里做本插件需要的事；找不到就退回自己的 Harmony 路径，插件仍可独立运行。

实测日志：

```
[NavalSuite] [接口] 已接入启动器注入的 NaSApi 门面：6 个访问器改为直连（不再每帧反射）。
[钩子] 已挂上启动器注入的进入点钩子 8 个（相机/战斗画布/舰船刷新），不再对这些方法打补丁。
[钩子] 钩子 3 已触发（Ship_Manager.Update）。
[钩子] 钩子 1 已触发（Camera_Battle.Update）。
[钩子] 钩子 2 已触发（UI_BattleCanvas.Update）。
```

### 89.4 两个必须记住的坑

1. **不能用泛型 `Dictionary<int, Delegate>`**：手工构造的 `Dictionary<,>.set_Item` MemberRef 在运行时解析不到，报 `MissingMethodException Method not found: void System.Collections.Generic.Dictionary`2.set_Item(int,System.Delegate)`。改成 `Delegate[]` 数组（`stelem.ref` / `ldelem.ref`）后正常。
2. **`DynamicInvoke` 的栈顺序**：必须先 `ldloc`（委托）再压 `object[]`，否则 `callvirt` 拿到的是 `[数组, 委托]`，调用不生效（表现是钩子注册成功但永远不触发）。
3. 所有 BCL 类型都要用**目标程序集自己的 mscorlib 作用域**构造（`new TypeReference("System","Delegate", mod, mod.TypeSystem.Object.Scope, false)`）；从启动器进程 `ImportReference` 宿主运行时类型会导致写盘失败（`AssemblyResolutionException`/无消息崩溃）。
4. Cecil 写盘必须给 resolver：`AddSearchDirectory(程序集目录)` + `AddSearchDirectory(<游戏>\BepInEx\core)`，否则解析 `UnityEngine.CoreModule` 失败。

### 89.5 启动器「程序集接口」页

- 「开放接口（写程序集）」：注入 `NaSApi.Api` + `NaSApi.Hooks` + 入口 IL，写 `csp_patch.txt`（含前后哈希、门面成员数、钩子注入数）。
- 「还原原版程序集」：用 `.nasorig` 覆盖回去。
- 命令行：`NaSLauncher.exe csp-patch <游戏目录> [等级]`，输出 `ok types=16 fields=16 methods=16 props=2 events=32 hooks=4/4 size=4980736->4983296 sha=...`。

本机实测（等级 2）：

- 原版 `4,980,736 B` / `237DF7E8…7536A1`（本机 Steam 版）→ 注入后 `4,983,296 B` / `B463DB62B0879321741DB78F11E617950A5CE44F16DD65572CE401EA8659B833`
- 启动游戏冒烟：`V0.17-nevsis(24)`、`补丁类成功 108/122（跳过 14）、已挂钩方法 96`、`加载完成 10/10`、`ALIVE responding=True`
- 战斗内 4 个钩子里 1/2/3 全部触发，`[性能守门]` 稳态 3.16~5.13 ms/帧（钩子开销未进 Top 榜）

### 89.6 版本

- 插件 **V0.17-nevsis(24)**，`Suite.Version = "0.17.24"`
- 启动器 **V0.6-nevsis(6)**
- 本版 dll 尺寸/哈希见附录 A

### 89.7 限制与下一步

- 等级 1 只开放 12 项字段访问器；等级 2/3 内容相同（预留属性/方法门面）。
- 目前插件只把「钩子可用性」接进来并打日志验证，**尚未把 96 个 Harmony 补丁逐个迁到钩子上**；迁移顺序建议：相机/HUD → 舰船 → 武器 → 飞机。
- 钩子走 `Delegate.DynamicInvoke`，每次调用有一次装箱 + 一次 `object[]` 分配；高频方法（`Ship_Manager.Update`，每舰每帧）如果挂重逻辑，建议在回调里再做一层节流。
- 启动器改程序集前必须退出游戏；`install.ps1` 已能识别注入后的哈希并跳过覆盖。

## 九十、战斗夜景与光影大改 / ReShade 进启动器（m23306、m23450）

### 90.1 需求原文

> 调节战斗中夜晚亮度，让它更暗一点，接近现实，让RGB略亮，但是照亮范围有限，视觉效果与灯条更接近，让战斗场景出现较为明显的明暗和光影变化（大改渲染，光照系统），现在这种全局光照塑料感较为严重，原版dlc提供了部分光追设置，但是优化较差，性能占用多而画面精致度不足，噪点过多（相对于一些调教较好的游戏性能占用不止翻倍但画面甚至不如，可能是这些游戏使用dx12且渲染器调教优），兼容reshade "<本地目录>\ReShade_Setup_6.8.0_Addon.exe"，可以基于reshade调教

> 不是整体变暗，是战斗中的夜晚

### 90.2 只改战斗里的夜晚

第一版把环境光系数乘在 `TOD_Sky.UpdateAmbient` 后面，结果船坞、菜单、画廊也被压暗，用户立刻指出不对。现在 `navalsuite\Core\NightDimmer.cs` 多了一道门：

```csharp
internal static bool InBattle()
{
    if (RunTime_Manager.instance == null) return false;
    var ships = RunTime_Manager.instance.ships;
    return ships != null && ships.Count > 0;
}
```

- 只有 `InBattle()` 为真时才动 `TOD_Sky` 的公开参数，离开战斗立刻 `Restore()` 把 `Night.ReflectionMultiplier`、`Night.LightIntensity`、`Ambient.Saturation` 还原；
- `UpdateAmbient` 的 Postfix 也加了同一道门，所以船坞里 `ambientLight` 不会再被乘。

### 90.3 改了什么（都是原版公开字段，不是每帧硬压）

| 参数 | 原版 | 现在 | 效果 |
|---|---|---|---|
| `general.nightDarkness`（环境光系数） | 0.55 | **0.30** | 夜里环境光只剩三成，暗部真正下去 |
| `Night.ReflectionMultiplier` | 1.0 | 0.45 | 海面/船壳不再到处反光，去掉塑料感 |
| `Night.ShadowStrength` | 1.0 | 1.0（锁死） | 月光投影保持清晰 |
| `Night.LightIntensity` | 0.10 | 0.14 | 环境压暗、直射略提，明暗边界更明显 |
| `Ambient.Saturation` | 1.0 | 1.12 | 冷调更明显 |
| `Day.ShadowStrength` | 1.0 | 1.0（锁死） | 白天阴影不被别的脚本关掉 |

参数每 2 秒对一次（`NightDimmer.Tick`），场景切换后自动重新生效，不需要手动 F5。

### 90.4 RGB 灯块：更亮、更近、像灯条

`suilt_rgb\RgbBlock.cs` 的 `SetupBlock`：

| 项 | 原版 | 现在 |
|---|---|---|
| `light.range` | 20 m | **6.5 m** |
| `light.intensity` | 1.6 | **4.0** |
| 光晕球半径 | 1.1 | **0.70** |
| 光晕加法亮度 | 0.40 | **0.62** |

原来是 20 米的大范围弱光，等于把半条甲板糊亮；现在光只落在灯块身边一圈，本体亮、范围小，观感和灯条接近。

### 90.5 ReShade 进启动器

用户给的 `ReShade_Setup_6.8.0_Addon.exe` 支持命令行无声安装（`--headless --api dxgi <游戏exe>`），实测一次装成：

```
dxgi.dll          5,592,064 B
ReShade.ini            401 B
ReShadePreset.ini      （本插件写的预设）
```

`nasfoundation\launcher\ReShadeSetup.cs`（新增，约 400 行）：

- 状态检测：看 `dxgi.dll` + 预设 + 着色器三件套，区分「未安装 / 已装但缺预设 / 已装好」；
- **安装**：调用 Setup 的 headless 模式，成功后自动写入着色器与预设；
- **写入预设与着色器**：把内置的自研 ReShade FX 写到 `reshade-shaders\Shaders\NavalSuite.fx`，并把 `ReShade.ini` 的 `PresetPath` / `EffectSearchPaths` 指对；
- **卸载**：把 `dxgi.dll`、`ReShade.ini`、`ReShade.log`、预设、着色器移进 `ReShade_backup`，游戏立刻回原版画面；
- 命令行（给脚本/自查用）：`reshade-status <gameDir>`、`reshade-write <gameDir>`、`reshade-install <gameDir> [setupExe]`、`reshade-uninstall <gameDir>`。

自研着色器 `NavalSuite.fx` 一次 pass，不依赖 `reshade-shaders` 仓库（避免几百 MB 依赖和额外开销）：

| 参数 | 默认 | 干什么 |
|---|---|---|
| `Exposure` | 0.00 EV | 整体曝光 |
| `Contrast` | 1.14 | 围绕 0.42 灰点拉开 |
| `BlackPoint` | 0.020 | 压掉环境光泛白 |
| `Saturation` | 1.06 | 轻微加饱和 |
| `NightStrength` | 0.62 | 暗部偏冷（压红抬蓝），像月光 |
| `Vignette` | 0.24 | 暗角，把注意力收到画面中心 |
| `Sharpen` | 0.20 | 4 tap 反锐化，成本可忽略 |

游戏里按 `Home` 打开 ReShade 面板可实时调这七个值。

### 90.6 为什么没有“换渲染器 / 开 DLC 光追”

- 游戏是 Unity 内置管线（Built-in RP），换 HDRP/URP 等于重做全部材质与后处理，插件做不到；
- 原版 DLC 的光追是屏幕空间近似，噪点与开销都不达标，用户自己也说不划算，所以这次走「原生参数 + 后处理」的路；
- 真正把画面做“精致”靠 ReShade 的调色与对比，这部分交给 ReShade，插件只调光。

### 90.7 实机验证

夜间快速战斗（时间拖到 21:45，敌舰 CVN-81）：

- 截图 `night2.png`：天空深蓝带星、海面暗但保留波纹层次、甲板暗部干净、红色/绿色 RGB 灯块呈小而亮的光点；
- 日志 `[夜景] 战斗夜景已生效：夜环境光 0.30 倍、夜间反射 0.45 倍、夜间阴影 1.0、环境饱和 1.12（只作用于战斗，船坞/菜单保持原版）`；
- 船坞/AI 视角不再被压暗（`InBattle()` 门控生效）；
- ReShade 日志 `Successfully compiled '<游戏目录>\reshade-shaders\Shaders\NavalSuite.fx'`，无编译错误；
- 性能：`[性能守门]` 稳态 4.45~4.80 ms/帧（`NightDimmer 0.00ms`，`GpuInstancing 0.01ms`），ReShade 单 pass 开销未进榜单。

### 90.8 版本与限制

- 版本 **V0.18-nevsis(25)**，`Suite.Version = "0.18.25"`；启动器 **V0.7-nevsis(7)**。
- 限制：
  - 只有战斗里才压暗（这是用户要求的行为，不是 bug）；
  - RGB 灯块仍然是点光源，不开实时阴影（几十个点光源开阴影会直接掉到个位数帧）；
  - ReShade 的 `dxgi.dll` 可能与其它注入器（MSI Afterburner、部分防作弊）冲突，出问题就点「卸载 ReShade」；
  - 沙箱里由启动器子进程写游戏目录会被拒（本机会话限制），装机时用正常权限即可。

## 第九十一节　雷达三波段改造 · 通信通道 · 信息链 HUD 落到血量上方（m24256）

### 91.1 需求原文
> 设置从 https://reshade.me/downloads/ReShade_Setup_6.8.0_Addon.exe 获取 reshade，fa18mod 作者授权我使用和改造，将三个长中短波段分别改命名为米波，s 波段，x 波段/可见光，三种波长的特性分别为显示探测到的船体的长宽高（不区分敌我）；显示舰船 ui（血量，名称等，显示敌我，不能锁定，不显示剪影）；显示 ui 和敌我以及舰船剪影（能锁定，显示对方当前速度），为雷达配置表添加这三种波长对应的雷达探测距离字段。新增一个通信通道数，由 wingman（僚机零件）决定数量，每个僚机或者中队占用一条，如果采取手动控制僚机中队，此通道占用从僚机切换到主控上。使用无 ui 显示，在血量 hud 上方显示雷达（原 fa18 的面板），火控和通信通道等数据。

### 91.2 三波段命名与语义
| 波段 | 名字 | 信息量 | 能否锁定 |
|---|---|---|---|
| 长波 | 米波 | 只给船体长 × 宽 × 高，不区分敌我 | 否 |
| 中波 | S 波段 | 名称 / 血量 / 敌我，不出剪影 | 否 |
| 短波 | X 波段·可见光 | 名称 / 血量 / 敌我 + 剪影 + 对方航速 | 是 |

### 91.3 雷达配置新增字段
`radars.txt` 每条雷达可写 `rangeMeter` / `rangeS` / `rangeX`（米）；不写时按对海距离自动给比例：米波 = 1.6×、S = 1.0×、X = 0.55×。
`RadarModule` 新增 `BandRanges(partId, out meter, out sBand, out xBand)` 与 `PlayerBandRanges(...)`（扫玩家舰零件取三波段最大值），HUD 优先用表里的值，没配才退回 fa18 基准值。

### 91.4 通信通道
新增 `navalsuite\Core\CommLinks.cs`：容量 = 玩家舰上命中 `ai.txt` 僚机零件（`global.wingmanPartIds` + `group.*.partIds`）的个数；占用 = 存活友军里带僚机零件的数量（僚机占用）+ 被玩家手动接管的中队数（主控占用，由 `WingmanManager.Tick` 上报 `SetManual`）。超额时 HUD 用橙色警告。日志：`[通信] 通信通道 0/0（僚机 0，主控 0）`。

### 91.5 信息链 HUD 改位置
`InfoChainHud` 从左上移到**右下、血量 HUD 上方**（`x = Screen.width - 300 - 18`、`y = Screen.height - 300 - 500`），显示三波段距离与语义、火控雷达状态、数据链、通信通道、舰队增益/干扰弹，并按接触所在波段逐条列接触（米波只报尺寸、S 报敌我+名称+HP、X 再加航速）。
fa18 自带的绿色「电子战 EW」面板继续被 `Fa18EwHudPatch` 接管隐藏（无 UI 显示）。

### 91.6 实机验证
- 战斗截图：米波 296.0 km / S 波段 185.0 km / X 波段·可见光 101.8 km（来自 radars.txt 的 185 km 对海距离与 1.6/1.0/0.55 比例），接触行 `S 接触 敌 CVN-81 田所号 HP 100%`。
- 通信通道 0/0（当前测试船没有僚机零件，符合预期）。
- `[性能守门]` 稳态 4.4~4.8 ms/帧，HUD 开销未进 Top 榜。

### 91.7 本版版本
- 插件 `V0.19-nevsis(26)`、`Suite.Version = 0.19.26`；启动器 `V0.8-nevsis(8)`。
- 编译：8 程序集共 684,032 B；冒烟 `补丁类成功 108/122（失败 0、跳过 14）`、`已挂钩方法 96`、`加载完成 10/10`。

### 91.8 限制（下一版继续）
1. 三波段目前只做到「雷达表字段 + HUD 按波段给不同信息」；原版顶部的敌舰浮标（名称/血量）还没按波段屏蔽，锁定门控也还没强制「只有 X 波段能锁」。
2. 干扰弹容量在未初始化时读 0（显示 6/0），需要保留上次有效值。
3. 通信通道的「手动接管→主控占用」逻辑已接好，但还没有带僚机零件的船做过实测。
4. ReShade Setup 仍需用户本地提供安装包；启动器后续会加「从官方地址下载」按钮。

## 第九十二节　信息链 HUD 改成「纯文字 + 左侧中部」（m24585）

- 需求：无 UI 面板、只要文字；位置从右上改到左侧中部，「武器系统 / 推进系统 / 侦测系统」三行状态的上方。
- 实现（`navalsuite\Modules\AirPlus\InfoChainHud.cs`）：
  - 去掉 `_bgTex` 背景绘制，只剩文字；标题仍带 1px 深色投影，海面/天空上都能读。
  - 位置：`x = 18`、`y = Screen.height - 676`（1080p 下 y=404，正文底部约 600，正好压在三行状态之上）。
  - 十几行文字合并成**一个** `GUI.Label`（`\n` 拼接）绘制，减少 IMGUI 布局开销；接触列表 0.25 s 缓存、三波段扫描 2 s 缓存、船体包围盒按船 5 s 缓存。
- 已知开销：IMGUI 画中文仍有约 4 ms/帧（首帧建字形图集约 95 ms 一次性）；后续考虑换成 uGUI Canvas 或预烘焙字形。

## 第九十三节　fa18 演示 mod 随套件分发（m24585）

- 需求：「给 fa18 也改成插件形式」。确认后采用**方案 A**：不改 fa18 本体，把它的两份文件打进 NaSFoundation 套件，由套件/启动器一起安装。
- 组成（与游戏里的布局一致）：
  - `BepInEx\NaSMods\fa18.lock\`：NaS 侧隔离加载器（`Fa18Lock.dll` 6,656 B + `mod.info`），负责让 fa18 的程序集在隔离环境里跑起来。
  - `NavalArt_Data\Mods\fa18final\`：游戏自带的 `fa18final.namod`（980,312 B）与 `fa18finalconfig.xml`。
- 打包：`nasfoundation\extras\fa18\` 存放源文件；`nasfoundation\pack.ps1` 在套件里复制这两棵树，并额外生成 `mods\fa18.lock_1.0.0.zip`（3,489 B）供启动器「安装 ZIP…」直接装 NaS 侧。
- 套件体积从 405,525 B 增到 **1,257,415 B**（`66042B15…472CD3`）；解压演练确认 `BepInEx\NaSMods` 下 10 个目录、`NavalArt_Data\Mods\fa18final\fa18final.namod` 存在、`NaSLauncher.exe` 存在。
- 安装说明（`安装说明.txt` 第七节）已写明：游戏 mod 只能放 `NavalArt_Data\Mods`，NaS 侧可以用启动器装 zip。
- 版本：插件 `V0.20-nevsis(27)` / `Suite.Version = 0.20.27`；启动器 `V0.8-nevsis(8)`。

## 第九十四节　全链路性能审计与首批释放（m00189）

- 需求：读整份游戏逻辑与本框架新增内容，评估更优实现与性能释放（游戏侧优化 + 插件找更优路径 + 充分利用硬件）。
- 方法：新增 `navalsuite\Modules\Perf\FrameProfiler.cs`（`UnityEngine.LowLevel.PlayerLoop` 在 FixedUpdate/Update/PreLateUpdate 三段首尾插标记），每 5 秒打一行 `[帧分解] fps / ms = Fixed + Update + Late + 渲染/其它（峰值）`；三路审计（运行时 879 行、插件 717 行、硬件 725 行）落在 `_work\audit\`，汇总见 `_work\audit\综合评估.md`。
- **关键结论**：战斗里最大单项不是渲染也不是插件，而是 **FixedUpdate（物理 + 浮力）8.5ms/物理步**；其次脚本 Update（含插件 <1ms）、Late 1.5、渲染/其它 4.7。降画质档收益很小。
- 实测（Nanchang vs CVN-81，1920×1080，同一场战斗）：原版 50Hz 25.5ms/39fps → `physics.fixedHz=40` 21.0ms/47.6fps → 加本轮优化 **20.6~21.2ms / 47.2~48.5fps（+19%）**；`fixedHz=30` 可到 48.5~52.9fps，默认仍保守用 40。
- 本轮落地的优化：
  - 新增 `navalsuite\Modules\Perf\PhysicsTuning.cs`：`world.txt` 的 `physics.fixedHz`（默认 50、战斗中 40）、`physics.solverIterations`（0=不改，实测 4 与 6 无差别）、`physics.fixedHzInBattleOnly`；进战斗套用、出战斗还原，F5 重读。
  - `PerfGuard`：`Allow()` 权重改为 `Math.Min(Ema, BudgetMs/2)` 并加 `Skipped` 计数 —— 老写法一次 15ms 尖峰会让 Vision 永久饿死且不出现在报告里。
  - `RenderQualityBoost`：不再写 `pixelLightCount`、不再写 `Spectrum.fourierSize`（波谱归 AirPlus）、`ApplyPostFx` 缓存 `FindObjectsOfType<PostProcessingBehaviour>`。
  - `RenderPerf`：`InBuilder()` 先判场景名 `Dock`（缓存 1s），零件重扫 1s → 4s（每次约 99KB 垃圾）。
  - `GameCompat.SetPlayerContacts`：`Delegate.CreateDelegate` 强类型快路径替代每 0.25s 每船的 `MethodInfo.Invoke + object[]`。
  - `RadarModule.GetRanges`：零件 ID → 雷达规格缓存 + 未命中集合（注意 `RadarSpec` 是结构体，`ResolveSpec` 用 `out` 而不是 `null`）。
  - `PartIndex.IdStr`：`ConditionalWeakTable<PartAttribute,string>` 按实例缓存 ID 串；`CommLinks.CountWingmanParts` 按船缓存 2s。
  - `CspHooks`：删掉给 1..8 注册的 8 个「只计数」空回调（`NaSApi.Hooks.Fire` 每次 `new object[1] + DynamicInvoke`，`Ship_Manager.Update` 每船每帧白付）。
  - `InfoChainHud`：文字从 IMGUI 改 **uGUI `Text`**（`Font.CreateDynamicFontFromOSFont("Microsoft YaHei",13)` + `Shadow`，`CanvasScaler` 1920×1080 参考分辨率），0.2s 节流，位置/样式与旧版一致；uGUI 不可用时自动回退 IMGUI。
- 待做清单（详见 `_work\audit\综合评估.md` §3）：Vision 三遍扫描合一（单次 16~27ms → <8ms）、`AircraftRtsPatches.cs:74`/`WingmanPatches.cs:270` 的每帧反射、游戏本体零风险热点（`Camera_Follow.cs:32` 每帧 `Debug.Log`、`UI_Radar.cs:88/93` 每帧两次 `FindObjectOfType`）、渲染侧 `PlanarReflection.cs:203/332` 每帧整趟重渲染。
- 版本：插件 `V0.21-nevsis(28)` / `Suite.Version = 0.21.28`；启动器保持 `V0.8-nevsis(8)`。

## 第九十五节　v1.0 发行：画质优先 + 主线程释放 + 功能完备校验（m00727）

- 需求原文（m00727）：「不是极限压缩画质,相反要提高他…让画面能够充分地调用gpu进行精致的渲染而不是堆在主线程里占用性能…有很多游戏原本的功能也是可以写新执行方式分配到额外线程…我需要功能完备,以及你校验一下是否存在一些可能的错误,这将会是第一个发行版v1.0」。
- 方向：v0.21 是把主线程让给物理；v1.0 改为**把省下的预算换回画质**（更高反射分辨率、纹理流、去重叠加），并把能安全并行的活挪出主线程，同时按 `_work\audit_v1\features.md` 的 P0 清单修缺陷。

### 渲染：更精致，而不是更低

| 项目 | v0.21 | v1.0 | 说明 |
| --- | --- | --- | --- |
| 海面平面反射分辨率 | HALF | **FULL**（船坞保持） | `AdvanceOcean.PlanarReflection.reflectionResolution`，由 `RenderQualityBoost.ApplyReflection` 写入 |
| 纹理流 | 无 | `streamingMipmapsActive` + 预算 = 显存 × 0.5（1~8GB）+ `maxQueuedFrames=2` | `ApplyTextureStreaming`，减少一次性纹理峰值 |
| 后处理 AO | PPS AO + Amplify AO 双重 | **只留 Amplify AO** | 原版 `Game.AOQuality` 已经开 AO，再叠一层只是白烧 GPU |
| 抗锯齿 | FXAA + 8×MSAA 叠加 | MSAA>1 时关 PPS FXAA | 避免两套 AA 互相抵消 |
| 海面反射/天空更新 | 每帧 | 默认每 2 帧（`render.reflectionEvery`/`render.skyEvery`，1~6 可调） | `Modules\Perf\RenderCadence.cs` + 两个 Harmony Prefix；每 30 秒打 `[渲染节奏]` |
| 波谱回读 | GPU 波谱 + 关回读 | **CPU 波谱 + 浮力正确** | 见下节「波谱与浮力」 |

### 线程：新增 `Core\AsyncWork.cs`

- `AsyncWork.Run(tag, work, onDone)` / `Post(tag, work)`：`Task.Run` 跑纯计算，完成回调回主线程（每帧最多 8 个）；由 `perf.mt` 开关控制，关掉则同步执行；异常记 `[后台] … 失败`，不吞。
- 纪律写在类注释里：**线程里禁止碰 Transform/Rigidbody/Renderer/Material/Texture/GameObject/SceneManager**，只允许纯数据计算（读档解析、模型导出、XML 解析这类用户触发任务）。
- 审计结论（`_work\audit_v1\threads.md`，500 行）：游戏本体全仓库只有 2 处 `Task.Run`（`SettingNew_Manager.cs:1354`、`SkipLogo.cs:13`），战斗循环里真正的浪费是**重复计算**而不是缺线程——`Ship_Manager.cs:1371-1379`/`:1391` 每帧对同一采样点查两次波高、`Camera_Follow.cs:32` 每帧 `Debug.Log`、`UI_OthershipInfo.cs:137-144` 每船每帧格式化。`Ocean.QueryWaves` 的 `m_query` 非线程安全，浮力只能「主线程取快照 → 后台算 → 主线程 AddForce」，因此本轮没有强行把浮力搬出主线程。
- `CameraFollowLogPatch`：Transpiler 把 `box Vector3 + call Debug.Log` 就地改成 `pop`（注意：第一版直接 `RemoveRange` 触发 `HarmonyException: IL Compile Error`，因为被删的指令是分支目标）。

### 波谱与浮力：一个长期潜伏的重缺陷

- 现场核对 `AdvanceOcean\WaveSpectrum.QueryWaves` 的条件：`(!disableReadBack || !displacementBuffer.IsGPU)` 才查询；而 `world.txt` 此前是 `waveGpu=true + waveDisableReadBack=true` → **浮力/波高查询恒返回 0，船不随浪起伏**（v0.20 之前就有，属长期缺陷）。
- 把回读打开（`waveDisableReadBack=false`）后实测**整帧卡在等 GPU**：`[帧分解] 3.4 fps 296.1ms = Fixed 15.9 + Update 100.2 + Late 1.7 + 渲染/其它 173.8`，不可接受。
- v1.0 定案：`global.waveGpu=false` + `waveFourierSize=LOW_32_CPU` + `waveDisableReadBack=true`。CPU 波谱走解析查询，浮力正确、无需每帧 GPU 同步；`[AirPlus] 海面波谱 …` 日志会记录实际档位。
- 另有 `SettingNew_Manager.ApplySettings`（`SettingNew_Manager.cs:547-563`）会把 `fourierSize` 写回 `*_CPU` 的静默覆盖问题，v1.0 加 `WaveSpectrumApplySettingsPatch`（Postfix 重新切回插件配置的档位），日志「[AirPlus] 设置已应用：海面波谱重新切回 …」。

### 功能完备：按 `features.md` 修的 P0

1. **三波段真正分级**（`Modules\Radar\Vision.cs`）：`BandOf(target)` 返回 0=X/可见光（≤`rangeX`，可锁定 + 剪影 + 显示航速）、1=S（≤`rangeS`，只显示 UI、不可锁定）、2=米波（≤`rangeMeter`，只显示尺寸）、-1=未探测。距离用 `Game.DISTANCE_RATIO` 换算，三档取 `RadarModule.PlayerBandRanges`，未配置时按对海距离 ×1.6/1.0/0.55。
2. **S 波段禁止锁定**（`NativeGatePatch.cs`）：`LockShipGatePatch` 先判 `Vision.BandLockNeedsX && Vision.BandOf(ship) != 0` → 返回 false 并每 10 秒记一条 `[雷达] 锁定被拒：… 需要 X 波段/可见光`；`TickLockGatePatch` 对已锁定目标实时复查，飘出 X 波段自动 `UnlockShip()`。开关 `radar.txt` 的 `bandLockNeedsX`。
3. **米波段不显示原生 UI**：`Vision.ApplyPlayerContacts` 中 `BandOf(ship)==2` 时清掉 `spotted`，米波目标不再显示名称/血量/敌我（剪影同理）。
4. **HUD 波段映射修正**（`InfoChainHud.cs`）：fa18 `RadarBand` 实际是 Long=0/Medium=1/Short=2，旧代码按 2=米波/0=X 写反了；现在先用 `Vision.BandOf` 重判，退回原生值时 `native 0 → 米波`、`native 2 → X`。
5. **干扰弹不再显示 `6/0`**：`_lastChaffCap/_lastChaffLeft` 记住上次有效容量，容量为 0 时沿用上次值。
6. **没有 fa18 也能看信息链**：不再整块隐藏，标题降级为「信息链 · 雷达」，只显示三波段/火控/通信，数据链与接触行省略。
7. **通信通道不再双计**：占用 = 僚机舰数 + `player.squadronList.Count`，手动接管的通道从僚机里扣除而不是两份都加。
8. **`radars.txt` 带上三字段**：`editor.ps1` 生成 `rangeMeter = 对海 km×1000×1.6`、`rangeS = ×1.0`、`rangeX = ×0.55`。
9. **ReShade 6.8.0 Addon 从官网取**：`ReShadeSetup.DownloadSetup` 用 `WebClient` 拉 `https://reshade.me/downloads/ReShade_Setup_6.8.0_Addon.exe`（<1MB 视为失败并删除），`Install()` 找不到本地 Setup 时自动调用；光影页新增「从官网下载 6.8.0 Addon」按钮。
10. **版本统一 V1.0**：插件 `V1.0-nevsis(29)` / `Suite.Version = "1.0.29"`；启动器 `V1.0-nevsis(9)`；9 个 `mod.info` 全部 `version = 1.0`；README 声明与附录 A 同步。

### 实测（Nanchang vs CVN-81，1920×1080，同机同场景）

| 版本 | 波谱 | 浮力 | 帧率 | 帧时间 | 分解 |
| --- | --- | --- | --- | --- | --- |
| v0.21 | GPU 64 + 关回读 | 失效（恒 0） | 47.2~49.9 fps | 20.4~21.2 ms | Fixed 8.6 + Update 7.6 + Late 1.4 + 渲染 4.7 |
| v1.0（GPU 回读试验） | GPU 64 + 开回读 | 正确 | **3.4 fps** | 296 ms | Fixed 15.9 + Update 100.2 + 渲染 173.8（等 GPU） |
| **v1.0（发行）** | **CPU 32 + 关回读** | **正确** | **43.4~44.4 fps** | **22.6~23.0 ms** | Fixed 8.6 + Update 8.0~8.1 + Late 1.4 + 渲染 5.4~5.9 |

主菜单：`112.7 fps / 8.9 ms`（Fixed 1.0 + Update 3.0 + Late 0.2 + 渲染 4.6）。用 5% 左右的帧时间换回「船真的随浪起伏 + FULL 反射 + 纹理流」，符合「画质优先」的取向；想要更高帧率可把 `world.txt` 的 `physics.fixedHz` 调到 30，或把 `render.reflectionEvery` 调大。

- 冒烟：`[版本] V1.0-nevsis(29)`、`补丁类成功 112/126 个，失败 0、按功能开关跳过 14`、`已挂钩方法 100`、`[接口] 6 个访问器`、`[钩子] 启动器进入点钩子已就绪`、`加载完成 10/10`；日志无异常，仅剩用户没装的第三方 mod 零件警告（`LoadPart 失败 … 读档流程会把这架飞机静默丢弃`，与本插件无关）。
## 第九十六节　授权声明 · 信息链标题 · 夜里压暗（m00727 后续）

- 版号**保持不变**：插件仍是 `V1.0-nevsis(29)`、`Suite.Version = "1.0.29"`、启动器 `V1.0-nevsis(9)`；本节只改内容，不换号。

### 授权声明（插件 + 声明 + 启动器三处）

- 发行声明表格新增「授权」行（见文首），明确：
  - fa18 演示 mod（`fa18final.namod`、`fa18finalconfig.xml`、配套 `Fa18Lock.dll` 隔离加载器）**经原作者授权**在本套件中集成、改造、随包分发；版权仍归原作者，本套件只做兼容层与运行时适配。
  - NavalArt 游戏本体及资源版权归 RZEntertainment / 原作者；本套件不含、不分发游戏程序集。
  - ReShade 安装器改为启动器从官网下载，不再随包分发。
- 插件启动日志新增两行 `[声明] …`（`navalsuite\Bootstrap\Plugin.cs` 的 `Awake`，在 `Suite.Harmony` 初始化之后），实机可见：
  `[声明] fa18 演示 mod（…）经原作者授权在本套件中集成、改造并随包分发；原始作品版权仍归原作者。`
  `[声明] NavalArt 游戏本体及其资源版权归 RZEntertainment / 原作者所有；本套件不含、不分发游戏程序集…`
- 启动器「声明」页（`nasfoundation\launcher\NaSLauncher.cs` 的 `BuildAboutTab`）同步加了「第三方授权与致谢」段落。

### 信息链标题

- `navalsuite\Modules\AirPlus\InfoChainHud.cs:264` 的标题从 `信息链 · FA18` / `信息链 · 雷达` 收敛为单一 `信息链`（不再按数据源加后缀）。

### 夜里的亮度与舰船阴影

先读游戏代码，确认夜里到底由谁决定亮度（`ilspy_new\TOD_Sky.cs`）：

| 位置 | 逻辑 |
| --- | --- |
| `TOD_Sky.cs:1159` | `IsNight=false` 时 `shadowStrength = Day.ShadowStrength; intensity = Lerp(0, Day.LightIntensity, SunVisibility)` |
| `TOD_Sky.cs:1167-1169` | `IsNight=true` 时 `shadowStrength = Night.ShadowStrength; intensity = Lerp(0f, Night.LightIntensity, MoonVisibility)` —— 夜里唯一方向光是月亮 |
| `TOD_Sky.cs:226/354` | 环境光强度 = `Lerp(Night.AmbientMultiplier, Day.AmbientMultiplier, LerpValue)` |
| `TOD_Sky.cs:393` | 反射强度 = `Lerp(Night.ReflectionMultiplier, Day.ReflectionMultiplier, LerpValue)` |
| `TOD_Sky.UpdateAmbient()` | 把 AmbientColor 写进 `RenderSettings`，所以补丁在 Postfix 里再乘系数 |
| `TOD_LightAtNight.cs:14` | 夜间灯光组按 `IsNight` 开关，属于“灯”不是环境光，本插件不动它 |

- 最终方案（第三版，按 m01877「不是舰船本身更暗，是背景的天和海更暗」）：**舰船照明维持 0.22 环境光，天空与海面单独压暗**。
  - **环境光：写死 `NightDimmer.Factor = 0.22`（不开放配置）**，夜间环境光/天空/赤道/地面/ambientIntensity 统一乘它；这是“舰船够暗”的基准，不再随背景一起调。
  - **背景：写死 `NightDimmer.SkyScale = 0.32`（不开放配置）**，只压“背景”，三个补丁各管一层：
    1. `[HarmonyPatch(typeof(TOD_Sky), "UpdateAmbient")]` Postfix：环境光五路 ×`Factor`、`RenderSettings.reflectionIntensity ×0.35`（原方案保留）。
    2. `[HarmonyPatch(typeof(TOD_Sky), "UpdateFog")]` Postfix：`RenderSettings.fogColor ×SkyScale`，压掉远景色带。
    3. `[HarmonyPatch(typeof(TOD_Sky), "UpdateShaderProperties")]` Postfix：天穹八条全局色（`TOD_MoonSkyColor`、`TOD_SunSkyColor`、`TOD_MoonCloudColor`、`TOD_SunCloudColor`、`TOD_ZenithColor`、`TOD_AmbientColor`、`TOD_GroundColor`、`TOD_FogColor`）各 ×`SkyScale` 后重写 `Shader.SetGlobal*`。
    4. `[HarmonyPatch(typeof(AdvanceOcean.Ocean), "Update")]` Postfix：`Ceto_DefaultSkyColor`、`Ceto_SpecularIntensity` ×`SkyScale`，海面反射的天空色一起变暗。
  - 为什么舰船不被连带压暗：船体材质走 Unity 环境光与月亮方向光，不读上面那批 `TOD_*` 全局色；`UpdateAmbient` 只乘环境光（0.22，可辨识），所以“天/海更暗、舰船亮度不变”。
  - 另外两个可选系数保留：`general.nightLightScale`（默认 **0.60**，乘 `Night.LightIntensity` 原值）、`general.nightShadowStrength`（默认 **0.55**）、`general.nightReflection`（默认 **0.35**）。
- 生效条件不变：只在**战斗里的夜晚**（`RunTime_Manager.instance.ships.Count > 0` 且 `TOD_Sky.IsNight`）生效，船坞/菜单/画廊保持原版；日志打一行
  `[夜景] 战斗夜景已生效：夜环境光 0.22 倍（写死，不开放配置）、背景压暗 ×0.32（大气亮度 1.00 → 0.32，雾色同步；天与海变暗，舰船照明不变）、月光直射 ×0.60（0.300）、月光阴影 0.55、夜间反射 ×0.35…`
- 实测对比（1920×1080，21:45，同一条 Nanchang vs CVN-81 快速战斗，`_work\imgstat.py` 采样均值）：
  | 方案 | 天空 | 海面 | 舰船 |
  | --- | --- | --- | --- |
  | 只压环境光 0.11（旧版，`night_half2.png`） | 97.8 / 121.3 / 148.5 | 35.1 / 51.3 / 65.6 | 15.4 / 19.1 / 24.4 |
  | 环境光 0.22 + 大气亮度 0.42（`night_bg2.png`） | 83.8 / 104.5 / 129.5 | 27.5 / 43.7 / 55.8 | 13.5 / 17.7 / 23.6 |
  | **环境光 0.22 + 背景 0.42（`night_bg3.png`）** | 70.1 / 85.0 / 105.2 | 20.9 / 38.4 / 46.0 | 19.2 / 23.2 / 28.1 |
  | **环境光 0.22 + 背景 0.32（`night_bg5.png`，当前）** | 56.5 / 67.2 / 82.4 | 15.1 / 31.3 / 35.9 | 17.3 / 20.6 / 25.5 |
  → 相对 0.11 旧版：天 −42%、海 −57%，舰船反而更亮（19.2/23.2/28.1），达到「背景更暗、舰船不发黑」的目标；帧率 45.0~47.1 fps / 21.2~22.5 ms，与改前一致（补丁都是每帧几次 `SetGlobal*`）。只改插件侧行为、不换版号；F5 可重读配置立即生效。
## 附录 B · V1.0-nevsis(30)（2026-11-27）

本版重点：**AAM 多目标齐射** + **随包三份文本**。

- AAM 多目标齐射：fa18 原生 PartAircraftAamRunner.Update 每波只发一枚并轮询 TargetCursor；
  新增 
avalsuite\Modules\AirPlus\AamSalvo.cs，在同一波次向最多 3 个不同目标各发 1 枚
  （am.salvoTargets / salvoRounds / salvoMinMeters / salvoMaxAngle / salvoInterval 可配），
  发完用 SetAamNextWave 抑制 fa18 同波补发；弹药仍从中队状态扣除。
  实机验证需玩家舰带 AAM 飞机的航空队（本轮由用户自测）。
- 随包文本：README.md（基于什么工具 / 安装 / 版本规则）、严正声明.md（修改了什么 / 开放了什么 /
  引用了什么 / 统一格式 / 免责）、功能介绍.md（新增功能详解，游戏 1.6 自带的不重复）；
  完整开发史移到包内 docs\完整开发记录.md。源文件在 <旧项目根>\release\。
- 版本：插件 V1.0-nevsis(30) / Suite.Version = "1.0.30"；启动器 V1.0-nevsis(10)。
- 编译与冒烟：8 个程序集 716,288 B；补丁类成功 115/129（失败 0、跳过 14）、已挂钩方法 103、
  [AAM] 已接上 fa18 空空导弹发射器（多目标齐射可用）、加载完成 10/10。
- 发行物：测试包 679,049 B 9D7674594EC23A048F93F85C72FB0247705E49357604568CBCBB827065785CD7；
  套件 1,277,650 B C1E2A5CA87935BDFDA366FE38B93AEBF2BC3A490F10FE2C07B4F00357FC721AC；
  启动器 zip 45,887 B 30C5FC57289E25CD6C7F86F0F17385161967B3761CA4F4D26C31DC0BE89EA244。
- 演练：<旧项目根>\dist\_drill_30，install.ps1 exit=0、plugins=10、configs=19、Assembly-CSharp 未改动。

---

## 附录 C · V1.0-nevsis(31)（删除废弃克隆机 + 重导出零件）

- 用户反馈：3001~3004 是弹药解耦之前的「配置表克隆机」，已经不需要它们来提供额外弹药挂载，应当删除。
- 代码：
  - 
avalsuite\Modules\AirPlus\AirPlusModule.cs 的 SeedAircraft() 删除 3001/3002/3003 的 Aircraft.SetDefault(...)
    默认播种，改注释说明「克隆机机制保留给自定义 ID（写 <新ID>.cloneFrom 并把 global.enableClonedAircraft 设 1）」；
    enableClonedAircraft 说明与 cloneText 日志同步为「3001~3004 已废弃，弹药改用 ammo.txt」。
  - 
avalsuite\Core\Tables.cs 的 aircraft 文档示例把 3003/3004 换成占位 3100（共 5 处），避免误导。
  - 保留：AircraftCloneService.cs 机制、PartDefaults.PluginMaxId = 3004、ExtraSave.cs 的 2992~3004 兼容范围。
- 配置：游戏目录 ircraft.txt 删除全部 3001..3004 行（48 行，原文件备份为 ircraft.txt.bak_<时间戳>），
  在 global.enableClonedAircraft 前加两行「已废弃 / 自定义克隆机用法」说明；删除后 159 行，重启未被重新播种。
- 版本：插件 V1.0-nevsis(31) / Suite.Version = "1.0.31"；启动器仍 V1.0-nevsis(10)；mod.info 仍 ersion = 1.0。
- 编译与冒烟：8 个程序集 714,752 B；[AirPlus] 已加载，克隆机型 已关闭（…3001~3004 克隆机已废弃，弹药改用 ammo.txt）、
  [版本] V1.0-nevsis(31)、补丁类成功 115/129（失败 0、跳过 14）、已挂钩方法 103、[AAM] 多目标齐射可用。
- 导出工具：<旧项目根>\tools\export_parts_tables.ps1 判定规则改为「0..1578 原版 / 2992..3000 插件生成 / 其余 MOD」，
  3001~3004 记为已废弃历史克隆机；插件生成 0 时报告写「当前配置里没有插件生成零件」。
- 重新导出：<旧项目根>\dist\零件与配置导出_V1.0-nevsis(31).zip（53,670 B），207 个零件（原版 207 / 插件 0）、
  16 个配置表、1285 行逐零件明细；ID 引用清理 3 处（ai.txt 940019,940023 ×2、missiles.txt 422452545,472014249）；复检 MOD 残留 0。
- 注释保留（用户要求「解释字段的注释必须保留」）：
  - `aircraft.txt` 的「配置表克隆机」段改成文档块：说明 3001~3004 为何废弃、机制如何给自定义 ID 用，
    并给出 20 行 `# 3100.*` 注释示例（cloneFrom / visualId / name / aircraftType / basePartId /
    hideCloneRenderers / hideFromInventory / 各性能字段 / 挂点弹药），字段含义全部保留在注释里。
  - `navalsuite\Core\Tables.cs` 的 aircraft 模板同步补上同一段注释示例，新装用户第一次生成配置就有。
  - `radars.txt` 补齐三波段字段与说明：末尾新增「三波段探测距离」说明块（米波只测长宽高 / S 波段只给 UI 不可锁 /
    X 波段可锁+剪影+航速），并按 rangeAS 为 11 个雷达条目写出显式 `rangeMeter / rangeS / rangeX`（×1.6 / ×1.0 / ×0.55）。
  - 导出包 `配置表\` 与游戏目录逐字节一致：radars.txt 79 行注释、aircraft.txt 160 行注释、weapons.txt 40 行注释均保留。
- 演练：<旧项目根>\dist\_drill_31，install.ps1 exit=0、plugins=10、configs=19、Assembly-CSharp 未改动。

## 附录 D · V1.0-nevsis(32)（配置数据落包）

- 本轮只改数据、不改代码逻辑：用户自行填写的 weapons.txt（86 个零件 ID、340 行、459 行含注释）与 adars.txt（16 个零件 ID、66 行、157 行含注释，含 ole/rangeAA/rangeAS/rangeMeter/rangeS/rangeX）随测试包 config-example\NavalSuite\ 一起分发，装完即是你调好的数值。
- 版本号 V1.0-nevsis(32) / Suite.Version = "1.0.32"；8 个程序集重新编译 716,288 B（Core 144,384 / Radar 43,520 / Weapons 32,768 / Air 240,128 / Builder 111,104 / Perf 43,520 / Tactics 50,688 / 入口 50,176），启动器保持 V1.0-nevsis(10)。
- 数据校验（_work\validate_cfg.ps1）：weapons 模组 ID 0 / 未知 ID 0 / 重复键 0 / 无法解析行 0；radars 模组 ID 0 / 未知 ID 0（1204、1208 为原版雷达模块，不在测距仪清单里但 ID 合法）/ 重复键 0；ole 为 AA/AS/BOTH 字符串属正常。
- 打包与演练：测试包 681,969 B、套件 1,277,403 B、启动器 V1.0-nevsis(10) 57,035 B；_drill_32 演练 exit=0、plugins=10、configs=19、Assembly-CSharp 未改动、安装后 weapons.txt 459 行 / adars.txt 157 行。
- 注：本轮未启动游戏做冒烟（用户要求不启动），版本号与配置解析以编译期与离线校验为准。