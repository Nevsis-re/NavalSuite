using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace NaSLauncher
{
    /// <summary>一个待安装的第三方 BepInEx 插件。</summary>
    internal sealed class PluginCandidate
    {
        /// <summary>插件 dll 在解压目录里的完整路径。</summary>
        public string DllPath;
        /// <summary>要整体复制的目录；为空表示只复制 dll。</summary>
        public string RootDir;
        /// <summary>安装到 plugins 下的子目录名。</summary>
        public string Folder;
        /// <summary>插件名（dll 文件名）。</summary>
        public string Name;
        /// <summary>程序集版本。</summary>
        public string Version;
    }

    /// <summary>
    /// 第三方 BepInEx 插件安装器。
    /// 使用独立的子目录安装（BepInEx 会递归扫描 plugins），
    /// 不覆盖 NavalSuite / NaSFoundation / BepInEx 自身的文件，
    /// 升级前把旧目录备份到 BepInEx\NaSMods\_backup，并写 plugin.info 清单。
    /// </summary>
    internal static class PluginInstaller
    {
        private static readonly string[] CoreDlls = new string[]
        {
            "bepinex.dll", "bepinex.preloader.dll", "0harmony.dll", "monomod.dll",
            "monomod.runtime.detour.dll", "mono.cecil.dll", "mono.cecil.rocks.dll",
            "mono.cecil.pdb.dll", "mono.cecil.mdb.dll", "winhttp.dll", "doorstop.dll"
        };

        /// <summary>插件目录。</summary>
        internal static string PluginsDir(string gameDir)
        {
            return Path.Combine(gameDir, "BepInEx", "plugins");
        }

        /// <summary>是不是 NavalSuite / 框架自身的文件：一律拒绝被第三方包覆盖。</summary>
        internal static bool IsProtected(string name)
        {
            string n = name.ToLowerInvariant();
            if (n.EndsWith(".dll")) n = n.Substring(0, n.Length - 4);
            if (n.Equals("navalsuite") || n.Equals("nasfoundation") || n.StartsWith("nasapi")) return true;
            if (n.StartsWith("suilt.navalsuite")) return true;
            foreach (string c in CoreDlls)
            {
                string cn = c.EndsWith(".dll") ? c.Substring(0, c.Length - 4) : c;
                if (n.Equals(cn)) return true;
            }
            return false;
        }

        /// <summary>安装已经解压到临时目录里的第三方插件，返回是否安装了至少一个。</summary>
        internal static bool Install(string extractedDir, string gameDir, string sourceLabel, Action<string> log)
        {
            string plugins = PluginsDir(gameDir);
            if (!Directory.Exists(Path.Combine(gameDir, "BepInEx")))
            {
                log("BepInEx 还没装：先点「自动下载并安装 BepInEx」。");
                return false;
            }
            Directory.CreateDirectory(plugins);

            List<string> dlls = new List<string>(Directory.GetFiles(extractedDir, "*.dll", SearchOption.AllDirectories));
            dlls.Sort(StringComparer.OrdinalIgnoreCase);
            List<PluginCandidate> found = new List<PluginCandidate>();
            foreach (string d in dlls)
            {
                if (!LooksLikePlugin(d)) continue;
                found.Add(BuildCandidate(d, extractedDir));
            }
            if (found.Count == 0)
            {
                log("压缩包里没有 BepInEx 插件（没找到带 BepInPlugin 的 dll），未安装。");
                return false;
            }

            bool any = false;
            foreach (PluginCandidate c in found) any |= InstallOne(c, plugins, sourceLabel, log);
            Audit(gameDir, log);
            return any;
        }

        /// <summary>zip 里是否有以指定文件名结尾的条目（用于识别航空工坊／空包，避免白解压 1 GB）。</summary>
        internal static bool ZipHasFileEndingWith(string zipPath, string suffix)
        {
            try
            {
                using (ZipArchive archive = ZipFile.OpenRead(zipPath))
                {
                    foreach (ZipArchiveEntry entry in archive.Entries)
                    {
                        string n = entry.FullName.Replace('\\', '/');
                        if (n.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) return true;
                    }
                }
            }
            catch { }
            return false;
        }

        /// <summary>zip 里是否至少有一个 dll 条目。</summary>
        internal static bool ZipHasDll(string zipPath)
        {
            return ZipHasFileEndingWith(zipPath, ".dll");
        }

        /// <summary>安全解压：拒绝 ../ 越界条目，避免压缩包往临时目录外写文件。</summary>
        internal static void SafeExtract(string zipPath, string destDir)
        {
            Directory.CreateDirectory(destDir);
            string root = Path.GetFullPath(destDir + Path.DirectorySeparatorChar);
            using (ZipArchive archive = ZipFile.OpenRead(zipPath))
            {
                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    string name = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
                    if (name.Length == 0) continue;
                    string full = Path.GetFullPath(Path.Combine(destDir, name));
                    if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("压缩包包含越界路径，已拒绝安装：" + entry.FullName);
                    if (entry.Name.Length == 0)
                    {
                        Directory.CreateDirectory(full);
                        continue;
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(full));
                    entry.ExtractToFile(full, true);
                }
            }
        }

        /// <summary>检查 plugins 里的同名插件冲突（工坊要求 NavalArtCustomAircraft.dll 恰好一份）。</summary>
        internal static void Audit(string gameDir, Action<string> log)
        {
            string plugins = PluginsDir(gameDir);
            if (!Directory.Exists(plugins)) { log("插件目录不存在：" + plugins); return; }

            Dictionary<string, List<string>> map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (string f in Directory.GetFiles(plugins, "*.dll", SearchOption.AllDirectories))
            {
                string key = Path.GetFileName(f);
                if (!map.ContainsKey(key)) map[key] = new List<string>();
                map[key].Add(f);
            }

            int conflicts = 0;
            foreach (KeyValuePair<string, List<string>> kv in map)
            {
                if (kv.Value.Count < 2) continue;
                conflicts++;
                log("[冲突] " + kv.Key + " 有 " + kv.Value.Count + " 份，游戏可能只加载其中一份：");
                foreach (string p in kv.Value) log("        " + MakeRelative(plugins, p));
            }
            if (map.ContainsKey("NavalArtCustomAircraft.dll") && map["NavalArtCustomAircraft.dll"].Count > 1)
            {
                log("[航空工坊] 找到了多份 NavalArtCustomAircraft.dll：工坊会报「找到多份自定义飞机插件」并拒绝导出。");
                log("           只保留一份（推荐 BepInEx\\plugins\\NavalArtCustomAircraft\\ 下的那份），其余删除或改名 .disabled。");
            }
            if (conflicts == 0) log("插件目录检查：没有同名插件冲突。");
        }

        /// <summary>SHA256 十六进制大写。</summary>
        internal static string Sha256(string path)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream fs = File.OpenRead(path))
            {
                byte[] h = sha.ComputeHash(fs);
                StringBuilder sb = new StringBuilder(h.Length * 2);
                foreach (byte b in h) sb.Append(b.ToString("X2"));
                return sb.ToString();
            }
        }

        private static PluginCandidate BuildCandidate(string dllPath, string tempRoot)
        {
            PluginCandidate c = new PluginCandidate();
            c.DllPath = dllPath;
            c.Name = Path.GetFileNameWithoutExtension(dllPath);
            c.Version = "?";
            try
            {
                AssemblyName an = AssemblyName.GetAssemblyName(dllPath);
                if (an.Version != null) c.Version = an.Version.ToString();
            }
            catch { }

            string dir = Path.GetDirectoryName(dllPath);
            if (string.Equals(Path.GetFullPath(dir), Path.GetFullPath(tempRoot), StringComparison.OrdinalIgnoreCase))
            {
                c.RootDir = "";
                c.Folder = SafeName(c.Name);
            }
            else
            {
                c.RootDir = dir;
                c.Folder = SafeName(Path.GetFileName(dir));
            }
            return c;
        }

        private static bool InstallOne(PluginCandidate c, string plugins, string sourceLabel, Action<string> log)
        {
            if (IsProtected(c.Name))
            {
                log("[拒绝] " + c.Name + ".dll 是 NavalSuite / 框架 / BepInEx 自身的文件，第三方包不能覆盖它。");
                return false;
            }

            string flat = Path.Combine(plugins, c.Name + ".dll");
            if (File.Exists(flat) || File.Exists(flat + ".disabled"))
            {
                log("[跳过] plugins 根目录已有 " + c.Name + ".dll（平铺安装）。为避免出现两份，请先删除或改名后再安装子目录版本。");
                return false;
            }

            string target = Path.Combine(plugins, c.Folder);
            string targetDll = Path.Combine(target, Path.GetFileName(c.DllPath));
            if (File.Exists(targetDll))
            {
                if (Sha256(targetDll) == Sha256(c.DllPath))
                {
                    log("已安装同一版本：" + c.Name + " " + c.Version + "，跳过。");
                    return false;
                }
                string backup = BackupRoot(plugins, c.Folder);
                CopyTree(target, backup);
                Directory.Delete(target, true);
                log("旧版本已备份到 " + MakeRelative(plugins, backup) + "。");
            }

            if (c.RootDir.Length == 0)
            {
                Directory.CreateDirectory(target);
                File.Copy(c.DllPath, targetDll, true);
            }
            else
            {
                CopyTree(c.RootDir, target);
            }
            WriteInfo(target, c, sourceLabel);
            log("已安装插件：" + c.Name + " " + c.Version + " → BepInEx\\plugins\\" + c.Folder);
            return true;
        }

        private static void WriteInfo(string target, PluginCandidate c, string sourceLabel)
        {
            int files = Directory.GetFiles(target, "*", SearchOption.AllDirectories).Length;
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("id = " + c.Name);
            sb.AppendLine("name = " + c.Name);
            sb.AppendLine("version = " + c.Version);
            sb.AppendLine("author = ");
            sb.AppendLine("source = " + sourceLabel);
            sb.AppendLine("sha256 = " + Sha256(Path.Combine(target, Path.GetFileName(c.DllPath))));
            sb.AppendLine("files = " + files.ToString());
            sb.AppendLine("installed = " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("# 由 NaSLauncher 第三方插件安装器写入：删除本目录即卸载。");
            File.WriteAllText(Path.Combine(target, "plugin.info"), sb.ToString(), new UTF8Encoding(true));
        }

        private static string BackupRoot(string plugins, string folder)
        {
            string root = Path.Combine(plugins, "..", "NaSMods", "_backup", "plugins",
                DateTime.Now.ToString("yyyyMMdd-HHmmss"), folder);
            root = Path.GetFullPath(root);
            Directory.CreateDirectory(root);
            return root;
        }

        private static bool LooksLikePlugin(string dllPath)
        {
            try
            {
                byte[] bytes = File.ReadAllBytes(dllPath);
                string s = Encoding.ASCII.GetString(bytes);
                return s.IndexOf("BepInPlugin", StringComparison.Ordinal) >= 0
                    && s.IndexOf("BepInEx", StringComparison.Ordinal) >= 0;
            }
            catch { return false; }
        }

        private static string SafeName(string name)
        {
            StringBuilder sb = new StringBuilder();
            char[] bad = Path.GetInvalidFileNameChars();
            foreach (char ch in name)
            {
                bool ok = true;
                foreach (char b in bad) if (ch == b) { ok = false; break; }
                sb.Append(ok ? ch : '_');
            }
            string s = sb.ToString().Trim();
            if (s.Length == 0) s = "plugin";
            return s;
        }

        private static string MakeRelative(string root, string path)
        {
            string r = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string p = Path.GetFullPath(path);
            return p.StartsWith(r, StringComparison.OrdinalIgnoreCase) ? p.Substring(r.Length) : p;
        }

        private static void CopyTree(string src, string dst)
        {
            Directory.CreateDirectory(dst);
            foreach (string f in Directory.GetFiles(src))
            {
                string n = Path.GetFileName(f);
                if (n.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase)) continue;
                File.Copy(f, Path.Combine(dst, n), true);
            }
            foreach (string d in Directory.GetDirectories(src))
                CopyTree(d, Path.Combine(dst, Path.GetFileName(d)));
        }

        /// <summary>递归列出 plugins 下的插件 dll（含子目录）。includeDisabled=true 时连 .disabled 一起列出。</summary>
        internal static List<string> ListPluginDlls(string gameDir, bool includeDisabled)
        {
            List<string> list = new List<string>();
            string plugins = PluginsDir(gameDir);
            if (!Directory.Exists(plugins)) return list;
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string f in Directory.GetFiles(plugins, "*.dll", SearchOption.AllDirectories))
                if (seen.Add(f)) list.Add(f);
            if (includeDisabled)
            {
                foreach (string f in Directory.GetFiles(plugins, "*.dll.disabled", SearchOption.AllDirectories))
                    if (seen.Add(f)) list.Add(f);
            }
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list;
        }
    }
}
