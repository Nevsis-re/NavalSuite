using System.Collections.Generic;

namespace NavalSuite
{
    /// <summary>
    /// 零件来源登记表（克隆件 / 补给件 / 倒角模具这类运行时零件 → 它的原型零件 ID）。
    ///
    /// 航空模块（图标、零件说明）和船坞模块（倒角模具登记 2992 的来源 701）都要用，
    /// 为免两个 dll 互相引用，下沉到 Core：谁都可以登记/查询。
    /// </summary>
    internal static class PartSourceRegistry
    {
        private static readonly Dictionary<string, string> Sources = new Dictionary<string, string>();

        /// <summary>记录零件 ID 来自哪个来源。</summary>
        internal static void Note(string id, string sourceId)
        {
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(sourceId)) return;
            Sources[id] = sourceId;
        }

        /// <summary>取来源零件 ID；没登记过返回 null。</summary>
        internal static string Get(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            string src;
            return Sources.TryGetValue(id, out src) ? src : null;
        }
    }
}
