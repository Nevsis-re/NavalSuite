using System;
using System.Collections.Generic;
using HarmonyLib;

namespace NavalSuite.Modules.AirPlus
{
    /// <summary>
    /// 「克隆飞机出击整队消失」的第二个坑：中队机种和我们改出来的机种对不上。
    ///
    /// 原版逻辑（ilspy\UI_SquadronPanel.cs:668-706 ProcessDockSquadron）：
    ///   bool flag = aircraftRtsList[index].aircraftType != s.squadronType
    ///               &amp;&amp; s.squadronType != AircraftType.AirDemonstration;
    ///   if (!flag) { s.aircraftList.Add(...); }      // 机种不一致的飞机被静默丢掉
    ///   最后 if (s.aircraftList.Count == 0) return false;
    /// → ilspy\Ship_Manager.cs:3208 拿到 false 直接 continue：整队没了、出击没反应。
    ///
    /// 我们改了克隆件的机种（例如 3004：Bomber → TorpedoBomber，见 aircraft.txt），
    /// 而存档里那队还写着 Fighter（存档里 "3"）→ 8 架全被丢掉。
    ///
    /// 这里在原版过滤之前先看一遍：这一队登记的飞机如果**全是同一个机种**，
    /// 就把该队的机种改成那个机种（数据自愈，不需要用户重编队）。
    /// 机种混杂时只打日志不动数据，避免把用户真正想要的编队改坏。
    /// </summary>
    internal static class SquadronTypeFix
    {
        /// <summary>在生成中队前修正机种。</summary>
        internal static void Before(DockSquadron squad, List<Aircraft_Rts> aircraftRtsList)
        {
            if (squad == null || aircraftRtsList == null) return;
            if (squad.loadAircraftIndex == null || squad.loadAircraftIndex.Length == 0) return;
            if (squad.squadronType == Aircraft_Rts.AircraftType.AirDemonstration) return;

            // 混杂队也要救：按多数派选机种，否则原版会把这个中队一架不剩地丢掉。
            var counts = new Dictionary<Aircraft_Rts.AircraftType, int>();
            Aircraft_Rts.AircraftType best = squad.squadronType;
            int bestCount = 0;
            int valid = 0;

            for (int i = 0; i < squad.loadAircraftIndex.Length; i++)
            {
                bool ok;
                Aircraft_Rts.AircraftType type = SquadronTypeOfIndex(squad, aircraftRtsList, i, out ok);
                if (!ok) continue;
                valid++;

                int count;
                if (!counts.TryGetValue(type, out count)) count = 0;
                count++;
                counts[type] = count;

                if (count > bestCount)
                {
                    bestCount = count;
                    best = type;
                }
            }

            if (valid == 0) return;

            if (best != squad.squadronType)
            {
                Suite.Log.LogInfo("[AirPlus] 中队 " + squad.squadronName + "：存档机种 " + squad.squadronType
                         + " → 按实际飞机改成 " + best + "（" + bestCount + "/" + valid
                         + " 架是这个机种；不改的话原版会把整队丢掉）");
                squad.squadronType = best;
            }

            if (bestCount < valid)
            {
                Suite.Log.LogWarning("[AirPlus] 中队 " + squad.squadronName + " 机种混杂：占多数的是 " + best
                         + "（" + bestCount + "/" + valid + " 架），已按它登记；剩下 "
                         + (valid - bestCount) + " 架会被原版跳过。想让它们一起出击请在船坞里换成同一种飞机");
            }
        }

        private static Aircraft_Rts.AircraftType SquadronTypeOfIndex(
            DockSquadron squad, List<Aircraft_Rts> list, int i, out bool ok)
        {
            ok = false;
            int index = squad.loadAircraftIndex[i];
            if (index < 0 || index >= list.Count) return Aircraft_Rts.AircraftType.Fighter;
            Aircraft_Rts ac = list[index];
            if (ac == null) return Aircraft_Rts.AircraftType.Fighter;
            ok = true;
            return ac.aircraftType;
        }
    }

    /// <summary>处理船坞中队前修正机种。</summary>
    [HarmonyPatch(typeof(UI_SquadronPanel), "ProcessDockSquadron")]
    internal static class ProcessDockSquadronTypePatch
    {
        [HarmonyPrefix]
        private static void Prefix(DockSquadron s, List<Aircraft_Rts> aircraftRtsList)
        {
            try
            {
                SquadronTypeFix.Before(s, aircraftRtsList);
            }
            catch (Exception e)
            {
                Suite.Log.LogWarning("[AirPlus] 中队机种自愈失败（已忽略）: " + e.Message);
            }
        }

        [HarmonyPostfix]
        private static void Postfix(DockSquadron s, List<Aircraft_Rts> aircraftRtsList, bool __result)
        {
            try
            {
                if (__result || s == null) return;
                int assigned = s.loadAircraftIndex == null ? 0 : s.loadAircraftIndex.Length;
                Suite.Log.LogWarning("[AirPlus] 中队 \"" + s.squadronName + "\" 一架飞机都没登记上（存档机种 "
                                     + s.squadronType + "，登记 " + assigned + " 架），出击时这队会被跳过。"
                                     + "机种和飞机不一致时原版会静默丢弃，请到船坞检查该中队");
            }
            catch
            {
                // 日志都不能影响原版流程
            }
        }
    }
}
