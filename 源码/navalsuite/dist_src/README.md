# Naval Suite —— 插件整合体

把原来 4 个功能重叠的插件（NavalMissileTweaks / NavalWeaponOverrides / NavalWingmanCommander / NavalArtPlus）
合并成一个插件，所有写死的数值和零件 ID 全部搬到人可读的配置表里。

- **DLL**：`<开发工作区>\navalsuite\out\NavalSuite.dll` → 复制到 `<旧项目根>\BepInEx\plugins\`
- **配置表目录**：`<旧项目根>\BepInEx\config\NavalSuite\`
- **游戏内热重载**：F5（改完表不用重启）
- **表编辑器**：`<旧项目根>\配置表编辑器.cmd`（Windows Forms，双击即可；源码在 `navalsuite\editor.ps1`，也可用任意文本编辑器直接改表）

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
