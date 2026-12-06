using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace NavalSuite
{
    /// <summary>
    /// 零件索引：把“零件 ID / GameObject 名字 / PartAttribute”三者统一起来，
    /// 供各模块按配置表里的 ID 找零件，避免到处写死字符串。
    /// </summary>
    public static class PartIndex
    {
        /// <summary>MOD 零件的模板（Mod_Manager 缓存的那份），ID -> 模板实例。</summary>
        private static readonly Dictionary<string, PartAttribute> _templates =
            new Dictionary<string, PartAttribute>(StringComparer.OrdinalIgnoreCase);

        // ---------------- ID ----------------

        /// <summary>取零件的数值 ID，兼容 MOD 零件。</summary>
        public static int IdOf(PartAttribute pa)
        {
            if (pa == null) return 0;
            if (pa.isModPart && pa.modPartId != 0) return pa.modPartId;
            int parsed;
            if (int.TryParse(IdStr(pa), out parsed)) return parsed;
            return pa.id;
        }

        /// <summary>
        /// 零件 ID 字符串。注意 PartAttribute.id 是 [Obsolete] 字段，原版零件上不一定是有效值；
        /// 原版零件的 PartAttribute.Id 属性返回的是零件名（如 "306"，实例上可能带 "(Clone)"）。
        /// 所以这里优先用 Id 属性，再去掉 "(Clone)" 后缀。
        /// </summary>
        // m00189 审计：IdStr 原来每次调用都要 pa.Id + IndexOf + Substring + Trim，
        // Vision 每 0.25s、CommLinks 每 0.5s 会按「船×零件×识别串」重复调用它，
        // 一场战斗能造出几十万个临时字符串。按零件实例缓存结果（弱引用，不会拖住已销毁零件）。
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PartAttribute, string> _idStrCache =
            new System.Runtime.CompilerServices.ConditionalWeakTable<PartAttribute, string>();

        /// <summary>取零件的字符串 ID，并去掉括号后缀。</summary>
        public static string IdStr(PartAttribute pa)
        {
            if (pa == null) return "";
            if (pa.isModPart && pa.modPartId != 0) return pa.modPartId.ToString();

            string cached;
            if (_idStrCache.TryGetValue(pa, out cached)) return cached;

            string sid = pa.Id;
            if (!string.IsNullOrEmpty(sid))
            {
                int paren = sid.IndexOf('(');
                if (paren > 0) sid = sid.Substring(0, paren);
                sid = sid.Trim();
                if (sid.Length > 0)
                {
                    try { _idStrCache.Add(pa, sid); } catch (Exception) { }
                    return sid;
                }
            }
            sid = pa.id.ToString();
            try { _idStrCache.Add(pa, sid); } catch (Exception) { }
            return sid;
        }

        /// <summary>取模块对应零件的字符串 ID。</summary>
        public static string IdStr(Module m)
        {
            return m == null ? "" : IdStr(m.attribute);
        }

        // ---------------- 查找 ----------------

        /// <summary>从物体及其父级、子级中查找零件。</summary>
        public static PartAttribute PartOf(GameObject go)
        {
            if (go == null) return null;
            var pa = go.GetComponent<PartAttribute>();
            if (pa != null) return pa;
            pa = go.GetComponentInParent<PartAttribute>();
            if (pa != null) return pa;
            return go.GetComponentInChildren<PartAttribute>(true);
        }

        /// <summary>从组件所在物体查找零件。</summary>
        public static PartAttribute PartOf(Component c)
        {
            return c == null ? null : PartOf(c.gameObject);
        }

        /// <summary>这个对象是不是配置里那个 ID 的零件：先比 ID，再比“配置 ID 是名字子串”。</summary>
        public static bool Matches(GameObject go, string token)
        {
            if (go == null || string.IsNullOrEmpty(token)) return false;
            var pa = PartOf(go);
            if (pa != null && string.Equals(IdStr(pa), token, StringComparison.OrdinalIgnoreCase)) return true;
            return go.name.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>判断模块的 ID、名称或物体名是否包含指定标记。</summary>
        public static bool Matches(Module m, string token)
        {
            if (m == null || string.IsNullOrEmpty(token)) return false;
            PartAttribute pa = m.attribute;
            if (pa != null && Matches(pa, token)) return true;
            if (m.name != null && m.name.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return m.gameObject != null && m.gameObject.name.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>零件匹配：MOD ID、原始 ID、basePartId、名字全试一遍，尽量不让用户写错。</summary>
        public static bool Matches(PartAttribute pa, string token)
        {
            if (pa == null || string.IsNullOrEmpty(token)) return false;
            if (string.Equals(IdStr(pa), token, StringComparison.OrdinalIgnoreCase)) return true;
            if (pa.id.ToString() == token) return true;
            if (pa.modPartId != 0 && pa.modPartId.ToString() == token) return true;
            if (!string.IsNullOrEmpty(pa.basePartId) &&
                string.Equals(pa.basePartId, token, StringComparison.OrdinalIgnoreCase)) return true;
            string sid = pa.Id;
            if (!string.IsNullOrEmpty(sid) && string.Equals(sid, token, StringComparison.OrdinalIgnoreCase)) return true;
            if (pa.gameObject != null &&
                pa.gameObject.name.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        /// <summary>船上装了该零件的（未损毁）模块数量。</summary>
        public static int CountAlive(Ship_Manager ship, string token)
        {
            if (ship == null || ship.modules == null || string.IsNullOrEmpty(token)) return 0;
            int n = 0;
            for (int i = 0; i < ship.modules.Length; i++)
            {
                var m = ship.modules[i];
                if (m == null || m.status == Module.ModuleStatus.Destroyed) continue;
                if (Matches(m, token)) n++;
            }
            return n;
        }

        /// <summary>按 token 列表统计“有几个不同零件各自至少存在一个”，用于火控雷达数量。</summary>
        public static int CountAliveKinds(Ship_Manager ship, IEnumerable<string> tokens)
        {
            if (ship == null || tokens == null) return 0;
            int n = 0;
            foreach (var t in tokens)
            {
                if (string.IsNullOrEmpty(t)) continue;
                if (CountAlive(ship, t) > 0) n++;
            }
            return n;
        }

        /// <summary>收集舰船上的全部零件。</summary>
        public static List<PartAttribute> PartsOf(Ship_Manager ship)
        {
            var list = new List<PartAttribute>();
            if (ship == null || ship.attributeList == null) return list;
            for (int i = 0; i < ship.attributeList.Count; i++)
            {
                var pa = ship.attributeList[i];
                if (pa != null) list.Add(pa);
            }
            return list;
        }

        /// <summary>按 token 列表统计“实际有几个零件”（同一个零件只算一次，多个同型零件分别计数）。</summary>
        public static int CountAliveAll(Ship_Manager ship, IEnumerable<string> tokens)
        {
            if (ship == null || ship.modules == null || tokens == null) return 0;
            var set = new List<string>();
            foreach (var t in tokens)
            {
                if (!string.IsNullOrEmpty(t)) set.Add(t);
            }
            if (set.Count == 0) return 0;

            int n = 0;
            for (int i = 0; i < ship.modules.Length; i++)
            {
                var m = ship.modules[i];
                if (m == null || m.status == Module.ModuleStatus.Destroyed) continue;
                for (int k = 0; k < set.Count; k++)
                {
                    if (Matches(m, set[k])) { n++; break; }
                }
            }
            return n;
        }

        /// <summary>把 "1,2,3" 这类配置值拆成 token 列表（去空白、去空项）。</summary>
        public static string[] SplitList(string csv)
        {
            if (string.IsNullOrEmpty(csv)) return new string[0];
            string[] raw = csv.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var list = new List<string>(raw.Length);
            for (int i = 0; i < raw.Length; i++)
            {
                string s = raw[i].Trim().Trim('"');
                if (s.Length > 0) list.Add(s);
            }
            return list.ToArray();
        }

        /// <summary>从表里取一个逗号分隔的 ID 列表；没配置时返回默认值。</summary>
        public static string[] ListFrom(CfgTable table, string id, string prop, string fallbackCsv)
        {
            string s = table.GetString(id, prop, null);
            if (string.IsNullOrEmpty(s)) s = fallbackCsv;
            return SplitList(s);
        }

        // ---------------- MOD 零件模板 ----------------

        /// <summary>注册 MOD 零件模板。</summary>
        public static void RegisterTemplate(PartAttribute pa)
        {
            if (pa == null) return;
            string key = IdStr(pa);
            if (key.Length == 0) return;
            _templates[key] = pa;
        }

        /// <summary>按 ID 取已注册的零件模板。</summary>
        public static PartAttribute Template(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            PartAttribute pa;
            return _templates.TryGetValue(id, out pa) ? pa : null;
        }

        /// <summary>清空零件模板缓存。</summary>
        public static void ClearTemplates()
        {
            _templates.Clear();
        }

        /// <summary>
        /// 把全场舰船的零件明细写进日志（按 F10 触发）。
        /// 目的：让用户能直接从日志里抄到“自定义零件”的真实 ID，写进配置表。
        /// </summary>
        public static void DumpShips()
        {
            if (Suite.Log == null) return;
            RunTime_Manager mgr = RunTime_Manager.instance;
            if (mgr == null || mgr.ships == null)
            {
                Suite.Log.LogWarning("[NavalSuite] 导出零件清单: 现在不在战斗里（没有 RunTime_Manager）");
                return;
            }

            List<Ship_Manager> ships = mgr.ships;
            Suite.Log.LogInfo("[NavalSuite] === 零件清单开始：全场 " + ships.Count + " 艘 ===");

            int printed = 0;
            for (int i = 0; i < ships.Count && printed < 24; i++)
            {
                Ship_Manager s = ships[i];
                if (s == null) continue;
                printed++;

                StringBuilder head = new StringBuilder();
                head.Append("[NavalSuite] 船 '").Append(s.name).Append("' team=").Append(s.team)
                    .Append(s.IsPlayer ? " (玩家)" : "")
                    .Append(s.isAlive ? "" : " (已沉)");

                List<PartAttribute> parts = s.attributeList;
                if (parts == null || parts.Count == 0)
                {
                    Suite.Log.LogInfo(head.Append(" 没有零件").ToString());
                    continue;
                }

                var seen = new Dictionary<string, int>(StringComparer.Ordinal);
                var order = new List<string>();
                var modOrder = new List<string>();
                for (int k = 0; k < parts.Count; k++)
                {
                    PartAttribute pa = parts[k];
                    if (pa == null) continue;
                    string sig;
                    bool isMod = false;
                    if (pa.module == null)
                    {
                        // 装饰件等没有 Module 的零件，也要能被写进配置（例如当识别零件）
                        sig = IdStr(pa) + " (id=" + pa.id + " mod=" + pa.modPartId +
                              " base=" + (pa.basePartId ?? "") + " name=" + pa.name + " [非模块])";
                    }
                    else
                    {
                        isMod = pa.isModPart || pa.modPartId != 0;
                        sig = IdStr(pa) + " (id=" + pa.id + " mod=" + pa.modPartId +
                              " base=" + (pa.basePartId ?? "") + " name=" + pa.name +
                              (isMod ? "  ★MOD" : "") + ")";
                    }

                    int c;
                    if (seen.TryGetValue(sig, out c)) seen[sig] = c + 1;
                    else
                    {
                        seen[sig] = 1;
                        order.Add(sig);
                        if (isMod) modOrder.Add(sig);
                    }
                }

                StringBuilder body = new StringBuilder();
                body.Append(" 零件 ").Append(parts.Count).Append(" 个 / 种类 ").Append(order.Count).Append(" 种: ");
                int shown = 0;
                for (int k = 0; k < modOrder.Count; k++)
                {
                    if (shown > 0) body.Append(" | ");
                    body.Append(modOrder[k]).Append(" x").Append(seen[modOrder[k]]);
                    shown++;
                }
                for (int k = 0; k < order.Count && shown < 40; k++)
                {
                    string sig = order[k];
                    if (modOrder.Contains(sig)) continue;
                    if (shown > 0) body.Append(" | ");
                    body.Append(sig).Append(" x").Append(seen[sig]);
                    shown++;
                }
                if (order.Count > shown) body.Append(" …（共 ").Append(order.Count).Append(" 种）");

                Suite.Log.LogInfo(head.Append(body).ToString());
            }

            Suite.Log.LogInfo("[NavalSuite] === 零件清单结束（★MOD 是你装的 MOD 零件，优先用它当识别零件）===");
        }
    }
}
