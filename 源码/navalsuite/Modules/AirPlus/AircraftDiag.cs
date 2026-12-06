using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace NavalSuite.Modules.AirPlus
{
    /// <summary>
    /// 「克隆飞机被弹回机库 / 出击没反应」的修复与诊断。
    ///
    /// 关键事实（原版 ilspy 证据）：
    ///   - Ship_Manager.SquadSortie() 在 RequestProperRunway 拿不到跑道时**静默 return false**（Ship_Manager.cs:3336-3341）。
    ///   - squadron.takeoffWay 是全队舰载机 takeOffWay 的按位与（Ship_Manager.cs:3226-3246），只要一架不同就可能 AND 成 0。
    ///   - mode == 0 时 Runway.Request 连循环都不进（Runway.cs:174-177），三个失败标记全保持 true，
    ///     于是玩家看到的提示还是「跑道忙」，甚至没有提示。
    ///   - 克隆件拿不到 AircraftData 数据库里的起降方式（Mod_Manager.cs:1180-1183 提前 return），
    ///     只能沿用克隆源预制体上的值 → 和舰上实际跑道不匹配时永远起飞不了。
    ///
    /// 因此这里做三件事：
    ///   1) 跑道放宽：原版拿不到跑道时，按「该舰实际存在的跑道模式」再请求一次（不凭空造跑道）。
    ///   2) 读档零件激活：Mod_Manager.LoadPart 出来的飞机如果是关着的，立刻点亮。
    ///   3) 全流程诊断日志：出击失败原因、起飞/降落方式、回收时机，一次游戏就能定位。
    /// </summary>
    internal static class AircraftDiag
    {
        /// <summary>输出舰船跑道信息。</summary>
        internal static void LogRunways(Ship_Manager sm)
        {
            if (sm == null) return;
            string text = "";
            Runway[] runways = sm.runways;
            if (runways == null || runways.Length == 0)
            {
                text = "（没有任何跑道）";
            }
            else
            {
                for (int i = 0; i < runways.Length; i++)
                {
                    Runway r = runways[i];
                    if (r == null) continue;
                    text += " [" + i + "]" + r.runwayMode + "/" + (r.mode == 0 ? "起飞" : (r.mode == 1 ? "降落" : "起降")) + "/" + r.length + "m" + (r.isBusy ? "(忙)" : "");
                }
            }
            Suite.Log.LogWarning("[AirPlus] 该舰跑道：" + text);
        }

        /// <summary>描述机队与飞机状态。</summary>
        internal static string Describe(Squadron squadron)
        {
            if (squadron == null) return "squadron=null";
            string text = "squadId=" + squadron.squadId + " type=" + squadron.squadronType;
            try
            {
                if (squadron.planeList != null)
                {
                    text += " 飞机 " + squadron.planeList.Count + " 架:";
                    for (int i = 0; i < squadron.planeList.Count; i++)
                    {
                        Aircraft_Rts p = squadron.planeList[i];
                        if (p == null) { text += " [null]"; continue; }
                        text += " " + p.name + "(型=" + p.aircraftType + " 起飞=" + p.takeOffWay + " 降落=" + p.landingWay + " 在库=" + p.inHangar + ")";
                    }
                }
            }
            catch (Exception e)
            {
                text += " (读 planeList 失败: " + e.Message + ")";
            }
            return text;
        }
    }

    /// <summary>
    /// 跑道放宽：原版 RequestProperRunway 返回 null 时，用「该舰实际存在的 runwayMode 并集」再请求一次。
    /// 只在原本会失败的情况下介入，对正常起降零影响。
    /// </summary>
    [HarmonyPatch(typeof(Ship_Manager), "RequestProperRunway")]
    internal static class RunwayFallbackPatch
    {
        private static float _lastLogAt = -99f;

        [HarmonyPostfix]
        private static void Postfix(Ship_Manager __instance, Aircraft_Rts.TakeOffLandingMode mode, bool isTakeoff, float requestLength, ref Runway __result)
        {
            try
            {
                if (__result != null) return;
                if (__instance == null) return;
                Runway[] runways = __instance.runways;
                if (runways == null || runways.Length == 0) return;

                Aircraft_Rts.TakeOffLandingMode have = (Aircraft_Rts.TakeOffLandingMode)0;
                for (int i = 0; i < runways.Length; i++)
                {
                    if (runways[i] == null) continue;
                    have |= runways[i].runwayMode;
                }
                if (have == (Aircraft_Rts.TakeOffLandingMode)0) return;   // 这船本来就没跑道

                Runway.RequestResult retry = Runway.Request(runways, mode | have, isTakeoff, requestLength);
                if (retry.Runway == null) return;                          // 放宽了还是不行 → 交回原版失败逻辑

                __result = retry.Runway;

                if (Time.unscaledTime - _lastLogAt > 1f)
                {
                    _lastLogAt = Time.unscaledTime;
                    Suite.Log.LogWarning("[AirPlus] 跑道放宽：" + (__instance.name ?? "?")
                                         + " 请求起飞=" + isTakeoff + " 方式=" + mode + " 长度=" + requestLength
                                         + "m 没有匹配跑道（多半是克隆件起降方式和舰上跑道不一致），改用 "
                                         + retry.Runway.runwayMode + "（跑道 " + retry.RunwayIndex + "）；"
                                         + "否则原版会静默放弃出击，飞机就留在机库里");
                }
            }
            catch (Exception e)
            {
                Suite.Log.LogWarning("[AirPlus] 跑道放宽失败（已忽略）: " + e.Message);
            }
        }
    }

    /// <summary>出击失败：把该队的起降方式、备用机、补给时间打出来（原版静默 return false）。</summary>
    [HarmonyPatch(typeof(Ship_Manager), "SquadSortie")]
    [SuiteGate("diag.aircraft")]
    internal static class SquadSortieFailLogPatch
    {
        private static float _lastAt = -99f;

        [HarmonyPostfix]
        private static void Postfix(Ship_Manager __instance, int squadId, bool __result)
        {
            try
            {
                if (__result) return;
                if (__instance == null) return;
                if (Time.unscaledTime - _lastAt < 0.5f) return;
                _lastAt = Time.unscaledTime;

                Ship_Manager.Squad squad = null;
                if (__instance.squads != null && squadId >= 0 && squadId < __instance.squads.Length)
                {
                    squad = __instance.squads[squadId];
                }
                string text = squad == null
                    ? "（拿不到 squad " + squadId + "）"
                    : ("起飞方式=" + squad.takeoffWay + " 降落方式=" + squad.landingWay
                       + " 备用机=" + squad.sparePlaneCount + " 已出击=" + squad.sortied
                       + " 补给剩余=" + squad.resupplyTime.ToString("0.0") + "s 机种=" + squad.Type);
                Suite.Log.LogWarning("[AirPlus] 中队出击失败 squadId=" + squadId + "：" + text);
            }
            catch (Exception e)
            {
                Suite.Log.LogWarning("[AirPlus] 出击诊断日志失败: " + e.Message);
            }
        }
    }

    /// <summary>中队初始化（出击真正开始）——确认克隆机确实进了中队。</summary>
    [HarmonyPatch(typeof(Squadron), "InitializeSquadron")]
    [SuiteGate("diag.aircraft")]
    internal static class SquadronInitLogPatch
    {
        [HarmonyPrefix]
        private static void Prefix(Squadron __instance, Aircraft_Rts.AircraftType squadType, Runway runway, Aircraft_Rts.TakeOffLandingMode takeoffWay, Aircraft_Rts.TakeOffLandingMode landingWay)
        {
            try
            {
                // 只记录走跑道起降的那个重载（另一个重载 runway == null）
                if (runway == null) return;
                Suite.Log.LogInfo("[AirPlus] 中队出击：机种=" + squadType + " 跑道=" + runway.index
                                  + " 起飞方式=" + takeoffWay + " 降落方式=" + landingWay);
                Suite.Log.LogInfo("[AirPlus] 出击飞机明细：" + AircraftDiag.Describe(__instance));
            }
            catch (Exception e)
            {
                Suite.Log.LogWarning("[AirPlus] 中队出击诊断失败: " + e.Message);
            }
        }
    }

    /// <summary>把一架飞机加进中队：确认克隆件被接受、机种/起降方式是什么。</summary>
    [HarmonyPatch(typeof(Squadron), "AddAircraftToSquadron")]
    [SuiteGate("diag.aircraft")]
    internal static class AddAircraftLogPatch
    {
        [HarmonyPrefix]
        private static void Prefix(Aircraft_Rts aircraftRts, Runway runway)
        {
            try
            {
                if (aircraftRts == null) return;
                Suite.Log.LogInfo("[AirPlus] 加入中队：" + aircraftRts.name
                                  + " 机种=" + aircraftRts.aircraftType
                                  + " 起飞=" + aircraftRts.takeOffWay
                                  + " 降落=" + aircraftRts.landingWay
                                  + " 在库=" + aircraftRts.inHangar
                                  + " 跑道=" + (runway == null ? -1 : runway.index));
            }
            catch (Exception e)
            {
                Suite.Log.LogWarning("[AirPlus] 加入中队诊断失败: " + e.Message);
            }
        }
    }

    /// <summary>中队回收 = 飞机被收回机库（inHangar=true, SetActive(false)）——这就是「回机库」的瞬间。</summary>
    [HarmonyPatch(typeof(Ship_Manager), "OnSquadronRecycle")]
    [SuiteGate("diag.aircraft")]
    internal static class SquadronRecycleLogPatch
    {
        [HarmonyPrefix]
        private static void Prefix(Squadron squadron)
        {
            try
            {
                Suite.Log.LogWarning("[AirPlus] 中队被回收（飞机会被关掉并标记在机库）：" + AircraftDiag.Describe(squadron));
            }
            catch (Exception e)
            {
                Suite.Log.LogWarning("[AirPlus] 回收诊断失败: " + e.Message);
            }
        }
    }

    /// <summary>
    /// 读档零件激活 + 失败留痕：
    /// RunTime_Manager 读档时 LoadPart 返回 null 就 `continue`，飞机整架消失（零件没注册的直接后果）；
    /// 返回非 null 但对象关着时（isModPart=false 的 CustomInstantiate 不 SetActive），这里负责点亮。
    /// </summary>
    [HarmonyPatch(typeof(Mod_Manager), "LoadPart")]
    internal static class LoadPartDiagPatch
    {
        private static readonly HashSet<string> Warned = new HashSet<string>();

        [HarmonyPostfix]
        private static void Postfix(bool isMod, string id, string modName, GameObject __result)
        {
            try
            {
                if (__result == null)
                {
                    string key = (id ?? "") + "|" + (modName ?? "");
                    if (!Warned.Add(key)) return;
                    Suite.Log.LogWarning("[AirPlus] LoadPart 失败：id=" + id + " isMod=" + isMod + " mod=" + modName
                                         + " → 读档流程会把这架飞机静默丢弃（克隆件没注册？）");
                    return;
                }
                AircraftActivate.EnsureActive(__result, "Mod_Manager.LoadPart");
            }
            catch (Exception e)
            {
                Suite.Log.LogWarning("[AirPlus] LoadPart 诊断失败（已忽略）: " + e.Message);
            }
        }
    }

    /// <summary>
    /// 船坞存档前的自愈：原版 `inHangar` 在整个游戏里只有「写 true」的地方，**从没有写回 false**。
    /// 于是「放进过机库、后来拖到甲板上」的飞机，看上去在甲板上（activeSelf=true），
    /// 但 inHangar 仍然是 true → 存档写成 &lt;aircraft inHangar="True"&gt; →
    /// 下次读档 Builder_Camera.cs:3950-3953 立刻 SetActive(false)，飞机就「回机库」了。
    /// 这里在存档前把「在甲板上却带着 inHangar=true」这种矛盾状态清掉。
    /// </summary>
    [HarmonyPatch(typeof(Builder_Camera), "SaveShip")]
    internal static class DockAircraftHangarFixPatch
    {
        [HarmonyPrefix]
        private static void Prefix(Builder_Camera __instance)
        {
            try
            {
                if (__instance == null || __instance.parent == null) return;

                Aircraft_Rts[] all = __instance.parent.GetComponentsInChildren<Aircraft_Rts>(true);
                if (all == null || all.Length == 0) return;

                int cleared = 0;
                string names = "";
                for (int i = 0; i < all.Length; i++)
                {
                    Aircraft_Rts ac = all[i];
                    if (ac == null) continue;
                    if (!ac.inHangar) continue;
                    if (!ac.gameObject.activeSelf) continue;   // 真的在机库（关着）就别动

                    // 在甲板上（开着）却带着「在机库」标记：矛盾状态，清掉标记，
                    // 否则这次存档会把它们写成在机库，读档后被收回机库。
                    ac.inHangar = false;
                    cleared++;
                    if (cleared <= 10) names += " " + ac.gameObject.name;
                }

                if (cleared > 0)
                {
                    Suite.Log.LogWarning("[AirPlus] 存档前修正：" + cleared + " 架飞机在甲板上（开着）却带着 inHangar=true 标记（原版把飞机放进过机库就不会再清除），"
                                         + "已清掉，否则读档后它们会被收进机库。清单:" + names);
                }
            }
            catch (Exception e)
            {
                Suite.Log.LogWarning("[AirPlus] 存档前机库标记自愈失败（已忽略）: " + e.Message);
            }
        }
    }

    // ── 船坞读档后统计飞机状态 ──
    // 需要区分两种「读档后飞机跑进机库」的可能：
    //   A) 存档里就带着 inHangar=true → 原版读档会 SetActive(false)，真的进了机库；
    //   B) 存档里没有 inHangar，但实例出生时是 inactive（克隆模板 SetActive(false)，
    //      而 Mod_Manager.CustomInstantiate 的非 mod 分支不会 SetActive(true)）→
    //      原版 UI 用 activeInHierarchy 判断「在机库」，于是看起来像被收进机库。
    /// <summary>船坞读档后输出飞机状态。</summary>
    [HarmonyPatch(typeof(Builder_Camera), "LoadShip")]
    [SuiteGate("diag.aircraft")]
    internal static class DockLoadAircraftLogPatch
    {
        [HarmonyPostfix]
        private static void Postfix(Builder_Camera __instance)
        {
            try
            {
                DockAircraftDiag.Log(__instance, "船坞读档完成");
            }
            catch (Exception e)
            {
                Suite.Log.LogWarning("[AirPlus] 读档飞机状态统计失败: " + e.Message);
            }
        }
    }

    /// <summary>输出船坞内飞机状态统计。</summary>
    internal static class DockAircraftDiag
    {
        /// <summary>输出飞机状态统计。</summary>
        internal static void Log(Builder_Camera bc, string where)
        {
            if (bc == null) return;
            Transform root = bc.parent;
            if (root == null) return;

            Aircraft_Rts[] all = root.GetComponentsInChildren<Aircraft_Rts>(true);
            int flagged = 0;
            int inactive = 0;
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < all.Length; i++)
            {
                Aircraft_Rts ac = all[i];
                if (ac == null) continue;
                bool inHangar = ac.inHangar;
                bool active = ac.gameObject.activeSelf;
                if (inHangar) flagged++;
                if (!active) inactive++;
                if (!inHangar && active) continue;

                PartAttribute pa = ac.GetComponent<PartAttribute>();
                string id = pa != null ? pa.Id : ac.gameObject.name;
                sb.Append("  ").Append(id)
                  .Append(" 在库=").Append(inHangar ? "是" : "否")
                  .Append(" 激活=").Append(active ? "是" : "否")
                  .Append(" y=").Append(ac.transform.position.y.ToString("0.#"))
                  .Append('\n');
            }

            Suite.Log.LogInfo("[AirPlus] " + where + "：飞机 " + all.Length
                     + " 架，标记在库 " + flagged + " 架，未激活 " + inactive + " 架");
            if (sb.Length > 0)
            {
                Suite.Log.LogInfo("[AirPlus] " + where + " 明细（在库或未激活的）：\n" + sb);
            }
        }
    }
}
