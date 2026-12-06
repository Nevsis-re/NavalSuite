using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using ZigAeroSpace;

namespace NavalSuite.Modules.Weapons
{
    /// <summary>
    /// 让导弹发射架随瞄准目标转动。
    ///
    /// 原版只在发射瞬间用 LeanTween 把 animTarget 转到一个写死的角度（targetFinalRotation），
    /// 平时纹丝不动。这里改成"有目标就一直朝向目标"，并按武器表配置：
    ///
    ///   &lt;id&gt;.aimRotate    = 1     是否随动（0 = 原版一次性转）
    ///   &lt;id&gt;.aimYawSpeed  = 20    水平转速（度/秒）
    ///   &lt;id&gt;.aimYawLimit  = 60    水平最大偏转（度，±）
    ///   &lt;id&gt;.aimPitch      = 0     是否带俯仰（防空发射架一般设 1）
    ///   &lt;id&gt;.aimPitchSpeed = 15    俯仰转速（度/秒）
    ///   &lt;id&gt;.aimPitchMin  = -5    俯仰下限
    ///   &lt;id&gt;.aimPitchMax  = 45    俯仰上限
    ///   &lt;id&gt;.aimReturn    = 1     没目标时是否回正
    ///
    /// 转的是 animTarget（有的话），否则是整个零件（"没有专门的水平转动模组，整个转动即可"）。
    /// 发射动画期间（animTime）不插手，交回原版 LeanTween，避免互相打架。
    /// </summary>
    internal static class LauncherAim
    {
        private sealed class State
        {
            /// <summary>随动节点。</summary>
            public Transform Node;
            /// <summary>初始（归位）朝向。</summary>
            public Quaternion Rest;
            /// <summary>是否整体随动旋转。</summary>
            public bool AimRotate;
            /// <summary>是否随动偏航。</summary>
            public bool AimYaw = true;
            /// <summary>是否随动俯仰。</summary>
            public bool AimPitch;
            /// <summary>偏航速度（度/秒）。</summary>
            public float YawSpeed = 20f;
            /// <summary>偏航限位（度）。</summary>
            public float YawLimit = 60f;
            /// <summary>俯仰速度（度/秒）。</summary>
            public float PitchSpeed = 15f;
            /// <summary>俯仰下限（度）。</summary>
            public float PitchMin = -5f;
            /// <summary>俯仰上限（度）。</summary>
            public float PitchMax = 45f;
            /// <summary>无目标时是否归位。</summary>
            public bool ReturnToRest = true;
            /// <summary>上次发射时间。</summary>
            public float LastLaunch = -99f;
            /// <summary>是否已输出初始化日志。</summary>
            public bool Logged;
            /// <summary>是否已输出目标日志。</summary>
            public bool TargetLogged;
            /// <summary>发射器零件 ID。</summary>
            public string Id;
            /// <summary>是否配置了俯仰键。</summary>
            public bool PitchKeySet;
            /// <summary>是否配置了偏航键。</summary>
            public bool YawKeySet;

            // 寻目标很贵（两次 InverseTransformPoint + 找 lockShip/LockSquadron），
            // 而瞄准方向在 0.2 秒内几乎不变 —— 所以按 0.2 秒节流，四倍速下也不会翻倍。
            /// <summary>当前瞄准目标位置。</summary>
            public Vector3 TargetPos;
            /// <summary>是否有有效目标。</summary>
            public bool HasTarget;
            /// <summary>下次搜索目标的时间。</summary>
            public float NextTargetAt;
        }

        private static readonly Dictionary<Weapon_ASMLauncher, State> _states = new Dictionary<Weapon_ASMLauncher, State>();

        /// <summary>发射后这段时间内不接管旋转（留给原版发射动画）。</summary>
        private const float LaunchHold = 0.45f;

        /// <summary>寻目标的刷新间隔（秒）。瞄准方向 0.2 秒内几乎不变，没必要每个 FixedUpdate 都算。</summary>
        private const float TargetRefresh = 0.2f;

        /// <summary>清空所有发射器的随动状态。</summary>
        public static void Clear()
        {
            _states.Clear();
        }

