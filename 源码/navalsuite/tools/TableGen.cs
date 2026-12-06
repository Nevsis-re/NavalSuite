using System;
using System.IO;

namespace NavalSuite
{
    /// <summary>
    /// 独立的配置表生成器（纯 .NET，不需要 Unity）。
    /// 只调用 Tables.Init，把 9 张表的说明头写出来，方便在进游戏之前就先改表。
    /// 用法：TableGen.exe &lt;配置目录&gt;
    /// </summary>
    public static class TableGen
    {
        /// <summary>生成并检查配置表，打印各表行数。</summary>
        public static int Main(string[] args)
        {
            try
            {
                string dir = args != null && args.Length > 0 ? args[0] : null;
                if (string.IsNullOrEmpty(dir))
                {
                    Console.WriteLine("用法: TableGen.exe <配置目录>");
                    return 2;
                }

                Directory.CreateDirectory(dir);
                Suite.Log = new StubLog();

                Tables.Init(dir);

                string[] names = { "parts", "missiles", "weapons", "radars", "ai", "aircraft", "perks", "hidden", "world" };
                int totalLines = 0;
                foreach (var name in names)
                {
                    string path = Path.Combine(dir, name + ".txt");
                    int lines = File.Exists(path) ? File.ReadAllLines(path).Length : 0;
                    totalLines += lines;
                    Console.WriteLine("  " + name + ".txt: " + lines + " 行");
                }

                Console.WriteLine("表目录: " + dir + "（共 " + names.Length + " 张，" + totalLines + " 行）");
                return 0;
            }
            catch (Exception e)
            {
                Console.WriteLine("失败: " + e.GetType().Name + ": " + e.Message);
                Console.WriteLine(e.StackTrace);
                return 1;
            }
        }
    }

    /// <summary>替代插件里的 BepInEx 日志，单测/生成器用。</summary>
    public sealed class StubLog
    {
        /// <summary>输出普通日志。</summary>
        public void LogInfo(string m) { Console.WriteLine("[info] " + m); }
        /// <summary>输出警告日志。</summary>
        public void LogWarning(string m) { Console.WriteLine("[warn] " + m); }
        /// <summary>输出错误日志。</summary>
        public void LogError(string m) { Console.WriteLine("[error] " + m); }
    }

    /// <summary>CfgTable/Tables 只依赖 Suite.Log，这里给个替身（真身由 BepInEx 提供）。</summary>
    public static class Suite
    {
        /// <summary>生成器使用的日志实例。</summary>
        public static StubLog Log;
    }
}
