using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using UnityEngine;

namespace NavalSuite.Modules.AirPlus
{
    /// <summary>
    /// fa18 demo（NAModToolCore.dll / FA18 final 模组）主动适配层。
    ///
    /// 背景：demo 把玩法做在 NAModToolCore 里，但它只认自己那套类型：
    ///   · <c>PartMissileLockSystem</c>：三波段雷达表（Long=敌方飞机、Medium=敌方舰船、Short=来袭导弹）
    ///     与火控/干扰弹/反舰发射；
    ///   · <c>PartAircraftProxy</c>：挂在飞机预制体上的整机弹药参数；
    ///   · <c>PartAircraftMissileRunner</c>：反舰导弹轮询与发射；
    ///   · <c>PartFleetDatalink</c>：给在飞导弹补目标。
    ///
    /// 本文件只做「桥」：全部运行期反射（不能 using NAModToolCore 类型），类型/成员只解析一次并缓存，
    /// 所有入口 try/catch，失败只警告一次。fa18 缺席时全部空转，原版路径不受影响。
    ///
    /// 由 Lead 接线（本文件不自行注册 Harmony / 不修改任何现有文件）：
    ///   · 每帧或低频调用 <see cref="Tick"/>（战斗场景内；内部 0.5s 节流）；
    ///   · 加载/变更飞机挂载后调用 <see cref="ApplyLoadoutToProxy"/>；
    ///   · 插件侧空基导弹发射前调用 <see cref="FeedLaunch"/>，返回 true 表示这一发交给 demo，调用方跳过回退；
    ///   · 需要 fa18 火控照射时调用 <see cref="TryLock"/>；需要主动放干扰弹时调用 <see cref="TryDeployChaff"/>；
    ///   · 退出战斗/切场景时可调用 <see cref="Reset"/> 清理缓存（可选）。
    /// </summary>
    internal static class Fa18Adapter
    {
        private const string LogPrefix = "[fa18适配] ";
        private const float TickInterval = 0.5f;   // 兜底值；实际读 datalink.txt 的 global.tickInterval
        private const float LogInterval = 30f;     // 兜底值；实际读 global.logInterval
        private const int MaxPushedTargets = 64;   // 兜底值；实际读 global.maxPushedTargets

        /// <summary>每份深弹备弹换算的干扰弹数量（用户需求：深弹数量 × 8）。</summary>
        private const int ChaffPerDepthCharge = 8; // 兜底值；实际读 chaff.txt 的 global.perRounds

        /// <summary>fa18 的波段编号（对应 RadarBand 枚举 Long=0, Medium=1, Short=2）。</summary>
        internal const int BandLong = 0;
        /// <summary>中程波段编号。</summary>
        internal const int BandMedium = 1;
        /// <summary>近程波段编号。</summary>
        internal const int BandShort = 2;

        private const BindingFlags AllInstance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        private const BindingFlags AllStatic = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;

        // =================================================================
        // 类型探测（只解析一次）
        // =================================================================

        private static bool _resolved;
        private static bool _present;
        private static bool _loggedMissing;
        private static bool _loggedDetected;

        private static Type _lockType;       // PartMissileLockSystem
        private static Type _proxyType;      // PartAircraftProxy
        private static Type _runnerType;     // PartAircraftMissileRunner
        private static Type _datalinkType;   // PartFleetDatalink
        private static Type _ewType;         // PartElectronicWarfare
        private static Type _aamRunnerType;  // PartAircraftAamRunner

        /// <summary>fa18 demo 是否存在（PartMissileLockSystem + PartAircraftProxy 都找到才算可用）。</summary>
        internal static bool Available
        {
            get { return Resolve(); }
        }

        private static bool Resolve()
        {
            if (_resolved) return _present;
            _resolved = true;
            try
            {
                Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
                for (int i = 0; i < assemblies.Length; i++)
                {
                    Assembly asm = assemblies[i];
                    if (asm == null || asm.IsDynamic) continue;
                    try
                    {
                        if (_lockType == null) _lockType = asm.GetType("PartMissileLockSystem", false, false);
                        if (_proxyType == null) _proxyType = asm.GetType("PartAircraftProxy", false, false);
                        if (_runnerType == null) _runnerType = asm.GetType("PartAircraftMissileRunner", false, false);
                        if (_datalinkType == null) _datalinkType = asm.GetType("PartFleetDatalink", false, false);
                        if (_ewType == null) _ewType = asm.GetType("PartElectronicWarfare", false, false);
                        if (_aamRunnerType == null) _aamRunnerType = asm.GetType("PartAircraftAamRunner", false, false);
                    }
                    catch (Exception)
                    {
                        // 个别动态程序集 GetType 会抛，忽略
                    }
                    if (_lockType != null && _proxyType != null && _runnerType != null &&
                        _datalinkType != null && _ewType != null) break;
                }

                _present = _lockType != null && _proxyType != null;
                if (!_present)
                {
                    if (!_loggedMissing)
                    {
                        _loggedMissing = true;
                        if (Suite.Log != null)
                            Suite.Log.LogInfo(LogPrefix + "未检测到 fa18 demo（缺 PartMissileLockSystem/PartAircraftProxy），" +
                                              "适配全部空转，走原版路径");
                    }
                    return false;
                }

                EnsureMembers();
                if (!_loggedDetected)
                {
                    _loggedDetected = true;
                    if (Suite.Log != null)
                        Suite.Log.LogInfo(LogPrefix + "已接上 fa18 demo：火控=" + (_lockType != null) +
                                          " 飞机代理=" + (_proxyType != null) +
                                          " 导弹runner=" + (_runnerType != null) +
                                          " 数据链=" + (_datalinkType != null) +
                                          " 电子战=" + (_ewType != null));
                }
                return _present;
            }
            catch (Exception ex)
            {
                WarnOnce("解析 fa18 类型失败: " + ex.Message);
                return false;
            }
        }

        // =================================================================
        // 成员缓存（只解析一次；部分成员在不同 demo 版本里可能不存在，允许 null）
        // =================================================================

        private static bool _membersReady;
        private static FieldInfo _radarTargetsField;     // PartMissileLockSystem.RadarTargets (List<Component>)
        private static FieldInfo _radarContactsField;    // PartMissileLockSystem.RadarContacts (List<RadarContact>)
        private static Type _contactType;
        private static FieldInfo _contactTargetField;
        private static FieldInfo _contactBandField;

        private static PropertyInfo _lockTargetProp;     // PartMissileLockSystem.Target（只读属性，真正的目标在私有字段 target）
        private static FieldInfo _lockTargetField;       // PartMissileLockSystem.target (private Component)
        private static FieldInfo _manualTargetField;     // PartMissileLockSystem.manualTarget (private Component)
        private static FieldInfo _decoyShipIdField;
        private static FieldInfo _decoyMaxAmmoField;
        private static FieldInfo _decoyAmmoField;
        private static FieldInfo _decoyReloadAtField;
        private static MethodInfo _fireDecoyMethod;      // private void FireDecoy()
        private static MethodInfo _tryLaunchSquadron;    // private static void TryLaunchSquadron(bool antiAir)

        private static PropertyInfo _canLockProp;        // PartElectronicWarfare.CanLock
        private static PropertyInfo _playerGainProp;     // PartElectronicWarfare.PlayerGain
        private static PropertyInfo _playerDecoyProp;    // PartElectronicWarfare.PlayerDecoyEffective
        private static PropertyInfo _silenceRemainProp;  // PartElectronicWarfare.SilenceRemaining
        private static MethodInfo _getShipRadarGain;     // public static float GetShipRadarGain(Component)
        private static MethodInfo _silenceRadarMethod;   // public static void SilenceRadar(float)

        private static MethodInfo _fleetRefresh;         // PartFleetDatalink.Refresh()
        private static PropertyInfo _fleetOnlineProp;    // PartFleetDatalink.Online
        private static PropertyInfo _fleetSharedProp;    // PartFleetDatalink.SharedContacts

        private static PropertyInfo _runnerInstanceProp; // PartAircraftMissileRunner.Instance
        private static FieldInfo _runnerInstanceField;   // s_instance
        private static MethodInfo _tryStartAutoAttack;   // private void TryStartAutoAttack(proxy, Component)

        private static Component _lockInstance;          // PartMissileLockSystem 单例（Component）
        private static readonly Dictionary<string, FieldInfo> ProxyFields =
            new Dictionary<string, FieldInfo>(StringComparer.Ordinal);

