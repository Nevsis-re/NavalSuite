using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace NavalSuite.Modules.AirPlus
{
    /// <summary>
    /// 空中增强模块（原 NavalArtPlus 插件迁移版）。
    /// 负责：克隆机型、远程轰炸机、编队/容量、perk、隐藏零件、装甲编辑、
    ///       爆炸范围、UI 缓存与节流、海面波谱 GPU 化。
    /// 所有可调数值都放在配置表里（BepInEx\config\NavalSuite\*.txt），
    /// 逻辑代码里不再出现写死的零件 ID 或魔法数字。
    /// </summary>
    public sealed class AirPlusModule : ISuiteModule
    {
        /// <summary>模块名称。</summary>
        public string Name => "空中增强 (AirPlus)";

        /// <summary>模块加载顺序。</summary>
        public int Order => 40;

        /// <summary>飞机配置表。</summary>
        internal static CfgTable Aircraft;
        /// <summary>零件配置表。</summary>
        internal static CfgTable Parts;
        /// <summary>技能配置表。</summary>
        internal static CfgTable Perks;
        /// <summary>隐藏配置表。</summary>
        internal static CfgTable Hidden;
        /// <summary>世界配置表。</summary>
        internal static CfgTable World;

        /// <summary>初始化配置表、设置、弹药与原生弹药桥。</summary>
        public void Initialize()
        {
            Aircraft = Tables.Get(Tables.Aircraft);
            Parts = Tables.Get(Tables.Parts);
            Perks = Tables.Get(Tables.Perks);
            Hidden = Tables.Get(Tables.Hidden);
            World = Tables.Get(Tables.World);

            SeedDefaults();
            AirPlusSettings.Reload();
            AamSalvo.Reload();
            AmmoCatalog.Initialize();
            // ACS 原生弹药系统（NavalAirAmmo）的反射桥：类型不存在时只打一条 Info，不影响其它功能。
            NavalAmmoBridge.Initialize();

            var cloneText = AirPlusSettings.EnableClonedAircraft
                ? string.Join(",", AirPlusSettings.CloneIds.ToArray())
                : "已关闭（global.enableClonedAircraft=0；3001~3004 克隆机已废弃，弹药改用 ammo.txt）";
            Suite.Log.LogInfo("[AirPlus] 已加载，克隆机型 " + cloneText +
                              "；隐藏零件 " + AirPlusSettings.HiddenIds.Count + " 个");
        }

        /// <summary>重载全部空中增强配置。</summary>
        public void OnReload()
        {
            AirPlusSettings.Reload();
            AamSalvo.Reload();
            AmmoCatalog.Reload();
            NavalAmmoBridge.Reload();
        }

        // ------------------------------------------------------------------
        // 默认值：全部用 SetDefault 写入，用户可在 txt 里改；只有不存在时才写。
        // 写完统一 Save()，保证第一次运行后配置文件里就能看到所有可调项。
        // ------------------------------------------------------------------
        private static void SeedDefaults()
        {
            SeedAircraft();
            SeedPerks();
            SeedHidden();
            SeedWorld();
            SeedParts();

            Aircraft.Save();
            Perks.Save();
            Hidden.Save();
            World.Save();
            Parts.Save();
        }

        private static void SeedAircraft()
        {
            // ===== 全局：配置表克隆机总开关 =====
            // 3001-3004 这类「用 aircraft.txt 克隆原版零件」的飞机默认不再生成：
            // 它们的武器数值（NUKE / AP / FFAR 等）已经迁到 ammo.txt，作为独立弹药类型
            // 由 ACS 原生弹药系统（NavalAirAmmo）统一管理，避免同一套数值写两份、互相打架。
            // 想恢复老的克隆行为：把这里改成 1 后按 F5 重载。
            Aircraft.SetDefault("global", "enableClonedAircraft", "0", "是否生成配置表克隆机（3001~3004 已废弃，仅给自定义克隆机用）；0=不生成");

            // ===== 全局：远程轰炸机（旧的 RemoteBomberIds + 写死的 3700/24/FFAR 参数）=====
            Aircraft.SetDefault("global", "remoteBomberIds", "693,1477", "远程轰炸机零件 ID 列表（逗号分隔）");
            Aircraft.SetDefault("global", "remoteAttackRadius", "3700", "远程轰炸机的攻击半径（原版约 1000）");
            Aircraft.SetDefault("global", "remoteBombCount", "24", "远程轰炸机每架挂弹数");
            Aircraft.SetDefault("global", "remoteBombName", "FFAR \"小老鼠\" (Mighty Mouse)", "远程轰炸机挂弹显示名");
            Aircraft.SetDefault("global", "remoteBombType", "SAP", "远程轰炸机挂弹弹种（HE/AP/SAP）");
            Aircraft.SetDefault("global", "remoteBombDamage", "500", "远程轰炸机挂弹伤害");
            Aircraft.SetDefault("global", "remoteBombPenetration", "16", "远程轰炸机挂弹穿深（毫米）");

            // ===== 配置表克隆机（3001~3004）已废弃 =====
            // 早期靠克隆原版零件给飞机多挂一种弹药；弹药解耦后改用 ammo.txt 的独立弹药，
            // 不再需要这些克隆件，这里也不再播种默认值。
            // 仍想用克隆机的人可以自己在 aircraft.txt 写 <新ID>.cloneFrom = <源零件ID>，
            // 并把 global.enableClonedAircraft 设成 1（默认 0 = 不生成任何克隆机）。

            // ===== 鱼雷机：机上航空鱼雷（AirWeapon_Torpedo）的参数 =====
            // 键名：torpedoName / torpedoSpeed / torpedoCaliber / torpedoRange / torpedoHeight / torpedoDamage
            // 只有表里写了才会去改写，这里不播种默认值（空值会把原版参数清掉）

            // ===== AAM 多目标齐射（m02059）：同一波次向多个不同目标各发一枚 =====
            // demo 原版每波只打一枚、目标靠 TargetCursor 轮询；插件把这一波扩成「最多 N 个目标」。
            Aircraft.SetDefault("aam", "salvoEnabled", "1", "AAM 多目标齐射：1=一波向多个不同目标各发一枚（0=保持 fa18 原版一次一枚）");
            Aircraft.SetDefault("aam", "salvoTargets", "3", "一波最多打几个不同目标（1~12）");
            Aircraft.SetDefault("aam", "salvoRounds", "1", "每个目标发几枚（1~4）");
            Aircraft.SetDefault("aam", "salvoMinMeters", "2000", "低于这个距离不发射（米），避免掠过目标");
            Aircraft.SetDefault("aam", "salvoMaxAngle", "60", "机头前方多少度以内才发射（5~180）");
            Aircraft.SetDefault("aam", "salvoInterval", "0", "两波齐射间隔秒数；0=沿用 fa18 的 aamWaveInterval");

            // ===== basePartId 修正：869/870 原本挂在错误母型下 =====
            Aircraft.SetDefault("869", "basePartId", "871", "把 869 的 basePartId 修正为 871");
            Aircraft.SetDefault("870", "basePartId", "871", "把 870 的 basePartId 修正为 871");
        }

        private static void SeedPerks()
        {
            // ===== 改写原版 perk（16/52/38/53/12）=====
            Perks.SetDefault("16", "cost", "2", "花费点数");
            Perks.SetDefault("16", "modifiers", "AADamageTaken:7,MoraleRecover:-20,ResupplyDuration:30,FormationCapacity:3", "效果列表：类型:数值");
            Perks.SetDefault("16", "dependencies", "", "前置 perk ID（逗号分隔，空=无）");
            Perks.SetDefault("16", "mutuallyExclusive", "", "互斥 perk ID（逗号分隔）");

            Perks.SetDefault("52", "cost", "2", "花费点数");
            Perks.SetDefault("52", "modifiers", "Firepower:5,MoraleRecover:-20,ResupplyDuration:20,FormationCapacity:2", "效果列表");
            Perks.SetDefault("52", "dependencies", "16", "前置 perk ID");

            Perks.SetDefault("38", "cost", "2", "花费点数");
            Perks.SetDefault("38", "modifiers", "AADamageTaken:7,MoraleRecover:-20,ResupplyDuration:30,FormationCapacity:3", "效果列表");
            Perks.SetDefault("38", "dependencies", "", "前置 perk ID");
            Perks.SetDefault("38", "mutuallyExclusive", "47", "互斥 perk ID");

            Perks.SetDefault("53", "cost", "2", "花费点数");
            Perks.SetDefault("53", "modifiers", "Firepower:5,MoraleRecover:-20,ResupplyDuration:20,FormationCapacity:2", "效果列表");
            Perks.SetDefault("53", "dependencies", "38", "前置 perk ID");

            Perks.SetDefault("12", "cost", "3", "花费点数");
            Perks.SetDefault("12", "modifiers", "Firepower:5,MoraleRecover:-20,ResupplyDuration:30,FormationCapacity:3", "效果列表");
            Perks.SetDefault("12", "dependencies", "", "前置 perk ID");
            Perks.SetDefault("12", "mutuallyExclusive", "46", "互斥 perk ID");

            // ===== 新增 101~104（按机种解锁的新 perk）=====
            Perks.SetDefault("101", "squadronType", "Bomber", "适用机种");
            Perks.SetDefault("101", "cost", "2", "花费点数");
            Perks.SetDefault("101", "dependencies", "52", "前置 perk ID");
            Perks.SetDefault("101", "modifiers", "AADamageTaken:8,ResupplyDuration:90,InterceptDamageTaken:-5,CruiseSpeed:5,FormationCapacity:9", "效果列表");

            Perks.SetDefault("102", "squadronType", "TorpedoBomber", "适用机种");
            Perks.SetDefault("102", "cost", "2", "花费点数");
            Perks.SetDefault("102", "dependencies", "53", "前置 perk ID");
            Perks.SetDefault("102", "modifiers", "AADamageTaken:8,ResupplyDuration:90,InterceptDamageTaken:-5,CruiseSpeed:5,FormationCapacity:9", "效果列表");

            Perks.SetDefault("103", "squadronType", "DiveBomber", "适用机种");
            Perks.SetDefault("103", "cost", "2", "花费点数");
            Perks.SetDefault("103", "dependencies", "12", "前置 perk ID");
            Perks.SetDefault("103", "modifiers", "AADamageTaken:10,ResupplyDuration:70,InterceptDamageTaken:-5,CruiseSpeed:10,FormationCapacity:7", "效果列表");

            Perks.SetDefault("104", "squadronType", "Fighter", "适用机种");
            Perks.SetDefault("104", "cost", "1", "花费点数");
            Perks.SetDefault("104", "dependencies", "43", "前置 perk ID");
            Perks.SetDefault("104", "modifiers", "FormationCapacity:4,Maneuverability:10,CruiseSpeed:5,Firepower:40,AirCombatAmmo:10,InterceptDamageTaken:-5", "效果列表");
        }

        private static void SeedHidden()
        {
            // hidden 表：`零件ID.hidden = true` 表示该零件不出现在库存里。
            // 旧插件源码里没有可见的 HiddenPartIds 清单（UIInventoryPanelPatch 只是把
            // PartClass.Hide 的零件重新归类为可见），这里先按需求文档给出的样例写入，
            // 由 world.global.applyHiddenList 总开关控制是否生效。
            Hidden.SetDefault("250", "hidden", "true", "隐藏该零件（不出现在库存/建造列表）");
            Hidden.SetDefault("154", "hidden", "true", "隐藏该零件");
            Hidden.SetDefault("1201", "hidden", "true", "隐藏该零件");
        }

        private static void SeedWorld()
        {
            // ===== 装甲编辑 =====
            World.SetDefault("global", "armorAnyPart", "true", "允许给任意零件改装甲（旧插件取消了“只有船体/模组零件可改”的限制）");
            World.SetDefault("global", "armorSoundVolume", "0.4", "改装甲音效音量");

            // ===== 爆炸范围/伤害 =====
            World.SetDefault("global", "explosionEnabled", "true", "是否启用爆炸范围/伤害修正");
            World.SetDefault("global", "explosionRules", "nuke,ffar", "启用的爆炸规则名（逗号分隔，见 explosion.<名>.*）");
            World.SetDefault("global", "explosionRangeMul", "1", "所有爆炸半径的全局倍率（1=不变；1.5=半径放大一半。伤害球与爆炸特效一起变）");
            World.SetDefault("explosion.nuke", "minDamage", "100000", "当量下限：伤害 ≥ 此值的爆炸按本条规则处理");
            World.SetDefault("explosion.nuke", "maxDamage", "1E+30", "当量上限");
            World.SetDefault("explosion.nuke", "rangeMul", "100", "爆炸半径倍率（核弹原逻辑 ×100）");
            World.SetDefault("explosion.nuke", "rangeMeters", "0", "直接设定爆炸半径（米，>0 时忽略 rangeMul）");
            World.SetDefault("explosion.nuke", "caliber", "-1", "限定口径（-1=不限）");
            World.SetDefault("explosion.nuke", "damageMul", "1", "伤害倍率");
            World.SetDefault("explosion.ffar", "minDamage", "500", "小当量火箭弹规则下限");
            World.SetDefault("explosion.ffar", "maxDamage", "500", "小当量火箭弹规则上限");
            World.SetDefault("explosion.ffar", "type", "SAP", "限定弹种（HE/AP/SAP，空=不限）");
            World.SetDefault("explosion.ffar", "rangeMul", "0.05", "爆炸半径倍率（原 Damage==500 && SAP → ×0.05）");
            World.SetDefault("explosion.ffar", "rangeMeters", "0", "直接设定爆炸半径（米，>0 时忽略 rangeMul）");
            World.SetDefault("explosion.ffar", "caliber", "-1", "限定口径（-1=不限）");
            World.SetDefault("explosion.ffar", "damageMul", "1", "伤害倍率");

            // ===== 编队/容量 =====
            World.SetDefault("global", "squadronCapacityUnclamp", "true", "编队容量按“机种基础容量+修正”计算，不再被队形槽位限制");
            World.SetDefault("global", "formationSpacingX", "15", "队形槽位溢出时每排横向间距");
            World.SetDefault("global", "formationSpacingZ", "20", "队形槽位溢出时每排纵向后退距离");
            World.SetDefault("global", "attackSquadronMerge", "true", "A 中队（攻击机中队）：B/TB/DB 可以混编进同一个中队，攻击剖面按挂载决定（关=原版同型限制）");

            World.SetDefault("global", "separateModParts", "true", "模组零件数值分离：自动导出到 _mod_part_defaults.txt，不混进原版零件数据（0=混在一起）");
            // ===== 隐藏零件 =====
            World.SetDefault("global", "applyHiddenList", "true", "是否让 hidden 表生效（关=所有原版隐藏零件都放出来）");

            // ===== UI 缓存与节流 =====
            World.SetDefault("global", "textCache", "true", "UGUI Text 文本去重（相同文本不触发重建）");
            World.SetDefault("global", "tmpTextCache", "true", "TextMeshPro 文本去重");
            World.SetDefault("global", "uguiCache", "true", "Slider/Image/Toggle/Scrollbar 等控件值去重");
            World.SetDefault("global", "layoutRebuildInterval", "4", "LayoutRebuilder 强制重建的节流：每 N 次只放行 1 次（1=不节流）");

            // ===== 海面波谱 =====
            World.SetDefault("global", "waveGpu", "false", "海面波谱是否切到 GPU 计算：GPU 模式画质高，但 QueryWaves 需要回读，整帧会卡在等 GPU（实测 173ms/帧）；默认用 CPU 波谱");
            World.SetDefault("global", "waveFourierSize", "LOW_32_CPU", "傅里叶尺寸（LOW_32_CPU/MEDIUM_64_CPU/HIGH_128_CPU 或 *_GPU）；CPU 波谱才能让浮力查询随浪起伏");
            World.SetDefault("global", "waveMinShaderLevel", "50", "要求的最低 shader level（低于此值保持 CPU）");
            World.SetDefault("global", "waveDisableReadBack", "true", "GPU 波谱是否禁用回读：true=不每帧同步 GPU（推荐，否则整帧等 GPU）；CPU 波谱不受此项影响、浮力照常");
        }

        private static void SeedParts()
        {
            // parts 表语义：零件数值覆盖（只写想改的零件，不写=保持原版）。
            // 克隆件的机体数值统一放在 aircraft 表；这里预留给“个别零件单独覆盖”的场景，
            // 默认不写任何行，用户可自行添加 `零件ID.armor = 120` 之类。
        }
    }

    /// <summary>
    /// 运行期配置快照：Initialize/OnReload 时从配置表读一次，补丁里直接读静态字段，
    /// 避免每次调用都查字符串表。
    /// </summary>
    internal static class AirPlusSettings
    {
        // ---- 飞机克隆 ----
        // 是否生成 aircraft.txt 里的克隆机（3001-3004 等）。默认 false：这些机型的武器数值
        // 已迁到 ammo.txt 作为独立弹药类型，由 ACS 原生弹药系统（NavalAirAmmo）提供。
        /// <summary>是否生成克隆机型，默认关闭。</summary>
        internal static bool EnableClonedAircraft = false;
        /// <summary>克隆机型的零件 ID 列表。</summary>
        internal static readonly List<string> CloneIds = new List<string>();
        /// <summary>远程轰炸机型的零件 ID 列表。</summary>
        internal static readonly List<string> RemoteBomberIds = new List<string>();
        // 按零件 ID 指定的投放距离（米）；没写就退回攻击半径边缘投放
        /// <summary>按零件 ID 指定的投放距离（米）。</summary>
        internal static readonly Dictionary<string, float> ReleaseDistances =
            new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        /// <summary>远程炸弹名称。</summary>
        internal static string RemoteBombName = "FFAR";
        /// <summary>远程炸弹弹种。</summary>
        internal static Weapon_Bullet.BulletType RemoteBombType = Weapon_Bullet.BulletType.SAP;
        /// <summary>远程炸弹伤害。</summary>
        internal static float RemoteBombDamage = 500f;
        /// <summary>远程炸弹穿透。</summary>
        internal static float RemoteBombPenetration = 16f;
        /// <summary>远程炸弹数量。</summary>
        internal static int RemoteBombCount = 24;
        /// <summary>远程攻击半径（米）。</summary>
        internal static float RemoteAttackRadius = 3700f;

        // ---- 隐藏零件 ----
        /// <summary>隐藏零件 ID 集合。</summary>
        internal static readonly HashSet<string> HiddenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>是否应用隐藏零件列表。</summary>
        internal static bool ApplyHiddenList = true;

        // ---- 装甲编辑 ----
        /// <summary>是否允许给任意零件改装甲。</summary>
        internal static bool ArmorAnyPart = true;
        /// <summary>装甲音效音量。</summary>
        internal static float ArmorSoundVolume = 0.4f;

        // ---- 爆炸 ----
        /// <summary>是否启用爆炸规则。</summary>
        internal static bool ExplosionEnabled = true;
        /// <summary>爆炸规则列表。</summary>
        internal static readonly List<ExplosionRule> ExplosionRules = new List<ExplosionRule>();
        /// <summary>爆炸半径倍率。</summary>
        internal static float ExplosionRangeMul = 1f;

        // ---- 编队 ----
        /// <summary>是否解除中队数量上限。</summary>
        internal static bool SquadronCapacityUnclamp = true;
        /// <summary>编队横向间距（米）。</summary>
        internal static float FormationSpacingX = 15f;
        /// <summary>编队纵向间距（米）。</summary>
        internal static float FormationSpacingZ = 20f;

        // ---- UI ----
        /// <summary>是否缓存 UI 文本。</summary>
        internal static bool TextCache = true;
        /// <summary>是否缓存 TMP 文本。</summary>
        internal static bool TmpTextCache = true;
        /// <summary>是否缓存 UGUI 控件值。</summary>
        internal static bool UguiCache = true;
        /// <summary>布局重建间隔帧数。</summary>
        internal static int LayoutRebuildInterval = 4;

        // ---- 波谱 ----
        /// <summary>是否用 GPU 计算波谱。</summary>
        internal static bool WaveGpu = false;
        /// <summary>波谱傅里叶尺寸。</summary>
        internal static AdvanceOcean.FOURIER_SIZE WaveFourierSize = AdvanceOcean.FOURIER_SIZE.LOW_32_CPU;
        /// <summary>波谱最低着色器级别。</summary>
        internal static int WaveMinShaderLevel = 50;
        /// <summary>是否关闭波谱回读。</summary>
        internal static bool WaveDisableReadBack = true;

        /// <summary>爆炸规则。</summary>
        internal sealed class ExplosionRule
        {
            /// <summary>规则名称。</summary>
            internal string Name;
            /// <summary>最小伤害。</summary>
            internal float MinDamage;
            /// <summary>最大伤害。</summary>
            internal float MaxDamage;
            /// <summary>适用弹种，空表示不限。</summary>
            internal string Type;      // 空=不限弹种
            /// <summary>适用口径，小于 0 表示不限。</summary>
            internal float Caliber = -1f;      // <0 = 不限口径
            /// <summary>直接指定爆炸半径（米）。</summary>
            internal float RangeMeters;        // >0 = 直接设定半径（米），优先于 RangeMul
            /// <summary>爆炸半径倍率。</summary>
            internal float RangeMul = 1f;
            /// <summary>伤害倍率。</summary>
            internal float DamageMul = 1f;
        }

        /// <summary>读取空中增强配置。</summary>
        internal static void Reload()
        {
            var world = AirPlusModule.World;
            var aircraft = AirPlusModule.Aircraft;
            var hidden = AirPlusModule.Hidden;

            // 克隆机型：两种写法都认（表头里给玩家看的是 cloneFrom，老表可能是 cloneOf）
            CloneIds.Clear();
            foreach (var key in aircraft.Entries)
            {
                if (string.Equals(key.Prop, "cloneOf", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(key.Prop, "cloneFrom", StringComparison.OrdinalIgnoreCase))
                {
                    if (!CloneIds.Contains(key.Id)) CloneIds.Add(key.Id);
                }
            }

            // 配置表克隆机总开关（默认 0=不生成；这些机型的武器数值已迁到 ammo.txt）
            EnableClonedAircraft = aircraft.GetBool("global", "enableClonedAircraft", false);

            RemoteBomberIds.Clear();
            RemoteBomberIds.AddRange(PartIndex.SplitList(aircraft.GetString("global", "remoteBomberIds", "")));

            ReleaseDistances.Clear();
            foreach (var entry in aircraft.Entries)
            {
                if (entry == null || !string.Equals(entry.Prop, "releaseDistance", StringComparison.OrdinalIgnoreCase)) continue;
                float meters;
                if (!float.TryParse(entry.Value, System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out meters)) continue;
                if (meters > 0f) ReleaseDistances[entry.Id] = meters;
            }
            RemoteAttackRadius = aircraft.GetFloat("global", "remoteAttackRadius", RemoteAttackRadius);
            RemoteBombCount = aircraft.GetInt("global", "remoteBombCount", RemoteBombCount);
            RemoteBombName = aircraft.GetString("global", "remoteBombName", RemoteBombName);
            RemoteBombDamage = aircraft.GetFloat("global", "remoteBombDamage", RemoteBombDamage);
            RemoteBombPenetration = aircraft.GetFloat("global", "remoteBombPenetration", RemoteBombPenetration);
            RemoteBombType = ParseBulletType(aircraft.GetString("global", "remoteBombType", RemoteBombType.ToString()), RemoteBombType);

            // ===== 隐藏零件 =====
            HiddenIds.Clear();
            ApplyHiddenList = world.GetBool("global", "applyHiddenList", true);
            if (ApplyHiddenList)
            {
                foreach (var entry in hidden.Entries)
                {
                    if (entry.Prop != "hidden") continue;
                    if (!ParseBool(entry.Value)) continue;
                    HiddenIds.Add(entry.Id);
                }
            }

            // ===== 装甲 =====
            ArmorAnyPart = world.GetBool("global", "armorAnyPart", ArmorAnyPart);
            ArmorSoundVolume = world.GetFloat("global", "armorSoundVolume", ArmorSoundVolume);

            // ===== 爆炸 =====
            ExplosionEnabled = world.GetBool("global", "explosionEnabled", ExplosionEnabled);
            ExplosionRangeMul = world.GetFloat("global", "explosionRangeMul", ExplosionRangeMul);
            ExplosionRules.Clear();
            foreach (var name in PartIndex.SplitList(world.GetString("global", "explosionRules", "")))
            {
                var rule = new ExplosionRule
                {
                    Name = name,
                    MinDamage = world.GetFloat("explosion." + name, "minDamage", 0f),
                    MaxDamage = world.GetFloat("explosion." + name, "maxDamage", float.MaxValue),
                    Type = world.GetString("explosion." + name, "type", ""),
                    Caliber = world.GetFloat("explosion." + name, "caliber", -1f),
                    RangeMeters = world.GetFloat("explosion." + name, "rangeMeters", 0f),
                    RangeMul = world.GetFloat("explosion." + name, "rangeMul", 1f),
                    DamageMul = world.GetFloat("explosion." + name, "damageMul", 1f),
                };
                ExplosionRules.Add(rule);
            }

            // ===== 编队 =====
            SquadronCapacityUnclamp = world.GetBool("global", "squadronCapacityUnclamp", SquadronCapacityUnclamp);
            FormationSpacingX = world.GetFloat("global", "formationSpacingX", FormationSpacingX);
            FormationSpacingZ = world.GetFloat("global", "formationSpacingZ", FormationSpacingZ);

            // ===== UI =====
            TextCache = world.GetBool("global", "textCache", TextCache);
            TmpTextCache = world.GetBool("global", "tmpTextCache", TmpTextCache);
            UguiCache = world.GetBool("global", "uguiCache", UguiCache);
            LayoutRebuildInterval = Math.Max(1, world.GetInt("global", "layoutRebuildInterval", LayoutRebuildInterval));

            // ===== 波谱 =====
            WaveGpu = world.GetBool("global", "waveGpu", WaveGpu);
            var sizeText = world.GetString("global", "waveFourierSize", WaveFourierSize.ToString());
            AdvanceOcean.FOURIER_SIZE size;
            WaveFourierSize = Enum.TryParse(sizeText, true, out size) ? size : AdvanceOcean.FOURIER_SIZE.LOW_32_CPU;
            WaveMinShaderLevel = world.GetInt("global", "waveMinShaderLevel", WaveMinShaderLevel);
            WaveDisableReadBack = world.GetBool("global", "waveDisableReadBack", WaveDisableReadBack);
        }

        /// <summary>这个零件是不是配置里的远程轰炸机。</summary>
        internal static bool IsRemoteBomber(PartAttribute part)
        {
            if (part == null || RemoteBomberIds.Count == 0) return false;

            string id = PartIndex.IdStr(part);
            for (int i = 0; i < RemoteBomberIds.Count; i++)
            {
                if (string.Equals(RemoteBomberIds[i], id, StringComparison.OrdinalIgnoreCase)) return true;
            }
            for (int i = 0; i < RemoteBomberIds.Count; i++)
            {
                if (PartIndex.Matches(part.gameObject, RemoteBomberIds[i])) return true;
            }
            return false;
        }

        /// <summary>按零件 ID 取投放距离（米），没配置返回 0。</summary>
        internal static float ReleaseDistanceOf(PartAttribute part)
        {
            if (part == null || ReleaseDistances.Count == 0) return 0f;

            float v;
            string id = PartIndex.IdStr(part);
            if (!string.IsNullOrEmpty(id) && ReleaseDistances.TryGetValue(id, out v)) return v;
            if (!string.IsNullOrEmpty(part.Id) && ReleaseDistances.TryGetValue(part.Id, out v)) return v;

            foreach (var kv in ReleaseDistances)
            {
                if (PartIndex.Matches(part.gameObject, kv.Key)) return kv.Value;
            }
            return 0f;
        }

        /// <summary>解析弹种名，失败时返回默认值。</summary>
        internal static Weapon_Bullet.BulletType ParseBulletType(string text, Weapon_Bullet.BulletType fallback)
        {
            if (string.IsNullOrEmpty(text)) return fallback;
            Weapon_Bullet.BulletType parsed;
            return Enum.TryParse(text, true, out parsed) ? parsed : fallback;
        }

        /// <summary>解析布尔写法。</summary>
        internal static bool ParseBool(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            if (text == "1" || text.Equals("true", StringComparison.OrdinalIgnoreCase) ||
                text.Equals("yes", StringComparison.OrdinalIgnoreCase) ||
                text.Equals("on", StringComparison.OrdinalIgnoreCase))
                return true;
            return false;
        }
    }
}
