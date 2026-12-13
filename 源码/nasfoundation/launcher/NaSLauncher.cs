using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace NaSLauncher
{
    /// <summary>启动器配置。</summary>
    internal sealed class LauncherConfig
    {
        /// <summary>游戏目录。</summary>
        public string GameDir = "";
        /// <summary>创意工坊 AppID。</summary>
        public string WorkshopAppId = "842780";
        /// <summary>BepInEx 下载地址。</summary>
        public string BepInExUrl = "https://github.com/BepInEx/BepInEx/releases/download/v5.4.23.6/BepInEx_win_x64_5.4.23.6.zip";

        /// <summary>读取 ini 配置，缺省字段保留默认值。</summary>
        public static LauncherConfig Load(string path)
        {
            LauncherConfig cfg = new LauncherConfig();
            try
            {
                if (File.Exists(path))
                {
                    foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
                    {
                        string t = line.Trim();
                        if (t.Length == 0 || t.StartsWith("#") || t.StartsWith(";")) continue;
                        int eq = t.IndexOf('=');
                        if (eq <= 0) continue;
                        string k = t.Substring(0, eq).Trim();
                        string v = t.Substring(eq + 1).Trim();
                        if (k.Equals("GameDir", StringComparison.OrdinalIgnoreCase)) cfg.GameDir = v;
                        else if (k.Equals("WorkshopAppId", StringComparison.OrdinalIgnoreCase)) cfg.WorkshopAppId = v;
                        else if (k.Equals("BepInExUrl", StringComparison.OrdinalIgnoreCase)) cfg.BepInExUrl = v;
                    }
                }
            }
            catch { }
            return cfg;
        }

        /// <summary>保存配置到 ini。</summary>
        public void Save(string path)
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# NaSLauncher 配置");
                sb.AppendLine("GameDir = " + GameDir);
                sb.AppendLine("WorkshopAppId = " + WorkshopAppId);
                sb.AppendLine("BepInExUrl = " + BepInExUrl);
                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
            }
            catch { }
        }
    }

    /// <summary>启动器 mod 列表行。</summary>
    internal sealed class ModRow
    {
        /// <summary>NASMOD 或 PLUGIN。</summary>
        public string Kind;      // "NASMOD" 或 "PLUGIN"
        /// <summary>文件夹名或 dll 文件名。</summary>
        public string DirName;   // 文件夹名或 dll 文件名
        /// <summary>mod ID。</summary>
        public string Id;
        /// <summary>显示名称。</summary>
        public string Name;
        /// <summary>版本号。</summary>
        public string Version;
        /// <summary>作者。</summary>
        public string Author;
        /// <summary>是否启用。</summary>
        public bool Enabled;
        /// <summary>来源说明。</summary>
        public string Source;
    }

    /// <summary>开发引用库条目。</summary>
    internal sealed class DevLib
    {
        /// <summary>库名称。</summary>
        public string Name;
        /// <summary>分类。</summary>
        public string Category;
        /// <summary>是否推荐。</summary>
        public bool Recommended;
        /// <summary>相对安装路径。</summary>
        public string RelPath;
        /// <summary>来源说明。</summary>
        public string Source;
        /// <summary>文件大小。</summary>
        public long Size;
        /// <summary>版本号。</summary>
        public string Version;
        /// <summary>是否可下载。</summary>
        public bool Available;
        /// <summary>是否已安装。</summary>
        public bool Installed;
    }
    /// <summary>启动器主窗口。</summary>
    internal sealed class MainForm : Form
    {
        // 启动器版本：命名规则与插件/mod 相同 —— V<版本号>-<作者>(<该作者第几次修改>)。
        // 启动器独立计数，与 NaSFoundation 框架版本、各 mod 版本互不牵连。
        /// <summary>启动器版本号。</summary>
        internal const string LauncherVersion = "V1.0-nevsis(11)";

        private readonly string _exeDir;
        private readonly string _configPath;
        private LauncherConfig _cfg;

        private TextBox _gameBox;
        private TabControl _tabs;
        private ListView _modList;
        private ListView _gameModList;
        private ListView _workshopList;
        private TextBox _log;
        private Label _status;
        private Label _bepLabel;
        private Label _acsLabel;
        private TextBox _appIdBox;
        private TextBox _urlBox;
        private ListView _devList;
        private Label _devStatus;
        private readonly List<DevLib> _devLibs = new List<DevLib>();

        /// <summary>初始化窗口、配置与界面。</summary>
        public MainForm()
        {
            AppDomain.CurrentDomain.AssemblyResolve += ResolveCecil;
            _exeDir = Path.GetDirectoryName(Application.ExecutablePath);
            _configPath = Path.Combine(_exeDir, "NaSLauncher.ini");
            _cfg = LauncherConfig.Load(_configPath);
            if (_cfg.GameDir.Length == 0) _cfg.GameDir = DetectGameDir();

            Text = "NaS 启动器 " + LauncherVersion + " · NaSFoundation";
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(760, 560);
            Size = new Size(980, 700);
            Font = new Font("Microsoft YaHei UI", 9f);

            BuildUi();
            RefreshAll();
        }

        // ---------------- 界面 ----------------
        private void BuildUi()
        {
            Panel top = new Panel();
            top.Dock = DockStyle.Top;
            top.Height = 38;
            top.Padding = new Padding(8, 6, 8, 4);
            Controls.Add(top);

            Label l = new Label();
            l.Text = "游戏目录";
            l.Width = 60;
            l.Dock = DockStyle.Left;
            l.TextAlign = ContentAlignment.MiddleLeft;
            top.Controls.Add(l);

            Button browse = new Button();
            browse.Text = "浏览…";
            browse.Width = 70;
            browse.Dock = DockStyle.Right;
            browse.Click += delegate { BrowseGameDir(); };
            top.Controls.Add(browse);

            Button open = new Button();
            open.Text = "打开目录";
            open.Width = 80;
            open.Dock = DockStyle.Right;
            open.Click += delegate
            {
                if (Directory.Exists(_cfg.GameDir)) Process.Start("explorer.exe", _cfg.GameDir);
            };
            top.Controls.Add(open);

            _gameBox = new TextBox();
            _gameBox.Dock = DockStyle.Fill;
            _gameBox.ReadOnly = true;
            _gameBox.Text = _cfg.GameDir;
            top.Controls.Add(_gameBox);

            _status = new Label();
            _status.Dock = DockStyle.Bottom;
            _status.Height = 22;
            _status.TextAlign = ContentAlignment.MiddleLeft;
            _status.Padding = new Padding(8, 0, 0, 0);
            Controls.Add(_status);

            _log = new TextBox();
            _log.Dock = DockStyle.Bottom;
            _log.Height = 130;
            _log.Multiline = true;
            _log.ScrollBars = ScrollBars.Vertical;
            _log.ReadOnly = true;
            _log.BackColor = Color.White;
            Controls.Add(_log);

            _tabs = new TabControl();
            _tabs.Dock = DockStyle.Fill;
            Controls.Add(_tabs);
            _tabs.BringToFront();

            BuildModsTab();
            BuildGameModsTab();
            BuildWorkshopTab();
            BuildDevLibsTab();
            BuildToolsTab();
            BuildExternalToolsTab();
            BuildEngineTab();
            _tabs.TabPages.Add(ReShadeTab.Build(delegate { return _cfg.GameDir; }, delegate (string m) { Log(m); }));
            _tabs.TabPages.Add(CspTab.Build(delegate { return _cfg.GameDir; }, delegate (string m) { Log(m); }));
            BuildAboutTab();
        }

        private ListView NewListView()
        {
            ListView lv = new ListView();
            lv.Dock = DockStyle.Fill;
            lv.View = View.Details;
            lv.FullRowSelect = true;
            lv.GridLines = true;
            lv.MultiSelect = false;
            lv.HideSelection = false;
            return lv;
        }

        private Panel NewButtonBar()
        {
            Panel p = new Panel();
            p.Dock = DockStyle.Bottom;
            p.Height = 78;
            p.Padding = new Padding(8);
            return p;
        }

        private Button AddButton(Panel bar, string text, EventHandler onClick, int x, int y, int w)
        {
            Button b = new Button();
            b.Text = text;
            b.SetBounds(x, y, w, 28);
            b.Click += onClick;
            bar.Controls.Add(b);
            return b;
        }

        private void BuildModsTab()
        {
            TabPage page = new TabPage("Mod / 插件");
            _tabs.TabPages.Add(page);

            _modList = NewListView();
            _modList.Columns.Add("类型", 60);
            _modList.Columns.Add("名称", 240);
            _modList.Columns.Add("ID", 180);
            _modList.Columns.Add("版本", 90);
            _modList.Columns.Add("状态", 70);
            _modList.Columns.Add("作者", 80);
            _modList.Columns.Add("位置", 300);
            page.Controls.Add(_modList);

            Panel bar = NewButtonBar();
            page.Controls.Add(bar);

            AddButton(bar, "刷新列表", delegate { RefreshAll(); }, 8, 6, 90);
            AddButton(bar, "启用 / 禁用", delegate { ToggleSelectedMod(); }, 104, 6, 100);
            AddButton(bar, "安装 ZIP…", delegate { InstallZip(); }, 210, 6, 100);
            AddButton(bar, "卸载所选", delegate { UninstallSelectedMod(); }, 316, 6, 90);
            AddButton(bar, "打开 NaSMods", delegate { OpenFolder("BepInEx\\NaSMods"); }, 412, 6, 110);
            AddButton(bar, "打开 plugins", delegate { OpenFolder("BepInEx\\plugins"); }, 528, 6, 110);
            AddButton(bar, "检查插件冲突", delegate { CheckPluginConflicts(); }, 644, 6, 110);

            Label tip = new Label();
            tip.SetBounds(8, 42, 900, 30);
            tip.Text = "NaSMods 里的 mod 用自身的 mod.info 启停；plugins 里的 BepInEx 插件（含子目录）用改扩展名（.dll ↔ .dll.disabled）启停。"
                + "第三方插件会装进各自的子目录并写 plugin.info，不覆盖 NavalSuite。";
            tip.ForeColor = Color.DimGray;
            bar.Controls.Add(tip);
        }

        private void BuildGameModsTab()
        {
            TabPage page = new TabPage("游戏 Mod 校验");
            _tabs.TabPages.Add(page);

            _gameModList = NewListView();
            _gameModList.Columns.Add("文件夹", 220);
            _gameModList.Columns.Add(".namod 文件", 240);
            _gameModList.Columns.Add("大小", 90);
            _gameModList.Columns.Add("状态", 240);
            page.Controls.Add(_gameModList);

            Panel bar = NewButtonBar();
            page.Controls.Add(bar);
            AddButton(bar, "检查文件夹名", delegate { ScanGameMods(); }, 8, 6, 110);
            AddButton(bar, "自动修复名称", delegate { FixGameModFolders(); }, 124, 6, 110);
            AddButton(bar, "打开 Mods 目录", delegate { OpenFolder("NavalArt_Data\\Mods"); }, 240, 6, 120);
            AddButton(bar, "打开 ModTool", delegate { OpenModTool(); }, 366, 6, 110);

            Label tip = new Label();
            tip.SetBounds(8, 42, 900, 30);
            tip.Text = "游戏只认「文件夹名 = .namod 文件名」的 mod；名字对不上会在加载里找不到。这里可以一键检查并按 .namod 名字修正文件夹。";
            tip.ForeColor = Color.DimGray;
            bar.Controls.Add(tip);
        }

        private void BuildWorkshopTab()
        {
            TabPage page = new TabPage("创意工坊");
            _tabs.TabPages.Add(page);

            Panel top = new Panel();
            top.Dock = DockStyle.Top;
            top.Height = 38;
            page.Controls.Add(top);
            Label l = new Label();
            l.Text = "NavalArt 的 Steam AppID";
            l.SetBounds(8, 10, 150, 20);
            top.Controls.Add(l);
            _appIdBox = new TextBox();
            _appIdBox.SetBounds(160, 8, 100, 22);
            _appIdBox.Text = _cfg.WorkshopAppId;
            top.Controls.Add(_appIdBox);
            Button save = new Button();
            save.Text = "保存";
            save.SetBounds(268, 6, 60, 26);
            save.Click += delegate { _cfg.WorkshopAppId = _appIdBox.Text.Trim(); SaveCfg(); Log("已保存 AppID：" + _cfg.WorkshopAppId); };
            top.Controls.Add(save);
            Button openPage = new Button();
            openPage.Text = "在浏览器打开工坊";
            openPage.SetBounds(338, 6, 130, 26);
            openPage.Click += delegate { OpenWorkshopPage(); };
            top.Controls.Add(openPage);
            Button scan = new Button();
            scan.Text = "扫描本地工坊内容";
            scan.SetBounds(478, 6, 140, 26);
            scan.Click += delegate { ScanWorkshop(); };
            top.Controls.Add(scan);
            Label url = new Label();
            url.Text = "https://steamcommunity.com/app/842780/workshop/";
            url.SetBounds(8, 40, 620, 20);
            url.ForeColor = Color.DimGray;
            top.Controls.Add(url);
            top.Height = 62;

            _workshopList = NewListView();
            _workshopList.Columns.Add("工坊 ID", 120);
            _workshopList.Columns.Add("标题 / 路径", 420);
            _workshopList.Columns.Add(".namod", 240);
            _workshopList.Columns.Add("大小", 90);
            page.Controls.Add(_workshopList);

            Label tip = new Label();
            tip.Dock = DockStyle.Bottom;
            tip.Height = 46;
            tip.Text = "NavalArt 的工坊固定地址：https://steamcommunity.com/app/842780/workshop/ 。本地工坊内容通过 Steam 注册表（HKCU\\Software\\Valve\\Steam 的 SteamPath）+ libraryfolders.vdf 找到 steamapps\\workshop\\content\\842780，没有缓存时只提示，不影响本地 mod 加载。";
            tip.ForeColor = Color.DimGray;
            page.Controls.Add(tip);
        }

        private void BuildToolsTab()
        {
            TabPage page = new TabPage("工具 / 设置");
            _tabs.TabPages.Add(page);

            _bepLabel = new Label();
            _bepLabel.SetBounds(12, 12, 900, 22);
            page.Controls.Add(_bepLabel);

            _acsLabel = new Label();
            _acsLabel.SetBounds(12, 36, 900, 22);
            page.Controls.Add(_acsLabel);

            Label urlLabel = new Label();
            urlLabel.Text = "BepInEx 下载地址";
            urlLabel.SetBounds(12, 70, 120, 20);
            page.Controls.Add(urlLabel);
            _urlBox = new TextBox();
            _urlBox.SetBounds(136, 68, 600, 22);
            _urlBox.Text = _cfg.BepInExUrl;
            page.Controls.Add(_urlBox);

            Button dl = new Button();
            dl.Text = "自动下载并安装 BepInEx";
            dl.SetBounds(136, 98, 180, 28);
            dl.Click += delegate { DownloadBepInEx(); };
            page.Controls.Add(dl);

            Button saveUrl = new Button();
            saveUrl.Text = "保存地址";
            saveUrl.SetBounds(744, 66, 80, 26);
            saveUrl.Click += delegate { _cfg.BepInExUrl = _urlBox.Text.Trim(); SaveCfg(); Log("已保存下载地址。"); };
            page.Controls.Add(saveUrl);

            Button btns;
            btns = new Button();
            btns.Text = "启动游戏";
            btns.SetBounds(12, 150, 120, 28);
            btns.Click += delegate { LaunchGame(); };
            page.Controls.Add(btns);

            btns = new Button();
            btns.Text = "打开 BepInEx 日志";
            btns.SetBounds(140, 150, 150, 28);
            btns.Click += delegate { OpenFileInFolder("BepInEx\\LogOutput.log"); };
            page.Controls.Add(btns);

            btns = new Button();
            btns.Text = "打开插件配置目录";
            btns.SetBounds(298, 150, 150, 28);
            btns.Click += delegate { OpenFolder("BepInEx\\config"); };
            page.Controls.Add(btns);

            btns = new Button();
            btns.Text = "打开 NaSFoundation 配置";
            btns.SetBounds(456, 150, 170, 28);
            btns.Click += delegate { OpenFolder("BepInEx\\config\\NaSFoundation"); };
            page.Controls.Add(btns);

            btns = new Button();
            btns.Text = "打开 BepInEx 目录";
            btns.SetBounds(634, 150, 140, 28);
            btns.Click += delegate { OpenFolder("BepInEx"); };
            page.Controls.Add(btns);

            btns = new Button();
            btns.Text = "校验游戏程序集";
            btns.SetBounds(12, 186, 140, 28);
            btns.Click += delegate { CheckGameAssembly(true); };
            page.Controls.Add(btns);

            btns = new Button();
            btns.Text = "从备份恢复原版程序集";
            btns.SetBounds(160, 186, 180, 28);
            btns.Click += delegate { RestoreGameAssembly(); };
            page.Controls.Add(btns);

            btns = new Button();
            btns.Text = "打开游戏 ModTool 目录";
            btns.SetBounds(348, 186, 180, 28);
            btns.Click += delegate { OpenModTool(); };
            page.Controls.Add(btns);

            Label tip = new Label();
            tip.SetBounds(12, 226, 920, 90);
            tip.Text = "说明：NaSFoundation 用运行时补丁（Harmony）修改游戏行为，不需要替换 Assembly-CSharp.dll；" +
                       "游戏程序集应保持原版。这里可以核对大小/哈希，发现被替换时可从备份还原。" +
                       "自动下载在无网络或地址失效时会失败（本机常见），离线安装请手动把 BepInEx 解压到游戏目录。";
            tip.ForeColor = Color.DimGray;
            page.Controls.Add(tip);
        }

        // ---------------- 外部工具（IDE / AI / 建模 / 反编译 / Git） ----------------
        private ListView _toolList;
        private readonly List<ToolRow> _toolRows = new List<ToolRow>();
        private readonly Dictionary<string, string> _toolOverrides = new Dictionary<string, string>();

        private sealed class ToolRow
        {
            /// <summary>工具标识。</summary>
            public string Key;
            /// <summary>工具名称。</summary>
            public string Name;
            /// <summary>可执行文件路径或网址。</summary>
            public string Path;
            /// <summary>用途说明。</summary>
            public string Use;
            /// <summary>exe 或 url。</summary>
            public string Kind;   // exe / url
            /// <summary>启动参数。</summary>
            public string Args;
        }

        private void BuildExternalToolsTab()
        {
            TabPage page = new TabPage("外部工具");
            _tabs.TabPages.Add(page);

            Panel bar = NewButtonBar();
            page.Controls.Add(bar);

            _toolList = NewListView();
            _toolList.Columns.Add("工具", 150);
            _toolList.Columns.Add("状态", 80);
            _toolList.Columns.Add("用途", 210);
            _toolList.Columns.Add("路径 / 地址", 460);
            page.Controls.Add(_toolList);
            _toolList.BringToFront();

            AddButton(bar, "重新检测", delegate { ScanTools(); }, 8, 6, 90);
            AddButton(bar, "打开所选", delegate { OpenSelectedTool(); }, 104, 6, 90);
            AddButton(bar, "指定路径…", delegate { BrowseToolPath(); }, 200, 6, 100);
            AddButton(bar, "写入游戏 tools.txt", delegate { WriteToolsConfig(true); }, 306, 6, 150);
            AddButton(bar, "配置表编辑器", delegate { OpenConfigEditor(); }, 462, 6, 120);
            AddButton(bar, "导出目录", delegate { OpenFolder("BepInEx\\config\\NavalSuite\\export"); }, 588, 6, 90);
            AddButton(bar, "打开启动器目录", delegate { Process.Start("explorer.exe", _exeDir); }, 684, 6, 130);
        }

        private string ToolsOverridePath()
        {
            return Path.Combine(_exeDir, "NaSLauncher.tools.ini");
        }

        private void LoadToolOverrides()
        {
            _toolOverrides.Clear();
            try
            {
                string p = ToolsOverridePath();
                if (!File.Exists(p)) return;
                foreach (string line in File.ReadAllLines(p, Encoding.UTF8))
                {
                    string t = line.Trim();
                    if (t.Length == 0 || t.StartsWith("#")) continue;
                    int eq = t.IndexOf('=');
                    if (eq <= 0) continue;
                    _toolOverrides[t.Substring(0, eq).Trim()] = t.Substring(eq + 1).Trim();
                }
            }
            catch { }
        }

        private void SaveToolOverrides()
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# NaS 启动器 外部工具路径（由启动器写入，可手工改）");
                foreach (KeyValuePair<string, string> kv in _toolOverrides)
                {
                    if (string.IsNullOrEmpty(kv.Value)) continue;
                    sb.AppendLine(kv.Key + " = " + kv.Value);
                }
                File.WriteAllText(ToolsOverridePath(), sb.ToString(), new UTF8Encoding(true));
            }
            catch (Exception ex) { Log("保存工具路径失败：" + ex.Message); }
        }

        private string Override(string key)
        {
            string v;
            return _toolOverrides.TryGetValue(key, out v) ? v : "";
        }

        private static string FindUnder(string root, string pattern)
        {
            try
            {
                if (!Directory.Exists(root)) return "";
                string[] hits = Directory.GetFiles(root, pattern, SearchOption.AllDirectories);
                if (hits.Length == 0) return "";
                Array.Sort(hits, StringComparer.OrdinalIgnoreCase);
                return hits[hits.Length - 1];
            }
            catch { return ""; }
        }

        private static string FindInPath(string exe)
        {
            try
            {
                string path = Environment.GetEnvironmentVariable("PATH") ?? "";
                foreach (string dir in path.Split(';'))
                {
                    if (dir.Trim().Length == 0) continue;
                    string p = Path.Combine(dir.Trim(), exe);
                    if (File.Exists(p)) return p;
                }
            }
            catch { }
            return "";
        }

        private static string Pf()
        {
            return Environment.GetEnvironmentVariable("ProgramFiles") ?? "C:\\Program Files";
        }

        private static string Pf86()
        {
            return Environment.GetEnvironmentVariable("ProgramFiles(x86)") ?? "C:\\Program Files (x86)";
        }

        private static string LocalApp()
        {
            return Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? "";
        }

        // ================= 注册表查询（Everything 用的那几套）=================
        // 1) App Paths：装过且注册了启动路径的程序，直接拿 exe
        // 2) Uninstall：按 DisplayName 关键字找 InstallLocation / DisplayIcon
        // 3) 文件关联：HKCR\.ext → ProgID → shell\open\command
        // 4) Steam：HKCU\Software\Valve\Steam\SteamPath

        private static string RegRead(RegistryHive hive, RegistryView view, string path, string name)
        {
            try
            {
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view))
                using (RegistryKey k = baseKey.OpenSubKey(path))
                {
                    if (k == null) return "";
                    object v = (name == null) ? k.GetValue("") : k.GetValue(name);
                    return v == null ? "" : v.ToString().Trim();
                }
            }
            catch { return ""; }
        }

        /// <summary>把注册表里的 exe 路径洗干净："C:\x\a.exe,0" / "C:\x\a.exe" --flag 都能取到 exe。</summary>
        private static string CleanExe(string s)
        {
            if (s == null) return "";
            s = s.Trim();
            if (s.Length == 0) return "";
            if (s[0] == '"')
            {
                int e = s.IndexOf('"', 1);
                if (e > 1) return s.Substring(1, e - 1).Trim();
            }
            int comma = s.IndexOf(',');
            if (comma > 3) s = s.Substring(0, comma);
            int exe = s.ToLowerInvariant().IndexOf(".exe", StringComparison.Ordinal);
            if (exe > 0) return s.Substring(0, exe + 4).Trim();
            return s.Trim();
        }

        private static string RegAppPath(string exeName)
        {
            string[] subs =
            {
                "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\App Paths\\" + exeName,
                "SOFTWARE\\WOW6432Node\\Microsoft\\Windows\\CurrentVersion\\App Paths\\" + exeName
            };
            RegistryHive[] hives = { RegistryHive.CurrentUser, RegistryHive.LocalMachine };
            RegistryView[] views = { RegistryView.Registry64, RegistryView.Registry32 };
            foreach (RegistryHive hive in hives)
                foreach (RegistryView view in views)
                    foreach (string sub in subs)
                    {
                        string v = CleanExe(RegRead(hive, view, sub, ""));
                        if (v.Length == 0) v = CleanExe(RegRead(hive, view, sub, "Path"));
                        if (v.Length > 0 && File.Exists(v)) return v;
                    }
            return "";
        }

        /// <summary>浅层找文件（最多 depth 层），避免在 Program Files 里全盘递归卡住。</summary>
        private static string FindShallow(string root, string pattern, int depth)
        {
            try
            {
                if (root.Length == 0 || !Directory.Exists(root)) return "";
                string[] here = Directory.GetFiles(root, pattern, SearchOption.TopDirectoryOnly);
                if (here.Length > 0)
                {
                    Array.Sort(here, StringComparer.OrdinalIgnoreCase);
                    return here[here.Length - 1];
                }
                if (depth <= 0) return "";
                foreach (string dir in Directory.GetDirectories(root))
                {
                    string hit = FindShallow(dir, pattern, depth - 1);
                    if (hit.Length > 0) return hit;
                }
            }
            catch { }
            return "";
        }

        private static string RegUninstallExe(string keyword, string exeName)
        {
            string[] roots =
            {
                "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall",
                "SOFTWARE\\WOW6432Node\\Microsoft\\Windows\\CurrentVersion\\Uninstall"
            };
            RegistryHive[] hives = { RegistryHive.LocalMachine, RegistryHive.CurrentUser };
            RegistryView[] views = { RegistryView.Registry64, RegistryView.Registry32 };
            foreach (RegistryHive hive in hives)
                foreach (RegistryView view in views)
                    foreach (string root in roots)
                    {
                        try
                        {
                            using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view))
                            using (RegistryKey k = baseKey.OpenSubKey(root))
                            {
                                if (k == null) continue;
                                foreach (string sub in k.GetSubKeyNames())
                                {
                                    using (RegistryKey e = k.OpenSubKey(sub))
                                    {
                                        if (e == null) continue;
                                        object dn = e.GetValue("DisplayName");
                                        string name = dn == null ? "" : dn.ToString();
                                        if (name.Length == 0) continue;
                                        if (name.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) < 0) continue;

                                        object locObj = e.GetValue("InstallLocation");
                                        string loc = locObj == null ? "" : locObj.ToString().Trim().Trim('"');
                                        if (loc.Length > 0)
                                        {
                                            string hit = FindShallow(loc, exeName, 3);
                                            if (hit.Length > 0) return hit;
                                        }
                                        string icon = CleanExe(e.GetValue("DisplayIcon") == null ? "" : e.GetValue("DisplayIcon").ToString());
                                        if (icon.Length > 0 && File.Exists(icon)) return icon;
                                    }
                                }
                            }
                        }
                        catch { }
                    }
            return "";
        }

        private static string RegAssocExe(string ext)
        {
            string progid = RegRead(RegistryHive.ClassesRoot, RegistryView.Default, ext, "");
            if (progid.Length == 0)
                progid = RegRead(RegistryHive.CurrentUser, RegistryView.Default, "Software\\Classes\\" + ext, "");
            if (progid.Length == 0) return "";
            if (progid.IndexOf('\\') >= 0 || progid.IndexOf('.') < 0) return "";   // 不是 ProgID 就是别的写法
            string cmd = RegRead(RegistryHive.ClassesRoot, RegistryView.Default, progid + "\\shell\\open\\command", "");
            string exe = CleanExe(cmd);
            return (exe.Length > 0 && File.Exists(exe)) ? exe : "";
        }

        private static string RegSteamPath()
        {
            string p = RegRead(RegistryHive.CurrentUser, RegistryView.Default, "Software\\Valve\\Steam", "SteamPath");
            if (p.Length == 0)
                p = RegRead(RegistryHive.LocalMachine, RegistryView.Registry32, "SOFTWARE\\Valve\\Steam", "InstallPath");
            if (p.Length == 0)
                p = RegRead(RegistryHive.LocalMachine, RegistryView.Registry64, "SOFTWARE\\Valve\\Steam", "InstallPath");
            return p.Replace('/', '\\').TrimEnd('\\');
        }

        private static string RegSdkVsPath()
        {
            // vswhere 是 VS Installer 自己写入的工具，路径固定，不需要注册表
            string vswhere = Pf86() + "\\Microsoft Visual Studio\\Installer\\vswhere.exe";
            if (!File.Exists(vswhere)) return "";
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(vswhere, "-latest -property installationPath -nologo");
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                psi.CreateNoWindow = true;
                using (Process p = Process.Start(psi))
                {
                    string outp = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(4000);
                    outp = (outp ?? "").Trim();
                    if (outp.Length > 0 && Directory.Exists(outp))
                    {
                        string devenv = Path.Combine(outp, "Common7\\IDE\\devenv.exe");
                        if (File.Exists(devenv)) return devenv;
                    }
                }
            }
            catch { }
            return "";
        }

        private string DetectVisualStudio()
        {
            string o = Override("vs");
            if (o.Length > 0) return o;
            string p = RegAppPath("devenv.exe");
            if (p.Length > 0) return p;
            p = RegSdkVsPath();
            if (p.Length > 0) return p;
            p = RegUninstallExe("Visual Studio", "devenv.exe");
            if (p.Length > 0) return p;
            return FindUnder(Pf86() + "\\Microsoft Visual Studio", "devenv.exe") != ""
                ? FindUnder(Pf86() + "\\Microsoft Visual Studio", "devenv.exe")
                : FindUnder(Pf() + "\\Microsoft Visual Studio", "devenv.exe");
        }

        private string DetectVSCode()
        {
            string o = Override("vscode");
            if (o.Length > 0) return o;
            string p = RegAppPath("Code.exe");
            if (p.Length > 0) return p;
            p = RegUninstallExe("Visual Studio Code", "Code.exe");
            if (p.Length > 0) return p;
            p = RegUninstallExe("VS Code", "Code.exe");
            if (p.Length > 0) return p;
            string[] c =
            {
                LocalApp() + "\\Programs\\Microsoft VS Code\\Code.exe",
                Pf() + "\\Microsoft VS Code\\Code.exe"
            };
            foreach (string q in c) if (q.Length > 0 && File.Exists(q)) return q;
            return FindInPath("code.cmd");
        }

        private string DetectDsh()
        {
            string o = Override("dsh");
            if (o.Length > 0) return o;
            string[] c = { Override("dsh"), Override("harness"), Path.Combine(_exeDir, "DeepseekHarness") };
            foreach (string p in c) if (Directory.Exists(p)) return p;
            string reg = RegUninstallExe("DeepSeek Harness", "*.exe");
            if (reg.Length > 0) return Path.GetDirectoryName(reg);
            return "";
        }

        private string DetectCopilot()
        {
            string dir = Environment.GetEnvironmentVariable("USERPROFILE") + "\\.vscode\\extensions";
            try
            {
                if (Directory.Exists(dir))
                {
                    string[] hits = Directory.GetDirectories(dir, "github.copilot*");
                    if (hits.Length > 0) return hits[0];
                }
            }
            catch { }
            return "";
        }

        private string DetectBlender()
        {
            string o = Override("blender");
            if (o.Length > 0) return o;
            string p = RegAppPath("blender.exe");
            if (p.Length > 0) return p;
            p = RegUninstallExe("Blender", "blender.exe");
            if (p.Length > 0) return p;
            p = RegAssocExe(".blend");
            if (p.Length > 0) return p;
            string[] roots =
            {
                Pf() + "\\Blender Foundation", LocalApp() + "\\Programs\\Blender Foundation",
                Path.Combine(_exeDir, "Blender")
            };
            foreach (string r in roots)
            {
                string hit = FindUnder(r, "blender.exe");
                if (hit.Length > 0) return hit;
            }
            return FindInPath("blender.exe");
        }

        private static string FirstNonEmpty(params string[] items)
        {
            foreach (string s in items) if (s != null && s.Length > 0) return s;
            return "";
        }

        private static string UserProfile()
        {
            return Environment.GetEnvironmentVariable("USERPROFILE") ?? "";
        }

        private static string RoamingApp()
        {
            return Environment.GetEnvironmentVariable("APPDATA") ?? "";
        }

        /// <summary>npm 全局安装的命令行工具（codex / claude 常见落点）。</summary>
        private static string NpmGlobal(string cmd)
        {
            string[] dirs =
            {
                RoamingApp() + "\\npm\\" + cmd,
                RoamingApp() + "\\npm\\" + cmd + ".cmd",
                LocalApp() + "\\Programs\\" + cmd + "\\" + cmd + ".exe",
                UserProfile() + "\\.local\\bin\\" + cmd + ".exe",
                UserProfile() + "\\.local\\bin\\" + cmd + ".cmd"
            };
            foreach (string d in dirs) if (d.Length > 0 && File.Exists(d)) return d;
            return "";
        }

        private void AddTool(string key, string name, string use, string path, string kind, string args)
        {
            ToolRow r = new ToolRow();
            r.Key = key;
            r.Name = name;
            r.Use = use;
            r.Path = path ?? "";
            r.Kind = kind;
            r.Args = args ?? "";
            _toolRows.Add(r);
        }

        private void ScanTools()
        {
            if (_toolList == null) return;
            LoadToolOverrides();
            _toolRows.Clear();

            AddTool("vs", "Visual Studio", "写 C# 插件 / 调试", DetectVisualStudio(), "exe", "");
            AddTool("vscode", "VS Code", "写 C# / Python / JSON", DetectVSCode(), "exe", "");
            AddTool("dsh", "DeepSeek Harness", "AI 助手（本会话所在工具）", DetectDsh(), "dir", "");
            AddTool("codex", "Codex CLI", "AI 写代码（命令行）",
                FirstNonEmpty(Override("codex"), RegAppPath("codex.exe"), RegAppPath("codex.cmd"), NpmGlobal("codex"), FindInPath("codex.cmd"), FindInPath("codex.exe")), "exe", "");
            AddTool("claude", "Claude Code", "AI 写代码（命令行）",
                FirstNonEmpty(Override("claude"), RegAppPath("claude.exe"), RegAppPath("claude.cmd"), NpmGlobal("claude"), FindInPath("claude.cmd"), FindInPath("claude.exe")), "exe", "");
            AddTool("copilot", "GitHub Copilot", "VS Code 里的 AI 补全", DetectCopilot(), "dir", "");
            AddTool("github", "GitHub", "仓库 / 议题 / 工坊页", "https://github.com", "url", "");
            AddTool("git", "Git", "版本管理",
                FirstNonEmpty(Override("git"), RegAppPath("git.exe"), RegUninstallExe("Git", "git.exe"),
                    File.Exists(Pf() + "\\Git\\cmd\\git.exe") ? Pf() + "\\Git\\cmd\\git.exe" : "",
                    FindInPath("git.exe")), "exe", "");
            AddTool("dnspy", "dnSpy", "反编译 / 调试 .NET",
                FirstNonEmpty(Override("dnspy"), RegAppPath("dnSpy.exe"), RegUninstallExe("dnSpy", "dnSpy.exe"),
                    FindUnder(UserProfile() + "\\Downloads", "dnSpy.exe"), FindInPath("dnSpy.exe")), "exe", "");
            AddTool("ilspy", "ILSpy", "反编译游戏程序集",
                FirstNonEmpty(Override("ilspy"), RegAppPath("ILSpy.exe"), RegUninstallExe("ILSpy", "ILSpy.exe"),
                    FindInPath("ilspycmd.exe"), FindUnder(Pf(), "ILSpy.exe")), "exe", "");
            AddTool("blender", "Blender", "打开导出的模型、补外表面材质", DetectBlender(), "exe", "");

            _toolList.BeginUpdate();
            _toolList.Items.Clear();
            foreach (ToolRow r in _toolRows)
            {
                bool ok = r.Path.Length > 0;
                ListViewItem it = new ListViewItem(r.Name);
                it.SubItems.Add(ok ? "就绪" : "未找到");
                it.SubItems.Add(r.Use);
                it.SubItems.Add(r.Path);
                it.Tag = r;
                if (!ok) it.ForeColor = Color.Firebrick;
                _toolList.Items.Add(it);
            }
            _toolList.EndUpdate();

            WriteToolsConfig(false);
            Log("外部工具检测完成：" + _toolRows.Count + " 项。");
        }

        private void OpenSelectedTool()
        {
            if (_toolList == null || _toolList.SelectedItems.Count == 0) { Log("先选一个工具。"); return; }
            ToolRow r = _toolList.SelectedItems[0].Tag as ToolRow;
            if (r == null) return;
            if (r.Path.Length == 0) { Log("「" + r.Name + "」没检测到，先用「指定路径…」指定。"); return; }
            try
            {
                if (r.Kind == "url") Process.Start(r.Path);
                else if (r.Kind == "dir") Process.Start("explorer.exe", r.Path);
                else Process.Start(r.Path, r.Args);
                Log("已打开：" + r.Name);
            }
            catch (Exception ex) { Log("打开失败：" + ex.Message); }
        }

        private void BrowseToolPath()
        {
            if (_toolList == null || _toolList.SelectedItems.Count == 0) { Log("先选一个工具。"); return; }
            ToolRow r = _toolList.SelectedItems[0].Tag as ToolRow;
            if (r == null) return;
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Title = "选择 " + r.Name + " 的程序";
                d.Filter = "程序 (*.exe)|*.exe|所有文件 (*.*)|*.*";
                if (d.ShowDialog(this) != DialogResult.OK) return;
                _toolOverrides[r.Key] = d.FileName;
                SaveToolOverrides();
                ScanTools();
                Log("已指定 " + r.Name + " → " + d.FileName);
            }
        }

        private static string IniEscape(string s)
        {
            return s == null ? "" : s.Replace("\r", " ").Replace("\n", " ");
        }

        private void WriteToolsConfig(bool verbose)
        {
            try
            {
                string dir = GamePath("BepInEx\\config\\NavalSuite");
                Directory.CreateDirectory(dir);
                string file = Path.Combine(dir, "tools.txt");
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# 由 NaS 启动器写入：游戏里的导出插件会读这里的路径");
                sb.AppendLine("# blender.path 填了以后，白模导出可以选「导出并在 Blender 打开」");
                foreach (ToolRow r in _toolRows)
                {
                    if (r.Path.Length == 0) continue;
                    if (r.Kind != "exe" && r.Kind != "dir" && r.Kind != "url") continue;
                    sb.AppendLine(r.Key + ".path = " + IniEscape(r.Path));
                }
                string editor = FindEditorPath();
                if (editor.Length > 0) sb.AppendLine("editor.path = " + IniEscape(editor));
                sb.AppendLine("modelExportDir = " + IniEscape(Path.Combine(dir, "export")));
                Directory.CreateDirectory(Path.Combine(dir, "export"));
                File.WriteAllText(file, sb.ToString(), new UTF8Encoding(true));
                if (verbose) Log("已写入 " + file);
            }
            catch (Exception ex)
            {
                if (verbose) Log("写入 tools.txt 失败：" + ex.Message);
            }
        }

        private string FindEditorPath()
        {
            string[] c =
            {
                GamePath("editor.ps1"),
                GamePath("editor\\editor.ps1"),
                Path.Combine(_exeDir, "editor.ps1")
            };
            foreach (string p in c) if (File.Exists(p)) return p;
            return "";
        }

        private void OpenConfigEditor()
        {
            string p = FindEditorPath();
            if (p.Length == 0)
            {
                Log("没找到 editor.ps1：安装包里应带 editor\\editor.ps1（安装后是游戏目录下 editor.ps1）。");
                return;
            }
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("powershell.exe",
                    "-NoProfile -ExecutionPolicy Bypass -File \"" + p + "\"");
                psi.UseShellExecute = false;
                Process.Start(psi);
                Log("已启动配置表编辑器：" + p);
            }
            catch (Exception ex) { Log("启动配置表编辑器失败：" + ex.Message); }
        }

        // ---------------- 性能 / 引擎接口（m22294） ----------------
        private sealed class EngineFlag
        {
            /// <summary>引擎开关键。</summary>
            public string Key;
            /// <summary>显示文本。</summary>
            public string Text;
            /// <summary>对应的复选框。</summary>
            public CheckBox Box;
        }

        private readonly List<EngineFlag> _engineFlags = new List<EngineFlag>();
        private TextBox _tbFrameBudget;
        private TextBox _tbNight;

        private void BuildEngineTab()
        {
            TabPage page = new TabPage("性能 / 引擎");
            _tabs.TabPages.Add(page);

            Label head = new Label();
            head.SetBounds(12, 10, 960, 24);
            head.Text = "引擎接口：插件里可调的性能开关直接开放到这里（写入游戏配置，重启游戏后生效）";
            head.Font = new Font(head.Font, FontStyle.Bold);
            page.Controls.Add(head);

            Label tipFile = new Label();
            tipFile.SetBounds(12, 34, 960, 20);
            tipFile.ForeColor = Color.DimGray;
            tipFile.Text = "存放位置：" + GamePath("BepInEx\\config\\NavalSuite\\features.txt") + "（开关） 与 suilt.navalsuite.cfg（数值）";
            page.Controls.Add(tipFile);

            _engineFlags.Clear();
            AddEngineFlag(page, "module.perf", "性能工具模块（总开关；关掉后下面几项都不跑）", 12, 64);
            AddEngineFlag(page, "render.boost", "画质增强（高/极高档：阴影、像素灯、MSAA、海洋、天空）", 12, 94);
            AddEngineFlag(page, "perf.render", "渲染优化 RenderPerf（阴影距离、碰撞体、渲染器清理）", 12, 124);
            AddEngineFlag(page, "perf.mt", "多线程加速（顶点焊接、两两包围盒等大循环交给线程池）", 12, 154);
            AddEngineFlag(page, "perf.gpuInstancing", "GPU 实例化（共用材质的零件合并提交，减少绘制）", 12, 184);
            AddEngineFlag(page, "perf.uiCache", "UI 值缓存拦截（关掉最接近原版；改完要重启才挂钩）", 520, 64);
            AddEngineFlag(page, "diag.aircraft", "飞机起降 / 存档诊断日志（排查用；重启才挂钩）", 520, 94);

            Label l1 = new Label();
            l1.SetBounds(12, 226, 300, 20);
            l1.Text = "主线程每帧预算（毫秒，0 = 不限）";
            page.Controls.Add(l1);
            _tbFrameBudget = new TextBox();
            _tbFrameBudget.SetBounds(320, 224, 80, 22);
            page.Controls.Add(_tbFrameBudget);

            Label l2 = new Label();
            l2.SetBounds(430, 226, 300, 20);
            l2.Text = "夜晚环境光系数（1 = 原版，0.55 = 更黑）";
            page.Controls.Add(l2);
            _tbNight = new TextBox();
            _tbNight.SetBounds(740, 224, 80, 22);
            page.Controls.Add(_tbNight);

            Button b;
            b = new Button();
            b.Text = "读取游戏配置";
            b.SetBounds(12, 258, 120, 28);
            b.Click += delegate { LoadEngineTab(true); };
            page.Controls.Add(b);

            b = new Button();
            b.Text = "保存到游戏配置";
            b.SetBounds(140, 258, 130, 28);
            b.Click += delegate { SaveEngineTab(); };
            page.Controls.Add(b);

            b = new Button();
            b.Text = "全部开启（诊断除外）";
            b.SetBounds(278, 258, 160, 28);
            b.Click += delegate { SetAllEngineFlags(true); };
            page.Controls.Add(b);

            b = new Button();
            b.Text = "打开 features.txt";
            b.SetBounds(446, 258, 130, 28);
            b.Click += delegate { OpenFileInFolder("BepInEx\\config\\NavalSuite\\features.txt"); };
            page.Controls.Add(b);

            b = new Button();
            b.Text = "打开插件配置目录";
            b.SetBounds(584, 258, 140, 28);
            b.Click += delegate { OpenFolder("BepInEx\\config"); };
            page.Controls.Add(b);

            Label tip = new Label();
            tip.SetBounds(12, 298, 960, 150);
            tip.ForeColor = Color.DimGray;
            tip.Text =
                "说明：这些开关不替换游戏程序集，也不改 Unity 的渲染管线；插件只在运行时调用 Unity / 游戏自带的公开接口。\r\n" +
                "· 多线程（perf.mt）：把插件自己算的纯数值大循环（顶点焊接、两两包围盒判定、批量距离）交给线程池；Unity 对象仍然只在主线程访问。\r\n" +
                "· GPU 实例化（perf.gpuInstancing）：把「被两个以上渲染器共用」的材质打开 Material.enableInstancing，零件多时能减少绘制提交。\r\n" +
                "· 画质增强（render.boost）：跟随游戏「光照质量」档位提高阴影距离/分辨率、像素灯、MSAA、各向异性、LOD、海洋与天空精度。\r\n" +
                "· 每帧预算与夜晚亮度写入 suilt.navalsuite.cfg，游戏里按 F5 即可重读（开关类改动需要重启游戏）。";
            page.Controls.Add(tip);

            LoadEngineTab(false);
        }

        private void AddEngineFlag(TabPage page, string key, string text, int x, int y)
        {
            CheckBox ck = new CheckBox();
            ck.Text = text;
            ck.SetBounds(x, y, 490, 24);
            page.Controls.Add(ck);
            EngineFlag f = new EngineFlag();
            f.Key = key;
            f.Text = text;
            f.Box = ck;
            _engineFlags.Add(f);
        }

        private string FeaturesPath()
        {
            return GamePath("BepInEx\\config\\NavalSuite\\features.txt");
        }

        private string PluginCfgPath()
        {
            return GamePath("BepInEx\\config\\suilt.navalsuite.cfg");
        }

        private void LoadEngineTab(bool verbose)
        {
            Dictionary<string, bool> map = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string p = FeaturesPath();
                if (File.Exists(p))
                {
                    foreach (string line in File.ReadAllLines(p, Encoding.UTF8))
                    {
                        string t = line.Trim();
                        if (t.Length == 0 || t.StartsWith("#")) continue;
                        int eq = t.IndexOf('=');
                        if (eq <= 0) continue;
                        string k = t.Substring(0, eq).Trim();
                        if (!k.EndsWith(".enabled", StringComparison.OrdinalIgnoreCase)) continue;
                        string v = t.Substring(eq + 1).Trim();
                        if (v.Length > 0 && (v[0] == '#')) continue;
                        int hash = v.IndexOf('#');
                        if (hash >= 0) v = v.Substring(0, hash).Trim();
                        map[k.Substring(0, k.Length - 8)] = (v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase));
                    }
                }
            }
            catch (Exception ex) { Log("读取 features.txt 失败：" + ex.Message); }

            foreach (EngineFlag f in _engineFlags)
            {
                bool v;
                if (!map.TryGetValue(f.Key, out v))
                    v = !(f.Key == "perf.uiCache" || f.Key == "diag.aircraft");   // 与插件默认一致
                f.Box.Checked = v;
            }

            try
            {
                string cfg = PluginCfgPath();
                if (File.Exists(cfg))
                {
                    foreach (string line in File.ReadAllLines(cfg, Encoding.UTF8))
                    {
                        string t = line.Trim();
                        if (t.StartsWith("frameBudgetMs")) _tbFrameBudget.Text = ValueOfIni(t, "3.5");
                        else if (t.StartsWith("nightDarkness")) _tbNight.Text = ValueOfIni(t, "0.55");
                    }
                }
                if (_tbFrameBudget.Text.Length == 0) _tbFrameBudget.Text = "3.5";
                if (_tbNight.Text.Length == 0) _tbNight.Text = "0.55";
            }
            catch (Exception ex) { Log("读取插件配置失败：" + ex.Message); }

            if (verbose) Log("已读取引擎接口配置（" + _engineFlags.Count + " 个开关）。");
        }

        private static string ValueOfIni(string line, string fallback)
        {
            int eq = line.IndexOf('=');
            if (eq <= 0) return fallback;
            string v = line.Substring(eq + 1).Trim();
            int hash = v.IndexOf('#');
            if (hash >= 0) v = v.Substring(0, hash).Trim();
            return v.Length == 0 ? fallback : v;
        }

        private void SetAllEngineFlags(bool on)
        {
            foreach (EngineFlag f in _engineFlags) f.Box.Checked = on && !(f.Key == "diag.aircraft");
            Log("已把引擎开关全部勾上（诊断日志除外），点「保存到游戏配置」写入。");
        }

        private void SaveEngineTab()
        {
            try
            {
                string dir = GamePath("BepInEx\\config\\NavalSuite");
                Directory.CreateDirectory(dir);
                string p = FeaturesPath();
                List<string> lines = new List<string>();
                if (File.Exists(p)) lines.AddRange(File.ReadAllLines(p, Encoding.UTF8));

                foreach (EngineFlag f in _engineFlags)
                {
                    string keyLine = f.Key + ".enabled";
                    string val = f.Box.Checked ? "1" : "0";
                    bool hit = false;
                    for (int i = 0; i < lines.Count; i++)
                    {
                        string t = lines[i].Trim();
                        if (!t.StartsWith(keyLine, StringComparison.OrdinalIgnoreCase)) continue;
                        int eq = lines[i].IndexOf('=');
                        if (eq <= 0) continue;
                        string rest = lines[i].Substring(eq + 1);
                        int hash = rest.IndexOf('#');
                        string comment = hash >= 0 ? rest.Substring(hash) : "";
                        lines[i] = keyLine + " = " + val + (comment.Length > 0 ? ("   " + comment.TrimStart()) : "");
                        hit = true;
                    }
                    if (!hit) lines.Add(keyLine + " = " + val + "   # " + f.Text + "（启动器写入）");
                }
                File.WriteAllText(p, string.Join("\r\n", lines.ToArray()) + "\r\n", new UTF8Encoding(false));

                string cfg = PluginCfgPath();
                if (File.Exists(cfg))
                {
                    string[] cl = File.ReadAllLines(cfg, Encoding.UTF8);
                    for (int i = 0; i < cl.Length; i++)
                    {
                        string t = cl[i].Trim();
                        if (t.StartsWith("frameBudgetMs =")) cl[i] = "frameBudgetMs = " + _tbFrameBudget.Text.Trim();
                        else if (t.StartsWith("nightDarkness =")) cl[i] = "nightDarkness = " + _tbNight.Text.Trim();
                    }
                    File.WriteAllText(cfg, string.Join("\r\n", cl) + "\r\n", new UTF8Encoding(false));
                }

                Log("已写入引擎接口配置：" + p + "（重启游戏生效；夜晚亮度/帧预算可在游戏里按 F5 重读）。");
            }
            catch (Exception ex) { Log("保存引擎接口配置失败：" + ex.Message); }
        }

        private void BuildAboutTab()
        {
            TabPage page = new TabPage("声明");
            _tabs.TabPages.Add(page);
            TextBox t = new TextBox();
            t.Multiline = true;
            t.ReadOnly = true;
            t.ScrollBars = ScrollBars.Vertical;
            t.Dock = DockStyle.Fill;
            t.Text =
                "NaSFoundation / NaSLauncher\r\n" +
                "作者：nevsis\r\n" +
                "启动器版本：" + LauncherVersion + "（独立计数）\r\n" +
                "框架版本：1.1.0\r\n\r\n" +
                "版本号规则\r\n" +
                "  统一为 V<版本号>-<作者>(<该作者第几次修改>)，例如 V0.1-nevsis(1) = 0.1 版、作者 nevsis、该作者第 1 次修改。\r\n" +
                "  启动器、框架、每个 mod 各自独立计数；括号里的次数只统计该作者自己的修改。\r\n\r\n" +
                "第三方授权与致谢\r\n" +
                "  · fa18 演示 mod（fa18final.namod / fa18finalconfig.xml 及配套 Fa18Lock 隔离加载器）：\r\n" +
                "    经 fa18 mod 原作者授权，允许在本套件中集成、改造并随分发包一起提供；\r\n" +
                "    原始作品版权仍归原作者，本套件只提供兼容层与运行时适配，不主张其著作权。\r\n" +
                "  · NavalArt 游戏本体及其资源版权归 RZEntertainment / 原作者所有；本套件不含、不分发游戏程序集。\r\n" +
                "  · BepInEx、Harmony、ReShade 等第三方组件遵循各自许可证；ReShade 安装器由启动器从官网下载，不再随包分发。\r\n\r\n" +
                "用途\r\n" +
                "  面向《NavalArt》的 mod 基础框架：统一加载 BepInEx 插件与 NaSMods 格式的 mod，" +
                "在运行时用 Harmony 隔离并叠加各个 mod 对游戏行为的修改，使多个修改同一处游戏逻辑的 mod 可以并存。\r\n\r\n" +
                "不包含游戏源码\r\n" +
                "  本套件不附带、也不分发游戏的 Assembly-CSharp.dll 或其他游戏程序集，" +
                "不修改游戏安装目录中的程序集文件；所有行为修改都在运行时通过 Harmony 补丁完成。\r\n\r\n" +
                "修改内容\r\n" +
                "  · NaSFoundation.dll：mod 扫描、依赖排序、程序集隔离加载、补丁冲突登记、服务总线、事件总线。\r\n" +
                "  · NaSLauncher.exe：mod / 插件启停与 ZIP 安装、游戏内 mod 文件夹名校验、创意工坊入口与本地扫描、BepInEx 检测与下载、开发库（引用库）安装与模板工程、启动游戏。\r\n" +
                "  · 各 mod：各自独立打包，版本号单独计数，互不强制依赖；只通过 NaSApi / 服务总线协商兼容。\r\n\r\n" +
                "安装与卸载\r\n" +
                "  安装：把 NaSFoundation.dll 放进 BepInEx\\plugins，mod 放进 BepInEx\\NaSMods；启动器可单独放在任意目录。\r\n" +
                "  卸载：删除上述文件即可，不会在游戏目录留下改动。\r\n\r\n" +
                "基准环境\r\n" +
                "  NavalArt（Unity 2021.3.14f1c1）、BepInEx 5.4.23.6 x64。\r\n";
            page.Controls.Add(t);
        }

        // ---------------- 数据 ----------------
        private string GamePath(string rel)
        {
            return Path.Combine(_cfg.GameDir, rel);
        }

        private void SaveCfg()
        {
            _cfg.GameDir = _cfg.GameDir.Trim();
            _cfg.Save(_configPath);
        }

        private void BrowseGameDir()
        {
            FolderBrowserDialog dlg = new FolderBrowserDialog();
            dlg.Description = "选择 NavalArt 游戏根目录（里面有 NavalArt.exe）";
            if (dlg.ShowDialog() == DialogResult.OK)
            {
                _cfg.GameDir = dlg.SelectedPath;
                _gameBox.Text = _cfg.GameDir;
                SaveCfg();
                RefreshAll();
            }
        }

        private string DetectGameDir()
        {
            try
            {
                string cur = AppDomain.CurrentDomain.BaseDirectory;
                if (File.Exists(Path.Combine(cur, "NavalArt.exe"))) return cur.TrimEnd('\\');
            }
            catch { }
            string[] probes = new string[]
            {
                Environment.GetEnvironmentVariable("NAVALART_DIR") ?? ""
            };
            foreach (string p in probes) { if (File.Exists(Path.Combine(p, "NavalArt.exe"))) return p; }
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey("Software\\Valve\\Steam"))
                {
                    if (k != null)
                    {
                        object sp = k.GetValue("SteamPath");
                        if (sp != null)
                        {
                            string v = sp.ToString().Replace('/', '\\');
                            string lib = Path.Combine(v, "steamapps", "libraryfolders.vdf");
                            if (File.Exists(lib))
                            {
                                foreach (string line in File.ReadAllLines(lib))
                                {
                                    int i = line.IndexOf("\"path\"");
                                    if (i < 0) continue;
                                    int a = line.IndexOf('"', i + 6);
                                    int b = line.IndexOf('"', a + 1);
                                    if (a > 0 && b > a)
                                    {
                                        string root = line.Substring(a + 1, b - a - 1).Replace("\\\\", "\\");
                                        string cand = Path.Combine(root, "steamapps", "common", "NavalArt");
                                        if (File.Exists(Path.Combine(cand, "NavalArt.exe"))) return cand;
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch { }
            return "";
        }

        private void Log(string msg)
        {
            _log.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + msg + "\r\n");
        }

        private void RefreshAll()
        {
            _gameBox.Text = _cfg.GameDir;
            if (_cfg.GameDir.Length == 0 || !File.Exists(Path.Combine(_cfg.GameDir, "NavalArt.exe")))
            {
                _status.Text = "未找到游戏目录：请点「浏览…」选择 NavalArt.exe 所在目录。";
            }
            else
            {
                _status.Text = "游戏目录：" + _cfg.GameDir + "   BepInEx：" + (_bepExists() ? "已安装" : "未安装");
            }
            ScanMods();
            ScanGameMods();
            CheckGameAssembly(false);
            ScanDevLibs();
            ScanTools();
        }

        private bool _bepExists()
        {
            return File.Exists(GamePath("BepInEx\\core\\BepInEx.dll")) || File.Exists(GamePath("BepInEx\\core\\BepInEx.Preloader.dll"));
        }

        private void ScanMods()
        {
            _modList.BeginUpdate();
            _modList.Items.Clear();

            string nasDir = GamePath("BepInEx\\NaSMods");
            if (Directory.Exists(nasDir))
            {
                string[] dirs = Directory.GetDirectories(nasDir);
                Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
                foreach (string d in dirs)
                {
                    string manifest = Path.Combine(d, "mod.info");
                    string folder = Path.GetFileName(d);
                    if (folder.StartsWith("_")) continue; // _backup 等内部目录
 
                    ModRow row = new ModRow();
                    row.Kind = "NASMOD";
                    row.DirName = folder;
                    row.Source = d;
                    Dictionary<string, string> ini = File.Exists(manifest) ? ReadIni(manifest) : new Dictionary<string, string>();
                    row.Id = Get(ini, "id", folder);
                    row.Name = Get(ini, "name", folder);
                    row.Version = Get(ini, "version", "?");
                    row.Author = Get(ini, "author", "");
                    row.Enabled = !Get(ini, "enabled", "1").Equals("0");
                    if (!File.Exists(manifest))
                    {
                        row.Name = folder + "（缺少 mod.info）";
                        row.Version = "?";
                    }
                    AddRow(row);
                }
            }

            string plugins = GamePath("BepInEx\\plugins");
            if (Directory.Exists(plugins))
            {
                List<string> files = new List<string>();
                files.AddRange(Directory.GetFiles(plugins, "*.dll"));
                files.AddRange(Directory.GetFiles(plugins, "*.dll.disabled"));
                files.AddRange(Directory.GetFiles(plugins, "*.disabled"));
                files.Sort(StringComparer.OrdinalIgnoreCase);
                foreach (string f in files)
                {
                    string fn = Path.GetFileName(f);
                    bool disabled = fn.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase);
                    string dllPath = f;
                    if (disabled) dllPath = f.Substring(0, f.Length - ".disabled".Length);
                    bool check = File.Exists(dllPath) && dllPath.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
                    ModRow row = new ModRow();
                    row.Kind = "PLUGIN";
                    row.DirName = fn;
                    row.Source = f;
                    row.Id = Path.GetFileNameWithoutExtension(dllPath.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? dllPath : f);
                    row.Name = row.Id;
                    row.Version = "?";
                    row.Enabled = !disabled;
                    if (check)
                    {
                        try
                        {
                            AssemblyName an = AssemblyName.GetAssemblyName(dllPath);
                            row.Version = an.Version == null ? "?" : an.Version.ToString();
                            row.Name = an.Name;
                        }
                        catch { row.Version = "（无法读取）"; }
                    }
                    AddRow(row);
                }

                // 第三方插件：装在 plugins 的子目录里（BepInEx 会递归扫描）。
                HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (ListViewItem it in _modList.Items)
                {
                    ModRow r = it.Tag as ModRow;
                    if (r != null && r.Kind == "PLUGIN") seen.Add(Path.GetFullPath(r.Source));
                }
                foreach (string f in PluginInstaller.ListPluginDlls(_cfg.GameDir, true))
                {
                    if (seen.Contains(Path.GetFullPath(f))) continue;
                    bool disabledSub = f.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase);
                    string dllPath = disabledSub ? f.Substring(0, f.Length - ".disabled".Length) : f;
                    ModRow row = new ModRow();
                    row.Kind = "PLUGIN";
                    row.DirName = Path.GetFileName(f);
                    row.Source = f;
                    row.Id = Path.GetFileNameWithoutExtension(dllPath);
                    row.Name = row.Id;
                    row.Version = "?";
                    row.Enabled = !disabledSub;
                    string info = Path.Combine(Path.GetDirectoryName(f), "plugin.info");
                    if (File.Exists(info))
                    {
                        Dictionary<string, string> ini = ReadIni(info);
                        row.Id = Get(ini, "id", row.Id);
                        row.Name = Get(ini, "name", row.Name);
                        row.Version = Get(ini, "version", row.Version);
                        row.Author = Get(ini, "author", "");
                    }
                    else
                    {
                        try
                        {
                            AssemblyName an = AssemblyName.GetAssemblyName(dllPath);
                            row.Version = an.Version == null ? "?" : an.Version.ToString();
                            row.Name = an.Name;
                        }
                        catch { row.Version = "（无法读取）"; }
                    }
                    AddRow(row);
                }
            }

            _modList.EndUpdate();
        }

        private void AddRow(ModRow row)
        {
            ListViewItem it = new ListViewItem(row.Kind);
            it.SubItems.Add(row.Name);
            it.SubItems.Add(row.Id);
            it.SubItems.Add(row.Version);
            it.SubItems.Add(row.Enabled ? "启用" : "禁用");
            it.SubItems.Add(row.Author);
            it.SubItems.Add(row.Source);
            it.Tag = row;
            if (!row.Enabled) it.ForeColor = Color.Gray;
            _modList.Items.Add(it);
        }

        private static string Get(Dictionary<string, string> d, string k, string def)
        {
            string v;
            if (d.TryGetValue(k, out v) && v != null && v.Length > 0) return v;
            return def;
        }

        private static Dictionary<string, string> ReadIni(string path)
        {
            Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
            {
                string t = line.Trim();
                if (t.Length == 0 || t.StartsWith("#") || t.StartsWith(";")) continue;
                int eq = t.IndexOf('=');
                if (eq <= 0) continue;
                d[t.Substring(0, eq).Trim()] = t.Substring(eq + 1).Trim();
            }
            return d;
        }

        private static void SetIniValue(string path, string key, string value)
        {
            List<string> lines = new List<string>(File.ReadAllLines(path, Encoding.UTF8));
            bool done = false;
            for (int i = 0; i < lines.Count; i++)
            {
                string t = lines[i].Trim();
                if (t.StartsWith(key, StringComparison.OrdinalIgnoreCase))
                {
                    int eq = t.IndexOf('=');
                    if (eq > 0 && t.Substring(0, eq).Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
                    {
                        lines[i] = key + " = " + value;
                        done = true;
                        break;
                    }
                }
            }
            if (!done) lines.Add(key + " = " + value);
            File.WriteAllLines(path, lines.ToArray(), new UTF8Encoding(true));
        }

        private void ToggleSelectedMod()
        {
            if (_modList.SelectedItems.Count == 0) { Log("先在列表里选择一个 mod。"); return; }
            ModRow row = _modList.SelectedItems[0].Tag as ModRow;
            if (row == null) return;
            try
            {
                if (row.Kind == "NASMOD")
                {
                    string manifest = Path.Combine(row.Source, "mod.info");
                    if (!File.Exists(manifest)) { Log("这个文件夹缺少 mod.info，无法启停。"); return; }
                    SetIniValue(manifest, "enabled", row.Enabled ? "0" : "1");
                    Log((row.Enabled ? "已禁用 " : "已启用 ") + row.Name + "（修改 mod.info 的 enabled，重启游戏生效）");
                }
                else
                {
                    if (row.Enabled)
                    {
                        File.Move(row.Source, row.Source + ".disabled");
                        Log("已禁用插件 " + Path.GetFileName(row.Source) + "（改成 .disabled，重启游戏生效）");
                    }
                    else
                    {
                        string target = row.Source.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase)
                            ? row.Source.Substring(0, row.Source.Length - ".disabled".Length) : row.Source;
                        if (File.Exists(target)) { Log("目标文件已存在：" + target); return; }
                        File.Move(row.Source, target);
                        Log("已启用插件 " + Path.GetFileName(target));
                    }
                }
                ScanMods();
            }
            catch (Exception ex) { Log("操作失败：" + ex.Message); }
        }

        private void InstallZip()
        {
            if (_cfg.GameDir.Length == 0) { Log("先选择游戏目录。"); return; }
            OpenFileDialog dlg = new OpenFileDialog();
            dlg.Filter = "zip 压缩包|*.zip";
            dlg.Title = "选择要安装的 mod / 插件 zip";
            if (dlg.ShowDialog() != DialogResult.OK) return;
            if (PluginInstaller.ZipHasFileEndingWith(dlg.FileName, "NavalArtAircraftStudio.exe"))
            {
                Log("这个压缩包是「航空工坊」编辑器本身（Studio\\NavalArtAircraftStudio.exe），里面没有 BepInEx 插件。");
                Log("工坊不用装进游戏目录：解压到任意位置，运行 NavalArtAircraftStudio.exe 即可；");
                Log("它会把做好的机型写进 BepInEx\\plugins\\NavalArtCustomAircraft\\Aircraft\\。");
                Log("前提是已装 NavalArtCustomAircraft 插件（全游戏只能有一份），那个插件请用「安装 ZIP…」单独装。");
                return;
            }
            if (!PluginInstaller.ZipHasDll(dlg.FileName) && !PluginInstaller.ZipHasFileEndingWith(dlg.FileName, "mod.info"))
            {
                Log("压缩包里既没有 dll，也没有 mod.info，未安装。");
                return;
            }
            try
            {
                string temp = Path.Combine(Path.GetTempPath(), "nas_install_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(temp);
                PluginInstaller.SafeExtract(dlg.FileName, temp);

                string manifest = FindDeepFile(temp, "mod.info");
                if (manifest != null)
                {
                    string root = Path.GetDirectoryName(manifest);
                    string manifestFolder = Path.GetFileName(root);
                    string destRoot = GamePath("BepInEx\\NaSMods");
                    Directory.CreateDirectory(destRoot);
                    string dest = Path.Combine(destRoot, manifestFolder);
                    if (Directory.Exists(dest)) { Log("已存在同名 mod：" + manifestFolder + "，先卸载或改名。"); return; }
                    CopyDir(root, dest);
                    Log("已安装 mod：" + manifestFolder + " → BepInEx\\NaSMods\\" + manifestFolder);
                }
                else
                {
                    // 第三方 BepInEx 插件：装进独立子目录，不覆盖 NavalSuite / 框架 / BepInEx 自身。
                    bool ok = PluginInstaller.Install(temp, _cfg.GameDir, Path.GetFileName(dlg.FileName), Log);
                    if (!ok)
                    {
                        Log("未安装。若这是「航空工坊」压缩包：里面只有 Studio 编辑器与它自己的运行库，");
                        Log("不含 BepInEx 插件。编辑器解压到任意目录单独运行即可；它导出的机型会写进");
                        Log("BepInEx\\plugins\\NavalArtCustomAircraft\\Aircraft\\，前提是已装 NavalArtCustomAircraft 插件（只能一份）。");
                    }
                }
                try { Directory.Delete(temp, true); } catch { }
                ScanMods();
            }
            catch (Exception ex) { Log("安装失败：" + ex.Message); }
        }

        private void CheckPluginConflicts()
        {
            if (_cfg.GameDir.Length == 0) { Log("先选择游戏目录。"); return; }
            PluginInstaller.Audit(_cfg.GameDir, Log);
            ScanMods();
        }

        private static string FindDeepFile(string root, string name)
        {
            string direct = Path.Combine(root, name);
            if (File.Exists(direct)) return direct;
            foreach (string f in Directory.GetFiles(root, name, SearchOption.AllDirectories)) return f;
            return null;
        }

        private static void CopyDir(string src, string dst)
        {
            Directory.CreateDirectory(dst);
            foreach (string f in Directory.GetFiles(src)) File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
            foreach (string d in Directory.GetDirectories(src)) CopyDir(d, Path.Combine(dst, Path.GetFileName(d)));
        }

        private void UninstallSelectedMod()
        {
            if (_modList.SelectedItems.Count == 0) { Log("先选择一个 mod。"); return; }
            ModRow row = _modList.SelectedItems[0].Tag as ModRow;
            if (row == null) return;
            if (MessageBox.Show("确定卸载「" + row.Name + "」？", "确认", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            try
            {
                if (row.Kind == "NASMOD") Directory.Delete(row.Source, true);
                else
                {
                    File.Delete(row.Source);
                    string dir = Path.GetDirectoryName(row.Source);
                    string plugins = GamePath("BepInEx\\plugins");
                    if (!string.Equals(Path.GetFullPath(dir), Path.GetFullPath(plugins), StringComparison.OrdinalIgnoreCase))
                    {
                        string info = Path.Combine(dir, "plugin.info");
                        if (File.Exists(info)) File.Delete(info);
                        if (Directory.Exists(dir) && Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Length == 0)
                            Directory.Delete(dir, true);
                    }
                }
                Log("已卸载：" + row.Name);
                ScanMods();
            }
            catch (Exception ex) { Log("卸载失败：" + ex.Message); }
        }

        private void ScanGameMods()
        {
            _gameModList.BeginUpdate();
            _gameModList.Items.Clear();
            string dir = GamePath("NavalArt_Data\\Mods");
            if (!Directory.Exists(dir)) { _gameModList.EndUpdate(); return; }
            foreach (string d in Directory.GetDirectories(dir))
            {
                string folder = Path.GetFileName(d);
                string[] namods = Directory.GetFiles(d, "*.namod", SearchOption.TopDirectoryOnly);
                string namod = namods.Length > 0 ? Path.GetFileName(namods[0]) : "";
                string status;
                if (namods.Length == 0) status = "缺少 .namod";
                else if (namods.Length > 1) status = "有多个 .namod：" + namods.Length + " 个";
                else if (!Path.GetFileNameWithoutExtension(namod).Equals(folder, StringComparison.OrdinalIgnoreCase)) status = "文件夹名与 mod 名不一致（游戏会找不到）";
                else status = "正常";
                ListViewItem it = new ListViewItem(folder);
                it.SubItems.Add(namod);
                it.SubItems.Add(namods.Length > 0 ? new FileInfo(namods[0]).Length.ToString() : "-");
                it.SubItems.Add(status);
                if (status != "正常") it.ForeColor = Color.Firebrick;
                _gameModList.Items.Add(it);
            }
            _gameModList.EndUpdate();
        }

        private void FixGameModFolders()
        {
            string dir = GamePath("NavalArt_Data\\Mods");
            if (!Directory.Exists(dir)) { Log("没有 NavalArt_Data\\Mods 目录。"); return; }
            int fixedCount = 0;
            foreach (string d in Directory.GetDirectories(dir))
            {
                string folder = Path.GetFileName(d);
                string[] namods = Directory.GetFiles(d, "*.namod", SearchOption.TopDirectoryOnly);
                if (namods.Length != 1) continue;
                string want = Path.GetFileNameWithoutExtension(namods[0]);
                if (want.Equals(folder, StringComparison.OrdinalIgnoreCase)) continue;
                string target = Path.Combine(dir, want);
                if (Directory.Exists(target)) { Log("无法修复 " + folder + "：目标目录已存在 " + want); continue; }
                try
                {
                    Directory.Move(d, target);
                    fixedCount++;
                    Log("已把文件夹 " + folder + " 改名为 " + want);
                }
                catch (Exception ex) { Log("修复 " + folder + " 失败：" + ex.Message); }
            }
            Log(fixedCount == 0 ? "没有需要修复的 mod 文件夹。" : "共修复 " + fixedCount + " 个 mod 文件夹。");
            ScanGameMods();
        }

        private void OpenFolder(string rel)
        {
            string p = GamePath(rel);
            if (!Directory.Exists(p)) { Log("目录不存在：" + p); return; }
            Process.Start("explorer.exe", p);
        }

        private void OpenFileInFolder(string rel)
        {
            string p = GamePath(rel);
            if (!File.Exists(p)) { Log("文件不存在：" + p); return; }
            Process.Start("explorer.exe", "/select,\"" + p + "\"");
        }

        private void OpenModTool()
        {
            string p = GamePath("NavalArt_Data\\ModTool");
            if (!Directory.Exists(p)) { Log("没有找到 ModTool 目录：" + p); return; }
            Process.Start("explorer.exe", p);
        }

        private void OpenWorkshopPage()
        {
            string id = _appIdBox.Text.Trim();
            if (id.Length == 0) { Log("先在设置里填写 NavalArt 的 Steam AppID（可在商店页 URL 找到）。"); return; }
            try { Process.Start("https://steamcommunity.com/app/" + id + "/workshop/"); }
            catch (Exception ex) { Log("打开失败：" + ex.Message); }
        }

        private void ScanWorkshop()
        {
            _workshopList.BeginUpdate();
            _workshopList.Items.Clear();
            string id = _appIdBox.Text.Trim();
            if (id.Length == 0) { _workshopList.EndUpdate(); Log("先填写 AppID。"); return; }
            List<string> roots = SteamLibraries();
            int found = 0;
            foreach (string root in roots)
            {
                string content = Path.Combine(root, "steamapps", "workshop", "content", id);
                if (!Directory.Exists(content)) continue;
                foreach (string item in Directory.GetDirectories(content))
                {
                    string[] namods = Directory.GetFiles(item, "*.namod", SearchOption.AllDirectories);
                    string title = Path.GetFileName(item);
                    string namod = "";
                    string size = "";
                    if (namods.Length > 0)
                    {
                        namod = Path.GetFileName(namods[0]);
                        size = new FileInfo(namods[0]).Length.ToString();
                    }
                    ListViewItem it = new ListViewItem(title);
                    it.SubItems.Add(item);
                    it.SubItems.Add(namod.Length > 0 ? namod : "（无 .namod）");
                    it.SubItems.Add(size.Length > 0 ? size : "-");
                    _workshopList.Items.Add(it);
                    found++;
                }
            }
            _workshopList.EndUpdate();
            if (found == 0) Log("本地没有找到 AppID " + id + " 的工坊内容（可能没订阅或 Steam 库路径未识别）。");
            else Log("本地工坊：找到 " + found + " 个条目。");
        }

        private List<string> SteamLibraries()
        {
            List<string> list = new List<string>();
            try
            {
                string steam = RegSteamPath();
                if (steam.Length == 0) return list;
                list.Add(steam);
                string vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
                if (!File.Exists(vdf)) return list;
                foreach (string line in File.ReadAllLines(vdf))
                {
                    int i = line.IndexOf("\"path\"");
                    if (i < 0) continue;
                    int a = line.IndexOf('"', i + 6);
                    int b = line.IndexOf('"', a + 1);
                    if (a > 0 && b > a)
                    {
                        string lib = line.Substring(a + 1, b - a - 1).Replace("\\\\", "\\");
                        if (lib.Length > 0 && !list.Contains(lib)) list.Add(lib);
                    }
                }
            }
            catch { }
            return list;
        }

        private void CheckGameAssembly(bool verbose)
        {
            string acs = GamePath("NavalArt_Data\\Managed\\Assembly-CSharp.dll");
            if (!File.Exists(acs))
            {
                _acsLabel.Text = "游戏程序集：未找到 " + acs;
                if (verbose) Log(_acsLabel.Text);
                return;
            }
            FileInfo fi = new FileInfo(acs);
            string hash = Sha256(acs);
            bool original = fi.Length == 4980736L && hash.StartsWith("D132FD6F", StringComparison.OrdinalIgnoreCase);
            _acsLabel.Text = "游戏程序集：Assembly-CSharp.dll  " + fi.Length + " 字节  " + hash.Substring(0, 16) + "…  " + (original ? "原版（正常）" : "非原版！");
            _acsLabel.ForeColor = original ? Color.DarkGreen : Color.Firebrick;
            if (verbose) Log("Assembly-CSharp.dll：" + fi.Length + " 字节 / SHA256 " + hash + "（" + (original ? "原版" : "非原版") + "）");
        }

        private void RestoreGameAssembly()
        {
            string acs = GamePath("NavalArt_Data\\Managed\\Assembly-CSharp.dll");
            string[] candidates = new string[]
            {
                acs + ".orig_navalsuite",
                GamePath("NavalArt_Data\\Managed\\Assembly-CSharp.dll.original_acs.bak"),
                GamePath("NavalArt_Data\\Managed\\Assembly-CSharp.dll.demo_acs.bak"),
                Path.Combine(_exeDir, "Assembly-CSharp.dll.orig")
            };
            foreach (string c in candidates)
            {
                if (File.Exists(c))
                {
                    File.Copy(c, acs, true);
                    Log("已从备份还原游戏程序集：" + c);
                    CheckGameAssembly(true);
                    return;
                }
            }
            Log("没有找到备份，无法还原；可以从 Steam 校验游戏完整性恢复原版。");
        }

        private static string Sha256(string path)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream fs = File.OpenRead(path))
            {
                byte[] h = sha.ComputeHash(fs);
                StringBuilder sb = new StringBuilder();
                foreach (byte b in h) sb.Append(b.ToString("X2"));
                return sb.ToString();
            }
        }

        // ---------------- 开发库 ----------------
        private void BuildDevLibsTab()
        {
            TabPage page = new TabPage("开发库");
            _tabs.TabPages.Add(page);

            _devList = NewListView();
            _devList.MultiSelect = true;
            _devList.Columns.Add("库", 230);
            _devList.Columns.Add("类别", 110);
            _devList.Columns.Add("版本", 100);
            _devList.Columns.Add("大小", 80);
            _devList.Columns.Add("状态", 70);
            _devList.Columns.Add("来源", 320);
            page.Controls.Add(_devList);

            Panel bar = NewButtonBar();
            bar.Height = 112;
            page.Controls.Add(bar);

            AddButton(bar, "扫描", delegate { ScanDevLibs(); }, 8, 6, 70);
            AddButton(bar, "安装所选", delegate { InstallDevLibs(false); }, 84, 6, 90);
            AddButton(bar, "安装推荐库", delegate { InstallDevLibs(true); }, 180, 6, 100);
            AddButton(bar, "卸载所选", delegate { RemoveDevLibs(); }, 286, 6, 90);
            AddButton(bar, "复制引用清单", delegate { CopyRefList(); }, 382, 6, 110);
            AddButton(bar, "生成模板工程", delegate { GenerateDevTemplate(); }, 498, 6, 110);
            AddButton(bar, "打开 NaSDev", delegate { OpenDevDir(); }, 614, 6, 110);

            _devStatus = new Label();
            _devStatus.SetBounds(8, 40, 920, 20);
            _devStatus.ForeColor = Color.DimGray;
            bar.Controls.Add(_devStatus);

            Label tip = new Label();
            tip.SetBounds(8, 64, 930, 44);
            tip.Text = "把 mod 常用的引用库统一装到 BepInEx\\NaSDev\\refs：写 mod 时引用这里的 dll 即可，不影响游戏运行。" +
                       "推荐库 = BepInEx / Harmony / MonoMod / Cecil / Unity 基础模块 / Newtonsoft.Json / NaSFoundation API。" +
                       "游戏程序集（Assembly-CSharp）不复制，模板工程直接从 NavalArt_Data\\Managed 引用。";
            tip.ForeColor = Color.DimGray;
            bar.Controls.Add(tip);
        }

        private string DevRoot()
        {
            return GamePath("BepInEx\\NaSDev");
        }

        private string DevRefsDir()
        {
            return Path.Combine(DevRoot(), "refs");
        }

        private void ScanDevLibs()
        {
            _devLibs.Clear();
            AddDevLib("BepInEx.dll", "BepInEx", true, "BepInEx\\core\\BepInEx.dll");
            AddDevLib("BepInEx.Harmony.dll", "BepInEx", true, "BepInEx\\core\\BepInEx.Harmony.dll");
            AddDevLib("BepInEx.Preloader.dll", "BepInEx", false, "BepInEx\\core\\BepInEx.Preloader.dll");
            AddDevLib("0Harmony.dll", "Harmony", true, "BepInEx\\core\\0Harmony.dll");
            AddDevLib("0Harmony20.dll", "Harmony", false, "BepInEx\\core\\0Harmony20.dll");
            AddDevLib("HarmonyXInterop.dll", "Harmony", true, "BepInEx\\core\\HarmonyXInterop.dll");
            AddDevLib("MonoMod.RuntimeDetour.dll", "MonoMod", true, "BepInEx\\core\\MonoMod.RuntimeDetour.dll");
            AddDevLib("MonoMod.Utils.dll", "MonoMod", true, "BepInEx\\core\\MonoMod.Utils.dll");
            AddDevLib("Mono.Cecil.dll", "Cecil", true, "BepInEx\\core\\Mono.Cecil.dll");
            AddDevLib("Mono.Cecil.Rocks.dll", "Cecil", true, "BepInEx\\core\\Mono.Cecil.Rocks.dll");
            AddDevLib("Mono.Cecil.Pdb.dll", "Cecil", true, "BepInEx\\core\\Mono.Cecil.Pdb.dll");
            AddDevLib("Mono.Cecil.Mdb.dll", "Cecil", false, "BepInEx\\core\\Mono.Cecil.Mdb.dll");
            AddDevLib("UnityEngine.CoreModule.dll", "Unity", true, "NavalArt_Data\\Managed\\UnityEngine.CoreModule.dll");
            AddDevLib("UnityEngine.IMGUIModule.dll", "Unity", true, "NavalArt_Data\\Managed\\UnityEngine.IMGUIModule.dll");
            AddDevLib("UnityEngine.UIModule.dll", "Unity", true, "NavalArt_Data\\Managed\\UnityEngine.UIModule.dll");
            AddDevLib("UnityEngine.TextRenderingModule.dll", "Unity", true, "NavalArt_Data\\Managed\\UnityEngine.TextRenderingModule.dll");
            AddDevLib("UnityEngine.PhysicsModule.dll", "Unity", true, "NavalArt_Data\\Managed\\UnityEngine.PhysicsModule.dll");
            AddDevLib("UnityEngine.ParticleSystemModule.dll", "Unity", true, "NavalArt_Data\\Managed\\UnityEngine.ParticleSystemModule.dll");
            AddDevLib("UnityEngine.AudioModule.dll", "Unity", false, "NavalArt_Data\\Managed\\UnityEngine.AudioModule.dll");
            AddDevLib("Newtonsoft.Json.dll", "第三方", true, "NavalArt_Data\\Managed\\Newtonsoft.Json.dll");
            AddDevLib("Newtonsoft.Json.UnityConverters.dll", "第三方", false, "NavalArt_Data\\Managed\\Newtonsoft.Json.UnityConverters.dll");
            AddDevLib("NaSFoundation.dll", "框架 API", true, "BepInEx\\plugins\\NaSFoundation.dll");
            AddDevLib("Assembly-CSharp.dll", "游戏（参考）", false, "NavalArt_Data\\Managed\\Assembly-CSharp.dll");
            AddDevLib("Assembly-CSharp-firstpass.dll", "游戏（参考）", false, "NavalArt_Data\\Managed\\Assembly-CSharp-firstpass.dll");
            AddDevLib("VanillaUi.cs", "原版 UI 组件", true, "BepInEx\\NaSDev\\ui\\VanillaUi.cs");
            AddDevLib("VanillaSkin.cs", "原版 UI 组件", true, "BepInEx\\NaSDev\\ui\\VanillaSkin.cs");
            AddDevLib("原版UI组件说明.md", "原版 UI 组件", false, "BepInEx\\NaSDev\\ui\\原版UI组件说明.md");

            _devList.BeginUpdate();
            _devList.Items.Clear();
            int avail = 0;
            int inst = 0;
            foreach (DevLib d in _devLibs)
            {
                ListViewItem it = new ListViewItem(d.Name);
                it.SubItems.Add(d.Category);
                it.SubItems.Add(d.Version);
                it.SubItems.Add(d.Available ? (d.Size / 1024).ToString() + " KB" : "-");
                it.SubItems.Add(d.Installed ? "已安装" : (d.Available ? "可用" : "缺失"));
                it.SubItems.Add(d.Source);
                it.Tag = d;
                if (!d.Available) it.ForeColor = Color.Gray;
                else if (d.Installed) it.ForeColor = Color.DarkGreen;
                _devList.Items.Add(it);
                if (d.Available) avail++;
                if (d.Installed) inst++;
            }
            _devList.EndUpdate();
            _devStatus.Text = "引用库目录：" + DevRefsDir() + "    可用 " + avail + " / 已安装 " + inst + "（共 " + _devLibs.Count + " 项）";
            if (avail == 0) Log("没找到可用的引用库：请确认游戏目录正确、BepInEx 已安装。");
        }

        private void AddDevLib(string name, string category, bool recommended, string relPath)
        {
            DevLib d = new DevLib();
            d.Name = name;
            d.Category = category;
            d.Recommended = recommended;
            d.RelPath = relPath;
            d.Source = Path.Combine(_cfg.GameDir == null ? "" : _cfg.GameDir, relPath);
            d.Available = _cfg.GameDir.Length > 0 && File.Exists(d.Source);
            d.Version = "?";
            d.Size = 0;
            if (d.Available)
            {
                try
                {
                    FileInfo fi = new FileInfo(d.Source);
                    d.Size = fi.Length;
                    if (!name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                    {
                        d.Version = "源码";
                    }
                    else
                    {
                        AssemblyName an = AssemblyName.GetAssemblyName(d.Source);
                        d.Version = an.Version == null ? "?" : an.Version.ToString();
                    }
                }
                catch { d.Version = "（无法读取）"; }
                string dest = Path.Combine(DevRefsDir(), name);
                try { d.Installed = File.Exists(dest) && new FileInfo(dest).Length == d.Size; }
                catch { d.Installed = false; }
            }
            _devLibs.Add(d);
        }

        private void InstallDevLibs(bool recommendedOnly)
        {
            if (_cfg.GameDir.Length == 0) { Log("先选择游戏目录。"); return; }
            Directory.CreateDirectory(DevRefsDir());
            List<DevLib> targets = new List<DevLib>();
            if (recommendedOnly)
            {
                foreach (DevLib d in _devLibs) if (d.Recommended && d.Available) targets.Add(d);
            }
            else
            {
                foreach (ListViewItem it in _devList.SelectedItems)
                {
                    DevLib d = it.Tag as DevLib;
                    if (d != null && d.Available) targets.Add(d);
                }
                if (targets.Count == 0) { Log("先在列表里选择要安装的库（按住 Ctrl 可多选）。"); return; }
            }
            int ok = 0;
            foreach (DevLib d in targets)
            {
                try
                {
                    File.Copy(d.Source, Path.Combine(DevRefsDir(), d.Name), true);
                    ok++;
                }
                catch (Exception ex) { Log("安装 " + d.Name + " 失败：" + ex.Message); }
            }
            WriteRefsManifest();
            Log("已安装 " + ok + " 个引用库 → " + DevRefsDir() + "（清单 devlibs.txt，引用参数 refs.txt）");
            ScanDevLibs();
        }

        private void RemoveDevLibs()
        {
            int n = 0;
            foreach (ListViewItem it in _devList.SelectedItems)
            {
                DevLib d = it.Tag as DevLib;
                if (d == null) continue;
                string dest = Path.Combine(DevRefsDir(), d.Name);
                if (File.Exists(dest))
                {
                    try { File.Delete(dest); n++; }
                    catch (Exception ex) { Log("删除 " + d.Name + " 失败：" + ex.Message); }
                }
            }
            WriteRefsManifest();
            Log("已卸载 " + n + " 个引用库（refs.txt / devlibs.txt 已同步）。");
            ScanDevLibs();
        }

        private void WriteRefsManifest()
        {
            Directory.CreateDirectory(DevRefsDir());
            List<string> refLines = new List<string>();
            List<string> manLines = new List<string>();
            string[] installed = Directory.Exists(DevRefsDir()) ? Directory.GetFiles(DevRefsDir(), "*.dll") : new string[0];
            Array.Sort(installed, StringComparer.OrdinalIgnoreCase);
            foreach (string f in installed)
            {
                refLines.Add("/r:\"" + f + "\"");
                string v = "?";
                try { AssemblyName an = AssemblyName.GetAssemblyName(f); v = an.Version == null ? "?" : an.Version.ToString(); }
                catch { }
                string src = "";
                foreach (DevLib d in _devLibs)
                    if (d.Name.Equals(Path.GetFileName(f), StringComparison.OrdinalIgnoreCase)) src = d.RelPath;
                manLines.Add(Path.GetFileName(f) + " | " + v + " | " + new FileInfo(f).Length + " | " + Sha256(f) + " | " + src);
            }
            File.WriteAllLines(Path.Combine(DevRoot(), "refs.txt"), refLines.ToArray(), new UTF8Encoding(true));
            List<string> head = new List<string>();
            head.Add("# NaSDev 已装引用库（NaSLauncher 生成，可手工追加）");
            head.Add("# 名称 | 版本 | 字节 | SHA256 | 游戏内来源");
            head.AddRange(manLines);
            File.WriteAllLines(Path.Combine(DevRoot(), "devlibs.txt"), head.ToArray(), new UTF8Encoding(true));
        }

        private void CopyRefList()
        {
            if (_cfg.GameDir.Length == 0) { Log("先选择游戏目录。"); return; }
            List<string> lines = new List<string>();
            string refs = DevRefsDir();
            if (Directory.Exists(refs))
            {
                string[] fs = Directory.GetFiles(refs, "*.dll");
                Array.Sort(fs, StringComparer.OrdinalIgnoreCase);
                foreach (string f in fs) lines.Add("/r:\"" + f + "\"");
            }
            string managed = GamePath("NavalArt_Data\\Managed");
            string[] extra = new string[] { "Assembly-CSharp.dll", "UnityEngine.CoreModule.dll", "UnityEngine.IMGUIModule.dll", "UnityEngine.UIModule.dll" };
            foreach (string e in extra)
            {
                string p = Path.Combine(managed, e);
                if (File.Exists(p)) lines.Add("/r:\"" + p + "\"");
            }
            try
            {
                Clipboard.SetText(string.Join(Environment.NewLine, lines.ToArray()));
                Log("已复制 " + lines.Count + " 条引用参数到剪贴板（可直接贴到 csc 命令行）。");
            }
            catch (Exception ex) { Log("复制失败：" + ex.Message); }
        }

        private void GenerateDevTemplate()
        {
            if (_cfg.GameDir.Length == 0) { Log("先选择游戏目录。"); return; }
            string dir = Path.Combine(DevRoot(), "模板");
            Directory.CreateDirectory(dir);

            StringBuilder man = new StringBuilder();
            man.AppendLine("# 我的 mod（NaSFoundation）");
            man.AppendLine("id = my.mod");
            man.AppendLine("name = 我的 mod");
            man.AppendLine("version = 0.1.0");
            man.AppendLine("author = 你的名字");
            man.AppendLine("description = 用 NaSFoundation 写的示例 mod");
            man.AppendLine("entry = MyMod.dll");
            man.AppendLine("enabled = 1");
            man.AppendLine("# 必需依赖写 id，逗号分隔");
            man.AppendLine("dependencies =");
            man.AppendLine("# 可选依赖：装了就用，不装也能跑");
            man.AppendLine("optionalDependencies =");
            man.AppendLine("# 1 = 框架加载时自动扫描 [HarmonyPatch] 类并打补丁；0 = 自己打");
            man.AppendLine("autoPatch = 0");
            File.WriteAllText(Path.Combine(dir, "mod.info"), man.ToString(), new UTF8Encoding(true));

            StringBuilder cs = new StringBuilder();
            cs.AppendLine("using System;");
            cs.AppendLine("using NaSFoundation;");
            cs.AppendLine("");
            cs.AppendLine("public sealed class MyMod : NaSMod");
            cs.AppendLine("{");
            cs.AppendLine("    public override void OnLoad()");
            cs.AppendLine("    {");
            cs.AppendLine("        Context.LogInfo(\"MyMod 已加载：\" + Info.Name + \" \" + Info.Version);");
            cs.AppendLine("        // 注册服务：别的 mod 用 GetService 就能拿到，不是必要前置");
            cs.AppendLine("        Context.RegisterService(\"my.mod.api\", this);");
            cs.AppendLine("    }");
            cs.AppendLine("");
            cs.AppendLine("    public override void OnUpdate()");
            cs.AppendLine("    {");
            cs.AppendLine("        // 每帧调用；重活请自己节流");
            cs.AppendLine("    }");
            cs.AppendLine("");
            cs.AppendLine("    public override void OnUnload()");
            cs.AppendLine("    {");
            cs.AppendLine("        Context.LogInfo(\"MyMod 已卸载\");");
            cs.AppendLine("    }");
            cs.AppendLine("}");
            File.WriteAllText(Path.Combine(dir, "MyMod.cs"), cs.ToString(), new UTF8Encoding(true));

            StringBuilder b = new StringBuilder();
            b.AppendLine("# 编译示例：把 MyMod.cs 编成 MyMod.dll");
            b.AppendLine("$ErrorActionPreference = 'Stop'");
            b.AppendLine("$game = '" + _cfg.GameDir.Replace("'", "''") + "'");
            b.AppendLine("$refs = Join-Path $game 'BepInEx\\NaSDev\\refs'");
            b.AppendLine("$managed = Join-Path $game 'NavalArt_Data\\Managed'");
            b.AppendLine("$csc = 'C:\\Windows\\Microsoft.NET\\Framework64\\v4.0.30319\\csc.exe'");
            b.AppendLine("$out = Join-Path $PSScriptRoot 'MyMod.dll'");
            b.AppendLine("$cscArgs = @('/target:library','/optimize+','/langversion:5',('/out:' + $out),");
            b.AppendLine("  ('/r:' + (Join-Path $refs 'NaSFoundation.dll')),");
            b.AppendLine("  ('/r:' + (Join-Path $game 'BepInEx\\core\\BepInEx.dll')),");
            b.AppendLine("  ('/r:' + (Join-Path $game 'BepInEx\\core\\0Harmony.dll')),");
            b.AppendLine("  ('/r:' + (Join-Path $managed 'Assembly-CSharp.dll')),");
            b.AppendLine("  ('/r:' + (Join-Path $managed 'UnityEngine.CoreModule.dll')),");
            b.AppendLine("  (Join-Path $PSScriptRoot 'MyMod.cs'))");
            b.AppendLine("& $csc $cscArgs");
            b.AppendLine("if ($LASTEXITCODE -ne 0) { Write-Host '编译失败，请检查引用路径' -ForegroundColor Red; exit 1 }");
            b.AppendLine("Write-Host ('已编译：' + $out)");
            File.WriteAllText(Path.Combine(dir, "build.ps1"), b.ToString(), new UTF8Encoding(true));

            StringBuilder r = new StringBuilder();
            r.AppendLine("NaSFoundation mod 模板");
            r.AppendLine("======================");
            r.AppendLine("");
            r.AppendLine("1. 先在启动器「开发库」页点「安装推荐库」，把引用库装到 BepInEx\\NaSDev\\refs。");
            r.AppendLine("2. 修改 mod.info（id / name / author）与 MyMod.cs。");
            r.AppendLine("3. 运行 build.ps1 生成 MyMod.dll。");
            r.AppendLine("4. 把整个文件夹（mod.info + MyMod.dll）复制到 BepInEx\\NaSMods\\，或打包 zip 用启动器安装。");
            r.AppendLine("5. 启动游戏看 BepInEx\\LogOutput.log 里的 [NaSFoundation] 记录。");
            r.AppendLine("");
            r.AppendLine("框架 API 见 NaSFoundation_README.md 与 NaSApi；有兼容接口时用 RegisterService / GetService 互通。");
            File.WriteAllText(Path.Combine(dir, "README.txt"), r.ToString(), new UTF8Encoding(true));

            // 原版 UI 组件（源码）：一起放进模板，编译时编进自己的 mod 里
            try
            {
                string uiSrc = Path.Combine(DevRoot(), "ui");
                string uiDst = Path.Combine(dir, "ui");
                if (Directory.Exists(uiSrc))
                {
                    Directory.CreateDirectory(uiDst);
                    foreach (string f in Directory.GetFiles(uiSrc, "*.cs"))
                        File.Copy(f, Path.Combine(uiDst, Path.GetFileName(f)), true);
                    foreach (string f in Directory.GetFiles(uiSrc, "*.md"))
                        File.Copy(f, Path.Combine(uiDst, Path.GetFileName(f)), true);

                    StringBuilder ex = new StringBuilder();
                    ex.AppendLine("// 原版风格面板示例：编译前把 ui\\VanillaUi.cs 一起编进本工程（见 build.ps1）");
                    ex.AppendLine("using System;");
                    ex.AppendLine("using NaSFoundation;");
                    ex.AppendLine("using NavalSuite;");
                    ex.AppendLine("using UnityEngine;");
                    ex.AppendLine("");
                    ex.AppendLine("public sealed class UiExample : NaSMod");
                    ex.AppendLine("{");
                    ex.AppendLine("    private VanillaUi.Panel _panel;");
                    ex.AppendLine("    private bool _visible;");
                    ex.AppendLine("");
                    ex.AppendLine("    public override void OnLoad()");
                    ex.AppendLine("    {");
                    ex.AppendLine("        Context.LogInfo(\"UiExample：打开面板看原版 UI 组件\");");
                    ex.AppendLine("    }");
                    ex.AppendLine("");
                    ex.AppendLine("    public override void OnUpdate()");
                    ex.AppendLine("    {");
                    ex.AppendLine("        if (Input.GetKeyDown(KeyCode.F9)) _visible = !_visible;");
                    ex.AppendLine("        if (!_visible) { if (_panel != null) { VanillaUi.Close(_panel); _panel = null; } return; }");
                    ex.AppendLine("        if (_panel == null) Build();");
                    ex.AppendLine("        if (_panel != null) _panel.SetVisible(true);");
                    ex.AppendLine("    }");
                    ex.AppendLine("");
                    ex.AppendLine("    private void Build()");
                    ex.AppendLine("    {");
                    ex.AppendLine("        _panel = VanillaUi.CreatePanel(\"我的原版风面板\", 320f, 120f, 420f, 260f, delegate { _visible = false; _panel = null; });");
                    ex.AppendLine("        if (_panel == null) return;");
                    ex.AppendLine("        VanillaUi.Label(_panel, 12f, 30f, 396f, 22f, \"这一段是原版字体与配色的文本\", 13);");
                    ex.AppendLine("        VanillaUi.Toggle(_panel, 12f, 60f, 260f, 24f, \"一个原版开关\", true, delegate (bool on) { Context.LogInfo(\"开关 = \" + on); });");
                    ex.AppendLine("        VanillaUi.Input(_panel, 12f, 92f, 240f, 26f, \"可编辑文本\", delegate (string v) { Context.LogInfo(\"输入 = \" + v); });");
                    ex.AppendLine("        VanillaUi.Button(_panel, 12f, 130f, 140f, 30f, \"原版按钮\", delegate { Context.LogInfo(\"点了按钮\"); });");
                    ex.AppendLine("        VanillaUi.Label(_panel, 12f, 176f, 396f, 60f, \"面板/按钮/输入框/开关全部克隆游戏自带预制体，\\n字体、圆角、配色、悬停高亮与原版一致。\", 11);");
                    ex.AppendLine("    }");
                    ex.AppendLine("}");
                    File.WriteAllText(Path.Combine(dir, "UiExample.cs"), ex.ToString(), new UTF8Encoding(true));

                    // build.ps1 重写为「一次编译带上 UI 源码」
                    StringBuilder bb = new StringBuilder();
                    bb.AppendLine("# 编译示例：MyMod.cs + UiExample.cs + ui\\VanillaUi.cs 一起编成 MyMod.dll");
                    bb.AppendLine("$ErrorActionPreference = 'Stop'");
                    bb.AppendLine("$game = '" + _cfg.GameDir.Replace("'", "''") + "'");
                    bb.AppendLine("$refs = Join-Path $game 'BepInEx\\NaSDev\\refs'");
                    bb.AppendLine("$managed = Join-Path $game 'NavalArt_Data\\Managed'");
                    bb.AppendLine("$csc = 'C:\\Windows\\Microsoft.NET\\Framework64\\v4.0.30319\\csc.exe'");
                    bb.AppendLine("$out = Join-Path $PSScriptRoot 'MyMod.dll'");
                    bb.AppendLine("$cscArgs = @('/target:library','/optimize+','/langversion:5',('/out:' + $out),");
                    bb.AppendLine("  ('/r:' + (Join-Path $refs 'NaSFoundation.dll')),");
                    bb.AppendLine("  ('/r:' + (Join-Path $game 'BepInEx\\core\\BepInEx.dll')),");
                    bb.AppendLine("  ('/r:' + (Join-Path $game 'BepInEx\\core\\0Harmony.dll')),");
                    bb.AppendLine("  ('/r:' + (Join-Path $managed 'Assembly-CSharp.dll')),");
                    bb.AppendLine("  ('/r:' + (Join-Path $managed 'UnityEngine.CoreModule.dll')),");
                    bb.AppendLine("  ('/r:' + (Join-Path $managed 'UnityEngine.UI.dll')),");
                    bb.AppendLine("  ('/r:' + (Join-Path $managed 'UnityEngine.UIModule.dll')),");
                    bb.AppendLine("  ('/r:' + (Join-Path $managed 'UnityEngine.TextRenderingModule.dll')),");
                    bb.AppendLine("  ('/r:' + (Join-Path $managed 'UnityEngine.IMGUIModule.dll')),");
                    bb.AppendLine("  ('/r:' + (Join-Path $managed 'UnityEngine.InputLegacyModule.dll')),");
                    bb.AppendLine("  (Join-Path $PSScriptRoot 'MyMod.cs'),");
                    bb.AppendLine("  (Join-Path $PSScriptRoot 'UiExample.cs'),");
                    bb.AppendLine("  (Join-Path $PSScriptRoot 'ui\\VanillaUi.cs'),");
                    bb.AppendLine("  (Join-Path $PSScriptRoot 'ui\\VanillaSkin.cs'))");
                    bb.AppendLine("& $csc $cscArgs");
                    bb.AppendLine("if ($LASTEXITCODE -ne 0) { Write-Host '编译失败，请检查引用路径' -ForegroundColor Red; exit 1 }");
                    bb.AppendLine("Write-Host ('已编译：' + $out)");
                    File.WriteAllText(Path.Combine(dir, "build.ps1"), bb.ToString(), new UTF8Encoding(true));
                }
            }
            catch (Exception ex) { Log("复制原版 UI 组件失败：" + ex.Message); }

            Log("已生成模板工程：" + dir + "（mod.info / MyMod.cs / build.ps1 / README.txt / ui\\ 原版 UI 组件）");
            try { Process.Start("explorer.exe", dir); }
            catch { }
        }

        private void OpenDevDir()
        {
            string p = DevRoot();
            try { Directory.CreateDirectory(p); }
            catch { }
            if (!Directory.Exists(p)) { Log("无法创建目录：" + p); return; }
            Process.Start("explorer.exe", p);
        }
        private void DownloadBepInEx()
        {
            string url = _urlBox.Text.Trim();
            if (url.Length == 0) { Log("先填写 BepInEx 下载地址。"); return; }
            if (_cfg.GameDir.Length == 0) { Log("先选择游戏目录。"); return; }
            try
            {
                Log("开始下载：" + url);
                string temp = Path.Combine(Path.GetTempPath(), "nas_bep_" + Guid.NewGuid().ToString("N") + ".zip");
                using (WebClient wc = new WebClient())
                {
                    wc.Headers.Add("User-Agent", "NaSLauncher/1.1");
                    wc.DownloadFile(url, temp);
                }
                Log("下载完成：" + new FileInfo(temp).Length + " 字节，开始解压。");
                string tmpDir = Path.Combine(Path.GetTempPath(), "nas_bep_" + Guid.NewGuid().ToString("N"));
                ZipFile.ExtractToDirectory(temp, tmpDir);
                string bep = FindDeepDir(tmpDir, "BepInEx");
                if (bep == null) { Log("压缩包里没有 BepInEx 目录，未安装。"); return; }
                string dest = GamePath("BepInEx");
                if (Directory.Exists(dest)) Log("游戏目录已有 BepInEx，将覆盖同名文件。");
                CopyDir(bep, dest);
                string winhttp = FindDeepFile(tmpDir, "winhttp.dll");
                if (winhttp != null) File.Copy(winhttp, GamePath("winhttp.dll"), true);
                Log("BepInEx 已安装到游戏目录。");
                RefreshAll();
            }
            catch (Exception ex) { Log("下载/安装失败（可手动解压 BepInEx）：" + ex.Message); }
        }

        private static string FindDeepDir(string root, string name)
        {
            foreach (string d in Directory.GetDirectories(root))
            {
                if (Path.GetFileName(d).Equals(name, StringComparison.OrdinalIgnoreCase)) return d;
                string sub = FindDeepDir(d, name);
                if (sub != null) return sub;
            }
            return null;
        }

        private void LaunchGame()
        {
            if (_cfg.GameDir.Length == 0) { Log("先选择游戏目录。"); return; }
            string exe = Path.Combine(_cfg.GameDir, "NavalArt.exe");
            if (!File.Exists(exe)) { Log("找不到 NavalArt.exe：" + exe); return; }
            try
            {
                Process.Start(new ProcessStartInfo { FileName = exe, WorkingDirectory = _cfg.GameDir });
                Log("已启动游戏。");
            }
            catch (Exception ex) { Log("启动失败：" + ex.Message); }
        }

        // 启动器随包带 Mono.Cecil（放 exe 同目录）；没有就退回游戏 BepInEx\core 里的那份。
        /// <summary>从启动器目录或 BepInEx 加载 Mono.Cecil。</summary>
        internal static Assembly ResolveCecil(object sender, ResolveEventArgs args)
        {
            try
            {
                if (args == null || args.Name == null) return null;
                if (args.Name.IndexOf("Mono.Cecil", StringComparison.OrdinalIgnoreCase) < 0) return null;
                string simple = args.Name.Split(',')[0].Trim();
                string exeDir = Path.GetDirectoryName(Application.ExecutablePath);
                string game = "";
                try { game = LauncherConfig.Load(Path.Combine(exeDir, "NaSLauncher.ini")).GameDir ?? ""; } catch { }
                if (game.Length == 0) game = Environment.GetEnvironmentVariable("NAVALART_DIR") ?? "";
                string[] cands = new string[]
                {
                    Path.Combine(exeDir, simple + ".dll"),
                    Path.Combine(exeDir, "Mono.Cecil.dll"),
                    Path.Combine(exeDir, @"BepInEx\core\" + simple + ".dll"),
                    game.Length > 0 ? Path.Combine(game, @"BepInEx\core\" + simple + ".dll") : ""
                };
                foreach (string c in cands)
                {
                    if (c.Length > 0 && File.Exists(c)) return Assembly.LoadFrom(c);
                }
            }
            catch { }
            return null;
        }
    }

    /// <summary>启动器入口。</summary>
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            AppDomain.CurrentDomain.AssemblyResolve += MainForm.ResolveCecil;
            if (args != null && args.Length > 0 && args[0].ToLowerInvariant().StartsWith("csp-"))
            {
                return CspTab.RunCli(args);
            }
            if (args != null && args.Length > 0 && args[0].ToLowerInvariant().StartsWith("reshade-"))
            {
                return ReShadeCli(args);
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
            return 0;
        }

        /// <summary>光影（ReShade）的命令行入口，便于脚本验证：
        /// reshade-status &lt;gameDir&gt; / reshade-write &lt;gameDir&gt; / reshade-uninstall &lt;gameDir&gt;
        /// / reshade-install &lt;gameDir&gt; [setupExe]</summary>
        private static int ReShadeCli(string[] args)
        {
            string cmd = args[0].ToLowerInvariant();
            string game = args.Length > 1 ? args[1] : null;
            Action<string> log = delegate (string m) { Console.WriteLine(m); };
            if (string.IsNullOrEmpty(game)) { Console.WriteLine("用法: " + cmd + " <游戏目录> [setupExe]"); return 2; }

            if (cmd == "reshade-status") { Console.WriteLine(ReShadeSetup.Status(game)); return 0; }
            if (cmd == "reshade-write") { return ReShadeSetup.WriteShaders(game, log) ? 0 : 1; }
            if (cmd == "reshade-uninstall") { return ReShadeSetup.Uninstall(game, log) ? 0 : 1; }
            if (cmd == "reshade-install")
            {
                string setup = args.Length > 2 ? args[2] : null;
                return ReShadeSetup.Install(game, setup, log) ? 0 : 1;
            }
            Console.WriteLine("不认识的命令: " + cmd);
            return 2;
        }
    }
}