        private static void EnsureMembers()
        {
            if (_membersReady) return;
            _membersReady = true;
            try
            {
                if (_lockType != null)
                {
                    _radarTargetsField = FindField(_lockType, "RadarTargets", AllStatic);
                    _radarContactsField = FindField(_lockType, "RadarContacts", AllStatic);
                    _lockTargetProp = _lockType.GetProperty("Target", AllStatic);
                    _lockTargetField = FindField(_lockType, "target", AllInstance);
                    _manualTargetField = FindField(_lockType, "manualTarget", AllInstance);
                    _decoyShipIdField = FindField(_lockType, "decoyShipId", AllInstance);
                    _decoyMaxAmmoField = FindField(_lockType, "decoyMaxAmmo", AllInstance);
                    _decoyAmmoField = FindField(_lockType, "decoyAmmo", AllInstance);
                    _decoyReloadAtField = FindField(_lockType, "decoyReloadAt", AllInstance);
                    _fireDecoyMethod = FindMethod(_lockType, "FireDecoy", AllInstance, Type.EmptyTypes);
                    _tryLaunchSquadron = FindMethod(_lockType, "TryLaunchSquadron", AllStatic, new Type[] { typeof(bool) });

                    if (_radarContactsField != null && _radarContactsField.FieldType.IsGenericType)
                    {
                        Type[] args = _radarContactsField.FieldType.GetGenericArguments();
                        if (args.Length == 1) _contactType = args[0];
                    }
                    if (_contactType != null)
                    {
                        _contactTargetField = FindField(_contactType, "target", AllInstance);
                        _contactBandField = FindField(_contactType, "band", AllInstance);
                        if (Suite.Log != null)
                        {
                            System.Text.StringBuilder sb = new System.Text.StringBuilder();
                            sb.Append("[fa18适配] RadarContact 字段：");
                            FieldInfo[] flds = _contactType.GetFields(AllInstance);
                            for (int fi = 0; fi < flds.Length; fi++)
                            {
                                sb.Append(flds[fi].FieldType.Name).Append(' ').Append(flds[fi].Name);
                                if (fi + 1 < flds.Length) sb.Append(", ");
                            }
                            Suite.Log.LogInfo(sb.ToString());
                        }
                    }
                }

                if (_ewType != null)
                {
                    _canLockProp = _ewType.GetProperty("CanLock", AllStatic);
                    _playerGainProp = _ewType.GetProperty("PlayerGain", AllStatic);
                    _playerDecoyProp = _ewType.GetProperty("PlayerDecoyEffective", AllStatic);
                    _silenceRemainProp = _ewType.GetProperty("SilenceRemaining", AllStatic);
                    _getShipRadarGain = FindMethod(_ewType, "GetShipRadarGain", AllStatic, new Type[] { typeof(Component) });
                    _silenceRadarMethod = FindMethod(_ewType, "SilenceRadar", AllStatic, new Type[] { typeof(float) });
                }

                if (_datalinkType != null)
                {
                    _fleetRefresh = FindMethod(_datalinkType, "Refresh", AllStatic, Type.EmptyTypes);
                    _fleetOnlineProp = _datalinkType.GetProperty("Online", AllStatic);
                    _fleetSharedProp = _datalinkType.GetProperty("SharedContacts", AllStatic);
                }

                if (_runnerType != null)
                {
                    _runnerInstanceProp = _runnerType.GetProperty("Instance", AllStatic);
                    _runnerInstanceField = FindField(_runnerType, "s_instance", AllStatic);
                    _tryStartAutoAttack = FindMethod(_runnerType, "TryStartAutoAttack", AllInstance, null);
                }
            }
            catch (Exception ex)
            {
                WarnOnce("解析 fa18 成员失败: " + ex.Message);
            }
        }

        // =================================================================
        // 缓存状态
        // =================================================================

        private static float _lastTick = -10f;
        private static float _lastLog = -10f;
        private static readonly List<Component> PushedTargets = new List<Component>();
        private static readonly List<object> PushedContacts = new List<object>();
        private static readonly List<Component> TmpShips = new List<Component>();
        private static readonly HashSet<int> ChaffVisualShips = new HashSet<int>();
        private static bool _fcGateReady = true;

        /// <summary>退出战斗/切场景时清理缓存（可选调用；类型缓存保留）。</summary>
        internal static void Reset()
        {
            PushedTargets.Clear();
            PushedContacts.Clear();
            TmpShips.Clear();
            ChaffVisualShips.Clear();
            _lastTick = -10f;
            _lastLog = -10f;
            _fcGateReady = true;
            _lockInstance = null;
        }

        // =================================================================
        // 主 Tick：三波段雷达双向补齐 + 干扰弹挂点/弹药同步
        // =================================================================

        /// <summary>
        /// 每个宿主 Update 调一次即可（内部 0.5s 节流）。fa18 缺席直接 return。
        /// 只做低频、非每帧重扫全场景的工作。
        /// </summary>
        internal static void Tick()
        {
            if (!Available) return;

            if (!Fa18Tuning.DatalinkEnabled) return;

            float now = Time.unscaledTime;
            if (now - _lastTick < Fa18Tuning.TickInterval) return;
            _lastTick = now;

            try
            {
                RunTime_Manager rt = RunTime_Manager.instance;
                if (rt == null) return;

                // 0) fa18 信息链的前置条件：玩家舰上要有火控雷达（m15817）。
                //    没有火控雷达 → 不再往 demo 雷达表推目标、撤掉旧推送，三波段视野也会一起关掉。
                bool fcReady = NavalSuite.FireControlRadar.PlayerReady;
                if (fcReady != _fcGateReady)
                {
                    _fcGateReady = fcReady;
                    if (!fcReady) ClearPushed();
                    if (Suite.Log != null)
                        Suite.Log.LogInfo("[fa18适配] 火控雷达" +
                                          (fcReady ? "就位 → 数据链推送恢复" : "缺失 → 数据链推送停止（三波段视野同步关闭）"));
                }

                // 1) 本插件看到的目标 → demo 的雷达表（demo 每 5~6 秒清表，所以要持续补推）
                if (fcReady) PushOurContacts(rt);

                // 2) 干扰弹：把 fa18 的干扰弹池接到「深弹数量 × 8」，并给玩家舰补视觉挂点
                Ship_Manager player = FindPlayerShip(rt);
                if (player != null) EnsureChaffAmmo(player);
                SyncChaffVisuals(rt);

                // 3) 低频状态日志
                if (now - _lastLog >= Fa18Tuning.LogInterval)
                {
                    _lastLog = now;
                    LogStatus(rt, player);
                }
            }
            catch (Exception ex)
            {
                WarnOnce("Tick 失败: " + ex.Message);
            }
        }

        // =================================================================
        // 功能点 1：三波段视野
        // =================================================================

        /// <summary>
        /// 读取 fa18 的三波段探测距离（米）。fa18 的公式是
        /// Long=10000×gain、Medium=5000×gain、Short=1000×gain，gain 来自舰上 Probe.accuracyGain。
        /// 优先用该机所属舰的 gain（联机多舰更准），退化到全局 PlayerGain。
        /// </summary>
        internal static bool TryGetBandRange(Aircraft_Rts plane, out float longMeters, out float mediumMeters, out float shortMeters)
        {
            longMeters = 0f;
            mediumMeters = 0f;
            shortMeters = 0f;
            if (!Available) return false;
            if (!NavalSuite.FireControlRadar.PlayerReady) return false;
            try
            {
                EnsureMembers();
                float gain = GetPlaneRadarGain(plane);
                if (gain <= 0f)
                {
                    gain = ReadStaticFloatProp(_playerGainProp);
                }
                if (gain <= 0f) return false;

                longMeters = Fa18Tuning.LongBand(gain);
                mediumMeters = Fa18Tuning.MediumBand(gain);
                shortMeters = Fa18Tuning.ShortBand(gain);
                return true;
            }
            catch (Exception ex)
            {
                WarnOnce("读取三波段距离失败: " + ex.Message);
                return false;
            }
        }

        private static float GetPlaneRadarGain(Aircraft_Rts plane)
        {
            if (plane == null || _getShipRadarGain == null) return 0f;
            try
            {
                // Aircraft_Rts.squadron → Squadron.owner（ISquadronOwner）→ 舰船 Component
                FieldInfo squadronField = FindField(typeof(Aircraft_Rts), "squadron", AllInstance);
                object squadron = squadronField != null ? squadronField.GetValue(plane) : null;
                if (squadron == null) return 0f;
                FieldInfo ownerField = squadron.GetType().GetField("owner", AllInstance);
                Component owner = (ownerField != null ? ownerField.GetValue(squadron) : null) as Component;
                if (owner == null) return 0f;
                object value = _getShipRadarGain.Invoke(null, new object[] { owner });
                return value is float ? (float)value : 0f;
            }
            catch (Exception)
            {
                return 0f;
            }
        }

        /// <summary>
        /// 该舰是否在指定波段的 fa18 雷达表里。
        /// band：0=Long（敌方飞机）、1=Medium（敌方舰船）、2=Short（来袭导弹）。
        /// 说明：Medium 读 RadarContacts；同时检查 RadarTargets（我们把舰船反向推给了 demo，
        /// 所以 Medium 波段也能在 RadarTargets 里看到 —— 这与 demo 自己 HUD 的判定一致）。
        /// </summary>
        internal static bool SpottedByBand(Ship_Manager ship, int band)
        {
            if (!Available || ship == null) return false;
            // 没有火控雷达时 fa18 的信息链不生效，也就不该借它的波段白送视野（m15817）
            if (!NavalSuite.FireControlRadar.PlayerReady) return false;
            try
            {
                EnsureMembers();

                if (band == BandMedium)
                {
                    if (ShipInContacts(ship)) return true;
                }
                return ShipInTargets(ship);
            }
            catch (Exception ex)
            {
                WarnOnce("查询波段命中失败: " + ex.Message);
                return false;
            }
        }

