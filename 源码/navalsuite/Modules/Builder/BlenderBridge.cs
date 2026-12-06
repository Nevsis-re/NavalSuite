using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace NavalSuite.Modules.Builder
{
    /// <summary>
    /// 白模导出后直接在建模软件里打开并铺外表面材质（m19680）。
    ///
    /// 以前导出只是生成一个 .obj 文件，用户还得自己去 Blender 里 import、再手动加材质。
    /// 现在：
    ///   1) 读 BepInEx\config\NavalSuite\tools.txt 里的 blender.path（启动器「外部工具」页会写）；
    ///   2) 在 obj 旁边生成一个一次性 Python 脚本：清空场景 → 导入 obj → 建一个灰白
    ///      外表面材质（Principled BSDF）→ 赋给所有网格 → 视角框住模型；
    ///   3) 用 `blender.exe --python 脚本 -- obj` 打开，用户看到的就是带材质的整条船。
    /// 导出文件本身照旧保留（不改变原有工作流）。
    /// </summary>
    internal static class BlenderBridge
    {
        private const string LogTag = "[联动建模] ";
        private const string MaterialName = "NavalSuite_OuterSkin";

        /// <summary>是否启用 Blender 联动。</summary>
        internal static bool Enabled = true;

        /// <summary>最近一次导出的 OBJ 路径。</summary>
        internal static string LastExport = "";

        /// <summary>从 tools.txt 读取 Blender 路径。</summary>
        internal static string ConfiguredBlender()
        {
            try
            {
                string root = Directory.GetParent(Application.dataPath).FullName;
                string file = Path.Combine(root, Path.Combine("BepInEx", Path.Combine("config", Path.Combine("NavalSuite", "tools.txt"))));
                if (!File.Exists(file)) return "";
                string[] lines = File.ReadAllLines(file);
                for (int i = 0; i < lines.Length; i++)
                {
                    string t = lines[i].Trim();
                    if (t.Length == 0 || t.StartsWith("#")) continue;
                    int eq = t.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = t.Substring(0, eq).Trim();
                    if (key != "blender.path") continue;
                    string v = t.Substring(eq + 1).Trim();
                    if (v.Length > 0 && File.Exists(v)) return v;
                }
            }
            catch (Exception) { }
            return "";
        }

        /// <summary>用 Blender 打开导出的 OBJ 文件。</summary>
        internal static bool TryOpen(string objPath)
        {
            if (!Enabled) return false;
            if (string.IsNullOrEmpty(objPath)) return false;
            if (!objPath.EndsWith(".obj", StringComparison.OrdinalIgnoreCase)) return false;
            if (!File.Exists(objPath)) return false;

            string blender = ConfiguredBlender();
            if (blender.Length == 0)
            {
                Log("没配置 Blender 路径：启动器 →「外部工具」→ 指定 blender.exe →「写入游戏 tools.txt」，之后导出会自动在 Blender 打开。");
                return false;
            }

            try
            {
                string py = WriteImportScript(objPath);
                string args = "--python \"" + py + "\" -- \"" + objPath + "\"";
                System.Diagnostics.ProcessStartInfo psi =
                    new System.Diagnostics.ProcessStartInfo(blender, args);
                psi.UseShellExecute = false;
                psi.WorkingDirectory = Path.GetDirectoryName(blender);
                System.Diagnostics.Process.Start(psi);
                LastExport = objPath;
                Log("已请求 Blender 打开并铺好外表面材质：" + objPath);
                return true;
            }
            catch (Exception ex)
            {
                Log("启动 Blender 失败：" + ex.Message + "（文件已正常导出，可手工打开）");
                return false;
            }
        }

        private static string WriteImportScript(string objPath)
        {
            string dir = Path.GetDirectoryName(objPath);
            string py = Path.Combine(dir ?? ".", "navalsuite_import.py");
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# 由 NavalSuite 白模导出生成（一次性脚本，可删）");
            sb.AppendLine("import bpy, sys, os");
            sb.AppendLine("argv = sys.argv");
            sb.AppendLine("path = argv[argv.index('--') + 1] if '--' in argv else ''");
            sb.AppendLine("if not path or not os.path.exists(path):");
            sb.AppendLine("    print('NavalSuite: obj not found ->', path)");
            sb.AppendLine("else:");
            sb.AppendLine("    bpy.ops.wm.read_factory_settings(use_empty=True)");
            sb.AppendLine("    try:");
            sb.AppendLine("        bpy.ops.wm.obj_import(filepath=path)");
            sb.AppendLine("    except Exception:");
            sb.AppendLine("        bpy.ops.import_scene.obj(filepath=path)");
            sb.AppendLine("    mat = bpy.data.materials.new('" + MaterialName + "')");
            sb.AppendLine("    mat.use_nodes = True");
            sb.AppendLine("    bsdf = mat.node_tree.nodes.get('Principled BSDF')");
            sb.AppendLine("    if bsdf:");
            sb.AppendLine("        bsdf.inputs['Base Color'].default_value = (0.72, 0.74, 0.78, 1.0)");
            sb.AppendLine("        bsdf.inputs['Roughness'].default_value = 0.55");
            sb.AppendLine("        bsdf.inputs['Metallic'].default_value = 0.0");
            sb.AppendLine("    for ob in bpy.context.scene.objects:");
            sb.AppendLine("        if ob.type != 'MESH':");
            sb.AppendLine("            continue");
            sb.AppendLine("        if ob.data.materials:");
            sb.AppendLine("            ob.data.materials[0] = mat");
            sb.AppendLine("        else:");
            sb.AppendLine("            ob.data.materials.append(mat)");
            sb.AppendLine("    bpy.context.view_layer.update()");
            sb.AppendLine("    for area in bpy.context.screen.areas:");
            sb.AppendLine("        if area.type == 'VIEW_3D':");
            sb.AppendLine("            for region in area.regions:");
            sb.AppendLine("                if region.type == 'WINDOW':");
            sb.AppendLine("                    override = {'area': area, 'region': region}");
            sb.AppendLine("                    with bpy.context.temp_override(**override):");
            sb.AppendLine("                        bpy.ops.object.select_all(action='SELECT')");
            sb.AppendLine("                        bpy.ops.view3d.view_selected()");
            sb.AppendLine("    print('NavalSuite: imported', path)");
            File.WriteAllText(py, sb.ToString(), new UTF8Encoding(false));
            return py;
        }

        private static void Log(string msg)
        {
            try
            {
                if (Suite.Log != null) Suite.Log.LogInfo(LogTag + msg);
            }
            catch { }
        }
    }
}
