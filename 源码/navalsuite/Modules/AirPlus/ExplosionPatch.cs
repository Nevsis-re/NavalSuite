using System;
using HarmonyLib;
using UnityEngine;

namespace NavalSuite.Modules.AirPlus
{
    /// <summary>
    /// 爆炸范围/伤害修正（改挂在 Ship_Manager.Damage 上）。
    ///
    /// 为什么不再挂 ArmorVsProjectileSolver.SolveExplosion：
    ///   1) 那里拿到的是 ExplosionProperties 的拷贝，改它的 Range 只影响伤害球，
    ///      不影响爆炸特效半径（特效半径用的是 Damage() 里算出来的 num2）；
    ///   2) ExplosionProperties.Range 是只读自动属性，靠反射改它很容易踩空。
    /// 挂在 Damage(DamageArgs args) 上就绕开了这两个问题：DamageArgs 是普通 class，
    /// args.ExplodingRange 会被 Damage() 拿去算 num2 = args.ExplodingRange * ExplosionRangeModifier，
    /// 然后 num2 同时喂给伤害球（ExplosionProperties.Range → Physics.OverlapSphere）
    /// 和特效半径（RpcSetLineRoute / BeforeRpcDamageEffects）。
    ///
    /// 规则仍然按当量/弹种区间配置（world.txt 的 explosion.&lt;名&gt;.*），
    /// 另外多一个全局倍率 global.explosionRangeMul，所有爆炸半径一起缩放。
    /// </summary>
    [HarmonyPatch(typeof(Ship_Manager), "Damage", new[] { typeof(Ship_Manager.DamageArgs) })]
    internal static class DamageExplosionPatch
    {
        private static bool _loggedMiss;
        private static bool _loggedHit;

        [HarmonyPrefix]
        private static void Prefix(Ship_Manager.DamageArgs args)
        {
            try
            {
                if (args == null || !AirPlusSettings.ExplosionEnabled) return;

                // 全局倍率：先作用在所有爆炸上，再按规则覆盖
                float mul = AirPlusSettings.ExplosionRangeMul;
                if (mul > 0f && !Mathf.Approximately(mul, 1f))
                {
                    args.ExplodingRange *= mul;
                }

                foreach (var rule in AirPlusSettings.ExplosionRules)
                {
                    if (args.Damage < rule.MinDamage || args.Damage > rule.MaxDamage) continue;
                    if (!string.IsNullOrEmpty(rule.Type) &&
                        !string.Equals(args.AmmunitionType.ToString(), rule.Type, StringComparison.OrdinalIgnoreCase)) continue;
                    if (rule.Caliber >= 0f && !Mathf.Approximately(args.Caliber, rule.Caliber)) continue;

                    float oldRange = args.ExplodingRange;
                    float oldDamage = args.Damage;

                    if (rule.RangeMeters > 0f)
                    {
                        args.ExplodingRange = rule.RangeMeters / Mathf.Max(0.0001f, Game.DISTANCE_RATIO);
                    }
                    else
                    {
                        args.ExplodingRange *= rule.RangeMul;
                    }
                    args.Damage *= rule.DamageMul;

                    if (!_loggedHit)
                    {
                        _loggedHit = true;
                        Suite.Log.LogInfo("[AirPlus] 爆炸规则 " + rule.Name + " 命中：当量 " + oldDamage + "→" + args.Damage +
                                          "，爆炸半径 " + oldRange + "→" + args.ExplodingRange +
                                          "（引擎单位，×" + Game.DISTANCE_RATIO + " = 米）");
                    }
                    return;
                }

                // 一条规则都没命中时提示一次，把真实数值打出来方便配置规则窗口
                if (!_loggedMiss && args.ExplodingRange > 0f)
                {
                    _loggedMiss = true;
                    Suite.Log.LogInfo("[AirPlus] 爆炸规则一条都没命中（只提示一次）：当量=" + args.Damage +
                                      " 弹种=" + args.AmmunitionType + " 口径=" + args.Caliber +
                                      " 爆炸半径(引擎单位)=" + args.ExplodingRange +
                                      "，已启用规则 " + AirPlusSettings.ExplosionRules.Count +
                                      " 条；想让某条规则生效，就按这里的当量/弹种去改 world.txt 的 explosion.<名>.*");
                }
            }
            catch (Exception e)
            {
                Suite.Log.LogError("[AirPlus] Damage 爆炸前缀异常（已忽略）: " + e);
            }
        }

        /// <summary>
        /// 目标方法存在性检查：方法签名一旦变化，只记一条警告并让 Suite 跳过该补丁，
        /// 绝不抛异常、也不影响其他模块。
        /// </summary>
        private static bool Prepare()
        {
            var method = AccessTools.Method(typeof(Ship_Manager), "Damage", new[] { typeof(Ship_Manager.DamageArgs) });
            if (method == null)
            {
                Suite.Log.LogWarning("[AirPlus] 找不到 Ship_Manager.Damage(DamageArgs)，已跳过爆炸修正");
                return false;
            }
            return true;
        }
    }
}