        private static bool ShipInTargets(Ship_Manager ship)
        {
            if (_radarTargetsField == null) return false;
            IList list = _radarTargetsField.GetValue(null) as IList;
            if (list == null) return false;
            for (int i = 0; i < list.Count; i++)
            {
                Component c = list[i] as Component;
                if (c == null) continue;
                if (c == ship) return true;
                if (c.GetComponentInParent<Ship_Manager>() == ship) return true;
            }
            return false;
        }

        private static bool ShipInContacts(Ship_Manager ship)
        {
            if (_radarContactsField == null || _contactTargetField == null) return false;
            IList list = _radarContactsField.GetValue(null) as IList;
            if (list == null) return false;
            for (int i = 0; i < list.Count; i++)
            {
                object contact = list[i];
                if (contact == null) continue;
                Component target = _contactTargetField.GetValue(contact) as Component;
                if (target == null) continue;
                if (target == ship || target.GetComponentInParent<Ship_Manager>() == ship) return true;
            }
            return false;
        }

        /// <summary>把插件侧（原生雷达接触）的敌舰反向写回 fa18 雷达表；demo 清表后每 tick 自动重推。</summary>
        private static void PushOurContacts(RunTime_Manager rt)
        {
            if (!Fa18Tuning.PushTargets && !Fa18Tuning.PushContacts) return;
            PushOurContactsCore(rt);
        }

        private static void PushOurContactsCore(RunTime_Manager rt)
        {
            if (_radarTargetsField == null) return;
            IList targets = _radarTargetsField.GetValue(null) as IList;
            if (targets == null) return;

            TmpShips.Clear();
            int playerTeam = 0;
            try { playerTeam = rt.GetPlayerTeam(); } catch (Exception) { }
            if (rt.ships != null)
            {
                for (int i = 0; i < rt.ships.Count; i++)
                {
                    Ship_Manager ship = rt.ships[i];
                    if (ship == null || !ship.isAlive) continue;
                    if (ship.team == playerTeam) continue;
                    bool spotted;
                    try { spotted = GameCompat.RadarContact(ship); }
                    catch (Exception) { spotted = false; }
                    if (!spotted) continue;
                    TmpShips.Add(ship);
                    if (Fa18Tuning.MaxPushedTargets <= 0 || TmpShips.Count >= Fa18Tuning.MaxPushedTargets) break;
                }
            }

            // 不再可见的旧推送要移除，避免 demo HUD 留幽灵目标
            for (int i = PushedTargets.Count - 1; i >= 0; i--)
            {
                Component c = PushedTargets[i];
                if (c == null || !TmpShips.Contains(c))
                {
                    try { targets.Remove(c); } catch (Exception) { }
                    PushedTargets.RemoveAt(i);
                }
            }

            for (int i = 0; i < TmpShips.Count; i++)
            {
                Component c = TmpShips[i];
                try
                {
                    if (Fa18Tuning.PushTargets && !targets.Contains(c)) targets.Add(c);
                    if (Fa18Tuning.PushTargets && !PushedTargets.Contains(c)) PushedTargets.Add(c);
                }
                catch (Exception)
                {
                    // 表结构变化时忽略，不影响主流程
                }
            }

            if (Fa18Tuning.PushTargets) Dedupe(targets);
            if (Fa18Tuning.PushContacts) PushContacts(TmpShips);
        }

        /// <summary>撤掉本插件推进 demo 雷达表的旧目标（火控雷达被击毁 / 不再满足信息链条件时用）。</summary>
        private static void ClearPushed()
        {
            try
            {
                if (_radarTargetsField != null)
                {
                    IList targets = _radarTargetsField.GetValue(null) as IList;
                    if (targets != null)
                    {
                        for (int i = 0; i < PushedTargets.Count; i++)
                        {
                            try { targets.Remove(PushedTargets[i]); } catch (Exception) { }
                        }
                    }
                }
                PushedTargets.Clear();

                if (_radarContactsField != null)
                {
                    IList contacts = _radarContactsField.GetValue(null) as IList;
                    if (contacts != null)
                    {
                        for (int i = 0; i < PushedContacts.Count; i++)
                        {
                            try { contacts.Remove(PushedContacts[i]); } catch (Exception) { }
                        }
                    }
                }
                PushedContacts.Clear();
            }
            catch (Exception)
            {
            }
        }

        /// <summary>把同一批舰船以 Medium 波段写进 RadarContacts（demo 的舰船接触表，雷达 UI/共享锁定会用到）。</summary>
        private static void PushContacts(List<Component> ships)
        {
            if (_radarContactsField == null || _contactType == null ||
                _contactTargetField == null || _contactBandField == null) return;
            IList contacts = _radarContactsField.GetValue(null) as IList;
            if (contacts == null) return;

            try
            {
                // 清理失效的旧接触对象（demo 清表后旧实例不会再回来）
                for (int i = PushedContacts.Count - 1; i >= 0; i--)
                {
                    object contact = PushedContacts[i];
                    if (contact == null || !contacts.Contains(contact))
                    {
                        try { contacts.Remove(contact); } catch (Exception) { }
                        PushedContacts.RemoveAt(i);
                    }
                }

                object mediumBand = Enum.Parse(_contactBandField.FieldType, "Medium");
                for (int i = 0; i < ships.Count; i++)
                {
                    Component ship = ships[i];
                    if (ship == null || ContactIndexOf(contacts, ship) >= 0) continue;
                    object contact = Activator.CreateInstance(_contactType);
                    _contactTargetField.SetValue(contact, ship);
                    _contactBandField.SetValue(contact, mediumBand);
                    contacts.Add(contact);
                    PushedContacts.Add(contact);
                }
            }
            catch (Exception)
            {
                // RadarContact 结构在不同版本可能不同：失败时只是不推 Medium，不影响其它功能
            }
        }

        private static int ContactIndexOf(IList contacts, Component ship)
        {
            if (_contactTargetField == null) return -1;
            for (int i = 0; i < contacts.Count; i++)
            {
                object contact = contacts[i];
                if (contact == null) continue;
                if (_contactTargetField.GetValue(contact) as Component == ship) return i;
            }
            return -1;
        }

        private static void Dedupe(IList list)
        {
            if (list == null || list.Count < 2) return;
            for (int i = list.Count - 1; i > 0; i--)
            {
                object item = list[i];
                if (item == null) continue;
                if (list.IndexOf(item) != i)
                {
                    try { list.RemoveAt(i); } catch (Exception) { return; }
                }
            }
        }

        // =================================================================
        // 功能点 2：干扰弹（深弹发射器数量 × 8）
        // =================================================================

        /// <summary>
        /// 玩家舰的干扰弹总容量 = 深弹发射器备弹总数 × 8。
        /// 原版只有深弹有真实弹舱（DepthChargeLauncher.MagazineCapacity/MagazineRounds），
        /// 所以干扰弹按它的数量换算，和用户需求「深弹发射器模型做干扰弹发射器，数量 = 深弹 × 8」一致。
        /// </summary>
        internal static int ChaffCapacity(Ship_Manager ship)
        {
            if (ship == null) return 0;
            if (!Fa18Tuning.ChaffEnabled) return 0;
            int total = 0;
            try
            {
                DepthChargeLauncher[] launchers = ship.depthChargeLaunchers;
                if (launchers != null)
                {
                    for (int i = 0; i < launchers.Length; i++)
                    {
                        DepthChargeLauncher launcher = launchers[i];
                        if (launcher == null) continue;
                        int rounds = launcher.MagazineCapacity;
                        if (rounds <= 0) rounds = launcher.MagazineRounds;
                        if (rounds <= 0) rounds = Fa18Tuning.ChaffRoundsDefault;
                        total += rounds * Fa18Tuning.ChaffPerRounds;
                    }
                }
                total += CustomLauncherCapacity(ship);
            }
            catch (Exception)
            {
                return 0;
            }
            return total;
        }

        /// <summary>
        /// 配置里 launcherIds 列出的零件也当干扰弹发射器：每座按 rounds × chaff 计。
        /// 只数玩家舰上的，不碰原版武器数组，所以不会让游戏把它当成第 N 个武器。
        /// </summary>
        private static int CustomLauncherCapacity(Ship_Manager ship)
        {
            if (Fa18Tuning.ChaffLauncherIds.Count <= 0) return 0;
            int total = 0;
            try
            {
                PartAttribute[] parts = ship.GetComponentsInChildren<PartAttribute>(true);
                if (parts == null) return 0;
                for (int i = 0; i < parts.Length; i++)
                {
                    PartAttribute pa = parts[i];
                    if (pa == null) continue;
                    string id = pa.Id;
                    if (!Fa18Tuning.IsCustomLauncher(id)) continue;
                    total += Fa18Tuning.LauncherRounds(id) * Fa18Tuning.LauncherChaff(id);
                }
            }
            catch (Exception)
            {
                return 0;
            }
            return total;
        }

        /// <summary>读取 fa18 当前玩家舰剩余干扰弹数（读不到返回 0）。</summary>
        internal static int ChaffRemaining(Ship_Manager ship)
        {
            if (!Available) return 0;
            try
            {
                EnsureMembers();
                EnsureLockInstance();
                if (_lockInstance == null || _decoyAmmoField == null) return 0;
                object value = _decoyAmmoField.GetValue(_lockInstance);
                return value == null ? 0 : Convert.ToInt32(value, CultureInfo.InvariantCulture);
            }
            catch (Exception)
            {
                return 0;
            }
        }

