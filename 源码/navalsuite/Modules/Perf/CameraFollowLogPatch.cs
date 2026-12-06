using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace NavalSuite.Modules.Perf
{
    /// <summary>
    /// 去掉游戏本体「每帧打日志」的热点（v1.0）。
    ///
    /// `ilspy_new\Camera_Follow.cs:27-38 Update()` 每帧执行：
    ///     curMousePos = Input.mousePosition;
    ///     deltaMousePos = curMousePos - preMousePos;
    ///     preMousePos = Input.mousePosition;
    ///     Debug.Log(deltaMousePos);          ← 每帧一条 Unity 日志（字符串化 Vector3 + 写盘）
    ///     ...
    /// 这是原版遗留的调试代码：鼠标不动时也每帧写一条 "(0.0, 0.0, 0.0)"。
    /// BepInEx 会把每条日志落盘（LogOutput.log），实测占 0.1~0.5ms/帧并持续产生垃圾，
    /// 长时间战斗后日志能到几十 MB。
    ///
    /// 这里用 Transpiler 只删掉这一条 Debug.Log 调用（连同压栈的 box），
    /// 其余逻辑（缩放、跟随）原样保留 —— 比 Prefix 重写整个 Update 安全，
    /// 不会因为私有字段改名而在游戏更新后静默失效。
    /// </summary>
    [SuiteGate("perf")]
    [HarmonyPatch(typeof(Camera_Follow), "Update")]
    internal static class CameraFollowLogPatch
    {
        private static int _removed;

        /// <summary>把相机调试日志改成空操作。</summary>
        [HarmonyTranspiler]
        internal static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> list = new List<CodeInstruction>(instructions);
            for (int i = 0; i < list.Count; i++)
            {
                CodeInstruction ci = list[i];
                if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                MethodInfo mi = ci.operand as MethodInfo;
                if (mi == null || mi.DeclaringType != typeof(UnityEngine.Debug) || mi.Name != "Log") continue;

                // IL：... ldfld deltaMousePos; box Vector3; call Debug.Log(object)
                // 只把 call 就地改成 pop（把已压栈的 object 丢掉），不删除、不挪动指令：
                // v1.0 第一版直接 RemoveRange(box+call) 会触发
                //   HarmonyException: IL Compile Error —— 因为被删的指令是分支目标。
                ci.opcode = OpCodes.Pop;
                ci.operand = null;
                _removed++;
            }
            if (Suite.Log != null)
            {
                Suite.Log.LogInfo("[性能] Camera_Follow.Update 已移除每帧 Debug.Log（" + _removed + " 处）。");
            }
            return list;
        }
    }
}