        private static State Get(Weapon_ASMLauncher inst)
        {
            State st;
            if (_states.TryGetValue(inst, out st)) return st;

            st = new State();
            Transform node = inst.animTarget != null ? inst.animTarget.transform : inst.transform;
            st.Node = node;
            st.Rest = node != null ? node.localRotation : Quaternion.identity;
            // 默认：本来就会转的发射架（有 animTarget）才随动，避免把固定发射箱拧歪。
            // 反舰（HE/AP/SemiAp）默认只水平转，防空（AA）默认只俯仰转 —— 这就是原版
            // 那种"反舰发射架开火前水平转到侧面、防空发射架抬头"的运动。
            st.AimRotate = inst.animTarget != null;
            bool isAA = inst.warheadType == Weapon_ASMLauncher.WarheadType.AA;
            st.AimPitch = isAA;
            st.AimYaw = !isAA;
            _states[inst] = st;
            return st;
        }

        /// <summary>按配置表把参数套到一台发射架上（由 WeaponsModule.ApplyLauncher 调用）。</summary>
        public static void Apply(Weapon_ASMLauncher inst, string id)
        {
            if (inst == null || WeaponsModule.Cfg == null) return;
            State st = Get(inst);
            st.Id = id;

            st.AimRotate = WeaponsModule.Cfg.GetBool(id, "aimRotate", st.AimRotate);
            // 轴：没在表里写就用"反舰=水平 / 防空=俯仰"的默认，写了就照写的来
            if (WeaponsModule.Cfg.Has(id, "aimYaw")) st.AimYaw = WeaponsModule.Cfg.GetBool(id, "aimYaw", st.AimYaw);
            if (WeaponsModule.Cfg.Has(id, "aimPitch")) st.AimPitch = WeaponsModule.Cfg.GetBool(id, "aimPitch", st.AimPitch);
            st.YawSpeed = Mathf.Clamp(WeaponsModule.Cfg.GetFloat(id, "aimYawSpeed", st.YawSpeed), 1f, 720f);
            st.YawLimit = Mathf.Clamp(WeaponsModule.Cfg.GetFloat(id, "aimYawLimit", st.YawLimit), 1f, 180f);
            st.PitchSpeed = Mathf.Clamp(WeaponsModule.Cfg.GetFloat(id, "aimPitchSpeed", st.PitchSpeed), 1f, 720f);
            st.PitchMin = WeaponsModule.Cfg.GetFloat(id, "aimPitchMin", st.PitchMin);
            st.PitchMax = WeaponsModule.Cfg.GetFloat(id, "aimPitchMax", st.PitchMax);
            if (st.PitchMax < st.PitchMin) st.PitchMax = st.PitchMin;
            st.ReturnToRest = WeaponsModule.Cfg.GetBool(id, "aimReturn", st.ReturnToRest);

            if (st.AimRotate && !st.Logged)
            {
                st.Logged = true;
                Suite.Log.LogInfo("[Launcher] 随动瞄准已启用: " + id + "（" +
                                  (st.AimYaw ? "水平 " + st.YawSpeed + "°/s 限位 ±" + st.YawLimit + "°" : "水平 不加") +
                                  (st.AimPitch ? "，俯仰 " + st.PitchMin + "~" + st.PitchMax + "°" : "，俯仰 不加") + "）");
            }
        }

        /// <summary>记录发射器最近一次开火时间。</summary>
        public static void MarkLaunched(Weapon_ASMLauncher inst)
        {
            State st;
            if (inst != null && _states.TryGetValue(inst, out st)) st.LastLaunch = Time.time;
        }

