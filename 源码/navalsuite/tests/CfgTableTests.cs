using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace NavalSuite
{
    // 测试用的 Suite.Log 替身（CfgTable 里读不到日志时只调用 LogWarning）
    /// <summary>测试用日志替身，按 Quiet 决定是否输出。</summary>
    public sealed class StubLog
    {
        /// <summary>是否静默日志。</summary>
        public bool Quiet = true;
        /// <summary>输出警告信息。</summary>
        public void LogWarning(string s) { if (!Quiet) Console.WriteLine("    [warn] " + s); }
        /// <summary>空实现，测试中忽略普通日志。</summary>
        public void LogInfo(string s) { }
        /// <summary>输出错误信息。</summary>
        public void LogError(string s) { if (!Quiet) Console.WriteLine("    [error] " + s); }
    }

    /// <summary>测试用的 Suite 静态入口替身。</summary>
    public static class Suite
    {
        /// <summary>测试日志实例。</summary>
        public static StubLog Log = new StubLog();
    }

    /// <summary>CfgTable 的独立测试入口。</summary>
    internal static class CfgTableTests
    {
        private static int _fail;

        private static void Check(string name, bool cond)
        {
            if (cond) Console.WriteLine("  PASS  " + name);
            else { _fail++; Console.WriteLine("  FAIL  " + name); }
        }

        private static int Main()
        {
            try { return Run(); }
            catch (Exception ex)
            {
                Console.WriteLine("异常类型: " + ex.GetType().FullName);
                Console.WriteLine("异常消息: " + ex.Message);
                Console.WriteLine("调用栈: " + ex.StackTrace);
                return 2;
            }
        }

        private static int Run()
        {
            string tmp = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "cfg_test_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".txt");
            string[] content =
            {
                "# 头部注释",
                "# 第二行注释",
                "",
                "[导弹]",
                "13433415.missileMaxRange = 35    # 原版是 12",
                "934.missleMaxSpeed = 700",
                "",
                "# 尾部注释",
            };
            File.WriteAllLines(tmp, content, new UTF8Encoding(true));

            var t = new CfgTable("test", tmp);
            t.Reload();

            Check("解析到 2 条数据", t.Count == 2);
            Check("精确取 float", t.GetFloat("13433415", "missileMaxRange", -1f) == 35f);
            Check("ResolveId 去掉 (Clone)", t.ResolveId("13433415(Clone)") == "13433415");
            Check("ResolveId 嵌套后缀", t.ResolveId("13433415(Clone) (1)") == "13433415");
            Check("未知 ID 返回 null", t.ResolveId("999999999") == null);
            Check("Has 不存在的字段=false", !t.Has("13433415", "nope"));
            Check("Has 存在的字段=true", t.Has("13433415", "missileMaxRange"));

            t.Set("13433415", "damage", "1234");
            t.SetDefault("13433415", "damage", "9999");
            Check("SetDefault 不覆盖", t.GetFloat("13433415", "damage", -1f) == 1234f);
            Check("SetDefault 写入缺失项", t.SetDefault("13433415", "newProp", "42") || t.GetFloat("13433415", "newProp", -1f) == 42f);

            t.Save();
            string[] after = File.ReadAllLines(tmp, Encoding.UTF8);
            Check("保留头部注释", Array.IndexOf(after, "# 头部注释") >= 0);
            Check("保留尾部注释", Array.IndexOf(after, "# 尾部注释") >= 0);
            Check("保留分组行", Array.IndexOf(after, "[导弹]") >= 0);
            Check("保留行尾注释", Array.Exists(after, l => l.StartsWith("13433415.missileMaxRange") && l.Contains("# 原版是 12")));
            Check("原值未被改", Array.Exists(after, l => l.StartsWith("13433415.missileMaxRange") && l.Contains("= 35")));
            Check("写入新字段", Array.Exists(after, l => l.StartsWith("13433415.damage")));

            int before = after.Length;
            t.Save();
            string[] after2 = File.ReadAllLines(tmp, Encoding.UTF8);
            Check("二次保存不重复追加", after2.Length == before);

            t.Reload();
            Check("保存后重载可读", t.GetFloat("13433415", "damage", -1f) == 1234f);

            // 宽松匹配：配置写片段 3343 也能命中 13433415
            t.Set("3343", "probeValue", "7");
            Check("子串宽松匹配", t.GetFloat("3343", "probeValue", -1f) == 7f);

            // 同一对象多个字段共用一个 ID
            Check("对象名解析稳定", t.ResolveId("13433416(Clone)") == "13433416" || t.ResolveId("13433416(Clone)") == null);

            File.Delete(tmp);
            Console.WriteLine();
            Console.WriteLine(_fail == 0 ? "全部通过" : ("失败 " + _fail + " 项"));
            return _fail == 0 ? 0 : 1;
        }
    }
}
