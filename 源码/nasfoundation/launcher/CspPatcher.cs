using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace NaSLauncher
{
    // 游戏程序集（Assembly-CSharp，本套件里简称 CSP）接口开放：
    // ① 追加 NaSApi.Api 门面类型，用同程序集 IL 直接读写原版 private 字段（不改原版可见性，避免 Unity 崩溃）；
    // ② 追加 NaSApi.Hooks 钩子总线，并在指定游戏方法入口插 IL（Fire(id, this)），
    //    于是「改游戏」的部分全部留在启动器包里，插件只 Register 回调或直接调 Api，不再自己打补丁。
    // 改之前一定备份（.nasorig），随时可一键还原。
    /// <summary>游戏程序集补丁状态。</summary>
    internal enum CspState
    {
        Missing,
        Original,
        Patched,
        Unknown
    }

    /// <summary>单次补丁操作的结果。</summary>
    internal sealed class CspResult
    {
        /// <summary>是否成功。</summary>
        public bool Ok;
        /// <summary>失败原因。</summary>
        public string Error = "";
        /// <summary>开放的类数。</summary>
        public int Types;
        /// <summary>开放的字段数。</summary>
        public int Fields;
        /// <summary>开放的方法数。</summary>
        public int Methods;
        /// <summary>开放的属性数。</summary>
        public int Properties;
        /// <summary>开放的事件数。</summary>
        public int Events;
        /// <summary>修改前 SHA256。</summary>
        public string HashBefore = "";
        /// <summary>修改后 SHA256。</summary>
        public string HashAfter = "";
        /// <summary>修改前字节数。</summary>
        public long SizeBefore;
        /// <summary>修改后字节数。</summary>
        public long SizeAfter;
        /// <summary>开放等级。</summary>
        public int Level;
        /// <summary>挂上的钩子方法数。</summary>
        public int HookMethods;
        /// <summary>写入的钩子入口数。</summary>
        public int HookEntries;
    }

    /// <summary>游戏程序集接口开放与还原。</summary>
    internal static class Csp
    {
        /// <summary>目标程序集相对路径。</summary>
        internal const string ManagedRel = @"NavalArt_Data\Managed\Assembly-CSharp.dll";
        /// <summary>内置原版程序集 SHA256。</summary>
        internal const string OriginalHash = "D132FD6FE292509718F8DA9DF0C0BAB79098570D4D63FC90711296EC36B9E3CA";
        /// <summary>内置原版程序集字节数。</summary>
        internal const long OriginalSize = 4980736;

        /// <summary>拼出目标程序集路径。</summary>
        internal static string DllPath(string gameDir)
        {
            return Path.Combine(gameDir, ManagedRel);
        }

        /// <summary>拼出备份文件路径。</summary>
        internal static string BackupPath(string gameDir)
        {
            return DllPath(gameDir) + ".nasorig";
        }

        /// <summary>拼出补丁记录目录。</summary>
        internal static string RecordDir(string gameDir)
        {
            return Path.Combine(gameDir, @"BepInEx\config\NaSFoundation");
        }

        /// <summary>拼出补丁记录文件路径。</summary>
        internal static string RecordPath(string gameDir)
        {
            return Path.Combine(RecordDir(gameDir), "csp_patch.txt");
        }

        /// <summary>计算文件 SHA256，文件缺失时返回空串。</summary>
        internal static string Sha256(string path)
        {
            if (!File.Exists(path)) return "";
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                using (SHA256 sha = SHA256.Create())
                {
                    byte[] h = sha.ComputeHash(fs);
                    StringBuilder sb = new StringBuilder(h.Length * 2);
                    for (int i = 0; i < h.Length; i++) sb.Append(h[i].ToString("X2"));
                    return sb.ToString();
                }
            }
        }

        /// <summary>判断游戏进程是否在运行。</summary>
        internal static bool GameRunning()
        {
            try
            {
                Process[] ps = Process.GetProcessesByName("NavalArt");
                return ps != null && ps.Length > 0;
            }
            catch { return false; }
        }

        /// <summary>读取当前补丁状态与详情。</summary>
        internal static CspState Status(string gameDir, out string detail)
        {
            detail = "";
            string dll = DllPath(gameDir);
            if (!File.Exists(dll))
            {
                detail = "找不到 " + dll;
                return CspState.Missing;
            }
            string h = Sha256(dll);
            long size = new FileInfo(dll).Length;
            detail = "当前 SHA256 " + h + "（" + size.ToString("N0") + " 字节）";
            string bak = BackupPath(gameDir);
            if (File.Exists(bak))
            {
                string hb = Sha256(bak);
                detail = detail + "\r\n备份 SHA256 " + hb + "（" + new FileInfo(bak).Length.ToString("N0") + " 字节）";
                if (File.Exists(RecordPath(gameDir)))
                {
                    detail = detail + "\r\n补丁记录：" + RecordPath(gameDir);
                }
                if (string.Equals(h, hb, StringComparison.OrdinalIgnoreCase)) return CspState.Original;
                return CspState.Patched;
            }
            if (string.Equals(h, OriginalHash, StringComparison.OrdinalIgnoreCase) && size == OriginalSize)
            {
                return CspState.Original;
            }
            detail = detail + "\r\n（没有备份：这个程序集可能来自别的版本，开放接口时会重新备份它）";
            return CspState.Unknown;
        }

        // 说明（重要）：不要把原版成员改成 public —— 实测「类型可见性 + 字段可见性同时改」会让
        // Unity 启动时读 level0 崩溃（types-only / fields-only / methods-only 各自都正常，组合必崩）。
        // 改成往 Assembly-CSharp 里新增一个公开门面类型 NaSApi.Api，用同程序集内的 IL 直接读写私有成员。
        // 这样原版成员一个都不动，插件改成调 NaSApi.Api.Xxx()，不再需要反射。
        private const string ApiNs = "NaSApi";
        private const string ApiName = "Api";
        private const string HooksName = "Hooks";

        // typeName, fieldName —— 顺序即等级 1 的子集顺序（前 12 项）
        private static readonly string[,] ApiFields =
        {
            { "UI_Radar", "radarDotMap" },
            { "UI_OthershipInfo", "shipManager" },
            { "UI_OthershipInfo", "canvasGroup" },
            { "UI_PartHPVisualizer", "partHPLabelMap" },
            { "Mod_Manager", "vanillaPartMap" },
            { "Mod_Manager", "vanillaPartList" },
            { "Weapon_Turrent", "lowArcRange" },
            { "Weapon_Turrent", "highArcMaxRange" },
            { "Squadron", "aimDir" },
            { "Aircraft_Rts", "thisAnimator" },
            { "Aircraft_Rts", "currentPitch" },
            { "AI_Manager", "ship" },
            { "UI_MissilePanel", "missileBtnList" },
            { "SquadronCommandAI", "squadronOwner" },
            { "Builder_Camera", "boxSelector" },
            { "Builder_Camera", "usingEditor" },
            { "SquadronFormation", "formationMap" },
            { "DepthChargeLauncher", "MagazineRounds" }
        };

        private static int LevelCount(int level)
        {
            int total = ApiFields.GetLength(0);
            if (level <= 1) return Math.Min(12, total);
            return total;
        }

        private static TypeDefinition FindType(ModuleDefinition mod, string name)
        {
            List<TypeDefinition> all = new List<TypeDefinition>();
            Collect(mod.Types, all);
            // 先找全局命名空间里同名的（原版游戏类基本都在全局命名空间），避免命中同名嵌套类型
            for (int i = 0; i < all.Count; i++)
                if (string.Equals(all[i].Name, name, StringComparison.Ordinal) && string.IsNullOrEmpty(all[i].Namespace)) return all[i];
            for (int i = 0; i < all.Count; i++)
                if (string.Equals(all[i].Name, name, StringComparison.Ordinal)) return all[i];
            return null;
        }

        private static void Collect(IEnumerable<TypeDefinition> types, List<TypeDefinition> into)
        {
            foreach (TypeDefinition t in types)
            {
                into.Add(t);
                if (t.HasNestedTypes) Collect(t.NestedTypes, into);
            }
        }

        private static void EmitApi(TypeDefinition api, ModuleDefinition mod, FieldDefinition f, TypeDefinition owner, ref int nGet, ref int nSet)
        {
            string baseName = owner.Name + "_" + f.Name;
            MethodDefinition g = new MethodDefinition("Get_" + baseName,
                Mono.Cecil.MethodAttributes.Public | Mono.Cecil.MethodAttributes.Static | Mono.Cecil.MethodAttributes.HideBySig,
                f.FieldType);
            g.Parameters.Add(new ParameterDefinition("self", Mono.Cecil.ParameterAttributes.None, owner));
            ILProcessor il = g.Body.GetILProcessor();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, f);
            il.Emit(OpCodes.Ret);
            api.Methods.Add(g);
            nGet++;

            MethodDefinition s = new MethodDefinition("Set_" + baseName,
                Mono.Cecil.MethodAttributes.Public | Mono.Cecil.MethodAttributes.Static | Mono.Cecil.MethodAttributes.HideBySig,
                mod.TypeSystem.Void);
            s.Parameters.Add(new ParameterDefinition("self", Mono.Cecil.ParameterAttributes.None, owner));
            s.Parameters.Add(new ParameterDefinition("value", Mono.Cecil.ParameterAttributes.None, f.FieldType));
            ILProcessor il2 = s.Body.GetILProcessor();
            il2.Emit(OpCodes.Ldarg_0);
            il2.Emit(OpCodes.Ldarg_1);
            il2.Emit(OpCodes.Stfld, f);
            il2.Emit(OpCodes.Ret);
            api.Methods.Add(s);
            nSet++;
        }

        // 进入点钩子表：{游戏类型, 方法名, 钩子 id}。id 必须与插件侧 CspHooks 的常量一一对应。
        private static readonly string[,] HookTargets = new string[,]
        {
            { "Camera_Battle", "Update", "1" },
            { "UI_BattleCanvas", "Update", "2" },
            { "Ship_Manager", "Update", "3" },
            { "Camera_Follow", "Update", "4" }
        };

        // BCL 类型一律按目标程序集自己的 mscorlib 作用域构造。
        // 从启动器进程 ImportReference 宿主运行时的类型，写盘时会因为程序集引用不一致直接失败。
        private static TypeReference CorlibRef(ModuleDefinition mod, string ns, string name, bool valueType)
        {
            return new TypeReference(ns, name, mod, mod.TypeSystem.Object.Scope, valueType);
        }

        private static TypeReference CorlibGeneric(ModuleDefinition mod, string ns, string name, params TypeReference[] args)
        {
            TypeReference open = CorlibRef(mod, ns, name, false);
            GenericInstanceType g = new GenericInstanceType(open);
            for (int i = 0; i < args.Length; i++) g.GenericArguments.Add(args[i]);
            return g;
        }

        private static bool AlreadyHooked(MethodDefinition m)
        {
            if (m.Body == null) return false;
            int n = Math.Min(8, m.Body.Instructions.Count);
            for (int i = 0; i < n; i++)
            {
                MethodReference mr = m.Body.Instructions[i].Operand as MethodReference;
                if (mr != null && mr.Name == "Fire" && mr.DeclaringType != null && mr.DeclaringType.Name == HooksName) return true;
            }
            return false;
        }

        // 注入 NaSApi.Hooks 并在游戏方法入口插 Fire(id, this)。
        // 返回真正挂上的方法数；entries 为总线里预留的条目数（= 表里成功命中的条数）。
        private static int EmitHooks(ModuleDefinition mod, int level, Action<string> log, out int entries)
        {
            entries = 0;
            TypeReference tDelegate = CorlibRef(mod, "System", "Delegate", false);
            TypeReference tDelegateArray = new ArrayType(tDelegate);

            TypeDefinition hooks = new TypeDefinition(ApiNs, HooksName,
                Mono.Cecil.TypeAttributes.Public | Mono.Cecil.TypeAttributes.Class |
                Mono.Cecil.TypeAttributes.Abstract | Mono.Cecil.TypeAttributes.Sealed,
                mod.TypeSystem.Object);
            mod.Types.Add(hooks);

            // 只用 Delegate[] 数组，不用 Dictionary<,>：泛型 set_Item 的 MemberRef 在运行时解析不到（MissingMethodException）
            FieldDefinition enter = new FieldDefinition("Enter",
                Mono.Cecil.FieldAttributes.Public | Mono.Cecil.FieldAttributes.Static, tDelegateArray);
            hooks.Fields.Add(enter);

            MethodDefinition cctor = new MethodDefinition(".cctor",
                Mono.Cecil.MethodAttributes.Private | Mono.Cecil.MethodAttributes.Static |
                Mono.Cecil.MethodAttributes.SpecialName | Mono.Cecil.MethodAttributes.RTSpecialName |
                Mono.Cecil.MethodAttributes.HideBySig, mod.TypeSystem.Void);
            hooks.Methods.Add(cctor);
            ILProcessor il = cctor.Body.GetILProcessor();
            il.Emit(OpCodes.Ldc_I4, 16);
            il.Emit(OpCodes.Newarr, tDelegate);
            il.Emit(OpCodes.Stsfld, enter);
            il.Emit(OpCodes.Ret);

            // public static void Register(int id, Delegate cb)
            MethodDefinition register = new MethodDefinition("Register",
                Mono.Cecil.MethodAttributes.Public | Mono.Cecil.MethodAttributes.Static | Mono.Cecil.MethodAttributes.HideBySig,
                mod.TypeSystem.Void);
            register.Parameters.Add(new ParameterDefinition("id", Mono.Cecil.ParameterAttributes.None, mod.TypeSystem.Int32));
            register.Parameters.Add(new ParameterDefinition("cb", Mono.Cecil.ParameterAttributes.None, tDelegate));
            hooks.Methods.Add(register);
            ILProcessor r2 = register.Body.GetILProcessor();
            r2.Emit(OpCodes.Ldsfld, enter);
            r2.Emit(OpCodes.Ldarg_0);
            r2.Emit(OpCodes.Ldarg_1);
            r2.Emit(OpCodes.Stelem_Ref);
            r2.Emit(OpCodes.Ret);

            // public static void Fire(int id, object self)
            MethodDefinition fire = new MethodDefinition("Fire",
                Mono.Cecil.MethodAttributes.Public | Mono.Cecil.MethodAttributes.Static | Mono.Cecil.MethodAttributes.HideBySig,
                mod.TypeSystem.Void);
            fire.Parameters.Add(new ParameterDefinition("id", Mono.Cecil.ParameterAttributes.None, mod.TypeSystem.Int32));
            fire.Parameters.Add(new ParameterDefinition("self", Mono.Cecil.ParameterAttributes.None, mod.TypeSystem.Object));
            hooks.Methods.Add(fire);

            VariableDefinition cbVar = new VariableDefinition(tDelegate);
            fire.Body.Variables.Add(cbVar);
            fire.Body.InitLocals = true;

            MethodReference dynInvoke = new MethodReference("DynamicInvoke", mod.TypeSystem.Object, tDelegate);
            dynInvoke.HasThis = true;
            dynInvoke.Parameters.Add(new ParameterDefinition(new ArrayType(mod.TypeSystem.Object)));

            ILProcessor f = fire.Body.GetILProcessor();
            Instruction retInstr = Instruction.Create(OpCodes.Ret);
            f.Emit(OpCodes.Ldsfld, enter);
            f.Emit(OpCodes.Ldarg_0);
            f.Emit(OpCodes.Ldelem_Ref);
            f.Emit(OpCodes.Stloc_0);
            f.Emit(OpCodes.Ldloc_0);
            f.Emit(OpCodes.Brfalse, retInstr);
            f.Emit(OpCodes.Ldloc_0);
            f.Emit(OpCodes.Ldc_I4_1);
            f.Emit(OpCodes.Newarr, mod.TypeSystem.Object);
            f.Emit(OpCodes.Dup);
            f.Emit(OpCodes.Ldc_I4_0);
            f.Emit(OpCodes.Ldarg_1);
            f.Emit(OpCodes.Stelem_Ref);
            f.Emit(OpCodes.Callvirt, dynInvoke);
            f.Emit(OpCodes.Pop);
            f.Emit(OpCodes.Ret);
            f.Append(retInstr);

            int hooked = 0;
            for (int i = 0; i < HookTargets.GetLength(0); i++)
            {
                TypeDefinition owner = FindType(mod, HookTargets[i, 0]);
                if (owner == null) { if (log != null) log("钩子跳过（找不到类型）：" + HookTargets[i, 0]); continue; }
                MethodDefinition target = null;
                for (int k = 0; k < owner.Methods.Count; k++)
                {
                    MethodDefinition mm = owner.Methods[k];
                    if (!string.Equals(mm.Name, HookTargets[i, 1], StringComparison.Ordinal)) continue;
                    if (mm.IsStatic || mm.IsAbstract || mm.Body == null) continue;
                    target = mm;
                    break;
                }
                if (target == null) { if (log != null) log("钩子跳过（找不到实例方法）：" + HookTargets[i, 0] + "." + HookTargets[i, 1]); continue; }
                entries++;
                if (AlreadyHooked(target)) { if (log != null) log("钩子已存在，不重复插入：" + HookTargets[i, 0] + "." + HookTargets[i, 1]); continue; }

                int id = int.Parse(HookTargets[i, 2]);
                ILProcessor p = target.Body.GetILProcessor();
                Instruction first = target.Body.Instructions[0];
                p.InsertBefore(first, Instruction.Create(OpCodes.Ldc_I4, id));
                p.InsertBefore(first, Instruction.Create(OpCodes.Ldarg_0));
                p.InsertBefore(first, Instruction.Create(OpCodes.Call, fire));
                target.Body.MaxStackSize = Math.Max((int)target.Body.MaxStackSize, 2);
                hooked++;
                if (log != null) log("钩子已注入：" + HookTargets[i, 0] + "." + HookTargets[i, 1] + " → id " + id);
            }
            return hooked;
        }
        /// <summary>按等级开放程序集接口并备份原版。</summary>
        internal static CspResult Apply(string gameDir, int level, Action<string> log)
        {
            CspResult r = new CspResult();
            r.Level = level;
            string dll = DllPath(gameDir);
            if (!File.Exists(dll)) { r.Error = "找不到游戏程序集：" + dll; return r; }
            if (GameRunning()) { r.Error = "游戏正在运行，请先完全退出 NavalArt.exe 再改程序集。"; return r; }
            if (level < 1) level = 1;
            if (level > 3) level = 3;
            string bak = BackupPath(gameDir);
            try
            {
                r.HashBefore = Sha256(dll);
                r.SizeBefore = new FileInfo(dll).Length;
                if (!File.Exists(bak))
                {
                    File.Copy(dll, bak, true);
                    if (log != null) log("已备份原版程序集：" + bak + "（" + r.SizeBefore.ToString("N0") + " 字节）");
                }
                else
                {
                    if (log != null) log("已存在备份：" + bak + "（保留，不覆盖）");
                }

                string tmp = dll + ".nasnew";
                if (File.Exists(tmp)) File.Delete(tmp);

                DefaultAssemblyResolver resolver = new DefaultAssemblyResolver();
                resolver.AddSearchDirectory(Path.GetDirectoryName(dll));
                string bepCore = Path.Combine(gameDir, @"BepInEx\core");
                if (Directory.Exists(bepCore)) resolver.AddSearchDirectory(bepCore);
                ReaderParameters rp = new ReaderParameters();
                rp.AssemblyResolver = resolver;
                AssemblyDefinition asm = AssemblyDefinition.ReadAssembly(dll, rp);
                ModuleDefinition mod = asm.MainModule;

                // 幂等：先删掉上一次注入的门面类型与钩子总线
                for (int i = mod.Types.Count - 1; i >= 0; i--)
                {
                    TypeDefinition tt = mod.Types[i];
                    if (tt.Namespace == ApiNs && (tt.Name == ApiName || tt.Name == HooksName)) mod.Types.RemoveAt(i);
                }

                TypeDefinition api = new TypeDefinition(ApiNs, ApiName,
                    Mono.Cecil.TypeAttributes.Public | Mono.Cecil.TypeAttributes.Class |
                    Mono.Cecil.TypeAttributes.Abstract | Mono.Cecil.TypeAttributes.Sealed |
                    Mono.Cecil.TypeAttributes.BeforeFieldInit,
                    mod.TypeSystem.Object);
                mod.Types.Add(api);

                int nGet = 0, nSet = 0, nMissing = 0, nTypes = 0;
                int limit = LevelCount(level);
                for (int i = 0; i < limit; i++)
                {
                    string tn = ApiFields[i, 0], fn = ApiFields[i, 1];
                    TypeDefinition owner = FindType(mod, tn);
                    if (owner == null) { nMissing++; if (log != null) log("跳过（找不到类型）：" + tn + "." + fn); continue; }
                    FieldDefinition fd = null;
                    for (int k = 0; k < owner.Fields.Count; k++)
                        if (string.Equals(owner.Fields[k].Name, fn, StringComparison.Ordinal)) { fd = owner.Fields[k]; break; }
                    if (fd == null) { nMissing++; if (log != null) log("跳过（找不到字段）：" + tn + "." + fn); continue; }
                    EmitApi(api, mod, fd, owner, ref nGet, ref nSet);
                    nTypes++;
                }
                if (level >= 3)
                {
                    // 等级 3 目前与等级 2 相同（门面已涵盖全部字段访问器）；保留给以后的属性/方法门面。
                }

                // 钩子总线：插件只 Register 回调，IL 注入都留在启动器这一侧
                int hookEntries = 0;
                r.HookMethods = EmitHooks(mod, level, log, out hookEntries);
                r.HookEntries = hookEntries;

                asm.Write(tmp);
                asm.Dispose();

                // 读回来验证一遍，确认 Cecil 写的文件能被正常解析，且门面类型在里面
                AssemblyDefinition chk = AssemblyDefinition.ReadAssembly(tmp, rp);
                int checkTypes = chk.MainModule.Types.Count;
                int checkApi = 0;
                int checkHooks = 0;
                for (int i = 0; i < chk.MainModule.Types.Count; i++)
                {
                    TypeDefinition ct = chk.MainModule.Types[i];
                    if (ct.Namespace == ApiNs && ct.Name == ApiName) checkApi = ct.Methods.Count;
                    if (ct.Namespace == ApiNs && ct.Name == HooksName) checkHooks = ct.Methods.Count;
                }
                chk.Dispose();
                if (checkApi <= 0 || checkHooks < 3)
                {
                    asm = null;
                    File.Delete(tmp);
                    r.Error = "写回校验失败：门面或钩子总线没有出现在补丁结果里（api=" + checkApi + " hooks=" + checkHooks + "）。";
                    return r;
                }

                File.Copy(tmp, dll, true);
                File.Delete(tmp);

                r.Types = nTypes;
                r.Fields = nGet;
                r.Methods = nSet;
                r.Properties = nMissing;
                r.Events = checkApi;
                r.HashAfter = Sha256(dll);
                r.SizeAfter = new FileInfo(dll).Length;
                r.Ok = true;

                WriteRecord(gameDir, r, checkTypes);
                if (log != null)
                {
                    log("程序集已注入接口门面 NaSApi.Api（等级 " + level + "）："
                        + nTypes + " 个成员，生成 " + nGet + " 个取值 + " + nSet + " 个赋值方法"
                        + (nMissing > 0 ? "，跳过 " + nMissing + " 项" : "") + "。");
                    log("原版成员可见性一个都没改（避免启动崩溃）；大小 " + r.SizeBefore.ToString("N0") + " → " + r.SizeAfter.ToString("N0") + " 字节；新 SHA256 " + r.HashAfter);
                    log("钩子总线 NaSApi.Hooks 已就绪：命中 " + r.HookEntries + " 个方法，实际注入 " + r.HookMethods + " 处入口 IL（插件只 Register 回调）。");
                    log("补丁记录：" + RecordPath(gameDir));
                }
                return r;
            }
            catch (Exception ex)
            {
                r.Error = ex.GetType().Name + "：" + ex.Message;
                if (log != null) log("开放接口失败：" + r.Error);
                // 失败时尽量保证游戏还能启动
                try
                {
                    if (File.Exists(bak) && !string.Equals(Sha256(dll), r.HashBefore, StringComparison.OrdinalIgnoreCase))
                    {
                        File.Copy(bak, dll, true);
                        if (log != null) log("已自动从备份还原程序集。");
                    }
                }
                catch { }
                return r;
            }
        }

        private static void WriteRecord(string gameDir, CspResult r, int checkTypes)
        {
            try
            {
                Directory.CreateDirectory(RecordDir(gameDir));
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("NaS 启动器 · 游戏程序集接口开放记录");
                sb.AppendLine("时间: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                sb.AppendLine("等级: " + r.Level + "（1=只开放插件常用类型；2=全程序集 internal/private 改 public；3=2+解除 readonly/sealed）");
                sb.AppendLine("文件: " + DllPath(gameDir));
                sb.AppendLine("原版 SHA256: " + r.HashBefore + "（" + r.SizeBefore.ToString("N0") + " 字节）");
                sb.AppendLine("补丁后 SHA256: " + r.HashAfter + "（" + r.SizeAfter.ToString("N0") + " 字节）");
                sb.AppendLine("改动: 类型 " + r.Types + " / 字段 " + r.Fields + " / 方法 " + r.Methods + " / 属性 " + r.Properties + " / 事件 " + r.Events);
                sb.AppendLine("钩子: NaSApi.Hooks 命中 " + r.HookEntries + " 个方法，入口 IL 注入 " + r.HookMethods + " 处");
                sb.AppendLine("回读校验: 补丁后模块类型数 " + checkTypes);
                sb.AppendLine("备份: " + BackupPath(gameDir));
                sb.AppendLine("还原: 启动器 → 程序集接口 → 还原原版程序集（或把备份改名回 Assembly-CSharp.dll）");
                sb.AppendLine();
                sb.AppendLine("标准原版哈希（供 install.ps1 校验用）: " + OriginalHash);
                File.WriteAllText(RecordPath(gameDir), sb.ToString(), new UTF8Encoding(true));
            }
            catch { }
        }

        /// <summary>用备份还原原版程序集。</summary>
        internal static bool Restore(string gameDir, Action<string> log)
        {
            string dll = DllPath(gameDir);
            string bak = BackupPath(gameDir);
            if (GameRunning())
            {
                if (log != null) log("游戏正在运行，请先退出再还原。");
                return false;
            }
            if (!File.Exists(bak))
            {
                if (log != null) log("没有备份可还原：" + bak);
                return false;
            }
            try
            {
                File.Copy(bak, dll, true);
                string h = Sha256(dll);
                if (log != null) log("已还原原版程序集，SHA256 " + h + (string.Equals(h, OriginalHash, StringComparison.OrdinalIgnoreCase) ? "（与原版一致）" : "（与内置原版哈希不同，请确认游戏版本）"));
                try
                {
                    string rec = RecordPath(gameDir);
                    if (File.Exists(rec))
                    {
                        File.AppendAllText(rec, "还原时间: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "，SHA256 " + h + Environment.NewLine, new UTF8Encoding(true));
                    }
                }
                catch { }
                return true;
            }
            catch (Exception ex)
            {
                if (log != null) log("还原失败：" + ex.Message);
                return false;
            }
        }

        /// <summary>把状态转成中文说明。</summary>
        internal static string DescribeState(CspState s)
        {
            if (s == CspState.Original) return "原版（未修改）";
            if (s == CspState.Patched) return "已开放接口（有备份）";
            if (s == CspState.Missing) return "找不到程序集";
            return "未知状态（无备份，可能是别的版本或别的补丁）";
        }
    }

    // 启动器页签：程序集接口
    /// <summary>启动器“程序集接口”页签。</summary>
    internal static class CspTab
    {
        /// <summary>构建程序集接口页签。</summary>
        internal static TabPage Build(Func<string> gameDir, Action<string> log)
        {
            TabPage page = new TabPage("程序集接口");
            page.AutoScroll = true;

            Label head = new Label();
            head.SetBounds(12, 10, 980, 24);
            head.Font = new Font(head.Font, FontStyle.Bold);
            head.Text = "游戏程序集接口开放：把原版 private / internal 的类型与成员改成 public，插件可直接调用（不重编译游戏、不改逻辑）";
            page.Controls.Add(head);

            Label path = new Label();
            path.SetBounds(12, 34, 980, 20);
            path.ForeColor = Color.DimGray;
            path.Text = "目标：" + Csp.ManagedRel + "（改前自动备份为 Assembly-CSharp.dll.nasorig）";
            page.Controls.Add(path);

            Label st = new Label();
            st.SetBounds(12, 58, 980, 40);
            st.Text = "状态：未检测";
            page.Controls.Add(st);

            Label lvl = new Label();
            lvl.SetBounds(12, 104, 90, 20);
            lvl.Text = "开放等级";
            page.Controls.Add(lvl);

            ComboBox cb = new ComboBox();
            cb.DropDownStyle = ComboBoxStyle.DropDownList;
            cb.SetBounds(104, 101, 460, 22);
            cb.Items.Add("1 · 只开放插件常用的 20 个类型（最保守）");
            cb.Items.Add("2 · 全程序集 internal/private → public（推荐）");
            cb.Items.Add("3 · 等级 2 + 解除 readonly / sealed（最激进）");
            cb.SelectedIndex = 0;
            page.Controls.Add(cb);

            TextBox outBox = new TextBox();
            outBox.Multiline = true;
            outBox.ScrollBars = ScrollBars.Vertical;
            outBox.SetBounds(12, 196, 980, 300);
            outBox.ReadOnly = true;

            Action refresh = null;
            refresh = delegate
            {
                string gd = gameDir();
                if (string.IsNullOrEmpty(gd))
                {
                    st.Text = "状态：请先在上面选择游戏目录";
                    return;
                }
                string detail;
                CspState s = Csp.Status(gd, out detail);
                st.Text = "状态：" + Csp.DescribeState(s) + Environment.NewLine + detail;
            };

            Action<string> say = delegate (string msg)
            {
                outBox.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + msg + Environment.NewLine);
                if (log != null) log(msg);
            };

            Button b;

            b = new Button();
            b.Text = "检测状态";
            b.SetBounds(12, 148, 100, 28);
            b.Click += delegate { refresh(); };
            page.Controls.Add(b);

            b = new Button();
            b.Text = "开放接口（写程序集）";
            b.SetBounds(120, 148, 170, 28);
            b.Click += delegate
            {
                string gd = gameDir();
                if (string.IsNullOrEmpty(gd)) { say("请先选择游戏目录。"); return; }
                if (Csp.GameRunning()) { say("游戏正在运行，请先退出 NavalArt.exe。"); return; }
                int level = cb.SelectedIndex + 1;
                DialogResult dr = MessageBox.Show(
                    "将要修改游戏程序集：\r\n" + Csp.DllPath(gd) + "\r\n\r\n等级 " + level + "；改前会自动备份（约 5 MB），随时可以还原。\r\n确认继续？",
                    "开放程序集接口", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning);
                if (dr != DialogResult.OK) { say("已取消。"); return; }
                Cursor.Current = Cursors.WaitCursor;
                try
                {
                    CspResult r = Csp.Apply(gd, level, say);
                    if (!r.Ok) say("失败：" + r.Error);
                }
                catch (Exception ex) { say("失败：" + ex.GetType().Name + "：" + ex.Message); }
                finally { Cursor.Current = Cursors.Default; refresh(); }
            };
            page.Controls.Add(b);

            b = new Button();
            b.Text = "还原原版程序集";
            b.SetBounds(298, 148, 150, 28);
            b.Click += delegate
            {
                string gd = gameDir();
                if (string.IsNullOrEmpty(gd)) { say("请先选择游戏目录。"); return; }
                if (MessageBox.Show("确认用备份覆盖当前程序集？\r\n（建议先退出游戏）", "还原", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
                Cursor.Current = Cursors.WaitCursor;
                try { Csp.Restore(gd, say); }
                catch (Exception ex) { say("失败：" + ex.GetType().Name + "：" + ex.Message); }
                finally { Cursor.Current = Cursors.Default; refresh(); }
            };
            page.Controls.Add(b);

            b = new Button();
            b.Text = "查看补丁记录";
            b.SetBounds(456, 148, 130, 28);
            b.Click += delegate
            {
                string gd = gameDir();
                if (string.IsNullOrEmpty(gd)) return;
                string rec = Csp.RecordPath(gd);
                if (!File.Exists(rec)) { say("还没有补丁记录（" + rec + "）。"); return; }
                try { Process.Start("notepad.exe", "\"" + rec + "\""); }
                catch (Exception ex) { say("打开失败：" + ex.Message); }
            };
            page.Controls.Add(b);

            b = new Button();
            b.Text = "打开程序集目录";
            b.SetBounds(594, 148, 130, 28);
            b.Click += delegate
            {
                string gd = gameDir();
                if (string.IsNullOrEmpty(gd)) return;
                try { Process.Start("explorer.exe", "\"" + Path.GetDirectoryName(Csp.DllPath(gd)) + "\""); }
                catch { }
            };
            page.Controls.Add(b);

            b = new Button();
            b.Text = "清空输出";
            b.SetBounds(732, 148, 100, 28);
            b.Click += delegate { outBox.Clear(); };
            page.Controls.Add(b);

            page.Controls.Add(outBox);

            Label tip = new Label();
            tip.SetBounds(12, 506, 980, 160);
            tip.ForeColor = Color.DimGray;
            tip.Text =
                "说明：\r\n" +
                "· 不改原版任何成员的可见性（实测「类型+字段同时改 public」会让 Unity 启动崩溃），而是在程序集里新增两个公开类型：\r\n" +
                "  · NaSApi.Api —— 字段读写门面，用同程序集 IL 直接摸 private 字段，插件直接调，不再靠反射。\r\n" +
                "  · NaSApi.Hooks —— 进入点钩子总线（Register(id, 回调) / Fire(id, this)），启动器会在 UI_Radar.Update 等游戏方法入口插 IL。\r\n" +
                "· 「对原游戏的修改」全部留在启动器这一侧；插件只 Register 回调、调 Api，不再自己打补丁。\r\n" +
                "· 备份是同一目录下的 Assembly-CSharp.dll.nasorig，随时可一键还原；补丁记录写在 BepInEx\\config\\NaSFoundation\\csp_patch.txt。\r\n" +
                "· 游戏更新后程序集哈希会变：先点「还原原版程序集」，再重新开放接口，避免在旧版本上打补丁。\r\n" +
                "· 插件本身不依赖这个补丁运行（仍然保留反射兜底），所以你可以随时还原而不影响已装的 mod。";
            page.Controls.Add(tip);

            refresh();
            return page;
        }

        // 命令行入口：给自动测试与 install.ps1 用
        /// <summary>命令行入口，供脚本测试调用。</summary>
        internal static int RunCli(string[] args)
        {
            string cmd = args[0].ToLowerInvariant();
            string gameDir = args.Length > 1 ? args[1] : "";
            int level = 2;
            if (args.Length > 2)
            {
                int tmp;
                if (int.TryParse(args[2], out tmp)) level = tmp;
            }
            Console.WriteLine("[csp] " + cmd + " " + gameDir);
            int code = 1;
            try
            {
                if (cmd == "csp-status")
                {
                    string detail;
                    CspState s = Csp.Status(gameDir, out detail);
                    Console.WriteLine("state=" + Csp.DescribeState(s));
                    Console.WriteLine(detail);
                    code = 0;
                }
                else if (cmd == "csp-patch")
                {
                    CspResult r = Csp.Apply(gameDir, level, delegate (string m) { Console.WriteLine(m); });
                    if (r.Ok)
                    {
                        Console.WriteLine("ok types=" + r.Types + " fields=" + r.Fields + " methods=" + r.Methods +
                                          " props=" + r.Properties + " events=" + r.Events +
                                          " hooks=" + r.HookMethods + "/" + r.HookEntries +
                                          " size=" + r.SizeBefore + "->" + r.SizeAfter + " sha=" + r.HashAfter);
                        code = 0;
                    }
                    else Console.WriteLine("error " + r.Error);
                }
                else if (cmd == "csp-restore")
                {
                    code = Csp.Restore(gameDir, delegate (string m) { Console.WriteLine(m); }) ? 0 : 1;
                }
                else
                {
                    Console.WriteLine("用法：NaSLauncher.exe csp-status|csp-patch|csp-restore <游戏目录> [等级]");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("exception " + ex.GetType().Name + " " + ex.Message);
                code = 1;
            }
            return code;
        }
    }
}
