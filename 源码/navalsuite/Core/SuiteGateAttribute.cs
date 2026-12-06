using System;

namespace NavalSuite
{
    /// <summary>
    /// 给补丁类标注「受哪个功能开关控制」。比按类名/命名空间猜更明确，
    /// 也让关闭某个功能时**整个补丁类都不挂钩**（而不是挂着再每帧判开关）。
    /// 优先级高于 <see cref="FeatureGate.FeatureOf"/> 里的关键词匹配。
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
    internal sealed class SuiteGateAttribute : Attribute
    {
        /// <summary>对应的功能开关键。</summary>
        internal readonly string Key;

        /// <summary>创建模块开关标记。</summary>
        internal SuiteGateAttribute(string key)
        {
            Key = key;
        }
    }
}
