using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace NaSLauncher
{
    /// <summary>
    /// 光影（ReShade）安装与预设（m23306）。
    ///
    /// 属于“对原游戏的修改”，所以放在启动器里：装 dxgi.dll、写 ReShade.ini、
    /// 铺一份自带的自研着色器（NavalSuite.fx，不依赖 reshade-shaders 仓库）和预设。
    /// 插件本身不碰 ReShade；它只管游戏内的光照参数。
    /// </summary>
    internal static class ReShadeSetup
    {
        /// <summary>ReShade 代理 DLL 名。</summary>
        internal const string DllName = "dxgi.dll";
        /// <summary>ReShade 配置文件名。</summary>
        internal const string IniName = "ReShade.ini";
        /// <summary>预设文件名。</summary>
        internal const string PresetName = "ReShadePreset.ini";
        /// <summary>着色器目录相对路径。</summary>
        internal const string ShaderDirRel = @"reshade-shaders\Shaders";
        /// <summary>插件着色器文件名。</summary>
        internal const string ShaderName = "NavalSuite.fx";

        private const string ShaderSource = @"/*
    NavalSuite 光影（ReShade FX，独立自包含，不需要 reshade-shaders 仓库）
    目标：压掉“塑料感”，把明暗拉开，夜里偏冷、灯条和舷窗更跳。
*/

texture2D texBackbuffer : COLOR;
sampler2D sBackbuffer { Texture = texBackbuffer; };

uniform float Exposure <
    ui_type = ""slider""; ui_min = -1.0; ui_max = 1.0; ui_step = 0.01;
    ui_label = ""曝光 (EV)"";
> = 0.0;

uniform float Contrast <
    ui_type = ""slider""; ui_min = 0.5; ui_max = 2.0; ui_step = 0.01;
    ui_label = ""对比"";
> = 1.12;

uniform float BlackPoint <
    ui_type = ""slider""; ui_min = 0.0; ui_max = 0.10; ui_step = 0.001;
    ui_label = ""黑位"";
> = 0.018;

uniform float Saturation <
    ui_type = ""slider""; ui_min = 0.0; ui_max = 2.0; ui_step = 0.01;
    ui_label = ""饱和"";
> = 1.05;

uniform float NightStrength <
    ui_type = ""slider""; ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
    ui_label = ""夜间冷调"";
> = 0.55;

uniform float Vignette <
    ui_type = ""slider""; ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
    ui_label = ""暗角"";
> = 0.22;

uniform float Sharpen <
    ui_type = ""slider""; ui_min = 0.0; ui_max = 1.0; ui_step = 0.01;
    ui_label = ""锐化"";
> = 0.18;

float3 Tonemap(float3 c)
{
    c *= exp2(Exposure);
    c = c / (1.0 + c * 0.55);
    return c;
}

float3 GradeColor(float3 c)
{
    c = (c - 0.42) * Contrast + 0.42;
    c = max(c - BlackPoint, 0.0) / max(1.0 - BlackPoint, 0.001);

    float luma = dot(c, float3(0.2126, 0.7152, 0.0722));
    float nightMask = saturate(1.0 - luma * 2.2) * NightStrength;
    c = lerp(c, float3(c.r * 0.86, c.g * 0.94, c.b * 1.18), nightMask);

    c = lerp(luma.xxx, c, Saturation);
    return saturate(c);
}

float3 SharpenPass(float2 uv, float3 base)
{
    if (Sharpen <= 0.001) return base;
    float2 px = 1.0 / float2(BUFFER_WIDTH, BUFFER_HEIGHT);
    float3 blur = tex2D(sBackbuffer, uv + float2(px.x, 0.0)).rgb
                + tex2D(sBackbuffer, uv - float2(px.x, 0.0)).rgb
                + tex2D(sBackbuffer, uv + float2(0.0, px.y)).rgb
                + tex2D(sBackbuffer, uv - float2(0.0, px.y)).rgb;
    blur *= 0.25;
    return saturate(base + (base - blur) * Sharpen * 1.6);
}

void NavalSuiteVS(uint id : SV_VertexID, out float4 pos : SV_Position, out float2 uv : TEXCOORD0)
{
    uv = float2((id << 1) & 2, id & 2);
    pos = float4(uv * float2(2, -2) + float2(-1, 1), 0, 1);
}

float4 NavalSuitePS(float4 pos : SV_Position, float2 uv : TEXCOORD0) : SV_Target
{
    float3 c = tex2D(sBackbuffer, uv).rgb;
    c = Tonemap(c);
    c = GradeColor(c);
    c = SharpenPass(uv, c);

    float2 d = uv - 0.5;
    float v = saturate(dot(d, d) * 2.2);
    c *= lerp(1.0, 1.0 - Vignette, v);

    return float4(c, 1.0);
}

technique NavalSuite <
    ui_label = ""NavalSuite 光影"";
>
{
    pass
    {
        VertexShader = NavalSuiteVS;
        PixelShader = NavalSuitePS;
    }
}
";

        private const string PresetSource = @"PreprocessorDefinitions=RESHADE_DEPTH_LINEARIZATION_FAR_PLANE=1000.0,RESHADE_DEPTH_INPUT_IS_UPSIDE_DOWN=0,RESHADE_DEPTH_INPUT_IS_REVERSED=1,RESHADE_DEPTH_INPUT_IS_LOGARITHMIC=0
Techniques=NavalSuite@NavalSuite.fx
TechniqueSorting=NavalSuite@NavalSuite.fx

[NavalSuite.fx]
Exposure=0.000000
Contrast=1.140000
BlackPoint=0.020000
Saturation=1.060000
NightStrength=0.620000
Vignette=0.240000
Sharpen=0.200000
";

        /// <summary>拼出代理 DLL 路径。</summary>
        internal static string DllPath(string gameDir) { return Path.Combine(gameDir, DllName); }
        /// <summary>拼出 ReShade 配置路径。</summary>
        internal static string IniPath(string gameDir) { return Path.Combine(gameDir, IniName); }
        /// <summary>拼出预设文件路径。</summary>
        internal static string PresetPath(string gameDir) { return Path.Combine(gameDir, PresetName); }
        /// <summary>拼出着色器目录。</summary>
        internal static string ShaderDir(string gameDir) { return Path.Combine(gameDir, ShaderDirRel); }
        /// <summary>拼出插件着色器路径。</summary>
        internal static string ShaderPath(string gameDir) { return Path.Combine(ShaderDir(gameDir), ShaderName); }

        /// <summary>状态：未安装 / 已安装但没有本插件的预设 / 已装好。</summary>
        internal static string Status(string gameDir)
        {
            try
            {
                if (string.IsNullOrEmpty(gameDir) || !Directory.Exists(gameDir)) return "找不到游戏目录";
                if (!File.Exists(DllPath(gameDir))) return "未安装（没有 dxgi.dll）";
                if (!File.Exists(ShaderPath(gameDir)) || !File.Exists(PresetPath(gameDir)))
                    return "ReShade 已装，但缺少 NavalSuite 预设（点「写入预设与着色器」）";
                return "已安装（dxgi.dll + NavalSuite 预设）";
            }
            catch (Exception e) { return "检测失败: " + e.Message; }
        }

        /// <summary>写/覆盖着色器与预设，并把 ReShade.ini 指向它。</summary>
        internal static bool WriteShaders(string gameDir, Action<string> log)
        {
            try
            {
                Directory.CreateDirectory(ShaderDir(gameDir));
                File.WriteAllText(ShaderPath(gameDir), ShaderSource, new UTF8Encoding(false));
                File.WriteAllText(PresetPath(gameDir), PresetSource, new UTF8Encoding(false));
                PatchIni(gameDir);
                log("已写入着色器：" + ShaderPath(gameDir));
                log("已写入预设：" + PresetPath(gameDir));
                return true;
            }
            catch (Exception e)
            {
                log("写入预设失败: " + e.Message);
                return false;
            }
        }

        private static void PatchIni(string gameDir)
        {
            string ini = IniPath(gameDir);
            string text = File.Exists(ini) ? File.ReadAllText(ini) : "[GENERAL]\r\n";
            if (text.IndexOf("PresetPath", StringComparison.Ordinal) < 0)
                text = text.Replace("[GENERAL]", "[GENERAL]\r\nPresetPath=.\\" + PresetName);
            text = ReplaceLine(text, "EffectSearchPaths", "EffectSearchPaths=.\\" + ShaderDirRel.Replace('/', '\\'));
            text = ReplaceLine(text, "TextureSearchPaths", "TextureSearchPaths=.\\reshade-shaders\\Textures");
            File.WriteAllText(ini, text, new UTF8Encoding(false));
        }

        private static string ReplaceLine(string text, string key, string newLine)
        {
            var lines = text.Replace("\r\n", "\n").Split('\n');
            bool done = false;
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].StartsWith(key + "=", StringComparison.OrdinalIgnoreCase))
                {
                    lines[i] = newLine;
                    done = true;
                }
            }
            string result = string.Join("\r\n", lines);
            if (!done) result = result + "\r\n" + newLine + "\r\n";
            return result;
        }

        /// <summary>用官方 Setup 的无声安装模式装 dxgi.dll，然后写预设。</summary>
        internal static bool Install(string gameDir, string setupExe, Action<string> log)
        {
            try
            {
                if (string.IsNullOrEmpty(gameDir) || !Directory.Exists(gameDir)) { log("游戏目录不存在"); return false; }
                string gameExe = Path.Combine(gameDir, "NavalArt.exe");
                if (!File.Exists(gameExe)) { log("没找到 NavalArt.exe，先确认游戏目录"); return false; }
                if (string.IsNullOrEmpty(setupExe) || !File.Exists(setupExe))
                {
                    setupExe = FindSetup(gameDir);
                    if (setupExe == null) setupExe = DownloadSetup(log);
                    if (setupExe == null) { log("没找到也下载不到 ReShade Setup，请在上面填路径（形如 ReShade_Setup_6.8.0_Addon.exe）"); return false; }
                }

                log("开始安装 ReShade：" + setupExe);
                var psi = new ProcessStartInfo(setupExe);
                psi.Arguments = "--headless --api dxgi \"" + gameExe + "\"";
                psi.UseShellExecute = false;
                psi.WorkingDirectory = Path.GetDirectoryName(setupExe);
                using (Process p = Process.Start(psi))
                {
                    if (p != null) p.WaitForExit(120000);
                }

                if (!File.Exists(DllPath(gameDir)))
                {
                    log("Setup 返回了，但没看到 dxgi.dll —— 可能被杀软拦了，或者 Setup 版本不支持 --headless");
                    return false;
                }
                log("dxgi.dll 已就位（" + new FileInfo(DllPath(gameDir)).Length + " 字节）");
                return WriteShaders(gameDir, log);
            }
            catch (Exception e)
            {
                log("安装失败: " + e.Message);
                return false;
            }
        }

        /// <summary>卸载：dxgi.dll / ReShade.ini / 日志 / 预设 / 我们写的着色器，先备份到 ReShade_backup。</summary>
        internal static bool Uninstall(string gameDir, Action<string> log)
        {
            try
            {
                string backup = Path.Combine(gameDir, "ReShade_backup");
                Directory.CreateDirectory(backup);
                string[] files = { DllName, IniName, "ReShade.log", PresetName };
                for (int i = 0; i < files.Length; i++)
                {
                    string f = Path.Combine(gameDir, files[i]);
                    if (!File.Exists(f)) continue;
                    string dst = Path.Combine(backup, files[i]);
                    if (File.Exists(dst)) File.Delete(dst);
                    File.Move(f, dst);
                }
                string shader = ShaderPath(gameDir);
                if (File.Exists(shader))
                {
                    string dstShader = Path.Combine(backup, ShaderName);
                    if (File.Exists(dstShader)) File.Delete(dstShader);
                    File.Move(shader, dstShader);
                }
                log("已卸载（原文件备份在 " + backup + "），下次启动游戏就是原版画面。");
                return true;
            }
            catch (Exception e)
            {
                log("卸载失败: " + e.Message);
                return false;
            }
        }

        /// <summary>用户指定的 ReShade 6.8.0 Addon 官方下载地址（m24256）。</summary>
        internal const string SetupUrl = "https://reshade.me/downloads/ReShade_Setup_6.8.0_Addon.exe";

        /// <summary>
        /// 没找到本地 Setup 时，从官网下载 6.8.0 Addon 版到临时目录。
        /// 用户要求「设置从 reshade.me 获取」，所以这里做真实下载而不是只提示手放。
        /// </summary>
        internal static string DownloadSetup(Action<string> log)
        {
            try
            {
                string dir = Path.Combine(Path.GetTempPath(), "NaSFoundation");
                Directory.CreateDirectory(dir);
                string dst = Path.Combine(dir, "ReShade_Setup_6.8.0_Addon.exe");
                if (File.Exists(dst) && new FileInfo(dst).Length > 1024 * 1024)
                {
                    log("使用已下载的 Setup：" + dst);
                    return dst;
                }
                log("开始下载 ReShade 6.8.0 Addon：" + SetupUrl);
                using (var wc = new System.Net.WebClient())
                {
                    wc.Headers.Add("User-Agent", "NaSFoundation/1.0");
                    wc.DownloadFile(SetupUrl, dst);
                }
                long len = new FileInfo(dst).Length;
                if (len < 1024 * 1024)
                {
                    log("下载的文件只有 " + len + " 字节，可能不是 Setup（代理/镜像返回了 HTML）");
                    try { File.Delete(dst); } catch { }
                    return null;
                }
                log("下载完成：" + dst + "（" + len + " 字节）");
                return dst;
            }
            catch (Exception e)
            {
                log("下载 ReShade Setup 失败：" + e.Message + "（可以手动下载后填到上面的路径）");
                return null;
            }
        }

        /// <summary>在常见目录里找 ReShade Setup。</summary>
        internal static string FindSetup(string gameDir)
        {
            // 只查系统标准目录 + 游戏目录 + 启动器自身目录，不预设任何本机盘符。
            string[] roots =
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
                Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                Path.GetTempPath(),
                gameDir, AppDomain.CurrentDomain.BaseDirectory
            };
            for (int i = 0; i < roots.Length; i++)
            {
                try
                {
                    if (!Directory.Exists(roots[i])) continue;
                    string[] hits = Directory.GetFiles(roots[i], "ReShade_Setup*.exe", SearchOption.TopDirectoryOnly);
                    if (hits.Length > 0) return hits[0];
                }
                catch { }
            }
            return null;
        }
    }

    /// <summary>「光影（ReShade）」页签。</summary>
    internal static class ReShadeTab
    {
        /// <summary>构建光影页签。</summary>
        internal static TabPage Build(Func<string> gameDir, Action<string> log)
        {
            var page = new TabPage("光影（ReShade）");
            page.Padding = new Padding(8);
            page.BackColor = Color.FromArgb(24, 26, 30);
            page.ForeColor = Color.Gainsboro;

            var top = new TableLayoutPanel();
            top.Dock = DockStyle.Top;
            top.ColumnCount = 4;
            top.RowCount = 3;
            top.Height = 108;
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 92));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 92));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 92));

            var lblStatus = new Label();
            lblStatus.AutoSize = false;
            lblStatus.Dock = DockStyle.Fill;
            lblStatus.TextAlign = ContentAlignment.MiddleLeft;
            lblStatus.ForeColor = Color.FromArgb(255, 190, 120);

            var txtSetup = new TextBox();
            txtSetup.Dock = DockStyle.Fill;
            txtSetup.Text = "";

            var btnFind = new Button();
            btnFind.Text = "自动查找…";
            btnFind.Dock = DockStyle.Fill;
            btnFind.Click += delegate
            {
                string found = ReShadeSetup.FindSetup(gameDir());
                if (found == null) { log("没找到 ReShade_Setup*.exe，请手动指定（例如 <本地目录>\\ReShade_Setup_6.8.0_Addon.exe）"); return; }
                txtSetup.Text = found;
                log("找到 ReShade Setup：" + found);
            };

            var btnBrowse = new Button();
            btnBrowse.Text = "浏览…";
            btnBrowse.Dock = DockStyle.Fill;
            btnBrowse.Click += delegate
            {
                using (var dlg = new OpenFileDialog())
                {
                    dlg.Filter = "ReShade Setup|ReShade_Setup*.exe|exe|*.exe";
                    dlg.Title = "选择 ReShade Setup 安装器";
                    if (dlg.ShowDialog() == DialogResult.OK) txtSetup.Text = dlg.FileName;
                }
            };

            var lblSetup = new Label();
            lblSetup.Text = "Setup";
            lblSetup.Dock = DockStyle.Fill;
            lblSetup.TextAlign = ContentAlignment.MiddleLeft;

            top.Controls.Add(lblSetup, 0, 0);
            top.Controls.Add(txtSetup, 1, 0);
            top.Controls.Add(btnFind, 2, 0);
            top.Controls.Add(btnBrowse, 3, 0);

            var lblState = new Label();
            lblState.Text = "状态";
            lblState.Dock = DockStyle.Fill;
            lblState.TextAlign = ContentAlignment.MiddleLeft;
            top.Controls.Add(lblState, 0, 1);
            top.Controls.Add(lblStatus, 1, 1);
            top.SetColumnSpan(lblStatus, 3);

            var bar = new FlowLayoutPanel();
            bar.Dock = DockStyle.Fill;
            bar.FlowDirection = FlowDirection.LeftToRight;
            bar.WrapContents = false;

            var btnInstall = new Button();
            btnInstall.Text = "安装 ReShade + 预设";
            btnInstall.AutoSize = true;
            btnInstall.Click += delegate
            {
                btnInstall.Enabled = false;
                try
                {
                    bool ok = ReShadeSetup.Install(gameDir(), txtSetup.Text.Trim(), log);
                    log(ok ? "安装完成，进游戏按 Home 可以调参数。" : "安装没有成功，看上面的日志。");
                }
                finally
                {
                    btnInstall.Enabled = true;
                    lblStatus.Text = ReShadeSetup.Status(gameDir());
                }
            };

            var btnWrite = new Button();
            btnWrite.Text = "写入预设与着色器";            btnWrite.AutoSize = true;
            btnWrite.Click += delegate
            {
                ReShadeSetup.WriteShaders(gameDir(), log);
                lblStatus.Text = ReShadeSetup.Status(gameDir());
            };

            var btnUninstall = new Button();
            btnUninstall.Text = "卸载 ReShade";
            btnUninstall.AutoSize = true;
            btnUninstall.Click += delegate
            {
                if (MessageBox.Show("把 dxgi.dll / ReShade.ini / 预设移进 ReShade_backup？\r\n（移走后游戏恢复原版画面）", "卸载 ReShade",
                        MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
                ReShadeSetup.Uninstall(gameDir(), log);
                lblStatus.Text = ReShadeSetup.Status(gameDir());
            };

            var btnOpen = new Button();
            btnOpen.Text = "打开游戏目录";
            btnOpen.AutoSize = true;
            btnOpen.Click += delegate
            {
                try { Process.Start("explorer.exe", gameDir()); } catch { }
            };

            var btnRefresh = new Button();
            btnRefresh.Text = "刷新状态";
            btnRefresh.AutoSize = true;
            btnRefresh.Click += delegate { lblStatus.Text = ReShadeSetup.Status(gameDir()); };

            // m24256：用户要求从这里（reshade.me）获取 6.8.0 Addon 版。
            var btnDownload = new Button();
            btnDownload.Text = "从官网下载 6.8.0 Addon";
            btnDownload.AutoSize = true;
            btnDownload.Click += delegate
            {
                btnDownload.Enabled = false;
                try
                {
                    string path = ReShadeSetup.DownloadSetup(log);
                    if (path != null) txtSetup.Text = path;
                }
                finally { btnDownload.Enabled = true; }
            };

            bar.Controls.Add(btnInstall);
            bar.Controls.Add(btnWrite);
            bar.Controls.Add(btnUninstall);
            bar.Controls.Add(btnOpen);
            bar.Controls.Add(btnRefresh);
            bar.Controls.Add(btnDownload);
            top.Controls.Add(bar, 0, 2);
            top.SetColumnSpan(bar, 4);

            var tip = new Label();
            tip.Dock = DockStyle.Top;
            tip.Height = 132;
            tip.ForeColor = Color.Silver;
            tip.Text = "说明：\r\n" +
                "· ReShade 装成 dxgi.dll + ReShade.ini，是“对原游戏的修改”，所以放在启动器里；插件本身不碰它。\r\n" +
                "· 自带一个自研着色器 NavalSuite.fx（对比/黑位/夜色调/暗角/锐化，一次 pass），不依赖 reshade-shaders 仓库。\r\n" +
                "· 游戏里按 Home 打开 ReShade 面板，可以实时调 Exposure / Contrast / NightStrength。\r\n" +
                "· 游戏内的光照（战斗夜景更黑、灯条更亮更近、阴影更强）由插件负责，两者叠加使用。";

            page.Controls.Add(tip);
            page.Controls.Add(top);
            lblStatus.Text = ReShadeSetup.Status(gameDir());
            return page;
        }
    }
}