        /// <summary>
        /// 主动让 fa18 放一轮干扰弹（它内部会做雷达静默 15s、诱骗来袭导弹、检查是否有货）。
        /// 返回 false 时调用方可以走原版/其它逻辑。
        /// </summary>
        internal static bool TryDeployChaff(Ship_Manager ship, out string how)
        {
            how = null;
            if (!Available)
            {
                how = "fa18 缺席";
                return false;
            }
            if (ship == null)
            {
                how = "舰船为空";
                return false;
            }
            try
            {
                EnsureMembers();
                EnsureChaffAmmo(ship);
                EnsureLockInstance();
                if (_lockInstance == null || _fireDecoyMethod == null)
                {
                    how = "fa18 火控未创建";
                    return false;
                }
                int ammo = ChaffRemaining(ship);
                if (ammo <= 0)
                {
                    how = "fa18 干扰弹为空（或装填中）";
                    return false;
                }
                _fireDecoyMethod.Invoke(_lockInstance, null);
                how = "PartMissileLockSystem.FireDecoy";
                return true;
            }
            catch (Exception ex)
            {
                WarnOnce("调用 fa18 干扰弹失败: " + ex.Message);
                how = "异常: " + ex.Message;
                return false;
            }
        }

        /// <summary>
        /// 把 fa18 的干扰弹池容量改成「深弹数量 × 8」。
        /// fa18 的弹池字段（decoyShipId/decoyMaxAmmo/decoyAmmo/decoyReloadAt）都是 private，
        /// 只能反射；只在该舰/容量变化时重写一次，之后让 fa18 自己扣弹与装填，避免无限弹药。
        /// </summary>
        private static void EnsureChaffAmmo(Ship_Manager ship)
        {
            EnsureMembers();
            EnsureLockInstance();
            if (_lockInstance == null || _decoyShipIdField == null || _decoyMaxAmmoField == null ||
                _decoyAmmoField == null) return;

            int capacity = ChaffCapacity(ship);
            if (capacity <= 0) return;

            try
            {
                int shipId = ship.GetInstanceID();
                int curShipId = Convert.ToInt32(_decoyShipIdField.GetValue(_lockInstance), CultureInfo.InvariantCulture);
                int curMax = Convert.ToInt32(_decoyMaxAmmoField.GetValue(_lockInstance), CultureInfo.InvariantCulture);
                int curAmmo = Convert.ToInt32(_decoyAmmoField.GetValue(_lockInstance), CultureInfo.InvariantCulture);

                if (curShipId != shipId || curMax != capacity)
                {
                    _decoyShipIdField.SetValue(_lockInstance, shipId);
                    _decoyMaxAmmoField.SetValue(_lockInstance, capacity);
                    _decoyAmmoField.SetValue(_lockInstance, capacity);
                    if (_decoyReloadAtField != null) _decoyReloadAtField.SetValue(_lockInstance, 0f);
                    if (Suite.Log != null)
                        Suite.Log.LogInfo(LogPrefix + "干扰弹池已接到深弹：容量 " + capacity +
                                          "（深弹备弹 ×" + Fa18Tuning.ChaffPerRounds + " + 自定义发射器）");
                }
                else if (curAmmo > capacity)
                {
                    _decoyAmmoField.SetValue(_lockInstance, capacity);
                }
            }
            catch (Exception ex)
            {
                WarnOnce("写 fa18 干扰弹池失败: " + ex.Message);
            }
        }

        /// <summary>
        /// 给玩家舰的每个深弹发射器补 8 个「干扰弹发射器」视觉挂点（纯外观：无碰撞、无脚本）。
        /// 幂等：挂点容器 NavalSuite_ChaffRack 已存在则跳过；每艘舰只建一次。
        /// 注意：不复用 Instantiate 整只发射器（会连带复制 DepthChargeLauncher/BaseWeapon 组件，
        /// 可能被 Ship_Manager 当成第 N 个真实武器），改为复制子渲染器网格。
        /// </summary>
        private static void SyncChaffVisuals(RunTime_Manager rt)
        {
            if (rt.ships == null) return;
            for (int i = 0; i < rt.ships.Count; i++)
            {
                Ship_Manager ship = rt.ships[i];
                if (ship == null || !ship.isAlive) continue;
                bool player;
                try { player = ship.IsPlayer; } catch (Exception) { player = false; }
                if (!player) continue;
                int id = ship.GetInstanceID();
                if (ChaffVisualShips.Contains(id)) continue;
                if (ChaffCapacity(ship) <= 0)
                {
                    ChaffVisualShips.Add(id); // 没深弹的舰不再每 tick 重查
                    continue;
                }
                try
                {
                    EnsureChaffVisuals(ship);
                    ChaffVisualShips.Add(id);
                }
                catch (Exception ex)
                {
                    WarnOnce("生成干扰弹挂点失败: " + ex.Message);
                }
            }
        }