        /// <summary>每帧（FixedUpdate 之后）把发射架转向当前目标。</summary>
        public static void Tick(Weapon_ASMLauncher inst)
        {
            if (inst == null) return;

            // 不在配置表里的发射架也要随动：这里懒创建状态（以前只靠 Apply 建，
            // 结果没配过的零件完全不转，用户看到的就是"没有实现旋转向锁定目标"）。
            State st = Get(inst);
            if (!st.AimRotate) return;
            if (st.Node == null) { _states.Remove(inst); return; }
            if (Time.time - st.LastLaunch < LaunchHold + Mathf.Max(0f, inst.animTime)) return;

            Vector3 targetPos;
            bool hasTarget = st.HasTarget;
            if (Time.time >= st.NextTargetAt)
            {
                hasTarget = TryTarget(inst, out targetPos);
                st.NextTargetAt = Time.time + TargetRefresh;
                st.HasTarget = hasTarget;
                if (hasTarget) st.TargetPos = targetPos;
            }
            targetPos = st.TargetPos;

            if (hasTarget && !st.TargetLogged)
            {
                st.TargetLogged = true;
                Suite.Log.LogInfo("[Launcher] 开始跟随目标: " + (st.Id ?? inst.gameObject.name));
            }

            Quaternion want;
            if (!hasTarget)
            {
                if (!st.ReturnToRest) return;
                // 已经回正的发射架不必再算：这一条在大船 + 四倍速下省掉大量 RotateTowards
                if (Quaternion.Angle(st.Node.localRotation, st.Rest) < 0.5f) return;
                want = st.Rest;
            }
            else
            {
                Transform space = st.Node.parent != null ? st.Node.parent : st.Node;
                Vector3 toTarget = space.InverseTransformPoint(targetPos) - space.InverseTransformPoint(st.Node.position);

                float yaw = 0f;
                if (st.AimYaw)
                {
                    yaw = Mathf.Atan2(toTarget.x, toTarget.z) * Mathf.Rad2Deg;
                    yaw = Mathf.Clamp(Mathf.DeltaAngle(0f, yaw), -st.YawLimit, st.YawLimit);
                }

                float pitch = 0f;
                if (st.AimPitch)
                {
                    float flat = new Vector2(toTarget.x, toTarget.z).magnitude;
                    pitch = -Mathf.Atan2(toTarget.y, flat) * Mathf.Rad2Deg;
                    pitch = Mathf.Clamp(pitch, st.PitchMin, st.PitchMax);
                }

                want = st.Rest * Quaternion.Euler(pitch, yaw, 0f);
            }

            float speed = st.YawSpeed;
            if (st.AimPitch && !st.AimYaw) speed = st.PitchSpeed;
            else if (st.AimPitch && st.AimYaw) speed = Mathf.Max(st.YawSpeed, st.PitchSpeed);
            st.Node.localRotation = Quaternion.RotateTowards(st.Node.localRotation, want, speed * Time.fixedDeltaTime);
        }

        private static bool TryTarget(Weapon_ASMLauncher inst, out Vector3 pos)
        {
            pos = Vector3.zero;
            if (inst.targetTransform != null) { pos = inst.targetTransform.position; return true; }
            if (inst.targetShip != null) { pos = inst.targetShip.GetWorldCubeCenter(); return true; }

            // 关键补充：玩家手动锁定的目标既不是 targetTransform 也不是 targetShip，
            // 而是 ship.lockShip（Weapon_Camera 锁定时写进去的）。原版只在 AI 发射的
            // 一瞬间设 targetShip，所以只读前两个字段的话平时永远没有目标。
            Ship_Manager owner = inst.moduleOwner;
            if (owner != null)
            {
                if (owner.lockShip != null) { pos = owner.lockShip.GetWorldCubeCenter(); return true; }
                Squadron squad = owner.LockSquadron;
                if (squad != null && squad.transform != null) { pos = squad.transform.position; return true; }
            }
            return false;
        }
    }

    // ---------------- 补丁 ----------------

    /// <summary>每帧驱动发射器随动。</summary>
    [HarmonyPatch(typeof(Weapon_ASMLauncher), "FixedUpdate")]
    internal static class LauncherAimTickPatch
    {
        private static void Postfix(Weapon_ASMLauncher __instance)
        {
            try { LauncherAim.Tick(__instance); }
            catch (Exception ex) { Suite.Log.LogWarning("[Launcher] 随动失败: " + ex.Message); }
        }
    }

    /// <summary>发射后记录开火时间。</summary>
    [HarmonyPatch(typeof(Weapon_ASMLauncher), "Launch")]
    internal static class LauncherAimLaunchPatch
    {
        private static void Postfix(Weapon_ASMLauncher __instance)
        {
            try { LauncherAim.MarkLaunched(__instance); }
            catch { }
        }
    }
}
