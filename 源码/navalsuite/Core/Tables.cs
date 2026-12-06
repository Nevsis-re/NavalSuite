using System;
using System.Collections.Generic;
using System.IO;

namespace NavalSuite
{
    /// <summary>
    /// 全部配置表的集中入口。表在首次 Get 时从 BepInEx\config\NavalSuite\&lt;名字&gt;.txt 载入，
    /// 文件不存在则按内置说明生成一份带注释的模板（不会覆盖已有文件）。
    /// </summary>
    public static class Tables
    {
        /// <summary>零件配置表名。</summary>
        public const string Parts = "parts";
        /// <summary>导弹配置表名。</summary>
        public const string Missiles = "missiles";
        /// <summary>武器配置表名。</summary>
        public const string Weapons = "weapons";
        /// <summary>雷达配置表名。</summary>
        public const string Radars = "radars";
        /// <summary>AI 配置表名。</summary>
        public const string Ai = "ai";
        /// <summary>飞机配置表名。</summary>
        public const string Aircraft = "aircraft";
        /// <summary>技能配置表名。</summary>
        public const string Perks = "perks";
        /// <summary>隐藏配置表名。</summary>
        public const string Hidden = "hidden";
        /// <summary>世界配置表名。</summary>
        public const string World = "world";
        /// <summary>弹药配置表名。</summary>
        public const string Ammo = "ammo";
        /// <summary>挂载配置表名。</summary>
        public const string Loadouts = "loadouts";
        /// <summary>干扰弹配置表名。</summary>
        public const string Chaff = "chaff";
        /// <summary>数据链配置表名。</summary>
        public const string Datalink = "datalink";
        /// <summary>功能开关配置表名。</summary>
        public const string Features = "features";

        /// <summary>配置表所在目录。</summary>
        public static string Dir;

        private static readonly Dictionary<string, CfgTable> _tables =
            new Dictionary<string, CfgTable>(StringComparer.OrdinalIgnoreCase);

        /// <summary>初始化目录并预载全部配置表。</summary>
        public static void Init(string dir)
        {
            Dir = dir;
            _tables.Clear();
            string[] all = { Parts, Missiles, Weapons, Radars, Ai, Aircraft, Perks, Hidden, World, Ammo, Loadouts, Chaff, Datalink, Features };
            for (int i = 0; i < all.Length; i++) Get(all[i]);
        }

        /// <summary>获取指定配置表，不存在时创建并写入表头。</summary>
        public static CfgTable Get(string name)
        {
            CfgTable t;
            if (_tables.TryGetValue(name, out t)) return t;

            string path = Path.Combine(Dir, name + ".txt");
            bool isNew = !File.Exists(path);
            t = new CfgTable(name, path);
            _tables[name] = t;

            string header = Header(name);
            if (isNew)
            {
                if (!string.IsNullOrEmpty(header)) t.AppendRaw(header);
                try { t.Save(); }
                catch (Exception ex) { Suite.Log.LogWarning("[NavalSuite] 生成表失败 " + path + ": " + ex.Message); }
            }
            t.Reload();

            // 迁移过来的旧表（没有说明头）在这里自动补一段说明，方便直接照着改
            if (!isNew && !string.IsNullOrEmpty(header) && !t.HasDocHeader())
            {
                t.PrependRaw(header);
                try { t.Save(); }
                catch (Exception ex) { Suite.Log.LogWarning("[NavalSuite] 补说明头失败 " + path + ": " + ex.Message); }
            }
            return t;
        }

        /// <summary>重新载入所有已打开的配置表。</summary>
        public static void ReloadAll()
        {
            foreach (var kv in _tables) kv.Value.Reload();
        }

        // ---------------- 各表的说明头（首次生成时写入文件顶部） ----------------

