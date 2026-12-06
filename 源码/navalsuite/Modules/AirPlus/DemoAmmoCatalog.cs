using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using UnityEngine;

namespace NavalSuite.Modules.AirPlus
{
    /// <summary>
    /// demo 插件（FA18_Demo 带的 NAmodToolCore.dll）空基导弹接入。
    ///
    /// 约定：
    /// - demo 的类型没有命名空间、也没有编译期引用，这里全部用运行期反射；
    /// - 载体是挂在飞机预制体上的 <c>PartAircraftProxy</c>（MonoBehaviour），
    ///   demo 自己的 Runner 在发射时读它身上的字段，所以我们只写字段，不建原生 AirWeapon、不碰它的 Runner；
    /// - 每条弹药是运行期只读快照（id 形如 demo.asm.&lt;飞机ID&gt;），扫描时从 proxy 读一次；
    /// - 没装 demo 时整个类不产生任何副作用，只打一条 Info。
    /// - 限制：demo 的 proxy 本来就是「整机一套弹药」，所以挂点映射对 demo 飞机只取序号最小的那条，
    ///   即整机只挂一种 demo 弹药（和 demo 自身行为一致）。
    /// </summary>
    internal static class DemoAmmoCatalog
    {
        private const BindingFlags InstanceFields =
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

        // PartAircraftProxy 字段名（全部来自 demo dll 的反射结果）
        private static readonly string[] AsmFields =
        {
            "missileCount", "missileRange", "missileSpeed", "missileTurnRate", "missileDamage",
            "missilePenetration", "missileExplodeRange", "missileCruiseDistance",
            "missileSeaSkimHeight", "missileLaunchDistance", "missileLaunchDelay",
        };

        private static readonly string[] AamFields =
        {
            "aamCount", "aamRange", "aamLaunchDistance", "aamSpeed", "aamTurnRate", "aamDamage",
            "aamExplodeRange", "aamMinRange", "aamWaveInterval", "aamCruiseDistance",
            "aamSecondaryCount", "aamSecondaryRange", "aamSecondarySpeed", "aamSecondaryTurnRate",
            "aamSecondaryDamage", "aamSecondaryExplodeRange",
        };

        private static readonly string[] AswFields =
        {
            "bombCount", "aswDepth", "aswExplodeRange", "aswDamage", "aswCaliber",
            "aswSinkSpeed", "aswFuse", "aswType",
        };

        private static readonly string[] GTorpedoFields =
        {
            "torpedoName", "torpedoSpeed", "torpedoCaliber", "torpedoRange", "torpedoHeight",
            "torpedoDamage", "torpedoHomingRange", "torpedoHomingTurnRate", "torpedoHomingMaxDepth",
        };

        /// <summary>demo 弹药代理类型。</summary>
        internal static Type ProxyType { get; private set; }

        private static readonly Dictionary<string, FieldInfo> FieldCache =
            new Dictionary<string, FieldInfo>(StringComparer.OrdinalIgnoreCase);

        private static readonly List<Component> Proxies = new List<Component>();
        private static bool _missingLogged;
        private static bool _foundLogged;
        private static bool _initialized;
        private static float _nextScan;
        private static float _nextProxyScan;

        private struct PendingApply
        {
            /// <summary>代理组件。</summary>
            internal Component Proxy;
            /// <summary>弹药定义。</summary>
            internal AmmoDef Def;
            /// <summary>计划应用时间。</summary>
            internal float Time;
        }

        private static readonly List<PendingApply> Pending = new List<PendingApply>();

        // =================================================================
        // 生命周期
        // =================================================================

        /// <summary>初始化并扫描 demo 弹药。</summary>
        internal static void Initialize()
        {
            _initialized = true;
            Reset();
            EnsureScanned();
        }

        /// <summary>重载 demo 弹药。</summary>
        internal static void Reload()
        {
            Reset();
            EnsureScanned();
        }

        private static void Reset()
        {
            ProxyType = null;
            FieldCache.Clear();
            Proxies.Clear();
            Pending.Clear();
            _nextScan = 0f;
            _nextProxyScan = 0f;
            AmmoCatalog.RemoveDemoDefs();
        }

