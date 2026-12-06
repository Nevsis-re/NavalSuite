using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Zig.PerkSystem;

namespace NavalArtPlus.Patches
{
    /// <summary>重写中队特长表，调整数值并追加自定义特长。</summary>
    [HarmonyPatch(typeof(SquadronPerkTable), "get_PerkTable")]
    internal static class SquadronPerkTablePatch
    {
        static void Postfix(SquadronPerkTable __instance,
                            ref IEnumerable<Perk<SquadronModifier>> __result)
        {
            var perks = __instance.Perks;
            if (perks == null) return;

            // 用 101 当哨兵，防重复初始化
            if (perks.Any(p => p != null && p.Id == 101)) return;

            var list = new List<SquadronPerk>(perks);

            // ========== 1. 全部显示 ==========
            foreach (var p in list)
                if (p != null) p.Hide = false;

            // ========== 2. 修改已有 perk ==========
            SetPerk(list, 16, 2,
                new[]
                {
                    Mod(SquadronModifier.AADamageTaken,     7f),
                    Mod(SquadronModifier.MoraleRecover,     -20f),
                    Mod(SquadronModifier.ResupplyDuration,  30f),
                    Mod(SquadronModifier.FormationCapacity, 3f),
                },
                deps: new int[0], mutex: new int[0]);

            SetPerk(list, 52, 2,
                new[]
                {
                    Mod(SquadronModifier.AADamageTaken,     5f),
                    Mod(SquadronModifier.MoraleRecover,     -20f),
                    Mod(SquadronModifier.ResupplyDuration,  20f),
                    Mod(SquadronModifier.FormationCapacity, 2f),
                },
                deps: new[] { 16 }, mutex: new int[0]);

            SetPerk(list, 38, 2,
                new[]
                {
                    Mod(SquadronModifier.AADamageTaken,     7f),
                    Mod(SquadronModifier.MoraleRecover,     -20f),
                    Mod(SquadronModifier.ResupplyDuration,  30f),
                    Mod(SquadronModifier.FormationCapacity, 3f),
                },
                deps: new int[0], mutex: new[] { 47 });

            SetPerk(list, 53, 2,
                new[]
                {
                    Mod(SquadronModifier.AADamageTaken,     5f),
                    Mod(SquadronModifier.MoraleRecover,     -20f),
                    Mod(SquadronModifier.ResupplyDuration,  20f),
                    Mod(SquadronModifier.FormationCapacity, 2f),
                },
                deps: new[] { 38 }, mutex: new int[0]);

            SetPerk(list, 12, 3,
                new[]
                {
                    Mod(SquadronModifier.AADamageTaken,     5f),
                    Mod(SquadronModifier.MoraleRecover,     -20f),
                    Mod(SquadronModifier.ResupplyDuration,  30f),
                    Mod(SquadronModifier.FormationCapacity, 3f),
                },
                deps: new int[0], mutex: new[] { 46 });

            // ========== 3. 追加新 perk ==========
            list.Add(MakePerk(101, Aircraft_Rts.AircraftType.Bomber, 2,
                deps: new[] { 52 },
                new[]
                {
                    Mod(SquadronModifier.AADamageTaken,        8f),
                    Mod(SquadronModifier.ResupplyDuration,     90f),
                    Mod(SquadronModifier.InterceptDamageTaken, -5f),
                    Mod(SquadronModifier.CruiseSpeed,          5f),
                    Mod(SquadronModifier.FormationCapacity,    9f),
                }));

            list.Add(MakePerk(102, Aircraft_Rts.AircraftType.TorpedoBomber, 2,
                deps: new[] { 53 },
                new[]
                {
                    Mod(SquadronModifier.AADamageTaken,        8f),
                    Mod(SquadronModifier.ResupplyDuration,     90f),
                    Mod(SquadronModifier.InterceptDamageTaken, -5f),
                    Mod(SquadronModifier.CruiseSpeed,          5f),
                    Mod(SquadronModifier.FormationCapacity,    9f),
                }));

            list.Add(MakePerk(103, Aircraft_Rts.AircraftType.DiveBomber, 2,
                deps: new[] { 12 },
                new[]
                {
                    Mod(SquadronModifier.AADamageTaken,        10f),
                    Mod(SquadronModifier.ResupplyDuration,     70f),
                    Mod(SquadronModifier.InterceptDamageTaken, -5f),
                    Mod(SquadronModifier.CruiseSpeed,          10f),
                    Mod(SquadronModifier.FormationCapacity,    7f),
                }));

            list.Add(MakePerk(104, Aircraft_Rts.AircraftType.Fighter, 1,
                deps: new[] { 43 },
                new[]
                {
                    Mod(SquadronModifier.FormationCapacity,    4f),
                    Mod(SquadronModifier.Maneuverability,      10f),
                    Mod(SquadronModifier.CruiseSpeed,          5f),
                    Mod(SquadronModifier.Firepower,            40f),
                    Mod(SquadronModifier.AirCombatAmmo,        10f),
                    Mod(SquadronModifier.InterceptDamageTaken, -5f),
                }));

            __instance.Perks = list.ToArray();
            __result = __instance.Perks;
        }

        private static Modifier<SquadronModifier> Mod(SquadronModifier t, float v)
            => new Modifier<SquadronModifier> { Type = t, Value = v };

        private static void SetPerk(List<SquadronPerk> list, int id, int cost,
            Modifier<SquadronModifier>[] mods, int[] deps, int[] mutex)
        {
            var p = list.FirstOrDefault(x => x != null && x.Id == id);
            if (p == null) return;
            p.Cost = cost;
            p.Modifiers = mods;
            p.Rule = new PerkRule { Dependencies = deps, MutuallyExclusives = mutex };
        }

        private static SquadronPerk MakePerk(int id, Aircraft_Rts.AircraftType type,
            int cost, int[] deps, Modifier<SquadronModifier>[] mods)
        {
            return new SquadronPerk
            {
                Id = id,
                Name = "{Perk" + id + "}",
                Description = "{Perk" + id + "_Description}",
                Cost = cost,
                Hide = false,
                SquadronType = type,
                Rule = new PerkRule { Dependencies = deps, MutuallyExclusives = new int[0] },
                Modifiers = mods,
            };
        }
    }
}