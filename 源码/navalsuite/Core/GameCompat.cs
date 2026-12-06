using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace NavalSuite
{
    /// <summary>
    /// 跨游戏版本兼容层。
    ///
    /// 背景：
    ///   · 旧版（<旧项目根>）的 Assembly-CSharp 是我们自己重建过的，里面被我们加过
    ///     Ship_Manager.playerVisualContact / playerRadarContact、SetPlayerContacts、
    ///     AirWeapon_Bomb.attackRange/rocketSpeed/salvo、DockBatcher 等成员。
    ///   · 新版本（<游戏目录>，0.20.4 + fa18 demo）是**原版编译**，这些成员都不存在，
    ///     而且我们不想再改新版本的 Assembly-CSharp（用户要求「尽可能以插件的形式移植」）。
    ///   · 所以凡是旧版靠"改 ACS 字段"实现的东西，这里全部改成：
    ///       1) 先反射探测旧版成员，有就用（旧版行为完全不变）；
    ///       2) 没有就把状态存在插件侧（ConditionalWeakTable / 组件），
    ///          再由插件侧的 Harmony 补丁把判定打进原版逻辑。
    ///
    /// 约定：本文件只能出现**两个版本都存在**的游戏类型（Ship_Manager / PartAttribute /
    /// Weapon_Turrent / AirWeapon_Bomb），其余全部走反射，保证同一份插件源码能同时编过新旧版本。
    /// </summary>
    internal static class GameCompat
    {
        private const BindingFlags AllInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags AllStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        // =================================================================
        // 一、雷达 / 目视接触
        // =================================================================

        private sealed class ContactState
        {
            /// <summary>视觉接触标记。</summary>
            public bool Visual = true;
            /// <summary>雷达接触标记。</summary>
            public bool Radar = true;
        }

        private static readonly ConditionalWeakTable<Ship_Manager, ContactState> Contacts =
            new ConditionalWeakTable<Ship_Manager, ContactState>();

        private static readonly FieldInfo NativeVisualField =
            typeof(Ship_Manager).GetField("playerVisualContact", AllInstance);

        private static readonly FieldInfo NativeRadarField =
            typeof(Ship_Manager).GetField("playerRadarContact", AllInstance);

        private static readonly MethodInfo NativeSetContacts =
            typeof(Ship_Manager).GetMethod("SetPlayerContacts", AllInstance, null,
                new[] { typeof(bool), typeof(bool) }, null);

        // 强类型委托：旧版每 0.25s 每船反射 Invoke + 装箱 object[2]，这里是热路径（插件审计 §8）
        private delegate void SetContactsDelegate(Ship_Manager ship, bool visual, bool radar);
        private static readonly SetContactsDelegate NativeSetContactsFast =
            NativeSetContacts != null
                ? (SetContactsDelegate)Delegate.CreateDelegate(typeof(SetContactsDelegate), NativeSetContacts)
                : null;

        /// <summary>旧版 ACS 是否有原生的接触字段（新版返回 false，接触状态改由插件侧保存）。</summary>
        internal static bool HasNativeContacts
        {
            get { return NativeSetContacts != null || NativeRadarField != null; }
        }

        private static ContactState ContactOf(Ship_Manager ship)
        {
            return Contacts.GetOrCreateValue(ship);
        }

        /// <summary>写入某艘船对玩家阵营的「剪影可见 / 雷达可见」。</summary>
        internal static void SetPlayerContacts(Ship_Manager ship, bool visual, bool radar)
        {
            if (ship == null) return;

            if (NativeSetContactsFast != null)
            {
                try
                {
                    NativeSetContactsFast(ship, visual, radar);
                    return;
                }
                catch (Exception) { }
            }

            if (NativeSetContacts != null)
            {
                try
                {
                    NativeSetContacts.Invoke(ship, new object[] { visual, radar });
                    return;
                }
                catch (Exception) { }
            }

            if (NativeRadarField != null)
            {
                try
                {
                    NativeRadarField.SetValue(ship, radar);
                    if (NativeVisualField != null) NativeVisualField.SetValue(ship, visual);
                    return;
                }
                catch (Exception) { }
            }

            // 新版：接触状态存在插件侧；剪影直接用原版 Ship_Manager.SetVisibleByPlayer 控制。
            ContactState st = ContactOf(ship);
            st.Radar = radar;
            if (st.Visual != visual)
            {
                st.Visual = visual;
                try { ship.SetVisibleByPlayer(visual); }
                catch (Exception) { }
            }
        }

        /// <summary>读取舰船的视觉接触状态，优先使用原版字段。</summary>
        internal static bool VisualContact(Ship_Manager ship)
        {
            if (ship == null) return false;
            if (NativeVisualField != null)
            {
                try { return (bool)NativeVisualField.GetValue(ship); }
                catch (Exception) { }
            }
            return ContactOf(ship).Visual;
        }

        /// <summary>读取舰船的雷达接触状态，优先使用原版字段。</summary>
        internal static bool RadarContact(Ship_Manager ship)
        {
            if (ship == null) return false;
            if (NativeRadarField != null)
            {
                try { return (bool)NativeRadarField.GetValue(ship); }
                catch (Exception) { }
            }
            return ContactOf(ship).Radar;
        }

        /// <summary>把某艘船恢复成「剪影可见 + 雷达可见」（关掉视野 / 卸载时用）。</summary>
        internal static void RestoreContacts(Ship_Manager ship)
        {
            if (ship == null) return;
            SetPlayerContacts(ship, true, true);
        }

        // =================================================================
        // 二、炮塔射程
        // =================================================================

        private static readonly PropertyInfo TurretMaxRangeProp =
            typeof(Weapon_Turrent).GetProperty("maxRange", AllInstance);

        private static readonly FieldInfo TurretLowArcField =
            typeof(Weapon_Turrent).GetField("lowArcRange", AllInstance);

        private static readonly FieldInfo TurretHighArcMaxField =
            typeof(Weapon_Turrent).GetField("highArcMaxRange", AllInstance);

        /// <summary>读炮塔射程（旧版是字段、新版是只读属性，这里统一）。</summary>
        internal static float GetTurretMaxRange(Weapon_Turrent turret)
        {
            if (turret == null) return 0f;
            if (TurretMaxRangeProp != null)
            {
                try { return Convert.ToSingle(TurretMaxRangeProp.GetValue(turret, null)); }
                catch (Exception) { }
            }
            if (TurretLowArcField != null)
            {
                try { return Convert.ToSingle(TurretLowArcField.GetValue(turret)); }
                catch (Exception) { }
            }
            return 0f;
        }

        /// <summary>
        /// 写炮塔射程。
        /// 新版 maxRange 是只读属性，getter 的 IL 是
        ///   IsUsingHighArcTrajectory() ? highArcMaxRange : lowArcRange
        /// 所以直接写这两个字段即可（两个都写，平射/高抛都按新射程走）。
        /// </summary>
        internal static void SetTurretMaxRange(Weapon_Turrent turret, float meters)
        {
            if (turret == null) return;

            if (TurretMaxRangeProp != null && TurretMaxRangeProp.CanWrite)
            {
                try { TurretMaxRangeProp.SetValue(turret, meters, null); return; }
                catch (Exception) { }
            }

            bool written = false;
            if (TurretLowArcField != null)
            {
                try { TurretLowArcField.SetValue(turret, meters); written = true; }
                catch (Exception) { }
            }
            if (TurretHighArcMaxField != null)
            {
                try { TurretHighArcMaxField.SetValue(turret, meters); written = true; }
                catch (Exception) { }
            }

            if (!written)
            {
                MethodInfo setter = TurretMaxRangeProp != null ? TurretMaxRangeProp.GetSetMethod(true) : null;
                if (setter != null)
                {
                    try { setter.Invoke(turret, new object[] { meters }); }
                    catch (Exception) { }
                }
            }
        }

        // =================================================================
        // 三、零件外观（材质 / 颜色）
        // =================================================================

        private static readonly MethodInfo PaChangeMaterial =
            typeof(PartAttribute).GetMethod("ChangeMaterial", AllInstance);

        private static readonly MethodInfo PaChangeColor =
            typeof(PartAttribute).GetMethod("ChangeColor", AllInstance);

        private static readonly MethodInfo PaCopyAppearance =
            typeof(PartAttribute).GetMethod("CopyAppearanceFieldsFrom", AllInstance);

        private static bool _appearanceWarned;

        /// <summary>
        /// 把来源零件的外观套到目标零件上。
        /// 旧版：ChangeMaterial(dockMat) + ChangeColor(src.color, true)。
        /// 新版：PartAttribute.CopyAppearanceFieldsFrom(src)（新版把换材质/颜色合并进了这个方法）。
        /// </summary>
        internal static void ApplyAppearance(PartAttribute dst, PartAttribute src, Material dockMat)
        {
            if (dst == null) return;

            if (src != null && PaCopyAppearance != null)
            {
                try
                {
                    PaCopyAppearance.Invoke(dst, new object[] { src });
                    return;
                }
                catch (Exception ex)
                {
                    WarnAppearanceOnce(ex);
                }
            }

            if (src != null && PaChangeColor != null)
            {
                try { PaChangeColor.Invoke(dst, new object[] { src.color, true }); }
                catch (Exception ex) { WarnAppearanceOnce(ex); }
            }

            if (dockMat != null && PaChangeMaterial != null)
            {
                try { PaChangeMaterial.Invoke(dst, new object[] { new Material(dockMat), false, false }); }
                catch (Exception ex) { WarnAppearanceOnce(ex); }
            }
        }

        private static void WarnAppearanceOnce(Exception ex)
        {
            if (_appearanceWarned) return;
            _appearanceWarned = true;
            if (Suite.Log != null)
            {
                Suite.Log.LogWarning("[兼容] 套用零件外观失败（只提示一次）: " + ex.Message);
            }
        }

        // =================================================================
        // 四、船坞合批（旧版 ACS 的 DockBatcher，新版没有这个类型）
        // =================================================================

        private static readonly Type DockBatcherType = FindType("DockBatcher");
        private static readonly MethodInfo DockBatcherReset = DockBatcherType != null
            ? DockBatcherType.GetMethod("Reset", AllStatic, null, Type.EmptyTypes, null)
            : null;
        private static readonly FieldInfo DockBatcherMinParts = DockBatcherType != null
            ? DockBatcherType.GetField("MinPartsToMerge", AllStatic)
            : null;

        private static bool _dockBatchInfoLogged;

        /// <summary>旧版有 DockBatcher 就 reset；新版没有这个类型，直接跳过（新版不需要手动还原合批）。</summary>
        internal static void ResetDockBatcher()
        {
            if (DockBatcherReset == null)
            {
                if (!_dockBatchInfoLogged)
                {
                    _dockBatchInfoLogged = true;
                    if (Suite.Log != null && DockBatcherType == null)
                    {
                        Suite.Log.LogInfo("[兼容] 当前游戏版本没有 DockBatcher，跳过硬还原（新版不需要）");
                    }
                }
                return;
            }
            try { DockBatcherReset.Invoke(null, null); }
            catch (Exception) { }
        }

        /// <summary>设置码头合批的最小零件数。</summary>
        internal static void SetDockBatchMinParts(int minParts)
        {
            if (DockBatcherMinParts == null) return;
            try { DockBatcherMinParts.SetValue(null, minParts); }
            catch (Exception) { }
        }

        // =================================================================
        // 五、火箭 / 导弹挂点参数
        // =================================================================
        // 旧版把这三个参数直接写在 AirWeapon_Bomb 上，新版没有这些字段，
        // 这里用 ConditionalWeakTable 存（键是挂点组件，组件销毁后自动回收）。

        /// <summary>旧版炸弹的火箭与导弹参数，用弱表挂在组件上。</summary>
        internal sealed class RocketInfo
        {
            /// <summary>攻击距离。</summary>
            public float AttackRange;
            /// <summary>火箭飞行速度。</summary>
            public float RocketSpeed;
            /// <summary>齐射数量。</summary>
            public int Salvo = 1;
            /// <summary>使用的弹药 ID。</summary>
            public string AmmoId;
            /// <summary>true = 导弹（高速直线弹/可交给 demo 模组），false = 火箭弹（原版投弹式齐射）。</summary>
            public bool IsMissile;
            /// <summary>伤害值。</summary>
            public float Damage;
            /// <summary>穿透值。</summary>
            public float Penetration;
            /// <summary>Weapon_Bullet.BulletType 的整数值（避免两个版本枚举字段差异）。</summary>
            public int BulletType;
        }

        private static readonly ConditionalWeakTable<AirWeapon_Bomb, RocketInfo> Rockets =
            new ConditionalWeakTable<AirWeapon_Bomb, RocketInfo>();

        // 旧版本（<旧项目根> 重建的 ACS）里 AirWeapon_Bomb 有这三个字段，游戏自己的
        // Squadron.ReleaseWeapon 直接读它们；新版没有，只能由插件侧读 CWT。
        // 所以两边都写：写得到字段就写字段（旧版原生逻辑继续有效），永远写 CWT（新版插件逻辑用）。
        private static readonly FieldInfo BombAttackRangeField =
            typeof(AirWeapon_Bomb).GetField("attackRange", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        private static readonly FieldInfo BombRocketSpeedField =
            typeof(AirWeapon_Bomb).GetField("rocketSpeed", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        private static readonly FieldInfo BombSalvoField =
            typeof(AirWeapon_Bomb).GetField("salvo", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        /// <summary>写入炸弹的火箭参数并同步原版字段。</summary>
        internal static void SetRocket(AirWeapon_Bomb bomb, float attackRange, float rocketSpeed, int salvo, string ammoId)
        {
            if (bomb == null) return;
            RocketInfo info = Rockets.GetOrCreateValue(bomb);
            info.AttackRange = attackRange;
            info.RocketSpeed = rocketSpeed;
            info.Salvo = salvo < 1 ? 1 : salvo;
            info.AmmoId = ammoId;
            info.IsMissile = false;

            try
            {
                if (BombAttackRangeField != null) BombAttackRangeField.SetValue(bomb, attackRange);
                if (BombRocketSpeedField != null) BombRocketSpeedField.SetValue(bomb, rocketSpeed);
                if (BombSalvoField != null) BombSalvoField.SetValue(bomb, salvo < 1 ? 1 : salvo);
            }
            catch (Exception) { }
        }

        /// <summary>读取炸弹的火箭参数。</summary>
        internal static RocketInfo GetRocket(AirWeapon_Bomb bomb)
        {
            if (bomb == null) return null;
            RocketInfo info;
            return Rockets.TryGetValue(bomb, out info) ? info : null;
        }

        /// <summary>判断炸弹是否按火箭弹处理。</summary>
        internal static bool IsRocket(AirWeapon_Bomb bomb)
        {
            RocketInfo info = GetRocket(bomb);
            return info != null && info.AttackRange > 0f && !info.IsMissile;
        }

        /// <summary>导弹挂点：参数同上，但由插件侧以高速直线弹（或 demo 模组）发射。</summary>
        internal static void SetMissile(AirWeapon_Bomb bomb, float attackRange, float speed,
                                        int salvo, string ammoId, float damage, float penetration, int bulletType)
        {
            if (bomb == null) return;
            RocketInfo info = Rockets.GetOrCreateValue(bomb);
            info.AttackRange = attackRange;
            info.RocketSpeed = speed;
            info.Salvo = salvo < 1 ? 1 : salvo;
            info.AmmoId = ammoId;
            info.IsMissile = true;
            info.Damage = damage;
            info.Penetration = penetration;
            info.BulletType = bulletType;
            try
            {
                if (BombAttackRangeField != null) BombAttackRangeField.SetValue(bomb, attackRange);
                if (BombRocketSpeedField != null) BombRocketSpeedField.SetValue(bomb, speed);
                if (BombSalvoField != null) BombSalvoField.SetValue(bomb, salvo < 1 ? 1 : salvo);
            }
            catch (Exception) { }
        }

        /// <summary>判断炸弹是否按导弹处理。</summary>
        internal static bool IsMissile(AirWeapon_Bomb bomb)
        {
            RocketInfo info = GetRocket(bomb);
            return info != null && info.IsMissile && info.AttackRange > 0f;
        }

        /// <summary>旧版 ACS 的 AirWeapon_Bomb 带 attackRange 字段，原生就能打火箭；新版没有。</summary>
        internal static bool NativeRocketSupport
        {
            get { return BombAttackRangeField != null; }
        }

        /// <summary>清掉某个挂点的火箭/导弹标记（恢复成普通炸弹）。</summary>
        internal static void ClearRocket(AirWeapon_Bomb bomb)
        {
            if (bomb == null) return;
            RocketInfo info;
            if (Rockets.TryGetValue(bomb, out info))
            {
                info.AttackRange = 0f;
                info.IsMissile = false;
            }
            SetRocket(bomb, 0f, 0f, 1, null);
        }

        // =================================================================
        // 工具
        // =================================================================

        		private static int _newEngine = -1;

		/// <summary>
		/// 新版本引擎（0.20.4）：以 Builder_Camera.CanVolumeScale 是否存在判定
		/// （旧版把体积缩放白名单写死在 UpdateEditorGizmo 里，没有这个方法）。
		/// </summary>
		internal static bool IsNewEngine
		{
			get
			{
				if (_newEngine >= 0) return _newEngine != 0;
				bool val = false;
				try
				{
					Type t = FindType("Builder_Camera");
					val = t != null && t.GetMethod("CanVolumeScale", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) != null;
				}
				catch (Exception) { }
				_newEngine = val ? 1 : 0;
				return val;
			}
		}
/// <summary>按简单类型名在所有已加载程序集里找类型（找不到返回 null）。</summary>
        internal static Type FindType(string simpleName)
        {
            if (string.IsNullOrEmpty(simpleName)) return null;
            try
            {
                Assembly[] asms = AppDomain.CurrentDomain.GetAssemblies();
                for (int i = 0; i < asms.Length; i++)
                {
                    Type t = asms[i].GetType(simpleName, false);
                    if (t != null) return t;
                }
                for (int i = 0; i < asms.Length; i++)
                {
                    Type[] types;
                    try { types = asms[i].GetTypes(); }
                    catch (ReflectionTypeLoadException ex)
                    {
                        types = ex.Types;
                        if (types == null) continue;
                    }
                    catch (Exception) { continue; }
                    for (int j = 0; j < types.Length; j++)
                    {
                        if (types[j] != null && types[j].Name == simpleName) return types[j];
                    }
                }
            }
            catch (Exception) { }
            return null;
        }
    }
}