        /// <summary>每个宿主 Update 调一次：补扫 + 处理延后重写。</summary>
        internal static void Tick()
        {
            if (!_initialized) return;

            EnsureScanned();

            for (int i = Pending.Count - 1; i >= 0; i--)
            {
                if (Time.unscaledTime < Pending[i].Time) continue;
                PendingApply p = Pending[i];
                Pending.RemoveAt(i);
                if (p.Proxy != null && p.Def != null) WriteValues(p.Proxy, p.Def);
            }
        }

        /// <summary>
        /// 确保能找到 demo 类型并扫到 proxy。内部节流（类型 5s / proxy 3s），可以每帧调用；
        /// 找到 proxy 后不再反复整表扫描，只有按 F5 重载（Reload → Reset）才会重扫。
        /// </summary>
        internal static void EnsureScanned(bool force = false)
        {
            float now = Time.unscaledTime;
            if (ProxyType == null && (force || now >= _nextScan))
            {
                _nextScan = now + 5f;
                FindProxyType();
            }
            if (ProxyType == null) return;
            if (Proxies.Count == 0 && (force || now >= _nextProxyScan))
            {
                _nextProxyScan = now + 3f;
                ScanProxies();
            }
        }

        private static void FindProxyType()
        {
            Assembly[] assemblies;
            try { assemblies = AppDomain.CurrentDomain.GetAssemblies(); }
            catch { return; }

            for (int i = 0; i < assemblies.Length; i++)
            {
                Assembly asm = assemblies[i];
                if (asm == null || asm.IsDynamic) continue;
                try
                {
                    Type t = asm.GetType("PartAircraftProxy", false, false);
                    if (t == null || !typeof(Component).IsAssignableFrom(t)) continue;
                    ProxyType = t;
                    if (!_foundLogged)
                    {
                        _foundLogged = true;
                        Suite.Log.LogInfo("[Ammo] 检测到 demo 插件（" + asm.GetName().Name + "），空基导弹已并入弹药目录");
                    }
                    return;
                }
                catch
                {
                    // 某些动态程序集 GetType 会抛，忽略
                }
            }

            if (!_missingLogged)
            {
                _missingLogged = true;
                Suite.Log.LogInfo("[Ammo] 未检测到 demo 插件（PartAircraftProxy），demo 弹药列表为空；装 demo 后按 F5 重载即可");
            }
        }

        private static void ScanProxies()
        {
            if (ProxyType == null) return;
            UnityEngine.Object[] objects;
            try { objects = Resources.FindObjectsOfTypeAll(ProxyType); }
            catch { return; }
            if (objects == null) return;

            for (int i = 0; i < objects.Length; i++)
            {
                Component proxy = objects[i] as Component;
                if (proxy == null || ProxyType == null) continue;
                if (!ProxyType.IsInstanceOfType(proxy)) continue;
                if (Proxies.Contains(proxy)) continue;
                Proxies.Add(proxy);
                try { BuildDefs(proxy); }
                catch (Exception ex) { Suite.Log.LogWarning("[Ammo] 解析 demo proxy 失败: " + ex.Message); }
            }
        }

        // =================================================================
        // 生成运行期弹药条目
        // =================================================================

