using System.Collections.Generic;
using HarmonyLib;
using ZigAeroSpace;

namespace NavalSuite.Modules.Weapons
{
    /// <summary>
    /// 发射架装填控制（weapons.txt）：
    ///   &lt;发射架ID&gt;.tubeReloadTime = 8    单管装填时间（秒）；不写 = 原版 reloadTime
    ///   &lt;发射架ID&gt;.shotsPerLoad  = 3    打几发之后才需要装填；不写/1 = 原版（一发一装填）
    ///
    /// 有了 shotsPerLoad，一个发射管可以连打 N 发再进装填，
    /// 配合 tubeReloadTime 就能让多根管子“错峰补位”，而不是打完一根再等下一根。
    /// </summary>
    internal static class LauncherReload
    {
        // 每个发射架的“打几发才装填”
        private static readonly Dictionary<Weapon_ASMLauncher, int> _perLoad = new Dictionary<Weapon_ASMLauncher, int>();
        // 每根管子当前还剩几发才进装填
        private static readonly Dictionary<LauncherTube, int> _left = new Dictionary<LauncherTube, int>();

        /// <summary>按配置设置发射器的装填时间与每管发数。</summary>
        public static void Apply(Weapon_ASMLauncher inst, string id)
        {
            if (inst == null || id == null || WeaponsModule.Cfg == null) return;

            float reload = WeaponsModule.Cfg.GetFloat(id, "tubeReloadTime", -1f);
            int perLoad = WeaponsModule.Cfg.GetInt(id, "shotsPerLoad", 1);

            if (perLoad < 1) perLoad = 1;
            _perLoad[inst] = perLoad;

            LauncherTube[] tubes = inst.tubes;
            if (tubes == null) return;

            for (int i = 0; i < tubes.Length; i++)
            {
                LauncherTube t = tubes[i];
                if (t == null) continue;
                if (reload >= 0f) t.reloadTime = reload;
                _left[t] = perLoad;
            }
        }

        /// <summary>一次发射之后：还没打完本管的“连发数”就立刻恢复可发射状态。</summary>
        public static void OnLaunched(Weapon_ASMLauncher inst, LauncherTube tube)
        {
            if (inst == null || tube == null) return;

            int perLoad;
            if (!_perLoad.TryGetValue(inst, out perLoad) || perLoad <= 1) return;

            int left;
            if (!_left.TryGetValue(tube, out left) || left <= 0) left = perLoad;
            left--;

            if (left > 0)
            {
                // 立刻可以再打一发：跳过原版的装填等待
                tube.isLoading = false;
                tube.launched = false;
                tube.timer = 0f;
                _left[tube] = left;
            }
            else
            {
                // 连发数打完，进入正常装填
                _left[tube] = perLoad;
            }
        }

        /// <summary>清空装填状态。</summary>
        public static void Clear()
        {
            _perLoad.Clear();
            _left.Clear();
        }
    }

    /// <summary>发射后推进装填计数。</summary>
    [HarmonyPatch(typeof(Weapon_ASMLauncher), "Launch")]
    internal static class LauncherReloadPatch
    {
        [HarmonyPostfix]
        static void Postfix(Weapon_ASMLauncher __instance, LauncherTube tube)
        {
            try
            {
                LauncherReload.OnLaunched(__instance, tube);
            }
            catch (System.Exception ex)
            {
                Suite.Log.LogWarning("[Weapons] 装填控制失败: " + ex.Message);
            }
        }
    }
}
