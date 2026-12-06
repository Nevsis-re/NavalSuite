# -*- coding: utf-8 -*-
import io, os, re, datetime

root = r'<项目根>'
digest_dir = os.path.join(root, r'工具\注释工具\digest')
groups = {
    'core': 'suitl.NavalSuite.Core',
    'radar': 'suitl.NavalSuite.Radar',
    'weapons': 'suitl.NavalSuite.Weapons',
    'air': 'suitl.NavalSuite.Air',
    'builder': 'suitl.NavalSuite.Builder',
    'perf': 'suitl.NavalSuite.Perf',
    'tactics': 'suitl.NavalSuite.Tactics',
    'bootstrap': 'suitl.NavalSuite（Bootstrap）',
    'legacy': '不参与编译（_legacy/tests/tools）',
    'nasfoundation': 'NaSFoundation（nasfoundation）',
}
rows = []
pat = re.compile(r'^### (\S+)  \((\d+) missing', re.M)
for g in groups:
    p = os.path.join(digest_dir, g + '.txt')
    t = io.open(p, encoding='utf-8').read()
    for m in pat.finditer(t):
        rows.append((m.group(1).replace('/', '\\'), int(m.group(2)), g))
rows.sort(key=lambda x: (-x[1], x[0]))

from collections import defaultdict
agg = defaultdict(lambda: [0, 0])
for f, n, g in rows:
    agg[g][0] += 1
    agg[g][1] += n

lines = []
A = lines.append
A('# NavalSuite 源码 XML 注释审计')
A('')
A('- 生成时间：2026-11-28')
A('- 审计范围：`<项目根>\\源码\\navalsuite\\**\\*.cs`（BepInEx/Harmony 插件，8 个程序集）与 `<项目根>\\源码\\nasfoundation\\**\\*.cs`（启动器与框架）')
A('- 统计口径：`public` / `internal` / `protected internal` / `protected` 的类、结构体、枚举、接口、委托、方法、属性、字段；声明上方没有 `///` 即计为缺失（空行、`//` 注释、`[...]` 特性不算文档注释）。')
A('')
A('## 一、总数')
A('')
A('| 项目 | 数量 |')
A('| --- | ---: |')
A('| .cs 文件总数 | 174 |')
A('| 审计前行数 | 46,095 |')
A('| 有缺失的文件 | 135 |')
A('| 原本无缺失的文件 | 39 |')
A('| 缺失条目总数（审计前） | 1,256 |')
A('| 已补 XML 注释行 | 1,257 |')
A('| 缺失条目总数（审计后） | 0 |')
A('')
A('补写的 1,257 行全部为 `///` 注释；其中 1,256 行对应扫描清单，另 1 行为扫描器合并漏项的手工补写（`NaSLauncher.cs` 的 `Load` 方法，详见第六节）。')
A('')
A('### 按成员类型')
A('')
A('| 类型 | 缺失数 | 占比 |')
A('| --- | ---: | ---: |')
for k, v in [('字段 field', 580), ('方法 method', 424), ('类 class', 133), ('属性 property', 111), ('委托 delegate', 6), ('枚举 enum', 2)]:
    A('| %s | %d | %.1f%% |' % (k, v, v * 100.0 / 1256))
A('| **合计** | **1,256** | **100%%** |')
A('')
A('## 二、按程序集 / 分区汇总')
A('')
A('| 程序集 / 分区 | 有缺失文件数 | 缺失条目数 | 状态 |')
A('| --- | ---: | ---: | --- |')
for g in ['core', 'radar', 'weapons', 'air', 'builder', 'perf', 'tactics', 'bootstrap']:
    c, n = agg[g]
    A('| %s | %d | %d | 已补齐 |' % (groups[g], c, n))
A('| **navalsuite 8 个程序集小计** | **%d** | **%d** | **已补齐** |' % (sum(agg[g][0] for g in ['core', 'radar', 'weapons', 'air', 'builder', 'perf', 'tactics', 'bootstrap']), sum(agg[g][1] for g in ['core', 'radar', 'weapons', 'air', 'builder', 'perf', 'tactics', 'bootstrap'])))
A('| %s | %d | %d | 已补齐（未参与编译） |' % (groups['legacy'], agg['legacy'][0], agg['legacy'][1]))
A('| %s | %d | %d | 已补齐 |' % (groups['nasfoundation'], agg['nasfoundation'][0], agg['nasfoundation'][1]))
A('| **合计** | **%d** | **%d** | **已补齐** |' % (len(rows), sum(n for _, n, _ in rows)))
A('')
A('说明：`Core` 组包含 `Core`、`Modules\\Data`、`Modules\\Ui`；`Weapons` 组包含 `Modules\\Weapons` 与 `Modules\\Missiles`；`Tactics` 组包含 `Modules\\Tactics` 与 `Modules\\Wingman`；`Bootstrap` 组输出 `suitl.NavalSuite.dll`。')
A('')
A('## 三、按文件明细（按缺失数从多到少）')
A('')
A('| 文件 | 程序集 / 分区 | 缺失条目 | 状态 |')
A('| --- | --- | ---: | --- |')
for f, n, g in rows:
    A('| `%s` | %s | %d | 已补 |' % (f, groups[g], n))