        private static void BuildDefs(Component proxy)
        {
            string aircraftId = ReadString(proxy, "aircraftId");
            if (string.IsNullOrEmpty(aircraftId))
            {
                PartAttribute pa = PartIndex.PartOf(proxy.gameObject);
                if (pa != null) aircraftId = PartIndex.IdStr(pa);
            }
            if (string.IsNullOrEmpty(aircraftId)) return;
            aircraftId = Sanitize(aircraftId);
            if (aircraftId.Length == 0) return;

            if (ReadBool(proxy, "antiShipMissile"))
            {
                AmmoDef d = NewDemoDef(proxy, "demo.asm." + aircraftId, "asm." + aircraftId,
                    AmmoKind.DemoAsm, "反舰导弹（demo " + aircraftId + "）", AsmFields);
                d.Damage = ReadFloat(proxy, "missileDamage");
                d.Penetration = ReadFloat(proxy, "missilePenetration");
                d.Count = Mathf.Max(1, (int)ReadFloat(proxy, "missileCount"));
                d.Range = ReadFloat(proxy, "missileRange");
                d.Speed = ReadFloat(proxy, "missileSpeed");
                AmmoCatalog.RegisterDemoDef(d);
            }

            if (ReadBool(proxy, "antiAirMissile"))
            {
                AmmoDef d = NewDemoDef(proxy, "demo.aam." + aircraftId, "aam." + aircraftId,
                    AmmoKind.DemoAam, "空空导弹（demo " + aircraftId + "）", AamFields);
                d.Damage = ReadFloat(proxy, "aamDamage");
                d.Count = Mathf.Max(1, (int)ReadFloat(proxy, "aamCount"));
                d.Range = ReadFloat(proxy, "aamRange");
                d.Speed = ReadFloat(proxy, "aamSpeed");
                AmmoCatalog.RegisterDemoDef(d);
            }

            if (ReadBool(proxy, "antiSubmarineBomb"))
            {
                AmmoDef d = NewDemoDef(proxy, "demo.asw." + aircraftId, "asw." + aircraftId,
                    AmmoKind.DemoAsw, "反潜炸弹（demo " + aircraftId + "）", AswFields);
                d.Damage = ReadFloat(proxy, "aswDamage");
                d.Count = Mathf.Max(1, (int)ReadFloat(proxy, "bombCount"));
                d.Penetration = ReadFloat(proxy, "aswDepth");
                AmmoCatalog.RegisterDemoDef(d);
            }

            if (ReadBool(proxy, "guidedTorpedo"))
            {
                string name = ReadString(proxy, "torpedoName");
                AmmoDef d = NewDemoDef(proxy, "demo.gtorpedo." + aircraftId, "gtorpedo." + aircraftId,
                    AmmoKind.DemoGTorpedo,
                    string.IsNullOrEmpty(name) ? "制导鱼雷（demo " + aircraftId + "）" : name,
                    GTorpedoFields);
                d.Damage = ReadFloat(proxy, "torpedoDamage");
                d.Speed = ReadFloat(proxy, "torpedoSpeed");
                d.Caliber = ReadFloat(proxy, "torpedoCaliber");
                d.Range = ReadFloat(proxy, "torpedoRange");
                d.Height = ReadFloat(proxy, "torpedoHeight");
                AmmoCatalog.RegisterDemoDef(d);
            }
        }

        private static AmmoDef NewDemoDef(Component proxy, string fullId, string shortId,
            AmmoKind kind, string name, string[] fields)
        {
            AmmoDef d = new AmmoDef
            {
                Id = fullId,
                ShortId = shortId,
                Kind = kind,
                Name = name,
            };
            for (int i = 0; i < fields.Length; i++)
            {
                object v = Read(proxy, fields[i]);
                if (v == null) continue;
                d.DemoValues[fields[i]] = v;
            }
            return d;
        }

        // =================================================================
        // 应用
        // =================================================================

        /// <summary>目标飞机上有没有 demo proxy（有则走 demo 路径）。菜单里会被频繁调用，不触发扫描。</summary>
        internal static bool HasProxy(GameObject go)
        {
            return FindProxy(go) != null;
        }