        private static string Header(string name)
        {
            switch (name)
            {
                case Parts: return
@"# ============================================================
# parts.txt —— 零件基础数据覆盖
# ------------------------------------------------------------
# 写法：零件ID.字段 = 值
#   零件ID 就是游戏里的零件 ID（原版数字 ID，或你自制 MOD 零件的 ID）
#   一行一个字段，可只写想改的字段，其余保持原版
#   行尾 # 后面是注释；以 # 或 // 开头的整行是注释
#
# 可用字段：
#   armor        装甲厚度
#   density      密度
#   volume       体积
#   cubeClass    方块类别（枚举名，例如 Armor / Deck / Hull）
#   weaponType   武器类型（枚举名）
#   year         年代
#   nation       国家
#   hidden       是否在库存里隐藏  1/0
#   name         零件显示名（会覆盖本地化名）
#
# 示例：
#   250.armor = 120
#   250.hidden = 1
#   940019.name = 齐射火控雷达
# ============================================================
";

                case Missiles: return
@"# ============================================================
# missiles.txt —— 导弹机制参数（不是数值覆盖，数值在 weapons.txt）
# ------------------------------------------------------------
# 写法：global.字段 = 值
#   salvoFire             1/0  整架齐射：点一次发射整根发射架的所有管（防空弹除外）
#   rateLimit             1/0  限制同一艘船同时飞行的齐射轮次
#   requireFireControl    1/0  没有火控雷达时是否禁止齐射（0 = 允许，最少 1 轮）
#   fireControlRadarIds   火控雷达零件ID，逗号分隔。留空 = 不限制轮次
#                               例：422452545,306,278,282,279,472014249
#   roundTimeout          一轮齐射最多算多少秒（默认 90）
#   dynamicInterception   1/0  拦截率随目标速度衰减（三阶）
#   speedPenaltyBase      速度基准 m/s（默认 340 = 1 马赫）
#   minInterceptionRate   衰减后的拦截率下限（%）
#   antiFlyObjectInterval 防空拦截扫描间隔（秒），原版 1.0
#   selfHitIgnore         1/0  导弹不打自己的发射平台
#
# 示例：
#   global.salvoFire = 1
#   global.fireControlRadarIds = 940019,940023
# ============================================================
";

                case Weapons: return
@"# ============================================================
# weapons.txt —— 武器数值覆盖（导弹发射架 / 舰炮 / 鱼雷 / 深水炸弹）
# ------------------------------------------------------------
# 写法：零件ID.字段 = 值
#   零件ID 是零件 ID；也支持“配置 ID 是 GameObject 名字子串”的宽松匹配
#   （游戏里名字常是 13433415(Clone)，写 13433415 即可）
#   优先级：精确匹配 > 最长子串匹配
#
# 【导弹发射架】
#   missleMaxSpeed     导弹最大速度
#   missleJetSpeed     出管初速
#   missleAcceleration 加速度
#   missileMaxRange    最大射程
#   maxGForce          最大过载
#   interceptionRate   拦截率（防空弹）
#   damage             伤害
#   explosionRadius    爆炸半径
#   boosterSpiltTime   助推器分离时间
#   startManeuverTime  开始机动时间
#   animTime           发射前旋转动画时长（负值 = 完全不旋转）
#   animYaw/animPitch/animRoll  旋转终点角（度）
#   minRange           最小射程（米），比这更近的目标不允许发射；0/不写 = 不限制
#   tubeReloadTime     单管装填时间（秒）；不写 = 原版
#   shotsPerLoad       打几发之后才需要装填；不写/1 = 一发一装填
#   随动瞄准（发射架）：
#   aimRotate       1/0 有目标时是否持续转向目标；默认「本来就会转的发射架（有 animTarget）自动开」
#   aimYawSpeed     水平转速（度/秒），默认 20
#   aimYawLimit     水平最大偏转（度，±），默认 60
#   aimPitch        1/0 是否带俯仰（防空发射架一般填 1），默认 0
#   aimPitchSpeed   俯仰转速（度/秒），默认 15
#   aimPitchMin/Max 俯仰上下限（度），默认 -5 / 45
#   aimReturn       1/0 没目标时是否转回原位，默认 1
#
# 【舰炮】
#   bulletSpeed maxRange heDamage apDamage spreadX spreadY
#   reloadTime traverseSpeed verticleTraverse aaSpread aaDamage caliber
#
# 【鱼雷】
#   torpedoSpeed maxRange damage loadTime caliber
#   cruiseHeight       定深：0 = 贴着水面，负数 = 水面下（原版 -2）
#
# 【深水炸弹】
#   EngineMuzzleSpeed MaxRange Damage ReloadTime
#
# 示例：
#   13433415.missileMaxRange = 35
#   930.reloadTime = 3.5
#   932.animTime = -1
# ============================================================
";

                case Radars: return
@"# ============================================================
# radars.txt —— 雷达 / 侦察探测距离（视野）
# ------------------------------------------------------------
# 原版没有“雷达探测距离”机制（Part_RangeFinder 是空壳），这张表由本插件实现。
#
# ★ 语义：雷达范围 = 能不能【看到】，不是能不能【打到】。
#   没被发现的敌船不会显示在雷达小地图上，敌方 AI 也不会把它当目标；
#   武器射程不受影响（想恢复“看到才能打到”就写 global.limitWeaponRange = 1）。
#
# 写法：零件ID.字段 = 值
#   role        雷达类型：AA（对空）/ AS（对海）/ BOTH（对空对海）
#   rangeAA     对空探测距离（米）
#   rangeAS     对海探测距离（米）
#
# m24256 三波段探测距离（米；不填就跟随 rangeAS）：
#   rangeMeter  米波距离：只测得出“这里有船 + 船体长宽高”，不区分敌我
#   rangeS      S 波段距离：能出舰船 UI（名称/血量/敌我），但不能锁定、不显示剪影
#   rangeX      X 波段 / 可见光距离：UI + 敌我 + 剪影 + 可锁定 + 显示对方当前速度
#   例：940019.rangeAS = 45000
#       940019.rangeMeter = 60000    # 米波看得最远，但只知道尺寸
#       940019.rangeS = 45000
#       940019.rangeX = 30000        # 可见光最近，但能锁定
#
# global.*（全局开关与兜底）
#   global.visionEnabled        1=开启可见性系统（默认），0=原版全图可见
#   global.visionAffectsUI      1=没被发现的敌船不出现在小地图上（默认）
#   global.visionAffectsAI      1=AI 只打己方看得到的船（默认）；舰船 AI、攻击机、战斗机都遵守
#   global.visionAffectsLock    1=没被发现的敌舰/机群不能被锁定（默认）；0=照旧能锁远处目标
#   （头顶血条、屏幕边缘红点、船体模型也都按同一套视野隐藏，所以这个开关是「看不见就真的看不见」）
#                               敌方飞机同理：看不见你的编队就不会来拦你
#   global.bareVisionMeters     裸眼视野（米，默认 10000）：没配雷达也没侦察机的船按这个看；0=不限制
#   global.role / rangeAA / rangeAS   没装任何雷达时的兜底（0 = 交给裸眼视野）
#   global.aircraftVisionCapMeters    飞机提供视野的上限，默认 20000（20km）
#   global.limitWeaponRange     1=把视野同时当成武器射程上限（旧行为），默认 0
#
# 飞机（中队级，本身就是一台会飞的传感器）：
#   squadron.<机种>.visionMeters    该机种提供的视野（米，0=不提供；超过上限自动收到 20km）
#   squadron.<机种>.attackRadiusMul     仅改“交战半径”倍率（1=原版）
#   squadron.<机种>.attackRadiusMeters  仅改“交战半径”绝对值（米）
#   机种名 = Aircraft_Rts.AircraftType 枚举名，大小写不敏感：
#   Fighter / Bomber / DiveBomber / TorpedoBomber / Reconnaissance …
#
# 示例：
#   306.role = BOTH
#   306.rangeAA = 60000          # 60km 发现空中目标
#   306.rangeAS = 40000          # 40km 发现海面目标
#   global.bareVisionMeters = 8000
#   squadron.Reconnaissance.visionMeters = 30000     # 侦察机飞到哪，全队就多看到 30km
#   squadron.Fighter.visionMeters = 5000             # 战斗机也能给 5km 视野
# ============================================================
";

                case Ai: return
@"# ============================================================
# ai.txt —— AI 控制与僚机
# ------------------------------------------------------------
# 一套配置分成两部分：
#   ① global.*  全局参数（编队距离、油门档位、面板按键……）
#   ② group.<组名>.*  接管组：按零件把友军 AI 分组，逐项决定接管哪些行为
#
# ---- global.* ----
#   wingmanPartIds          额外的僚机识别零件（逗号分隔；与各组的 partIds 取并集）
#   defaultDistance         新登记僚机默认编队距离（米）
#   defaultBearing          默认编队方位角（度；0=正前，正=右舷，负=左舷）
#   panelKey                指挥面板按键（Unity KeyCode 名，如 F9）
#   rescanIntervalFrames    每隔多少帧扫描一次全场舰船（120≈2 秒）
#   arrivedRadius           距编队点小于该值算“已就位”（米）
#   throttleFullDistance    超过该距离全速（米）
#   throttleCruiseDistance  该距离到上面之间油门线性下降（米）
#   throttleStopDistance    小于该距离油门归零（米）
#   throttleCruise          近距离巡航油门（0~1）
#   throttleSlewSeconds     油门从 0 到满所需时间（秒）
#   squadronAttackRange     僚机中队离目标多近直接攻击（米）
#   squadronApproachStandoff 过远时朝目标前方多远处切入（米）
#   squadronFormationSpacing 僚机中队之间的散开间距（米）
#   formationHeight         编队点高度（米，贴海 0.5）
#   useBackgroundThreading  1=后台线程算编队点，0=主线程直接算（结果相同）
#   backgroundThreadSleepMs 后台线程每轮休眠毫秒
#   syncFormationFollow     编队跟随总开关
#   syncAAState             同步玩家防空模式
#   syncWeaponSwitches      同步反导/反机开关
#
# ---- group.<组名>.* ----
#   partIds        本组识别零件（逗号分隔）；船上命中任意一个即归入本组
#   takeAim        1=接管瞄准（炮塔强制打玩家锁定目标）0=让它自己找
#   takeMissile    1=接管导弹（锁定同步 + 禁止自主反舰）0=导弹它自己决定
#   followFighter / followBomber / followTorpedo / followDiveBomber / followRecon
#                  1=接管对应机种的跟随攻击 0=不指挥该机种
#
# 没写进任何 group 的僚机（只靠 global.wingmanPartIds 识别）= 全部行为都接管。
#
# 示例：
#   group.default.partIds = 940019,940023
#   group.default.takeAim = 1
#   group.default.followFighter = 0
#
#   group.escort.partIds = 300000
#   group.escort.takeMissile = 0
# ============================================================
";

                case Aircraft: return
@"# ============================================================
# 飞机表（aircraft.txt）—— 飞机（五类机种，每类只列这类飞机能改的字段）
# ------------------------------------------------------------
# 五类机种：F 战斗机 / B 轰炸机 / TB 鱼雷机 / DB 俯冲轰炸机 / R 侦察机
# 整类改：  type.<机种>.<字段> = 值        例：type.f.maxSpeed 写 160
# 单个改：  <零件ID>.<字段> = 值          例：3100.maxSpeed 写 150（3100 是自定义克隆 ID）
# 优先级：  原版默认值 < type.<机种>.<字段> < <零件ID>.<字段>
# 改机种：  <零件ID>.aircraftType 写 f / b / tb / db / r
# 新建飞机：编辑器「新建条目」里选「＋按 ID 新建飞机」，会先问
#           「克隆自哪个零件」「用哪个模型」，再用克隆源的原版数据
#           把这类飞机的字段填成默认值，只改你需要改的那几行。
# ============================================================

# 【AAM 多目标齐射】aam.<字段> = 值（没装 fa18 demo 时整段不生效）
#   fa18 原版每波只让一架飞机打一枚 AAM、目标靠 TargetCursor 轮询（一波一枚、逐波换目标）。
#   打开这个开关后，同一波到点时改成「向最多 N 个互不相同的目标各发一枚」，仍走 demo 的
#   模型 / 制导 / 命中判定，弹药从中队状态里扣（HUD 与打空返航逻辑不变）。
# salvoEnabled    1=启用（默认），0=保持 fa18 原版一次一枚
# salvoTargets    一波最多打几个不同目标（1~12，默认 3）
# salvoRounds     每个目标发几枚（1~4，默认 1）
# salvoMinMeters  低于这个距离不发射（米，默认 2000），避免掠过目标
# salvoMaxAngle   机头前方多少度以内才发射（5~180，默认 60）
# salvoInterval   两波齐射的间隔秒数；0=沿用 fa18 的 aamWaveInterval

# 【F 战斗机】
#   整类改：type.f.<字段> = 值     单个零件改：<零件ID>.<字段> = 值
# maxSpeed              最大速度（m/s）
# maxHp                 最大耐久
# climbRate             爬升率（m/s）
# takeoffRun            起飞滑跑距离（米）
# capacity              载量 / 编制
# maneuverability       机动性（AI 咬尾、规避用）
# firepower             火力（AI 威胁评估用）
# normalPitch           引擎音调（默认 1）
# foldable              能否折翼（1=能，0=不能）
# takeOffWay            起飞方式：Runway / Sea / Verticle / SeaplaneCatapult / HeavyCatapult，也可写数字
# landingWay            降落方式：同上
# attackRadius          最小接战距离（米）：目标进到这个距离以内不能攻击；改大=在更远处开火
#                       （原版这个字段是引擎单位，1 单位 = 2 米，插件会自动按米换算并钳制）
# airCombatAmmo         空战弹药
# strafeWidth           扫射宽度（米）
# strafeRange           扫射距离（米）
# strafeDeployDistance  扫射开始距离（米）

# 【B 轰炸机】
#   整类改：type.b.<字段> = 值     单个零件改：<零件ID>.<字段> = 值
# maxSpeed              最大速度（m/s）
# maxHp                 最大耐久
# climbRate             爬升率（m/s）
# takeoffRun            起飞滑跑距离（米）
# capacity              载量 / 编制
# maneuverability       机动性（AI 咬尾、规避用）
# firepower             火力（AI 威胁评估用）
# normalPitch           引擎音调（默认 1）
# foldable              能否折翼（1=能，0=不能）
# takeOffWay            起飞方式：Runway / Sea / Verticle / SeaplaneCatapult / HeavyCatapult，也可写数字
# landingWay            降落方式：同上
# attackRadius          最小接战距离（米）：目标进到这个距离以内不能攻击；改大=在更远处开火
#                       （原版这个字段是引擎单位，1 单位 = 2 米，插件会自动按米换算并钳制）
# bombingErrorX         投弹横向误差（米，越小越准）
# bombingErrorY         投弹纵向误差（米，越小越准）
# bombName              炸弹名称
# bombType              炸弹类型
# bombDamage            炸弹伤害
# bombPenetration       炸弹穿甲
# bombCount             挂弹数量
# bombRadius            爆炸半径（米）
# releaseDistance       投放距离（米）：只对 global.remoteBomberIds 里的机型生效

# 【TB 鱼雷机】
#   整类改：type.tb.<字段> = 值     单个零件改：<零件ID>.<字段> = 值
# maxSpeed              最大速度（m/s）
# maxHp                 最大耐久
# climbRate             爬升率（m/s）
# takeoffRun            起飞滑跑距离（米）
# capacity              载量 / 编制
# maneuverability       机动性（AI 咬尾、规避用）
# firepower             火力（AI 威胁评估用）
# normalPitch           引擎音调（默认 1）
# foldable              能否折翼（1=能，0=不能）
# takeOffWay            起飞方式：Runway / Sea / Verticle / SeaplaneCatapult / HeavyCatapult，也可写数字
# landingWay            降落方式：同上
# attackRadius          最小接战距离（米）：目标进到这个距离以内不能攻击；改大=在更远处开火
#                       （原版这个字段是引擎单位，1 单位 = 2 米，插件会自动按米换算并钳制）
# torDeployDistance     投雷开始距离（米）
# torpedoDivision       鱼雷扇面角（度）
# torpedoName           鱼雷名称
# torpedoSpeed          鱼雷航速
# torpedoCaliber        鱼雷口径
# torpedoRange          鱼雷射程
# torpedoHeight         投雷高度（米）
# torpedoDamage         鱼雷伤害

# 【DB 俯冲轰炸机】
#   整类改：type.db.<字段> = 值     单个零件改：<零件ID>.<字段> = 值
# maxSpeed              最大速度（m/s）
# maxHp                 最大耐久
# climbRate             爬升率（m/s）
# takeoffRun            起飞滑跑距离（米）
# capacity              载量 / 编制
# maneuverability       机动性（AI 咬尾、规避用）
# firepower             火力（AI 威胁评估用）
# normalPitch           引擎音调（默认 1）
# foldable              能否折翼（1=能，0=不能）
# takeOffWay            起飞方式：Runway / Sea / Verticle / SeaplaneCatapult / HeavyCatapult，也可写数字
# landingWay            降落方式：同上
# attackRadius          最小接战距离（米）：目标进到这个距离以内不能攻击；改大=在更远处开火
#                       （原版这个字段是引擎单位，1 单位 = 2 米，插件会自动按米换算并钳制）
# bombingErrorX         投弹横向误差（米，越小越准）
# bombingErrorY         投弹纵向误差（米，越小越准）
# strafeWidth           扫射宽度（米）
# strafeRange           扫射距离（米）
# strafeDeployDistance  扫射开始距离（米）
# bombName              炸弹名称
# bombType              炸弹类型
# bombDamage            炸弹伤害
# bombPenetration       炸弹穿甲
# bombCount             挂弹数量
# bombRadius            爆炸半径（米）
# releaseDistance       投放距离（米）：只对 global.remoteBomberIds 里的机型生效

# 【R 侦察机】
#   整类改：type.r.<字段> = 值     单个零件改：<零件ID>.<字段> = 值
# maxSpeed              最大速度（m/s）
# maxHp                 最大耐久
# climbRate             爬升率（m/s）
# takeoffRun            起飞滑跑距离（米）
# capacity              载量 / 编制
# maneuverability       机动性（AI 咬尾、规避用）
# firepower             火力（AI 威胁评估用）
# normalPitch           引擎音调（默认 1）
# foldable              能否折翼（1=能，0=不能）
# takeOffWay            起飞方式：Runway / Sea / Verticle / SeaplaneCatapult / HeavyCatapult，也可写数字
# landingWay            降落方式：同上
# attackRadius          最小接战距离（米）：目标进到这个距离以内不能攻击；改大=在更远处开火
#                       （原版这个字段是引擎单位，1 单位 = 2 米，插件会自动按米换算并钳制）

# 【＋按 ID 新建飞机】
#   新建飞机选这一节：对话框上会多出「克隆源 ID」「外观模型 ID」两个输入框，
#   编辑器用克隆源的原版值铺一份模板，数值全是注释行 —— 只把要改的那几行行首 # 删掉。
#   没删 # 的字段不会写进表，插件会直接继承克隆源（省得表里堆一堆和原版一样的值）。
#   已有的克隆件也能在这改：ID 填你的克隆 ID（如 3100），删掉对应行行首 # 再改值。
# cloneFrom             从哪个原版零件复制组件（克隆源，新建时必填，例：762）
# cloneOf               同上（旧写法，插件 cloneFrom / cloneOf 两个都认）
# visualId              外观换成另一个零件的模型（可选，空 = 同 cloneFrom）
# visualOf              同上（旧写法）
# name                  新显示名（只影响 UI）
# aircraftType          机种：f 战斗机 / b 轰炸机 / tb 鱼雷机 / db 俯冲轰炸机 / r 侦察机
# basePartId            库存里挂在哪个母型下面（空 = 不挂，直接平铺）
# hideCloneRenderers    是否隐藏克隆源自己的模型（1=隐藏）
# hideFromInventory     是否从库存隐藏（1=隐藏）
#
# 【克隆机示例（全部注释掉，需要时删行首的井号并改 ID）】
#   3001~3004 历史克隆件已废弃（弹药解耦后由 ammo.txt 提供），机制保留给自定义 ID。
#   3100.cloneFrom = 762            # 从哪个原版零件复制组件（克隆源；旧写法 cloneOf 也认）
#   3100.visualId = 693             # 外观换成哪个零件的模型（可选，空 = 同 cloneFrom；旧写法 visualOf）
#   3100.name = 我的克隆机           # 新显示名（只影响 UI）
#   3100.aircraftType = f           # 机种：f 战斗机 / b 轰炸机 / tb 鱼雷机 / db 俯冲轰炸机 / r 侦察机
#   3100.basePartId = 693           # 库存里挂在哪个母型下面（空 = 不挂，直接平铺）
#   3100.hideCloneRenderers = 1     # 隐藏克隆源自己的模型（1 = 隐藏）
#   3100.hideFromInventory = 0      # 从库存隐藏（1 = 隐藏）
#   3100.maxSpeed = 550             # 以下为普通飞机字段，含义与上面各机种说明相同
#   3100.maxHp = 2600 / climbRate 113 / takeoffRun 60 / capacity 12 / firepower 630
#   3100.attackRadius = 6000        # 最小接战距离（米；原版是引擎单位，1 单位 = 2 米，插件自动换算）
#   3100.hardpoint.0 = ammo.torpedo # 挂点弹药（弹药定义见 ammo.txt，整机预设见 loadouts.txt）

# 【挂点弹药（配合 ammo.txt / loadouts.txt）】
#   同一架飞机可以给每个挂点换不同弹药，弹药参数集中在 ammo.txt。
#   <零件ID>.hardpoint.<序号> = <弹药ID>     序号从 0 开始，对应中队面板里挂点按钮的顺序
#   <零件ID>.loadout = <预设ID>              整架飞机套用一套预设（可选）
#   loadout.<预设ID>.hardpoint.<序号> = <弹药ID>
#   优先级：预设 < 这里的直写 < loadouts.txt（玩家在二级菜单里选的值）
#   没写挂点映射的飞机保持原版挂载（bombName/torpedo* 等旧字段照旧生效）。
#   弹药类型 kind：bomb 炸弹 / torpedo 鱼雷 / rocket 火箭弹 / mg 机枪
#
# 示例：
#   3100.hardpoint.0 = ammo.torpedo
#   3100.hardpoint.1 = ammo.ffar
#   3100.loadout = 巡逻
#   loadout.巡逻.hardpoint.0 = ammo.torpedo
#   loadout.巡逻.hardpoint.1 = ammo.ffar
";

                case Ammo: return
@"# ============================================================
# ammo.txt —— 飞机弹药目录（挂点能选的弹药都定义在这里）
# ------------------------------------------------------------
# 写法：ammo.<弹药ID>.<字段> = 值
#   弹药ID 自己起名（英文/数字/下划线），例如 ffar / bomb / torpedo
#   挂点映射写在 aircraft.txt 或 loadouts.txt：
#     <零件ID>.hardpoint.<序号> = <弹药ID>
#     <零件ID> = <弹药ID>,<弹药ID>,...   （紧凑写法，按顺序对应 0,1,2... 号挂点）
#
# 通用字段：
#   kind          必填，弹药类型：bomb 炸弹 / torpedo 鱼雷 / rocket 火箭弹 / missile 导弹 / mg 机枪
#                 （rocket 复用炸弹挂点：attackRange>0 时 ACS 侧走火箭齐射）
#   name          显示名（挂载菜单、tooltip 用）
#   damage        伤害
#   penetration   穿甲（毫米，bomb/rocket 用）
#   bulletType    弹种：HE / AP / SAP（bomb/rocket 用）
#   count         每个挂点的弹药数（bomb/rocket）
#   salvo         火箭弹每次齐射发数（rocket）
#   attackRange   火箭弹开火距离（米；1 米 = 2 引擎单位，插件自动换算）
#   speed         鱼雷航速 / 火箭弹初速（引擎单位；rocket 写 0 = 用 ACS 默认 250）
#   caliber       鱼雷口径
#   range         鱼雷射程
#   height        投雷高度
#   rpm           机枪射速（mg，不写则回退 speed）
#   nation        国家 / 阵营（可选，留空 = 通用）
#
# 示例（默认自带的三条）：
#   ammo.bomb.kind = bomb
#   ammo.bomb.damage = 500
#   ammo.torpedo.kind = torpedo
#   ammo.ffar.kind = rocket
#   ammo.ffar.attackRange = 7400
#   ammo.ffar.salvo = 4
#
# 说明：没在 ammo.txt 里定义的挂点映射会被忽略（日志里有一条 warning），
#       飞机保持原版挂载，不会被清空。
# ============================================================
";

                case Loadouts: return
@"# ============================================================
# loadouts.txt —— 玩家挂载选择（插件自动写，一般不用手改）
# ------------------------------------------------------------
# 你在游戏里用「二级挂载菜单」给某个挂点选的弹药会记在这里，
# 优先级高于 aircraft.txt 里的 <零件ID>.hardpoint.<序号>。
#
# 写法（两种都认，插件与 ACS 原生弹药系统共用本文件）：
#   紧凑写法：<零件ID> = <弹药ID>,<弹药ID>,...   按顺序挂到 0,1,2... 号挂点
#   旧写法：  <零件ID>.hardpoint.<序号> = <弹药ID>  插件「二级挂载菜单」自动写入
#   序号从 0 开始，对应中队面板里挂点按钮的顺序
#   弹药ID 见 ammo.txt（demo 飞机的空基导弹 ID 形如 demo.asm.<飞机ID>）
#
# 示例：
#   3100.hardpoint.0 = ammo.torpedo
#   3100.hardpoint.1 = ammo.ffar
#   58314.hardpoint.0 = demo.asm.58314
#   （demo 弹药的 ID 取 PartAircraftProxy.aircraftId，例如 demo.asm.58314）
#
# 想恢复 aircraft.txt 里的默认挂载：删掉对应行，进游戏按 F5 重载。
# ============================================================
";

                case Chaff: return
@"# ============================================================
# chaff.txt —— 干扰弹发射器（fa18 适配；没装 fa18 时本表不生效）
# ------------------------------------------------------------
# 干扰弹用「深弹发射器」当发射器：每座发射器的备弹 × perRounds = 干扰弹数。
# 如果想让别的零件也当干扰弹发射器，把零件 ID 写进 global.launcherIds，
# 再用 launcher.<零件ID>.* 单独配它的备弹 / 每轮干扰弹 / 外观挂点数量。
#
# global.*
#   enabled        1/0  干扰弹功能总开关（默认 1）
#   perRounds      每 1 发深弹备弹换几枚干扰弹（默认 8）
#   rackCount      每座发射器生成几个外观挂点（默认 8，0 = 不生成）
#   visuals        1/0  是否生成纯视觉挂点（默认 1）
#   roundsDefault  自定义发射器没写 rounds 时的默认备弹（默认 1）
#   launcherIds    额外视为干扰弹发射器的零件 ID，逗号分隔（例：930,932）
#   deployKey      热键（Unity KeyCode 名，如 B / G；留空 = 用插件默认 B 键）
#
# launcher.<零件ID>.*（只对 launcherIds 里列出的零件生效）
#   rounds         该零件每座备弹（覆盖 roundsDefault）
#   chaff          该零件每 1 发备弹换几枚干扰弹（默认 perRounds）
#   rack           该零件每座生成几个外观挂点（默认 rackCount）
#
# 示例：
#   global.perRounds = 8
#   global.launcherIds = 930,932
#   launcher.930.rounds = 20
#   launcher.930.chaff = 8
# ============================================================
";

                case Datalink: return
@"# ============================================================
# datalink.txt —— fa18 数据链 / 雷达字段（只对装了 fa18 的飞机生效）
# ------------------------------------------------------------
# 这张表对应 fa18 demo（NAModToolCore）的雷达三波段、数据链推送与火控距离。
# 没装 fa18 时整张表不生效，走原版补丁。
#
# global.*
#   enabled                 1/0  fa18 适配总开关（默认 1）
#   tickInterval            数据链补推间隔（秒，默认 0.5；fa18 每 5~6 秒清表，太小无意义）
#   logInterval             状态日志间隔（秒，默认 30）
#   maxPushedTargets        每次最多向 fa18 雷达表推多少个目标（默认 64，0 = 不推）
#   pushTargets             1/0  是否把插件看到的飞机/导弹写回 fa18 RadarTargets
#   pushContacts            1/0  是否把舰船写回 fa18 RadarContacts（中波段）
#   useRadarGain            1/0  三波段距离是否乘舰上雷达增益 Probe.accuracyGain（默认 1）
#   bandLongMeters          米波基准距离（米，默认 10000）
#   bandMediumMeters        S 波段基准距离（米，默认 5000）
#   bandShortMeters         X 波段 / 可见光基准距离（米，默认 1000）
#   mediumBandGivesVision   1/0  S 波段（舰船）命中是否算作本插件的“看到”（默认 1）
#
# m24256 三波段语义（原名长/中/短，fa18 作者已授权改造）：
#   米波       只显示探测到的船体长宽高，不区分敌我（看得最远、信息最少）
#   S 波段     显示舰船 UI（名称/血量）与敌我，不能锁定，不显示剪影
#   X 波段/可见光  显示 UI + 敌我 + 舰船剪影，可以锁定，并显示对方当前速度
#   asmLaunchMinMeters      反舰导弹最小发射距离（米，默认 1500）
#   aamLaunchMinMeters      空空导弹最小发射距离（米，默认 3000）
#
# 说明：三波段最终距离 = 基准 × Probe.accuracyGain（useRadarGain=1 时）。
# 增益来自舰上雷达模块的完好度与状态，所以打坏雷达会缩小视野。
#
# 示例：
#   global.bandLongMeters = 12000
#   global.bandMediumMeters = 6000
#   global.maxPushedTargets = 96
# ============================================================
";

                case Features: return
@"# ============================================================
# features.txt —— 全局功能开关（默认全开）
# ------------------------------------------------------------
# 写法：<功能名>.enabled = 1/0     1 = 开，0 = 关
#
# module.*   模块级开关：关掉等于整个模块不初始化、不挂钩补丁、不跑每帧逻辑
# 其余项     细分功能开关
# 层级：父模块关掉时，它下面的子功能一并失效
# 缺省：删掉某一行 = 恢复默认（开）；文件不存在会自动生成全部条目
#
# 生效方式：
#   Tick / 界面 / 加载逻辑  —— 按 F5 重读后立即生效
#   补丁是否挂钩            —— 启动时决定，改完要重启游戏
#
# 示例：
#   module.perf.enabled = 0         （关掉整套性能工具）
#   whiteModel.enabled = 0          （只关白模导出）
# ============================================================
";

                case Perks: return
@"# ============================================================
# perks.txt —— 中队 perk 数值
# ------------------------------------------------------------
# 写法：perk编号.字段 = 值
#   cost        点数消耗
#   name        显示名
#   description 说明文本
#   capacity    编队容量加成
#
# 示例：
#   16.cost = 2
#   101.capacity = 3
# ============================================================
";

                case Hidden: return
@"# ============================================================
# hidden.txt —— 隐藏零件清单
# ------------------------------------------------------------
# 每行一个零件 ID（不需要等号），写在这里的零件不会出现在库存里。
# 也可以用 parts.txt 里的 <id>.hidden = 1 达到同样效果。
#
# 示例：
#   250
#   154
# ============================================================
";

                case World: return
@"# ============================================================
# world.txt —— 世界尺度与寻路
# ------------------------------------------------------------
# 全局字段（ID 固定写 global）：
#   global.worldScale            世界边界倍数（默认 1 = 原版）
#   global.pathfindingScale      寻路边界倍数（默认 1 = 原版）
#   global.pathfindingBounds     寻路边界绝对值（米，写 0 表示用倍数）
#   global.pathfindBounds        进战前把 A* 网格预设到这么大（米，默认 200000）：全量 Scan 挪到加载界面，进战后不再二次重扫；0=不干预
#   global.quickBattleDistance   快速战斗出生距离倍率
#   global.astarPerFrame         每帧最多处理几个寻路请求
#   global.astarRepathIdle       空闲状态重寻路间隔（秒）
#   global.astarRepathCombat     交战状态重寻路间隔（秒）
#
# 性能（船坞渲染 / 合批）：
#   global.perfShareMaterials    材质共享（0=关，默认 0：Unity 里共享材质会串色，仅在确认安全时开）
#   global.perfInstancing        开启 GPU Instancing（默认 1）
#   global.perfOnlyInBuilder     性能优化只在船坞里生效（默认 1）
#   global.perfDockShadowOff     进船坞自动关实时阴影（默认 1）
#   global.dockMergeMinParts     合批门槛：船坞零件数低于此值不合批（默认 4000，0=永远合批）
#   global.ammoMagazineEnabled  弹药量：1=舰炮/防空炮/近防炮/鱼雷有备弹、打空不能开火（只有供应舰 2995~2997 能补）；0=原版无限弹药
#
# 渲染节奏（v1.0，把主线程开销让给画质）：
#   render.reflectionEvery      海面平面反射每几帧更新一次（1=原版每帧，2=隔帧，默认 2）
#   render.skyEvery             天空 TOD_Sky 每几帧更新一次（1=原版每帧，2=隔帧，默认 2）
#
# 爆炸范围/伤害（按当量区间匹配，不需要零件 ID）：
#   global.explosionEnabled      总开关
#   global.explosionRules        启用的规则名，逗号分隔（规则字段写在 explosion.<名>.*）
#   explosion.<名>.minDamage     当量下限
#   explosion.<名>.maxDamage     当量上限
#   explosion.<名>.type          限定弹种（HE/AP/SAP，空=不限）
#   explosion.<名>.caliber       限定口径（-1=不限）
#   explosion.<名>.rangeMeters   直接设定爆炸半径（米，>0 时忽略 rangeMul）
#   explosion.<名>.rangeMul      爆炸半径倍率
#   explosion.<名>.damageMul     伤害倍率
#
# 百科众数默认值（_wiki_defaults.txt，由 tools\mode_fill.ps1 从 wiki CSV 统计生成）：
#   global.wikiDefaults          1=读取众数文件（默认 1）
#   global.wikiAutoFill          1=对「没在 weapons.txt 里单独配置」的武器套用众数射程（默认 0）
#
# 示例：
#   global.worldScale = 16
#   global.astarPerFrame = 8
#   explosion.ffar.rangeMeters = 30
# ============================================================
";
            }
            return null;
        }
    }
}
