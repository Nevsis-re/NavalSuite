using System;
using System.Collections.Generic;
using System.Xml;

namespace NavalSuite
{
    /// <summary>
    /// 额外存档（&lt;舰名&gt;.navalsuite.xml）的扩展槽。
    ///
    /// 额外存档原本由航空模块（ExtraSave）写，彩模由船坞模块（ColoredModel）写，
    /// 两个模块拆成不同 dll 后不能互相引用，所以约定：各模块实现这个接口并注册进来，
    /// ExtraSave 在写/读时遍历所有已注册的扩展。
    /// </summary>
    internal interface IExtraSaveExtension
    {
        /// <summary>把本模块的数据追加进额外存档的根节点，并复制需要的资源文件。</summary>
        void WriteExtra(XmlDocument doc, XmlElement root, string extraPath);

        /// <summary>从额外存档根节点恢复本模块的数据。</summary>
        void ReadExtra(Builder_Camera bc, string extraPath, XmlNode root);
    }

    /// <summary>额外存档扩展的注册与读写入口。</summary>
    internal static class ExtraSaveExtensions
    {
        private static readonly List<IExtraSaveExtension> _items = new List<IExtraSaveExtension>();

        /// <summary>注册一个额外存档扩展。</summary>
        internal static void Register(IExtraSaveExtension ext)
        {
            if (ext == null) return;
            if (_items.Contains(ext)) return;
            _items.Add(ext);
        }

        /// <summary>调用所有扩展写入额外存档。</summary>
        internal static void WriteAll(XmlDocument doc, XmlElement root, string extraPath)
        {
            for (int i = 0; i < _items.Count; i++)
            {
                try { _items[i].WriteExtra(doc, root, extraPath); }
                catch (Exception ex)
                {
                    if (Suite.Log != null) Suite.Log.LogWarning("[额外存档] 扩展写入失败: " + ex.Message);
                }
            }
        }

        /// <summary>调用所有扩展读取额外存档。</summary>
        internal static void ReadAll(Builder_Camera bc, string extraPath, XmlNode root)
        {
            for (int i = 0; i < _items.Count; i++)
            {
                try { _items[i].ReadExtra(bc, extraPath, root); }
                catch (Exception ex)
                {
                    if (Suite.Log != null) Suite.Log.LogWarning("[额外存档] 扩展读取失败: " + ex.Message);
                }
            }
        }
    }
}
