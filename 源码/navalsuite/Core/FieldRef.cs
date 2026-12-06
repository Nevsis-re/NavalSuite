using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace NavalSuite
{
    /// <summary>
    /// 按字段名读写私有/公有成员，带缓存与"只警告一次"。
    /// 用它的目的：游戏字段改名时只是这一个覆盖项失效，而不是整个插件编译不过 / 加载失败。
    /// </summary>
    public static class FieldRef
    {
        private sealed class Key : IEquatable<Key>
        {
            /// <summary>目标类型。</summary>
            public readonly Type T;
            /// <summary>字段名。</summary>
            public readonly string Name;
            /// <summary>创建字段查找键。</summary>
            public Key(Type t, string n) { T = t; Name = n; }
            /// <summary>按类型与名称判断两个键是否相等。</summary>
            public bool Equals(Key o) { return o != null && o.T == T && o.Name == Name; }
            /// <summary>以 object 形式比较字段查找键。</summary>
            public override bool Equals(object o) { return Equals(o as Key); }
            /// <summary>计算字段查找键的哈希值。</summary>
            public override int GetHashCode() { return (T.GetHashCode() * 397) ^ Name.GetHashCode(); }
        }

        private static readonly Dictionary<Key, FieldInfo> _cache = new Dictionary<Key, FieldInfo>();
        private static readonly HashSet<string> _warned = new HashSet<string>();

        /// <summary>查找字段（含基类）并缓存结果。</summary>
        public static FieldInfo Find(Type t, string name)
        {
            if (t == null || string.IsNullOrEmpty(name)) return null;
            var key = new Key(t, name);
            FieldInfo fi;
            if (_cache.TryGetValue(key, out fi)) return fi;

            fi = AccessTools.Field(t, name);
            if (fi == null)
            {
                for (var b = t.BaseType; b != null && fi == null; b = b.BaseType) fi = AccessTools.Field(b, name);
            }
            _cache[key] = fi;

            if (fi == null)
            {
                string tag = t.FullName + "." + name;
                if (_warned.Add(tag) && Suite.Log != null)
                    Suite.Log.LogWarning("[NavalSuite] 找不到字段 " + tag + "（相关覆盖会跳过）");
            }
            return fi;
        }

        /// <summary>反射写入 float 字段并自动转换类型。</summary>
        public static bool Set(object target, string name, float value)
        {
            if (target == null) return false;
            var fi = Find(target.GetType(), name);
            if (fi == null) return false;
            try
            {
                if (fi.FieldType == typeof(float)) fi.SetValue(target, value);
                else if (fi.FieldType == typeof(int)) fi.SetValue(target, (int)value);
                else if (fi.FieldType == typeof(double)) fi.SetValue(target, (double)value);
                else fi.SetValue(target, Convert.ChangeType(value, fi.FieldType));
                return true;
            }
            catch (Exception ex)
            {
                if (Suite.Log != null) Suite.Log.LogWarning("[NavalSuite] 写字段 " + name + " 失败: " + ex.Message);
                return false;
            }
        }

        /// <summary>反射读取数值字段，失败时返回默认值。</summary>
        public static float Get(object target, string name, float def)
        {
            if (target == null) return def;
            var fi = Find(target.GetType(), name);
            if (fi == null) return def;
            try
            {
                object v = fi.GetValue(target);
                return v == null ? def : Convert.ToSingle(v);
            }
            catch { return def; }
        }

        /// <summary>反射读取 Vector3 字段，失败时返回默认值。</summary>
        public static Vector3 GetVec(object target, string name, Vector3 def)
        {
            if (target == null) return def;
            var fi = Find(target.GetType(), name);
            if (fi == null) return def;
            try
            {
                object v = fi.GetValue(target);
                return v is Vector3 ? (Vector3)v : def;
            }
            catch { return def; }
        }

        /// <summary>反射写入 Vector3 字段。</summary>
        public static bool SetVec(object target, string name, Vector3 value)
        {
            if (target == null) return false;
            var fi = Find(target.GetType(), name);
            if (fi == null) return false;
            try { fi.SetValue(target, value); return true; }
            catch { return false; }
        }
    }
}