        /// <summary>
        /// 纯查询：按已发现的 ProxyType 找组件。找不到类型/组件都返回 null。
        /// 注意：本方法不做扫描（扫描由 EnsureScanned / Tick 负责），避免菜单每帧全量反射。
        /// </summary>
        internal static Component FindProxy(GameObject go)
        {
            if (go == null || ProxyType == null) return null;
            try
            {
                Component c = go.GetComponent(ProxyType);
                if (c != null) return c;
                Component[] children = go.GetComponentsInChildren(ProxyType, true);
                return children != null && children.Length > 0 ? children[0] : null;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// 把一条 demo 弹药快照写进 proxy：先切启用的弹种布尔字段，再写数值字段。
        /// demo 自身的 Start/ConfigureWeapons 可能在稍后重算，所以再排一次 0.5s 后的幂等重写。
        /// </summary>
        internal static void ApplyMapping(Component proxy, string partId, AmmoDef def)
        {
            if (proxy == null || def == null || !def.IsDemo) return;

            SetBool(proxy, "antiShipMissile", def.Kind == AmmoKind.DemoAsm);
            SetBool(proxy, "antiAirMissile", def.Kind == AmmoKind.DemoAam);
            SetBool(proxy, "antiSubmarineBomb", def.Kind == AmmoKind.DemoAsw);
            SetBool(proxy, "guidedTorpedo", def.Kind == AmmoKind.DemoGTorpedo);
            WriteValues(proxy, def);

            if (proxy.gameObject.scene.IsValid())
            {
                Pending.Add(new PendingApply
                {
                    Proxy = proxy,
                    Def = def,
                    Time = Time.unscaledTime + 0.5f,
                });
            }

            Suite.Log.LogInfo("[Ammo] demo 飞机 " + partId + " 整机弹药 → " + def.Id + "（" + def.DisplayName + "）");
        }

        private static void WriteValues(Component proxy, AmmoDef def)
        {
            if (proxy == null || def == null) return;
            foreach (var kv in def.DemoValues)
            {
                try
                {
                    FieldInfo fi = Field(proxy, kv.Key);
                    if (fi == null) continue;
                    object value = kv.Value;
                    if (value != null && !fi.FieldType.IsInstanceOfType(value))
                    {
                        if (fi.FieldType.IsEnum) value = Enum.ToObject(fi.FieldType, Convert.ToInt32(value, CultureInfo.InvariantCulture));
                        else value = Convert.ChangeType(value, fi.FieldType, CultureInfo.InvariantCulture);
                    }
                    fi.SetValue(proxy, value);
                }
                catch (Exception ex)
                {
                    Suite.Log.LogWarning("[Ammo] 写 demo 字段 " + kv.Key + " 失败: " + ex.Message);
                }
            }
        }

        private static void SetBool(Component proxy, string field, bool value)
        {
            try
            {
                FieldInfo fi = Field(proxy, field);
                if (fi == null || fi.FieldType != typeof(bool)) return;
                fi.SetValue(proxy, value);
            }
            catch (Exception ex)
            {
                Suite.Log.LogWarning("[Ammo] 写 demo 开关 " + field + " 失败: " + ex.Message);
            }
        }

        // =================================================================
        // 反射小工具
        // =================================================================

        private static FieldInfo Field(Component proxy, string name)
        {
            FieldInfo fi;
            if (FieldCache.TryGetValue(name, out fi)) return fi;
            if (proxy == null) return null;

            Type t = proxy.GetType();
            while (t != null && t != typeof(MonoBehaviour) && t != typeof(Component) && t != typeof(object))
            {
                try
                {
                    fi = t.GetField(name, InstanceFields);
                }
                catch
                {
                    fi = null;
                }
                if (fi != null) break;
                t = t.BaseType;
            }
            if (fi != null) FieldCache[name] = fi;
            return fi;
        }

        private static object Read(Component proxy, string name)
        {
            try
            {
                FieldInfo fi = Field(proxy, name);
                if (fi == null) return null;
                object v = fi.GetValue(proxy);
                if (v is string && ((string)v).Length == 0) return null;
                return v;
            }
            catch
            {
                return null;
            }
        }

        private static bool ReadBool(Component proxy, string name)
        {
            object v = Read(proxy, name);
            if (v == null) return false;
            if (v is bool) return (bool)v;
            try { return Convert.ToBoolean(v, CultureInfo.InvariantCulture); }
            catch { return false; }
        }

        private static float ReadFloat(Component proxy, string name)
        {
            object v = Read(proxy, name);
            if (v == null) return 0f;
            try { return Convert.ToSingle(v, CultureInfo.InvariantCulture); }
            catch { return 0f; }
        }

        private static string ReadString(Component proxy, string name)
        {
            object v = Read(proxy, name);
            if (v == null) return "";
            string s = v as string;
            if (s != null) return s.Trim();
            try { return Convert.ToString(v, CultureInfo.InvariantCulture).Trim(); }
            catch { return ""; }
        }

        /// <summary>把 demo 的飞机 ID 变成能安全写进配置键的片段（只留字母数字和 _ -）。</summary>
        private static string Sanitize(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            var sb = new System.Text.StringBuilder(raw.Length);
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                if ((c >= '0' && c <= '9') || (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') ||
                    c == '_' || c == '-')
                {
                    sb.Append(c);
                }
                else
                {
                    sb.Append('_');
                }
            }
            return sb.ToString();
        }
    }
}
