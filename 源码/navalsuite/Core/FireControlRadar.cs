using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace NavalSuite
{
    /// <summary>
    /// 火控雷达判定（fa18 信息链的前置条件）。
    /// 原版游戏没有“火控雷达”这个字段，所以这里自己判：
    ///   · 默认：零件本地化名字里含「火控 / Fire Control / FCR / GFCS / 射击指挥仪」之一；
    ///   · 也可以在 datalink.txt 里写死 ID 列表（global.fireControlRadarIds），填了就只认这些 ID；
    ///   · 只数玩家舰上「未损毁」的零件。
    /// 数据链/三波段视野都要求玩家舰上至少有一座，避免没装火控雷达也白送视野。
    /// </summary>
    internal static class FireControlRadar
    {
        private const string LogTag = "[火控雷达] ";
        private const float RecheckInterval = 2f;
        private const float PlayerCacheInterval = 0.5f;

        private sealed class ShipState
        {
            /// <summary>该舰是否装有火控雷达。</summary>
            internal bool Has;
            /// <summary>火控雷达数量。</summary>
            internal int Count;
            /// <summary>下次检测时间。</summary>
            internal float Next;
        }

        private static bool _loaded;
        private static bool _require = true;
        private static string[] _explicitIds = new string[0];
        private static string[] _keywords = { "火控", "fire control", "fcr", "gfcs", "射击指挥仪" };

        private static ConditionalWeakTable<Ship_Manager, ShipState> _states =
            new ConditionalWeakTable<Ship_Manager, ShipState>();

        private static Ship_Manager _player;
        private static bool _playerReady;
        private static int _playerCount;
        private static float _nextPlayerCheck = -10f;
        private static int _loggedCount = -1;
        private static Ship_Manager _loggedShip;

        /// <summary>datalink.txt 里的配置是否要求火控雷达（0 = 不限制，全部放行）。</summary>
        internal static bool Required
        {
            get { EnsureLoaded(); return _require; }
        }

        /// <summary>玩家舰现在有火控雷达（或配置不要求）。给 fa18 数据链/三波段视野当总闸。</summary>
        internal static bool PlayerReady
        {
            get
            {
                EnsureLoaded();
                if (!_require) return true;

                float now = Time.unscaledTime;
                if (now < _nextPlayerCheck) return _playerReady;
                _nextPlayerCheck = now + PlayerCacheInterval;

                Ship_Manager ship = FindPlayerShip();
                int count = ship == null ? 0 : CountOn(ship);

                bool ready = count > 0;
                if (ready != _playerReady || count != _loggedCount || ship != _loggedShip)
                {
                    _playerReady = ready;
                    _playerCount = count;
                    if (Suite.Log != null)
                    {
                        if (ship == null)
                            Suite.Log.LogInfo(LogTag + "还没找到玩家舰，fa18 信息链暂时关闭");
                        else if (ready)
                            Suite.Log.LogInfo(LogTag + "玩家舰「" + ship.name + "」检测到 " + count +
                                              " 座火控雷达 → fa18 信息链启用");
                        else
                            Suite.Log.LogInfo(LogTag + "玩家舰「" + ship.name + "」没有火控雷达 → fa18 信息链关闭" +
                                              "（装上带“火控/Fire Control/FCR”字样的雷达后自动生效）");
                    }
                    _loggedCount = count;
                    _loggedShip = ship;
                }
                _player = ship;
                return ready;
            }
        }

        /// <summary>玩家舰上的火控雷达数量（用于日志/UI）。</summary>
        internal static int PlayerCount
        {
            get { EnsureLoaded(); return _require ? _playerCount : 0; }
        }

        /// <summary>该舰上的火控雷达数量（每次调用最多 2 秒重算一次）。</summary>
        internal static int CountOn(Ship_Manager ship)
        {
            if (ship == null) return 0;
            ShipState st = _states.GetValue(ship, delegate { return new ShipState(); });
            float now = Time.unscaledTime;
            if (now < st.Next) return st.Count;
            st.Next = now + RecheckInterval;

            int n = 0;
            try
            {
                List<PartAttribute> parts = ship.attributeList;
                if (parts != null)
                {
                    for (int i = 0; i < parts.Count; i++)
                    {
                        PartAttribute pa = parts[i];
                        if (pa == null) continue;
                        if (pa.module != null && pa.module.status == Module.ModuleStatus.Destroyed) continue;
                        string id = PartIndex.IdStr(pa);
                        if (id.Length == 0) continue;
                        if (IsFireControlPart(pa, id)) n++;
                    }
                }
            }
            catch (Exception)
            {
                // 舰船拆解中途可能抛异常，按“没有”处理即可
                n = 0;
            }
            st.Count = n;
            st.Has = n > 0;
            return n;
        }

        /// <summary>判断舰船是否装有火控雷达。</summary>
        internal static bool HasOn(Ship_Manager ship)
        {
            return CountOn(ship) > 0;
        }

        /// <summary>F5 / 启动时重读 datalink.txt。</summary>
        internal static void Reload()
        {
            try
            {
                CfgTable t = Tables.Get(Tables.Datalink);
                _require = t.GetBool("global", "requireFireControlRadar", true);

                string ids = t.GetString("global", "fireControlRadarIds", "");
                _explicitIds = PartIndex.SplitList(ids);

                string kw = t.GetString("global", "fireControlKeywords", "");
                if (!string.IsNullOrEmpty(kw))
                {
                    string[] raw = kw.Split(new char[] { ',', '，', ';', '|' }, StringSplitOptions.RemoveEmptyEntries);
                    var list = new List<string>(raw.Length);
                    for (int i = 0; i < raw.Length; i++)
                    {
                        string s = raw[i].Trim();
                        if (s.Length > 0) list.Add(s);
                    }
                    if (list.Count > 0) _keywords = list.ToArray();
                }

                _loaded = true;
                _states = new ConditionalWeakTable<Ship_Manager, ShipState>();
                _playerReady = false;
                _playerCount = 0;
                _nextPlayerCheck = -10f;
                _loggedCount = -1;
                _loggedShip = null;
                _player = null;

                if (Suite.Log != null)
                {
                    Suite.Log.LogInfo(LogTag + "判定方式：" +
                                      (_require ? "需要火控雷达" : "不限制（requireFireControlRadar=0）") +
                                      "；" + (_explicitIds.Length > 0
                                          ? "固定 ID " + _explicitIds.Length + " 个（" + string.Join(",", _explicitIds) + "）"
                                          : "按零件名关键字：" + string.Join("/", _keywords)));
                }
            }
            catch (Exception ex)
            {
                _loaded = true;
                if (Suite.Log != null) Suite.Log.LogWarning(LogTag + "读取 datalink.txt 失败，沿用默认判定: " + ex.Message);
            }
        }

        private static void EnsureLoaded()
        {
            if (!_loaded) Reload();
        }

        private static Ship_Manager FindPlayerShip()
        {
            try
            {
                RunTime_Manager rt = RunTime_Manager.instance;
                if (rt == null || rt.ships == null) return null;
                for (int i = 0; i < rt.ships.Count; i++)
                {
                    Ship_Manager s = rt.ships[i];
                    if (s == null || !s.isAlive) continue;
                    if (s.IsPlayer) return s;
                }
            }
            catch (Exception)
            {
            }
            return null;
        }

        private static bool IsFireControlPart(PartAttribute pa, string id)
        {
            if (_explicitIds.Length > 0)
            {
                for (int i = 0; i < _explicitIds.Length; i++)
                {
                    if (PartIndex.Matches(pa, _explicitIds[i])) return true;
                }
                return false;
            }

            string text = LocalizedPartName(id);
            if (string.IsNullOrEmpty(text)) return false;
            for (int i = 0; i < _keywords.Length; i++)
            {
                string kw = _keywords[i];
                if (string.IsNullOrEmpty(kw)) continue;
                if (text.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        private static string LocalizedPartName(string id)
        {
            try
            {
                TranslationEngine eng = global::TranslationEngine.Instance;
                if (eng == null) return null;
                string s = eng.Trans[PartAttribute.GetNameLocalizationKey(id)];
                if (string.IsNullOrEmpty(s)) return null;
                if (s.Length > 1 && s[0] == '{' && s[s.Length - 1] == '}') return null; // 缺键返回 "{key}"
                return s;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
