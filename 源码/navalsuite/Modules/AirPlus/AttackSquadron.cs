using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace NavalSuite.Modules.AirPlus
{
    /// <summary>
    /// 「A 中队」——统一攻击中队。
    ///
    /// 原版把攻击机分成轰炸机(B)/鱼雷机(TB)/俯冲轰炸机(DB)三种中队类型，同一中队里
    /// 只能放完全同型的飞机（<c>UI_SquadronPanel.ProcessDockSquadron</c> 里
    /// <c>aircraftType != squadronType &amp;&amp; squadronType != AirDemonstration</c> 的会被静默丢掉）。
    ///
    /// 飞机与弹药解耦之后，一架飞机挂炸弹还是鱼雷由挂载决定，机种只影响攻击剖面。
    /// 所以这里把三种攻击机合并成「A（攻击机中队）」：
    ///   * <c>global.attackSquadronMerge</c>（world.txt，默认开）打开时，
    ///     任意攻击机中队都可以编入 B/TB/DB 任意攻击机；
    ///   * 攻击剖面按挂载走（<see cref="AmmoCatalog"/>、新版 <see cref="NewVerAirAttack"/>），
    ///     不再看中队类型；
    ///   * 原版枚举不能改（存档/联机按 enum 走），「A」只在插件层体现为编队规则 + 日志。
    ///
    /// 实现方式是 Postfix（不是 Prefix）：让原版先跑一遍（同型飞机正常入队），
    /// 再把被原版丢掉的攻击机补进 <c>DockSquadron.aircraftList</c>，并把结果修正为 true。
    /// </summary>
    internal static class AttackSquadron
    {
        private const string LogTag = "[A中队] ";
        private static bool _logged;

        /// <summary>是否启用攻击机中队合并。</summary>
        internal static bool Enabled
        {
            get
            {
                try
                {
                    CfgTable w = Tables.Get(Tables.World);
                    return w.GetBool("global", "attackSquadronMerge", true);
                }
                catch (Exception) { return true; }
            }
        }

        /// <summary>判断机种是否属于攻击机。</summary>
        internal static bool IsAttacker(Aircraft_Rts.AircraftType type)
        {
            return type == Aircraft_Rts.AircraftType.Bomber ||
                   type == Aircraft_Rts.AircraftType.TorpedoBomber ||
                   type == Aircraft_Rts.AircraftType.DiveBomber;
        }

        /// <summary>首次合并时输出提示。</summary>
        internal static void LogOnce()
        {
            if (_logged) return;
            _logged = true;
            Suite.Log.LogInfo(LogTag + "攻击机中队已合并为 A：B/TB/DB 可混编，攻击剖面按挂载决定");
        }
    }

    /// <summary>
    /// 原版 <c>ProcessDockSquadron</c> 跑完之后补登记：把机种不同、但同属攻击机的飞机加回来。
    /// （在游戏里直接 Prefix 替换整段流程会触发 HarmonyX 的 IL Compile Error，所以走 Postfix。）
    /// </summary>
    [HarmonyPatch(typeof(UI_SquadronPanel), "ProcessDockSquadron")]
    internal static class ProcessDockSquadronMergePatch
    {
        private static readonly bool Unused = false; // m21622：字段改为 public 直连后不再需要反射缓存

        [HarmonyPostfix]
        private static void Postfix(DockSquadron __0, List<Aircraft_Rts> __1, int __2, ref bool __result)
        {
            DockSquadron squad = __0;
            List<Aircraft_Rts> all = __1;
            if (squad == null || all == null) return;
            if (!AttackSquadron.Enabled) return;

            try
            {
                // m21622：DockSquadron 的这几个成员在原版里是 public，直接访问，不再反射
                int[] loadIndex = squad.loadAircraftIndex;
                if (loadIndex == null || loadIndex.Length == 0) return;

                Aircraft_Rts.AircraftType squadronType = squad.squadronType;
                if (!AttackSquadron.IsAttacker(squadronType)) return;

                List<Aircraft_Rts> list = squad.aircraftList;
                if (list == null)
                {
                    list = new List<Aircraft_Rts>();
                    squad.aircraftList = list;
                }

                string[] trailColors = squad.trailColorArray;
                int max = Mathf.Min(__2, loadIndex.Length);
                bool added = false;

                for (int i = 0; i < max; i++)
                {
                    int index = loadIndex[i];
                    if (index < 0 || index >= all.Count) continue;

                    Aircraft_Rts aircraft = all[index];
                    if (aircraft == null || list.Contains(aircraft)) continue;
                    if (!AttackSquadron.IsAttacker(aircraft.aircraftType)) continue;

                    if (trailColors != null && i < trailColors.Length)
                    {
                        try { aircraft.SetTrailColor(trailColors[i]); }
                        catch (Exception) { }
                    }

                    list.Add(aircraft);
                    aircraft.assignedDockSquadron = squad;
                    added = true;
                }

                if (added || (list.Count > 0 && !__result))
                {
                    AttackSquadron.LogOnce();
                    __result = list.Count > 0;
                }
            }
            catch (Exception ex)
            {
                Suite.Log.LogWarning("[A中队] ProcessDockSquadron 补登记失败（已忽略）: " + ex.Message);
            }
        }
    }
}
