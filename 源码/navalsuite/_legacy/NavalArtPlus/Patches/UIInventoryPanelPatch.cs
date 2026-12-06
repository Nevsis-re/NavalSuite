using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace NavalArtPlus.Patches
{
    /// <summary>
    /// 让 PartClass.Hide 的零件重新分类，使其出现在库存面板里。
    /// 733/693 的字段特判在 ModManagerPatch 里做，这里不重复。
    /// </summary>
    [HarmonyPatch(typeof(UI_InventoryPanel), "InitVanillaParts")]
    internal static class UIInventoryPanel_InitVanillaParts_Patch
    {
        private static readonly FieldInfo _mapField =
            AccessTools.Field(typeof(Mod_Manager), "vanillaPartMap");

        [HarmonyPrefix]
        private static void Prefix()
        {
            var mm = Mod_Manager.instance;
            if (mm == null) return;
            var map = (Dictionary<string, PartAttribute>)_mapField.GetValue(mm);
            if (map == null) return;

            int maxVersion = 0;
            foreach (var kv in map)
            {
                var pa = kv.Value;
                if (pa == null || pa.cubeClass == PartClass.Hide) continue;
                if (pa.inventoryVersion > maxVersion)
                    maxVersion = pa.inventoryVersion;
            }
            if (maxVersion <= 0) maxVersion = 1;

            foreach (var kv in map)
            {
                var pa = kv.Value;
                if (pa == null) continue;
                if (pa.cubeClass != PartClass.Hide) continue;

                pa.inventoryVersion = maxVersion;

                if (pa.GetComponent<Weapon_Turrent>() != null
                    || pa.GetComponent<Weapon_Torpedo>() != null
                    || pa.GetComponent<Weapon_AntiAirGun>() != null
                    || pa.GetComponent("Weapon_ASMLauncher") != null)
                    pa.cubeClass = PartClass.Weapon;
                else if (pa.GetComponent<Aircraft_Rts>() != null)
                    pa.cubeClass = PartClass.Aircraft;
                else if (pa.GetComponent<Part_Engine>() != null)
                    pa.cubeClass = PartClass.Engine;
                else if (pa.GetComponent<Module>() != null)
                    pa.cubeClass = PartClass.Module;
                else
                    pa.cubeClass = PartClass.Decoration;
            }
        }
    }
}