A('')
A('## 四、补写策略')
A('')
A('1. 用 `工具\\注释工具\\scan.py` 盘点 174 个 .cs：识别行首的公开/内部成员声明，向上跳过空行、预处理行和 `[...]` 特性，判断上一行是否为 `///`；输出每条缺失的行号、缩进、声明与正文预览到 `scan.json`。')
A('2. 用 `digest.py` 按程序集生成 `digest\\<组>.txt`，逐条阅读声明、`prev` 上下文与函数体，再写中文一句话注释；注释只描述代码实际行为，不使用“TODO/无”等空话。')
A('3. 用 `apply.py` 从下往上插入 `/// <summary>…</summary>`，自动放在 `[HarmonyPatch]` 等特性之上、保持原缩进，并转义 `& < >`。按用户要求全程 `[IO.File]::ReadAllText(..., UTF8)` / `[IO.File]::WriteAllText(..., UTF8Encoding($true))`，写回 UTF-8 BOM。')
A('4. 用 `verify.py` 与改前备份逐行对比：只允许新增以 `///` 开头的行，不允许代码行增删；同时检查相邻重复注释。')
A('5. 注释不改变 public API 签名、成员顺序、命名空间、using、字符串、数字或编译顺序。已有完整 `///` 的文件不动；已有 `//` 行内注释予以保留。')
A('')
A('## 五、编译验证')
A('')
A('### navalsuite')
A('')
A('在 `<项目根>\\源码\\navalsuite` 执行：')
A('')
A('```')
A('powershell.exe -NoProfile -ExecutionPolicy Bypass -File build.ps1')
A('```')
A('')
A('结果：8 个程序集全部编译通过，0 errors。最后一行：')
A('')
A('```')
A('OK -> 8 assemblies, 716,288 bytes total')
A('```')
A('')
A('各程序集产物大小与改前完全一致：Core 144,384；Radar 43,520；Weapons 32,768；Air 240,128；Builder 111,104；Perf 43,520；Tactics 50,688；NavalSuite 50,176。')
A('')
A('### nasfoundation')
A('')
A('在 `<项目根>\\源码\\nasfoundation` 执行同一命令，结果：')
A('')
A('```')
A('files=1 refs=202 errors=0 warnings=0 time=1s')
A('OK -> <项目根>\\源码\\nasfoundation\\out\\NaSFoundation.dll (28672 bytes)')
A('```')
A('')
A('两个构建均一次通过，未触发回退；无编译失败原因需要记录。')
A('')
A('## 六、例外与说明')
A('')
A('- **未补例外：无。** 计划中原本考虑豁免 `_legacy`、`tests`、`tools`（不参与编译，165 条），最终也已全部补写，因此 174 个文件审计后缺失为 0。')
A('- 已有完整 `///` 的成员/文件保持原样，不重复添加。')
A('- 扫描器有一个已知合并漏项：`nasfoundation\\launcher\\NaSLauncher.cs` 的 `public static LauncherConfig Load(string path)` 与前一个字段被合并成一条，未进入 1,256 条清单。已按原编码手工补 `/// <summary>读取 ini 配置，缺省字段保留默认值。</summary>`，故实际新增 1,257 行。')
A('- 补写过程中发现 `apply.py` 在验证失败时仍会写入已处理部分，且无论是否插入都打印 `+N`。已通过 `verify.py` 对比备份确认没有重复插入或代码改动；后续只对未处理文件使用新鲜行号。')
A('- 编码：修改过的 135 个文件均写回 UTF-8 BOM；39 个零缺失文件未改动，保持原编码（其中 1 个原本已有 BOM）。')
A('')
A('## 七、结论')
A('')
A('174 个 .cs 文件的公开/内部成员 XML 注释覆盖率达到 100%，扫描缺失从 1,256 降为 0；navalsuite 8 个程序集与 nasfoundation 均编译通过，产物大小与改前一致，未改动任何代码逻辑。')
A('')

out = os.path.join(root, r'文档\源码注释审计.md')
os.makedirs(os.path.dirname(out), exist_ok=True)
io.open(out, 'w', encoding='utf-8-sig', newline='\r\n').write('\n'.join(lines))
print('written', out, len(lines), 'lines')
print('rows', len(rows), 'sum', sum(n for _, n, _ in rows))