        private static void EnsureChaffVisuals(Ship_Manager ship)
        {
            if (!Fa18Tuning.ChaffVisuals) return;
            DepthChargeLauncher[] launchers = ship.depthChargeLaunchers;
            if (launchers == null) launchers = new DepthChargeLauncher[0];
            int ignoreRaycast = LayerMask.NameToLayer("Ignore Raycast");
            int built = 0;
            for (int i = 0; i < launchers.Length; i++)
            {
                DepthChargeLauncher launcher = launchers[i];
                if (launcher == null) continue;
                Transform root = launcher.transform;
                if (root.Find("NavalSuite_ChaffRack") != null) continue;

                GameObject rack = new GameObject("NavalSuite_ChaffRack");
                rack.transform.SetParent(root, false);
                rack.transform.localPosition = Vector3.zero;
                rack.transform.localRotation = Quaternion.identity;

                int rackCount = Fa18Tuning.LauncherRack(null);
                if (rackCount <= 0) continue;
                for (int k = 0; k < rackCount; k++)
                {
                    float angle = k * Mathf.PI * 2f / rackCount;
                    float radius = 0.45f + 0.06f * (k % 3);
                    GameObject holder = new GameObject("NavalSuite_Chaff_" + k);
                    holder.transform.SetParent(rack.transform, false);
                    holder.transform.localPosition = new Vector3(
                        Mathf.Cos(angle) * radius,
                        0.12f + 0.08f * (k % 2),
                        Mathf.Sin(angle) * radius);
                    holder.transform.localRotation = Quaternion.Euler(0f, -angle * Mathf.Rad2Deg, 0f);
                    holder.transform.localScale = Vector3.one * 0.32f;
                    CopyRenderers(launcher, holder.transform, ignoreRaycast);
                    built++;
                }
            }

            if (Fa18Tuning.ChaffLauncherIds.Count > 0)
            {
                try
                {
                    PartAttribute[] parts = ship.GetComponentsInChildren<PartAttribute>(true);
                    if (parts != null)
                    {
                        for (int i = 0; i < parts.Length; i++)
                        {
                            PartAttribute pa = parts[i];
                            if (pa == null) continue;
                            string id = pa.Id;
                            if (!Fa18Tuning.IsCustomLauncher(id)) continue;
                            Transform root = pa.transform;
                            if (root.Find("NavalSuite_ChaffRack") != null) continue;
                            int rackCount = Fa18Tuning.LauncherRack(id);
                            if (rackCount <= 0) continue;
                            GameObject rack = new GameObject("NavalSuite_ChaffRack");
                            rack.transform.SetParent(root, false);
                            rack.transform.localPosition = Vector3.zero;
                            rack.transform.localRotation = Quaternion.identity;
                            for (int k = 0; k < rackCount; k++)
                            {
                                float angle = k * Mathf.PI * 2f / rackCount;
                                float radius = 0.45f + 0.06f * (k % 3);
                                GameObject holder = new GameObject("NavalSuite_Chaff_" + k);
                                holder.transform.SetParent(rack.transform, false);
                                holder.transform.localPosition = new Vector3(
                                    Mathf.Cos(angle) * radius,
                                    0.12f + 0.08f * (k % 2),
                                    Mathf.Sin(angle) * radius);
                                holder.transform.localRotation = Quaternion.Euler(0f, -angle * Mathf.Rad2Deg, 0f);
                                holder.transform.localScale = Vector3.one * 0.32f;
                                CopyRenderers(pa, holder.transform, ignoreRaycast);
                                built++;
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    WarnOnce("生成自定义干扰弹发射器挂点失败: " + ex.Message);
                }
            }

            if (built > 0 && Suite.Log != null)
            {
                Suite.Log.LogInfo(LogPrefix + "已为 " + ship.name + " 生成 " + built +
                                  " 个干扰弹发射器外观挂点（每座发射器按配置生成，纯视觉）");
            }
        }

        private static void CopyRenderers(Component source, Transform parent, int layer)
        {
            try
            {
                Renderer[] renderers = source.GetComponentsInChildren<Renderer>(true);
                if (renderers == null) return;
                int index = 0;
                for (int i = 0; i < renderers.Length; i++)
                {
                    Renderer r = renderers[i];
                    if (r == null) continue;
                    if (!(r is MeshRenderer)) continue; // 跳过 SkinnedMeshRenderer 等，避免引入动画依赖
                    MeshFilter filter = r.GetComponent<MeshFilter>();
                    if (filter == null || filter.sharedMesh == null) continue;

                    GameObject visual = new GameObject("chaff_mesh_" + index++);
                    visual.transform.SetParent(parent, false);
                    visual.transform.localPosition = Vector3.zero;
                    visual.transform.localRotation = Quaternion.identity;
                    visual.transform.localScale = Vector3.one;

                    MeshFilter newFilter = visual.AddComponent<MeshFilter>();
                    newFilter.sharedMesh = filter.sharedMesh;
                    MeshRenderer newRenderer = visual.AddComponent<MeshRenderer>();
                    newRenderer.sharedMaterials = r.sharedMaterials;
                    newRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    newRenderer.receiveShadows = false;
                    if (layer >= 0) visual.layer = layer;
                }
            }
            catch (Exception)
            {
                // 视觉复制失败不影响玩法
            }
        }

        // =================================================================
        // 功能点 3：把插件挂载回写到 fa18 proxy
        // =================================================================

        /// <summary>
        /// 读取插件当前挂载（ExtraSave.LoadoutOf → AmmoCatalog.GetAmmo），把 ASM/AAM 弹药数值
        /// 回写到 fa18 的 PartAircraftProxy 字段（attackRadius/firepower/launchDistance/射程/伤害等）。
        /// 由接线方在「挂载变更 / 补给 / 从存档恢复」后调用。
        /// demo 弹药的字段快照已经由 DemoAmmoCatalog 写过，这里只补派生字段（开火距离/攻击半径/火力）。
        /// </summary>
        internal static void ApplyLoadoutToProxy(Aircraft_Rts plane)
        {
            if (!Available || plane == null) return;
            try
            {
                EnsureMembers();
                Component proxy = FindProxy(plane.gameObject);
                if (proxy == null) return;

                Dictionary<int, string> map = ExtraSave.LoadoutOf(plane);
                if (map == null || map.Count == 0)
                {
                    WarnOnce("飞机 " + plane.name + " 没有插件挂载记录，跳过 fa18 proxy 回写");
                    return;
                }

                AmmoDef asm = null;
                AmmoDef aam = null;
                foreach (KeyValuePair<int, string> kv in map)
                {
                    if (string.IsNullOrEmpty(kv.Value)) continue;
                    AmmoDef def = AmmoCatalog.GetAmmo(kv.Value);
                    if (def == null) continue;
                    if (def.Kind == AmmoKind.DemoAsm || (def.Kind == AmmoKind.Missile && !LooksAirToAir(def)))
                    {
                        if (asm == null) asm = def;
                    }
                    else if (def.Kind == AmmoKind.DemoAam || def.Kind == AmmoKind.Aam ||
                             (def.Kind == AmmoKind.Missile && LooksAirToAir(def)))
                    {
                        if (aam == null) aam = def;
                    }
                }

                if (asm != null) WriteAsmFields(proxy, asm);
                if (aam != null) WriteAamFields(proxy, aam);

                SyncMissileLaunched(plane, proxy);

                if (Suite.Log != null)
                {
                    Suite.Log.LogInfo(LogPrefix + "proxy 回写 " + plane.name + "：ASM=" +
                                      (asm != null ? asm.DisplayName : "无") + " AAM=" +
                                      (aam != null ? aam.DisplayName : "无"));
                }
            }
            catch (Exception ex)
            {
                WarnOnce("回写 fa18 proxy 失败: " + ex.Message);
            }
        }

        private static void WriteAsmFields(Component proxy, AmmoDef def)
        {
            SetBoolField(proxy, "antiShipMissile", true);

            float range = def.Range > 0f ? def.Range : DemoFloat(def, "missileRange");
            float speed = def.Speed > 0f ? def.Speed : DemoFloat(def, "missileSpeed");
            float damage = def.Damage > 0f ? def.Damage : DemoFloat(def, "missileDamage");
            float pen = def.Penetration > 0f ? def.Penetration : DemoFloat(def, "missilePenetration");
            int count = def.Count > 0 ? def.Count : (int)DemoFloat(def, "missileCount");
            float launch = def.AttackRangeMeters > 0f ? def.AttackRangeMeters : DemoFloat(def, "missileLaunchDistance");

            if (range > 0f) SetFloatField(proxy, "missileRange", range);
            if (speed > 0f) SetFloatField(proxy, "missileSpeed", speed);
            if (damage > 0f) SetFloatField(proxy, "missileDamage", damage);
            if (pen > 0f) SetFloatField(proxy, "missilePenetration", pen);
            if (count > 0) SetIntField(proxy, "missileCount", count);
            if (launch <= 0f && range > 0f) launch = Mathf.Min(range * 0.5f, Fa18Tuning.DeployKeyLaunchMinMeters);
            if (launch > 0f)
            {
                float cap = range > 0f ? range : launch;
                SetFloatField(proxy, "missileLaunchDistance", Mathf.Clamp(launch, 100f, cap));
            }

            // 攻击半径/火力：取「现在值」和弹药值的较大者，避免把 demo 自己的机炮参数改小
            if (range > 0f) SetMaxFloatField(proxy, "attackRadius", range);
            else if (launch > 0f) SetMaxFloatField(proxy, "attackRadius", launch);
            if (damage > 0f) SetMaxFloatField(proxy, "firepower", damage);
            float interval = def.Rpm > 0f ? 60f / def.Rpm : 0f;
            if (interval > 0f) SetFloatFieldIfExists(proxy, "attackInterval", interval);
        }

        private static void WriteAamFields(Component proxy, AmmoDef def)
        {
            SetBoolField(proxy, "antiAirMissile", true);

            float range = def.Range > 0f ? def.Range : DemoFloat(def, "aamRange");
            float speed = def.Speed > 0f ? def.Speed : DemoFloat(def, "aamSpeed");
            float damage = def.Damage > 0f ? def.Damage : DemoFloat(def, "aamDamage");
            int count = def.Count > 0 ? def.Count : (int)DemoFloat(def, "aamCount");
            float launch = def.AttackRangeMeters > 0f ? def.AttackRangeMeters : DemoFloat(def, "aamLaunchDistance");

            if (range > 0f) SetFloatField(proxy, "aamRange", range);
            if (speed > 0f) SetFloatField(proxy, "aamSpeed", speed);
            if (damage > 0f) SetFloatField(proxy, "aamDamage", damage);
            if (count > 0) SetIntField(proxy, "aamCount", count);
            if (launch <= 0f && range > 0f) launch = Mathf.Min(range * 0.5f, Fa18Tuning.AamLaunchMinMeters);
            if (launch > 0f)
            {
                float cap = range > 0f ? range : launch;
                SetFloatField(proxy, "aamLaunchDistance", Mathf.Clamp(launch, 200f, cap));
            }
            if (range > 0f) SetMaxFloatField(proxy, "attackRadius", range);
            if (damage > 0f) SetMaxFloatField(proxy, "firepower", damage);
            float wave = def.Rpm > 0f ? 60f / def.Rpm : 0f;
            if (wave > 0f) SetFloatFieldIfExists(proxy, "aamWaveInterval", wave);
        }

        private static void SyncMissileLaunched(Aircraft_Rts plane, Component proxy)
        {
            if (!ReadBoolField(proxy, "missileLaunched")) return;
            // 只有「已落地/未出击」时才复位，避免空中把 demo 的已发射标记洗掉导致重复齐射
            bool grounded = true;
            try
            {
                object squadron = FindField(typeof(Aircraft_Rts), "squadron", AllInstance).GetValue(plane);
                if (squadron != null)
                {
                    PropertyInfo statusProp = squadron.GetType().GetProperty("status", AllInstance);
                    string status = statusProp != null ? statusProp.GetValue(squadron, null).ToString() : "";
                    grounded = status == "Idle" || status == "Landing" || status == "Entering";
                }
            }
            catch (Exception)
            {
                grounded = true;
            }
            if (!grounded) return;
            SetBoolField(proxy, "missileLaunched", false);
            if (Suite.Log != null)
                Suite.Log.LogInfo(LogPrefix + "已复位 " + plane.name + " 的 fa18 missileLaunched（可再次齐射）");
        }

        private static bool LooksAirToAir(AmmoDef def)
        {
            string text = ((def.Id ?? "") + " " + (def.Name ?? "") + " " + (def.ShortId ?? "")).ToLowerInvariant();
            return text.Contains("aam") || text.Contains("air-to-air") || text.Contains("airtoair") ||
                   text.Contains("空空") || text.Contains("sidewinder");
        }

        private static float DemoFloat(AmmoDef def, string field)
        {
            if (def == null || def.DemoValues == null) return 0f;
            object value;
            if (!def.DemoValues.TryGetValue(field, out value) || value == null) return 0f;
            try { return Convert.ToSingle(value, CultureInfo.InvariantCulture); }
            catch (Exception) { return 0f; }
        }

        // =================================================================
        // 功能点 4：火控雷达（用 fa18 的锁定）
        // =================================================================

        /// <summary>
        /// 用 fa18 的火控锁定目标：写 PartMissileLockSystem.Target（public static Component）和
        /// 它私有的 manualTarget 字段。fa18 不可用 / 没有雷达（CanLock=false）时返回 false，
        /// 调用方继续走原版锁定路径。
        /// </summary>
        internal static bool TryLock(Ship_Manager target)
        {
            if (!Available || target == null) return false;
            try
            {
                EnsureMembers();
                if (!ReadStaticBoolProp(_canLockProp)) return false;
                EnsureLockInstance();
                if (_lockInstance == null || _lockTargetField == null) return false;

                // PartMissileLockSystem.Target 是只读属性（get { return s_instance.target; }），
                // 所以必须写它背后的私有字段 target；manualTarget 也一起写，让它的自动选目标优先用我们给的目标。
                _lockTargetField.SetValue(_lockInstance, target);
                if (_manualTargetField != null)
                {
                    _manualTargetField.SetValue(_lockInstance, target);
                }
                return true;
            }
            catch (Exception ex)
            {
                WarnOnce("fa18 火控锁定失败: " + ex.Message);
                return false;
            }
        }

        /// <summary>
        /// 让 fa18 电子战进入雷达静默（普通干扰弹发射时会自动做 15s，这里供插件手动调用）。
        /// </summary>
        internal static void SilenceFa18Radar(float seconds)
        {
            if (!Available || seconds <= 0f) return;
            try
            {
                EnsureMembers();
                if (_silenceRadarMethod != null)
                {
                    _silenceRadarMethod.Invoke(null, new object[] { seconds });
                }
            }
            catch (Exception ex)
            {
                WarnOnce("fa18 雷达静默失败: " + ex.Message);
            }
        }

        // =================================================================
        // 功能点 5：AAM/ASM 发射交给 demo
        // =================================================================

        /// <summary>
        /// 插件侧要发射空基导弹时先问 fa18：返回 true 表示这一发已交给 demo，调用方跳过延时投放回退。
        ///   · target != null（舰船）：反舰（ASM）→ PartAircraftMissileRunner.TryStartAutoAttack(proxy,target)，
        ///     失败再退化到 PartMissileLockSystem.TryLaunchSquadron(false)；
        ///   · target == null：防空（AAM）→ 检查 proxy 的 antiAirMissile 与 PartAircraftAamRunner
        ///     （它的 Update 会自动搜索雷达表并发射），有则视为接管。
        /// 发射前会用 PartFleetDatalink.Refresh() 补目标、并用 TryLock 把目标告诉 fa18 火控。
        /// </summary>
        internal static bool FeedLaunch(Aircraft_Rts plane, AirWeapon airWeapon, Ship_Manager target, out string how)
        {
            how = null;
            if (!Available)
            {
                how = "fa18 缺席";
                return false;
            }
            if (plane == null || airWeapon == null)
            {
                how = "参数为空";
                return false;
            }
            try
            {
                EnsureMembers();
                AirWeapon_Bomb bomb = airWeapon as AirWeapon_Bomb;
                if (bomb == null)
                {
                    how = "非炸弹类挂点";
                    return false;
                }
                GameCompat.RocketInfo info = GameCompat.GetRocket(bomb);
                if (info == null || !info.IsMissile)
                {
                    how = "该挂点不是导弹";
                    return false;
                }

                Component proxy = FindProxy(plane.gameObject);
                if (proxy == null)
                {
                    how = "飞机上没有 PartAircraftProxy";
                    return false;
                }

                FeedDatalink();

                if (target != null)
                {
                    return FeedAntiShip(plane, proxy, target, out how);
                }
                return FeedAntiAir(plane, proxy, out how);
            }
            catch (Exception ex)
            {
                WarnOnce("fa18 发射适配失败: " + ex.Message);
                how = "异常: " + ex.Message;
                return false;
            }
        }

        private static bool FeedAntiShip(Aircraft_Rts plane, Component proxy, Ship_Manager target, out string how)
        {
            how = null;
            if (!ReadBoolField(proxy, "antiShipMissile"))
            {
                how = "proxy 未启用反舰导弹";
                return false;
            }
            float range = ReadFloatField(proxy, "missileRange");
            if (range > 0f)
            {
                float dist = Vector3.Distance(plane.transform.position, target.transform.position);
                if (dist > range)
                {
                    how = "超出 demo 反舰射程 " + range.ToString("F0") + "m";
                    return false;
                }
            }

            TryLock(target);
            object runner = RunnerInstance();
            if (runner != null && _tryStartAutoAttack != null)
            {
                try
                {
                    _tryStartAutoAttack.Invoke(runner, new object[] { proxy, target });
                    how = "PartAircraftMissileRunner.TryStartAutoAttack";
                    return true;
                }
                catch (Exception ex)
                {
                    WarnOnce("TryStartAutoAttack 调用失败（改试 TryLaunchSquadron）: " + ex.Message);
                }
            }
            if (_tryLaunchSquadron != null)
            {
                try
                {
                    _tryLaunchSquadron.Invoke(null, new object[] { false });
                    how = "PartMissileLockSystem.TryLaunchSquadron(false)";
                    return true;
                }
                catch (Exception ex)
                {
                    WarnOnce("TryLaunchSquadron 调用失败: " + ex.Message);
                }
            }
            how = "demo 反舰发射入口不可用";
            return false;
        }

        private static bool FeedAntiAir(Aircraft_Rts plane, Component proxy, out string how)
        {
            how = null;
            if (!ReadBoolField(proxy, "antiAirMissile"))
            {
                how = "proxy 未启用空空导弹";
                return false;
            }
            float range = ReadFloatField(proxy, "aamRange");
            Component locked = GetLockedTarget();
            if (locked != null && range > 0f)
            {
                float dist = Vector3.Distance(plane.transform.position, locked.transform.position);
                if (dist > range)
                {
                    how = "超出 demo 空空射程 " + range.ToString("F0") + "m";
                    return false;
                }
            }

            // demo 的 AAM 由 PartAircraftAamRunner.Update 自动从雷达表选目标/发射，
            // 只要它挂在飞机上且 proxy 启用了 AAM，就视为 demo 接管，调用方不要再生成直线弹。
            bool hasAamRunner = HasComponent(plane.gameObject, _aamRunnerType);
            if (hasAamRunner)
            {
                how = "PartAircraftAamRunner 自动接管";
                return true;
            }

            // 兼容旧版 demo：没有 AAM runner 时，让反舰 runner 转成中队自动攻击（仅舰船目标有效）
            how = "demo 空空 runner 缺席";
            return false;
        }

        private static void FeedDatalink()
        {
            if (_fleetRefresh == null) return;
            try { _fleetRefresh.Invoke(null, null); }
            catch (Exception) { }
        }

        // =================================================================
        // 反射小工具
        // =================================================================

        private static void EnsureLockInstance()
        {
            if (_lockInstance != null) return;
            if (_lockType == null) return;
            try
            {
                UnityEngine.Object found = UnityEngine.Object.FindObjectOfType(_lockType);
                _lockInstance = found as Component;
            }
            catch (Exception)
            {
                try
                {
                    UnityEngine.Object[] all = UnityEngine.Object.FindObjectsOfType(_lockType);
                    if (all != null && all.Length > 0) _lockInstance = all[0] as Component;
                }
                catch (Exception) { }
            }
        }

        private static object RunnerInstance()
        {
            if (_runnerType == null) return null;
            try
            {
                if (_runnerInstanceProp != null) return _runnerInstanceProp.GetValue(null, null);
                if (_runnerInstanceField != null) return _runnerInstanceField.GetValue(null);
            }
            catch (Exception) { }
            return null;
        }

        private static Component GetLockedTarget()
        {
            try
            {
                if (_lockTargetProp != null)
                {
                    object value = _lockTargetProp.GetValue(null, null);
                    if (value is Component) return (Component)value;
                }
            }
            catch (Exception) { }
            return null;
        }

        private static Ship_Manager FindPlayerShip(RunTime_Manager rt)
        {
            if (rt == null) return null;
            try
            {
                FieldInfo shipField = typeof(RunTime_Manager).GetField("ship", AllInstance);
                Ship_Manager ship = shipField != null ? shipField.GetValue(rt) as Ship_Manager : null;
                if (ship != null && ship.isAlive) return ship;
            }
            catch (Exception) { }

            if (rt.ships != null)
            {
                for (int i = 0; i < rt.ships.Count; i++)
                {
                    Ship_Manager s = rt.ships[i];
                    if (s != null && s.isAlive)
                    {
                        bool isPlayer;
                        try { isPlayer = s.IsPlayer; } catch (Exception) { isPlayer = false; }
                        if (isPlayer) return s;
                    }
                }
            }
            return null;
        }

        private static Component FindProxy(GameObject go)
        {
            if (go == null || _proxyType == null) return null;
            try
            {
                Component c = go.GetComponent(_proxyType);
                if (c != null) return c;
                Component[] children = go.GetComponentsInChildren(_proxyType, true);
                return children != null && children.Length > 0 ? children[0] : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static bool HasComponent(GameObject go, Type type)
        {
            if (go == null || type == null) return false;
            try
            {
                if (go.GetComponent(type) != null) return true;
                return go.GetComponentInChildren(type, true) != null;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static FieldInfo FindField(Type type, string name, BindingFlags flags)
        {
            Type t = type;
            while (t != null && t != typeof(object))
            {
                try
                {
                    FieldInfo field = t.GetField(name, flags);
                    if (field != null) return field;
                }
                catch (Exception) { }
                t = t.BaseType;
            }
            return null;
        }

        private static MethodInfo FindMethod(Type type, string name, BindingFlags flags, Type[] parameters)
        {
            try
            {
                if (parameters == null) return type.GetMethod(name, flags);
                return type.GetMethod(name, flags, null, parameters, null);
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static FieldInfo ProxyField(Component proxy, string name)
        {
            if (proxy == null || string.IsNullOrEmpty(name)) return null;
            FieldInfo cached;
            if (ProxyFields.TryGetValue(name, out cached)) return cached;
            FieldInfo found = FindField(proxy.GetType(), name, AllInstance);
            if (found != null) ProxyFields[name] = found;
            return found;
        }

        private static bool ReadBoolField(Component proxy, string name)
        {
            FieldInfo f = ProxyField(proxy, name);
            if (f == null) return false;
            try
            {
                object value = f.GetValue(proxy);
                return value is bool && (bool)value;
            }
            catch (Exception) { return false; }
        }

        private static float ReadFloatField(Component proxy, string name)
        {
            FieldInfo f = ProxyField(proxy, name);
            if (f == null) return 0f;
            try
            {
                object value = f.GetValue(proxy);
                return value == null ? 0f : Convert.ToSingle(value, CultureInfo.InvariantCulture);
            }
            catch (Exception) { return 0f; }
        }

        private static void SetBoolField(Component proxy, string name, bool value)
        {
            FieldInfo f = ProxyField(proxy, name);
            if (f == null || f.FieldType != typeof(bool)) return;
            try { f.SetValue(proxy, value); } catch (Exception) { }
        }

        private static void SetFloatField(Component proxy, string name, float value)
        {
            FieldInfo f = ProxyField(proxy, name);
            if (f == null || f.FieldType != typeof(float)) return;
            try { f.SetValue(proxy, value); } catch (Exception) { }
        }

        private static void SetFloatFieldIfExists(Component proxy, string name, float value)
        {
            FieldInfo f = ProxyField(proxy, name);
            if (f == null) return;
            try
            {
                if (f.FieldType == typeof(float)) f.SetValue(proxy, value);
            }
            catch (Exception) { }
        }

        private static void SetMaxFloatField(Component proxy, string name, float value)
        {
            FieldInfo f = ProxyField(proxy, name);
            if (f == null || f.FieldType != typeof(float)) return;
            try
            {
                float current = Convert.ToSingle(f.GetValue(proxy), CultureInfo.InvariantCulture);
                if (value > current) f.SetValue(proxy, value);
            }
            catch (Exception) { }
        }

        private static void SetIntField(Component proxy, string name, int value)
        {
            FieldInfo f = ProxyField(proxy, name);
            if (f == null || f.FieldType != typeof(int)) return;
            try { f.SetValue(proxy, value); } catch (Exception) { }
        }

        private static bool ReadStaticBoolProp(PropertyInfo prop)
        {
            if (prop == null) return false;
            try
            {
                object value = prop.GetValue(null, null);
                return value is bool && (bool)value;
            }
            catch (Exception) { return false; }
        }

        private static float ReadStaticFloatProp(PropertyInfo prop)
        {
            if (prop == null) return 0f;
            try
            {
                object value = prop.GetValue(null, null);
                return value == null ? 0f : Convert.ToSingle(value, CultureInfo.InvariantCulture);
            }
            catch (Exception) { return 0f; }
        }

        private static void LogStatus(RunTime_Manager rt, Ship_Manager player)
        {
            if (Suite.Log == null) return;
            try
            {
                int targets = 0;
                int contacts = 0;
                if (_radarTargetsField != null)
                {
                    IList list = _radarTargetsField.GetValue(null) as IList;
                    targets = list != null ? list.Count : 0;
                }
                if (_radarContactsField != null)
                {
                    IList list = _radarContactsField.GetValue(null) as IList;
                    contacts = list != null ? list.Count : 0;
                }
                float gain = ReadStaticFloatProp(_playerGainProp);
                int chaff = player != null ? ChaffRemaining(player) : 0;
                int cap = player != null ? ChaffCapacity(player) : 0;
                bool online = ReadStaticBoolProp(_fleetOnlineProp);
                bool decoyWorks = ReadStaticBoolProp(_playerDecoyProp);
                float silenced = ReadStaticFloatProp(_silenceRemainProp);
                int shared = 0;
                if (_fleetSharedProp != null)
                {
                    try
                    {
                        object value = _fleetSharedProp.GetValue(null, null);
                        shared = value == null ? 0 : Convert.ToInt32(value, CultureInfo.InvariantCulture);
                    }
                    catch (Exception) { shared = 0; }
                }
                Suite.Log.LogInfo(LogPrefix + "状态：雷达目标 " + targets + " / 舰船接触 " + contacts +
                                  " gain=" + gain.ToString("F1") +
                                  " 数据链在线=" + (online ? "是" : "否") + "(共享" + shared + ")" +
                                  " 干扰弹 " + chaff + "/" + cap + " 有效=" + (decoyWorks ? "是" : "否") +
                                  " 静默=" + silenced.ToString("F1") + "s" +
                                  " 推送 " + PushedTargets.Count + "/" + PushedContacts.Count);
            }
            catch (Exception)
            {
                // 日志失败无影响
            }
        }

        private static readonly HashSet<string> WarnedKeys = new HashSet<string>(StringComparer.Ordinal);

        private static void WarnOnce(string message)
        {
            string key = message ?? "unknown";
            if (!WarnedKeys.Add(key)) return;
            if (Suite.Log != null) Suite.Log.LogWarning(LogPrefix + message);
        }

        // ---- 供统一的「信息链」HUD 读取（m19680） ----

        /// <summary>EW 类型。</summary>
        internal static Type EwType
        {
            get { return _ewType; }
        }

        /// <summary>玩家雷达增益。</summary>
        internal static float PlayerGain
        {
            get
            {
                try
                {
                    if (_playerGainProp == null) return 0f;
                    object v = _playerGainProp.GetValue(null, null);
                    return v is float ? (float)v : Convert.ToSingle(v);
                }
                catch { return 0f; }
            }
        }

        /// <summary>舰队数据链是否在线。</summary>
        internal static bool FleetOnline
        {
            get
            {
                try
                {
                    if (_fleetOnlineProp == null) return false;
                    object v = _fleetOnlineProp.GetValue(null, null);
                    return v is bool && (bool)v;
                }
                catch { return false; }
            }
        }

        /// <summary>已推送的接触点数量。</summary>
        internal static int ContactCount
        {
            get { return PushedContacts.Count; }
        }

        /// <summary>计算三个波段的距离。</summary>
        internal static void BandRanges(float gain, out float longMeters, out float mediumMeters, out float shortMeters)
        {
            longMeters = Fa18Tuning.LongBand(gain);
            mediumMeters = Fa18Tuning.MediumBand(gain);
            shortMeters = Fa18Tuning.ShortBand(gain);
        }

        /// <summary>
        /// m24256：把 fa18 的舰船接触表（RadarContacts）读出来给信息链 HUD 用。
        /// band：0=短波（X 波段·可见光）/1=中波（S 波段）/2=长波（米波）。
        /// </summary>
        internal static int CollectContacts(List<Ship_Manager> ships, List<int> bands, int max)
        {
            if (ships == null || bands == null) return 0;
            ships.Clear();
            bands.Clear();
            if (_radarContactsField == null || _contactTargetField == null) return 0;

            IList list = null;
            try { list = _radarContactsField.GetValue(null) as IList; } catch (Exception) { }
            if (list == null) return 0;

            for (int i = 0; i < list.Count && ships.Count < max; i++)
            {
                object contact = list[i];
                if (contact == null) continue;

                Component target = null;
                try { target = _contactTargetField.GetValue(contact) as Component; } catch (Exception) { }
                if (target == null) continue;

                Ship_Manager s = target as Ship_Manager;
                if (s == null) s = target.GetComponentInParent<Ship_Manager>();
                if (s == null) continue;

                int band = 1;
                if (_contactBandField != null)
                {
                    try
                    {
                        object b = _contactBandField.GetValue(contact);
                        if (b != null) band = Convert.ToInt32(b);
                    }
                    catch (Exception) { }
                }

                ships.Add(s);
                bands.Add(band);
            }
            return ships.Count;
        }

        private static Ship_Manager FindPlayerShip()
        {
            try
            {
                if (RunTime_Manager.instance == null) return null;
                List<Ship_Manager> ships = RunTime_Manager.instance.ships;
                if (ships == null) return null;
                for (int i = 0; i < ships.Count; i++)
                {
                    Ship_Manager s = ships[i];
                    if (s != null && s.IsPlayer && s.isAlive) return s;
                }
            }
            catch { }
            return null;
        }

        /// <summary>安全读取干扰弹容量。</summary>
        internal static int ChaffCapacitySafe()
        {
            Ship_Manager s = FindPlayerShip();
            return s == null ? 0 : ChaffCapacity(s);
        }

        /// <summary>安全读取剩余干扰弹。</summary>
        internal static int ChaffRemainingSafe()
        {
            Ship_Manager s = FindPlayerShip();
            return s == null ? 0 : ChaffRemaining(s);
        }

        // =================================================================
        // AAM 多目标齐射支持（AamSalvo 使用）
        // =================================================================

        private static FieldInfo _aamStatesField;     // PartAircraftAamRunner.s_states
        private static MethodInfo _aamGetState;       // PartAircraftAamRunner.GetState(squadron)
        private static MethodInfo _aamLaunch;         // PartAircraftAamRunner.LaunchAam(target, distance, secondary)
        private static FieldInfo _aamStateAmmo, _aamStatePrimary, _aamStateSecondary;
        private static FieldInfo _aamStateNextWave, _aamStateActive, _aamStateLaunchReady;
        private static bool _aamMembersReady;

        private static void EnsureAamMembers()
        {
            if (_aamMembersReady) return;
            _aamMembersReady = true;
            try
            {
                Type runner = _aamRunnerType;
                if (runner == null) return;
                _aamGetState = runner.GetMethod("GetState", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                _aamLaunch = runner.GetMethod("LaunchAam", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                _aamStatesField = runner.GetField("s_states", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                Type st = runner.GetNestedType("PartAircraftAamSquadState", BindingFlags.Public | BindingFlags.NonPublic);
                if (st != null)
                {
                    _aamStateAmmo = st.GetField("Ammo");
                    _aamStatePrimary = st.GetField("PrimaryAmmo");
                    _aamStateSecondary = st.GetField("SecondaryAmmo");
                    _aamStateNextWave = st.GetField("NextWave");
                    _aamStateActive = st.GetField("Active");
                    _aamStateLaunchReady = st.GetField("LaunchReadyTime");
                }
                if (!_loggedAamReady && _aamGetState != null && _aamLaunch != null)
                {
                    _loggedAamReady = true;
                    Suite.Log.LogInfo("[AAM] 已接上 fa18 空空导弹发射器（多目标齐射可用）");
                }
            }
            catch (Exception ex)
            {
                WarnOnce("AAM 反射初始化失败: " + ex.Message);
            }
        }

        private static bool _loggedAamReady;

        /// <summary>空空导弹齐射是否可用。</summary>
        internal static bool AamSalvoAvailable
        {
            get
            {
                if (!Available) return false;
                EnsureAamMembers();
                return _aamGetState != null && _aamLaunch != null && _aamStatesField != null;
            }
        }

        /// <summary>某个中队的 demo AAM 状态（没有就返回 null）。</summary>
        private static object AamStateOf(Squadron sq)
        {
            if (sq == null || _aamGetState == null) return null;
            try { return _aamGetState.Invoke(null, new object[] { sq }); }
            catch (Exception) { return null; }
        }

        /// <summary>读取机队的空空导弹余弹。</summary>
        internal static int AamAmmoOf(Squadron sq)
        {
            if (!AamSalvoAvailable) return 0;
            object st = AamStateOf(sq);
            if (st == null) return 0;
            try { return _aamStateAmmo != null ? Convert.ToInt32(_aamStateAmmo.GetValue(st)) : 0; }
            catch (Exception) { return 0; }
        }

        /// <summary>该中队是否已由 demo 初始化（起飞后才初始化）。</summary>
        internal static bool AamReadyOf(Squadron sq, out float launchReadyTime)
        {
            launchReadyTime = 0f;
            if (!AamSalvoAvailable) return false;
            object st = AamStateOf(sq);
            if (st == null) return false;
            try
            {
                bool active = _aamStateActive == null || Convert.ToBoolean(_aamStateActive.GetValue(st));
                if (_aamStateLaunchReady != null) launchReadyTime = Convert.ToSingle(_aamStateLaunchReady.GetValue(st));
                return active;
            }
            catch (Exception) { return false; }
        }

        /// <summary>读取机队下一波齐射时间。</summary>
        internal static float AamNextWaveOf(Squadron sq)
        {
            if (!AamSalvoAvailable) return 0f;
            object st = AamStateOf(sq);
            if (st == null) return 0f;
            try { return _aamStateNextWave != null ? Convert.ToSingle(_aamStateNextWave.GetValue(st)) : 0f; }
            catch (Exception) { return 0f; }
        }

        /// <summary>设置机队下一波齐射时间。</summary>
        internal static void SetAamNextWave(Squadron sq, float time)
        {
            if (!AamSalvoAvailable) return;
            object st = AamStateOf(sq);
            if (st == null) return;
            try { if (_aamStateNextWave != null) _aamStateNextWave.SetValue(st, time); }
            catch (Exception) { }
        }

        /// <summary>扣掉齐射用的弹药（主弹优先，其次副弹），返回是否扣成功。</summary>
        internal static bool ConsumeAam(Squadron sq, int count)
        {
            if (!AamSalvoAvailable || count <= 0) return false;
            object st = AamStateOf(sq);
            if (st == null) return false;
            try
            {
                int primary = _aamStatePrimary != null ? Convert.ToInt32(_aamStatePrimary.GetValue(st)) : 0;
                int secondary = _aamStateSecondary != null ? Convert.ToInt32(_aamStateSecondary.GetValue(st)) : 0;
                if (primary + secondary < count) return false;
                int takePrimary = Mathf.Min(primary, count);
                int takeSecondary = count - takePrimary;
                if (_aamStatePrimary != null) _aamStatePrimary.SetValue(st, primary - takePrimary);
                if (_aamStateSecondary != null) _aamStateSecondary.SetValue(st, secondary - takeSecondary);
                if (_aamStateAmmo != null) _aamStateAmmo.SetValue(st, primary - takePrimary + secondary - takeSecondary);
                return true;
            }
            catch (Exception) { return false; }
        }

        /// <summary>用 demo 自己的发射器把一枚 AAM 打向指定目标（走它的模型/制导/命中判定）。</summary>
        internal static bool LaunchAamAt(Aircraft_Rts plane, Component target, bool secondary, out string how)
        {
            how = null;
            if (!AamSalvoAvailable)
            {
                how = "fa18 AAM 发射器缺席";
                return false;
            }
            if (plane == null || target == null)
            {
                how = "参数为空";
                return false;
            }
            try
            {
                Component proxy = FindProxy(plane.gameObject);
                if (proxy == null)
                {
                    how = "飞机上没有 PartAircraftProxy";
                    return false;
                }
                Component runner = null;
                try { runner = plane.GetComponent(_aamRunnerType); } catch (Exception) { }
                if (runner == null)
                {
                    try { runner = plane.GetComponentInChildren(_aamRunnerType, true); } catch (Exception) { }
                }
                if (runner == null)
                {
                    how = "飞机上没有 PartAircraftAamRunner";
                    return false;
                }

                float dist = Vector3.Distance(plane.transform.position, target.transform.position);
                _aamLaunch.Invoke(runner, new object[] { target, dist, secondary });
                how = "PartAircraftAamRunner.LaunchAam";
                return true;
            }
            catch (Exception ex)
            {
                how = "异常: " + ex.Message;
                WarnOnce("AAM 发射失败: " + ex.Message);
                return false;
            }
        }

        /// <summary>该飞机的 AAM 射程（读 proxy.aamRange，读不到返回 0）。</summary>
        internal static float AamRangeOf(Aircraft_Rts plane)
        {
            if (plane == null) return 0f;
            try
            {
                Component proxy = FindProxy(plane.gameObject);
                if (proxy == null) return 0f;
                return ReadFloatField(proxy, "aamRange");
            }
            catch (Exception) { return 0f; }
        }

        /// <summary>当前雷达表里可打的点（敌舰 / 来袭导弹），按距离从近到远。</summary>
        internal static int CollectAamTargets(Ship_Manager owner, float maxMeters, float minMeters,
                                             float maxAngle, Aircraft_Rts from, List<Component> outList)
        {
            if (outList == null) return 0;
            outList.Clear();
            if (_radarTargetsField == null) return 0;
            IList list = null;
            try { list = _radarTargetsField.GetValue(null) as IList; } catch (Exception) { }
            if (list == null) return 0;

            int playerTeam = 0;
            try { playerTeam = RunTime_Manager.instance.GetPlayerTeam(); } catch (Exception) { }

            Vector3 origin = from != null ? from.transform.position : (owner != null ? owner.transform.position : Vector3.zero);
            Vector3 forward = from != null ? from.transform.forward : Vector3.forward;

            for (int i = 0; i < list.Count; i++)
            {
                Component c = list[i] as Component;
                if (c == null) continue;
                if (from != null && (c == (Component)from || c.transform.IsChildOf(from.transform))) continue;

                Ship_Manager ship = c as Ship_Manager;
                if (ship == null) ship = c.GetComponentInParent<Ship_Manager>();
                if (ship != null)
                {
                    if (!ship.isAlive) continue;
                    if (ship.team == playerTeam) continue;
                }

                float dist = Vector3.Distance(origin, c.transform.position);
                if (dist > maxMeters) continue;
                if (dist < minMeters) continue;
                float angle = Vector3.Angle(forward, c.transform.position - origin);
                if (angle > maxAngle) continue;

                bool dup = false;
                for (int k = 0; k < outList.Count; k++)
                {
                    if (outList[k] == c) { dup = true; break; }
                }
                if (dup) continue;
                outList.Add(c);
            }

            // 按距离排序（近的优先）
            for (int i = 1; i < outList.Count; i++)
            {
                Component key = outList[i];
                float kd = Vector3.Distance(origin, key.transform.position);
                int j = i - 1;
                while (j >= 0 && Vector3.Distance(origin, outList[j].transform.position) > kd)
                {
                    outList[j + 1] = outList[j];
                    j--;
                }
                outList[j + 1] = key;
            }
            return outList.Count;
        }
    }
}
