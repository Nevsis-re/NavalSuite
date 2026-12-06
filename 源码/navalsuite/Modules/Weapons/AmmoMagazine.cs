using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace NavalSuite.Modules.Weapons
{
    /// <summary>
    /// 弹药量（备弹）系统：原版舰炮/防空炮/近防炮/鱼雷都没有弹药字段，
    /// 这里给每门武器加一个「弹仓容量 + 剩余弹量」，打空后不能再开火。
    ///
    /// 容量按用户给的拟合参数算（硬编码，不写配置表）：
    ///   N = N0 * (D/D0)^a * (R/R0)^b     （D=口径 mm，R=射速 发/分）
    ///   中口径舰炮  120 / 127 / 40   / -1.0 / 0.25
    ///   传统防空炮  500 / 35  / 1100 / -0.3 / 0.7
    ///   近防炮      2560/ 30  / 11000/  0.0 / 0.9
    ///   重型鱼雷    20  / 533 / 1    / -0.5 / 0.0
    /// 只受供应舰（2995~2997）的光环回补：见 SupplyAura。
    /// </summary>
    internal static class AmmoMagazine
    {
        /// <summary>是否启用弹药量系统。</summary>
        internal static bool Enabled = true;

        // 拟合参数：N0, D0(mm), R0(发/分), a, b, 下限, 上限
        private const float GunN0 = 120f, GunD0 = 127f, GunR0 = 40f, GunA = -1.0f, GunB = 0.25f;
        private const float GunMin = 8f, GunMax = 4000f;
        private const float AaN0 = 500f, AaD0 = 35f, AaR0 = 1100f, AaA = -0.3f, AaB = 0.7f;
        private const float AaMin = 20f, AaMax = 20000f;
        private const float CiwsN0 = 2560f, CiwsD0 = 30f, CiwsR0 = 11000f, CiwsA = 0.0f, CiwsB = 0.9f;
        private const float CiwsMin = 100f, CiwsMax = 40000f;
        private const float TorpN0 = 20f, TorpD0 = 533f, TorpR0 = 1f, TorpA = -0.5f, TorpB = 0.0f;
        private const float TorpMin = 2f, TorpMax = 400f;

        private static readonly Dictionary<int, int> _cap = new Dictionary<int, int>();
        private static readonly Dictionary<int, int> _remain = new Dictionary<int, int>();
        private static readonly Dictionary<int, float> _frac = new Dictionary<int, float>();
        private static readonly HashSet<int> _emptyNoted = new HashSet<int>();

        /// <summary>读取开关并初始化弹仓缓存。</summary>
        internal static void Init()
        {
            try
            {
                CfgTable world = Tables.Get(Tables.World);
                if (world != null)
                {
                    Enabled = world.GetBool("global", "ammoMagazineEnabled", true);
                    world.SetDefault("global", "ammoMagazineEnabled", "1",
                        "弹药量系统：1=舰炮/防空炮/近防炮/鱼雷有备弹、打空不能开火（只有供应舰 2995~2997 能补）；0=关掉，回到原版无限弹药");
                }
                _cap.Clear();
                _remain.Clear();
                _frac.Clear();
                _emptyNoted.Clear();
                Suite.Log.LogInfo("[弹药] 弹药量系统：" + (Enabled ? "开" : "关"));
            }
            catch (Exception ex)
            {
                Suite.Log.LogWarning("[弹药] 初始化失败（已按关闭处理）: " + ex.Message);
                Enabled = false;
            }
        }

        /// <summary>重载开关并清空弹仓缓存。</summary>
        internal static void OnReload()
        {
            _cap.Clear();
            _remain.Clear();
            _frac.Clear();
            _emptyNoted.Clear();
            try
            {
                CfgTable world = Tables.Get(Tables.World);
                if (world != null) Enabled = world.GetBool("global", "ammoMagazineEnabled", true);
            }
            catch { }
            Suite.Log.LogInfo("[弹药] 配置重载，弹仓数据已清空（重新按武器参数计算）");
        }

        // ------------------------------------------------------------------ 容量

        private static float Fit(float n0, float d0, float r0, float a, float b, float min, float max,
                                 float d, float r)
        {
            if (d <= 0f) d = d0;
            if (r <= 0f) r = r0;
            double n = n0 * Math.Pow(d / d0, a) * Math.Pow(r / r0, b);
            if (n < min) n = min;
            if (n > max) n = max;
            return (float)n;
        }

        private static int CapacityOf(Weapon_Turrent turret)
        {
            if (turret == null) return 0;
            float caliber = turret.caliber;
            float reload = turret.reloadTime;
            float rpm = 60f / Mathf.Max(0.02f, reload);
            // reloadTime 很小 = 高射速近防炮
            if (reload <= 0.2f)
            {
                return Mathf.RoundToInt(Fit(CiwsN0, CiwsD0, CiwsR0, CiwsA, CiwsB, CiwsMin, CiwsMax, caliber, rpm));
            }
            return Mathf.RoundToInt(Fit(GunN0, GunD0, GunR0, GunA, GunB, GunMin, GunMax, caliber, rpm));
        }

        private static int CapacityOf(Weapon_AntiAirGun aa)
        {
            if (aa == null) return 0;
            float caliber = aa.caliber;
            float rpm = aa.rpm;
            if (aa.isCIWS)
            {
                return Mathf.RoundToInt(Fit(CiwsN0, CiwsD0, CiwsR0, CiwsA, CiwsB, CiwsMin, CiwsMax, caliber, rpm));
            }
            return Mathf.RoundToInt(Fit(AaN0, AaD0, AaR0, AaA, AaB, AaMin, AaMax, caliber, rpm));
        }

        private static int CapacityOf(Weapon_Torpedo torp)
        {
            if (torp == null) return 0;
            float caliber = torp.caliber;
            float rpm = 60f / Mathf.Max(0.5f, torp.loadTime);
            return Mathf.RoundToInt(Fit(TorpN0, TorpD0, TorpR0, TorpA, TorpB, TorpMin, TorpMax, caliber, rpm));
        }

        private static int Capacity(Component c)
        {
            if (c == null) return 0;
            int key = c.GetInstanceID();
            int cap;
            if (_cap.TryGetValue(key, out cap)) return cap;

            Weapon_Turrent turret = c as Weapon_Turrent;
            if (turret != null) cap = CapacityOf(turret);
            else
            {
                Weapon_AntiAirGun aa = c as Weapon_AntiAirGun;
                if (aa != null) cap = CapacityOf(aa);
                else
                {
                    Weapon_Torpedo torp = c as Weapon_Torpedo;
                    cap = torp != null ? CapacityOf(torp) : 0;
                }
            }

            if (cap < 1) cap = 1;
            _cap[key] = cap;
            if (!_remain.ContainsKey(key)) _remain[key] = cap;
            return cap;
        }

        // ------------------------------------------------------------------ 查询 / 消耗

        /// <summary>公开的弹仓容量查询。</summary>
        internal static int CapacityOfPublic(Component c) { return Capacity(c); }

        /// <summary>查询剩余弹药数。</summary>
        internal static int Remaining(Component c)
        {
            if (c == null) return 0;
            int key = c.GetInstanceID();
            Capacity(c);
            int v;
            return _remain.TryGetValue(key, out v) ? v : 0;
        }

        /// <summary>判断武器是否已打空。</summary>
        internal static bool IsEmpty(Component c)
        {
            if (!Enabled || c == null) return false;
            return Remaining(c) <= 0;
        }

        /// <summary>消耗一发弹药，成功返回 true。</summary>
        internal static bool ConsumeOne(Component c)
        {
            if (!Enabled || c == null) return true;
            int key = c.GetInstanceID();
            Capacity(c);
            int v;
            if (!_remain.TryGetValue(key, out v) || v <= 0) return false;
            _remain[key] = v - 1;
            if (v - 1 == 0) Suite.Log.LogInfo("[弹药] " + c.gameObject.name + " 打空了（" + Capacity(c) + " 发）");
            return true;
        }

        /// <summary>防空炮是「每秒持续伤害」，按射速折算成每帧消耗。</summary>
        internal static void ConsumeFractional(Weapon_AntiAirGun aa)
        {
            if (!Enabled || aa == null) return;
            int key = aa.GetInstanceID();
            Capacity(aa);
            float rpm = Mathf.Max(1f, aa.rpm);
            float frac;
            _frac.TryGetValue(key, out frac);
            frac += rpm / 60f * Time.deltaTime;
            while (frac >= 1f)
            {
                frac -= 1f;
                if (!ConsumeOne(aa)) { frac = 0f; break; }
            }
            _frac[key] = frac;
        }

        /// <summary>记录一次打空提示，同一武器只提示一次。</summary>
        internal static void NoteEmpty(Component c)
        {
            if (c == null) return;
            int key = c.GetInstanceID();
            if (!_emptyNoted.Add(key)) return;
            Suite.Log.LogInfo("[弹药] " + c.gameObject.name + " 没有备弹了，停止开火（需要供应舰 2995~2997 靠近补给）");
        }

        // ------------------------------------------------------------------ 补给

        /// <summary>给一艘船的全部武器回补 fraction（0~1）比例的备弹，返回回补的武器数。</summary>
        internal static int RefillShip(Ship_Manager ship, float fraction)
        {
            if (!Enabled || ship == null || fraction <= 0f) return 0;
            int touched = 0;
            try
            {
                Weapon_Turrent[] turrets = ship.GetComponentsInChildren<Weapon_Turrent>(true);
                for (int i = 0; i < turrets.Length; i++) if (RefillOne(turrets[i], fraction)) touched++;

                Weapon_AntiAirGun[] aas = ship.GetComponentsInChildren<Weapon_AntiAirGun>(true);
                for (int i = 0; i < aas.Length; i++) if (RefillOne(aas[i], fraction)) touched++;

                Weapon_Torpedo[] torps = ship.GetComponentsInChildren<Weapon_Torpedo>(true);
                for (int i = 0; i < torps.Length; i++) if (RefillOne(torps[i], fraction)) touched++;
            }
            catch (Exception ex)
            {
                Suite.Log.LogWarning("[弹药] 补给失败: " + ex.Message);
            }
            return touched;
        }

        private static bool RefillOne(Component c, float fraction)
        {
            if (c == null) return false;
            int key = c.GetInstanceID();
            int cap = Capacity(c);
            int cur;
            if (!_remain.TryGetValue(key, out cur)) cur = cap;
            if (cur >= cap) return false;
            int add = Mathf.Max(1, Mathf.CeilToInt(cap * fraction));
            int next = Mathf.Min(cap, cur + add);
            _remain[key] = next;
            _emptyNoted.Remove(key);
            return true;
        }

        /// <summary>一条船的弹药概况（诊断用）。</summary>
        internal static string Describe(Ship_Manager ship)
        {
            if (ship == null) return "(null)";
            int n = 0, empty = 0;
            try
            {
                Weapon_Turrent[] turrets = ship.GetComponentsInChildren<Weapon_Turrent>(true);
                for (int i = 0; i < turrets.Length; i++) { n++; if (IsEmpty(turrets[i])) empty++; }
                Weapon_AntiAirGun[] aas = ship.GetComponentsInChildren<Weapon_AntiAirGun>(true);
                for (int i = 0; i < aas.Length; i++) { n++; if (IsEmpty(aas[i])) empty++; }
                Weapon_Torpedo[] torps = ship.GetComponentsInChildren<Weapon_Torpedo>(true);
                for (int i = 0; i < torps.Length; i++) { n++; if (IsEmpty(torps[i])) empty++; }
            }
            catch { }
            return "武器 " + n + " 门，打空 " + empty + " 门";
        }
    }

    /// <summary>弹仓为空时禁止舰炮开火。</summary>
    [HarmonyPatch(typeof(Weapon_Turrent), "get_CanFire")]
    internal static class TurretAmmoBlockPatch
    {
        private static bool Prefix(Weapon_Turrent __instance, ref bool __result)
        {
            if (!AmmoMagazine.Enabled) return true;
            if (!AmmoMagazine.IsEmpty(__instance)) return true;
            AmmoMagazine.NoteEmpty(__instance);
            __result = false;
            return false;
        }
    }

    /// <summary>舰炮开火后扣一发。</summary>
    [HarmonyPatch(typeof(Weapon_Turrent), "Fire")]
    internal static class TurretAmmoConsumePatch
    {
        private static void Postfix(Weapon_Turrent __instance, int __result)
        {
            if (AmmoMagazine.Enabled && __result == 1) AmmoMagazine.ConsumeOne(__instance);
        }
    }

    /// <summary>鱼雷的弹药拦截与消耗。</summary>
    [HarmonyPatch(typeof(Weapon_Torpedo), "Fire")]
    internal static class TorpedoAmmoPatch
    {
        private static bool Prefix(Weapon_Torpedo __instance, ref int __result)
        {
            if (!AmmoMagazine.Enabled) return true;
            if (!AmmoMagazine.IsEmpty(__instance)) return true;
            AmmoMagazine.NoteEmpty(__instance);
            __result = 0;
            return false;
        }

        private static void Postfix(Weapon_Torpedo __instance, int __result)
        {
            if (AmmoMagazine.Enabled && __result == 1) AmmoMagazine.ConsumeOne(__instance);
        }
    }

    /// <summary>防空炮按概率消耗弹药。</summary>
    [HarmonyPatch(typeof(Weapon_AntiAirGun), "DamageTarget")]
    internal static class AntiAirAmmoPatch
    {
        private static bool Prefix(Weapon_AntiAirGun __instance)
        {
            if (!AmmoMagazine.Enabled) return true;
            if (AmmoMagazine.IsEmpty(__instance))
            {
                AmmoMagazine.NoteEmpty(__instance);
                return false;
            }
            AmmoMagazine.ConsumeFractional(__instance);
            return true;
        }
    }
}
