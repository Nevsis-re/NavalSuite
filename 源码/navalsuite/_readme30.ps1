# 追加 README 第三十节
$ErrorActionPreference = 'Stop'
$readme = '<开发工作区>\navalsuite\README.md'

$sec = @'

---

## 三十、编辑器：新建飞机问克隆源/模型、空值不建条目、飞机表零件树

### 30.1 「克隆源 ID / 外观模型 ID」重新可见（m06646）

旧实现把克隆源与模型藏在两次模态 `Ask-Text` 询问里（只有选「＋按 ID 新建飞机」才会弹），
选 F / B / TB / DB / R 分节并手填一个数字 ID 时完全不会问，看上去「从 ID 复制组件和模型的功能没了」。

现在 `Show-NewEntryDialog` 上直接多了两个输入框，选到 `aircraft` 表任意分节时显示：

| 控件 | 含义 | 写进表的键 |
| --- | --- | --- |
| 克隆源 ID | 从哪个原版零件复制组件与数值（必填） | `cloneFrom`（插件也认旧写法 `cloneOf`） |
| 外观模型 ID | 外观换用哪个零件的模型（可空 = 同克隆源） | `visualId`（也认旧写法 `visualOf`） |

点「准备字段」或切换类型时：`$doPrepare` 读这两个框 → `Get-AirNewEntryTemplate <clone> <visual> <secKey>`；
`secKey` 由分节名决定（`^TB` → tb、`^DB` → db、`^F` → f、`^B` → b、`^R` → r），
所以「选 F 分节 + 克隆源 762」得到的模板会带 `aircraftType = f`，而不是按克隆源猜。
身份字段之外还会自动补 `basePartId` / `hideCloneRenderers` / `hideFromInventory` 的用法说明（见 30.3）。

`Ask-Text` 函数保留（别的流程可能用），但新建飞机不再弹它。

### 30.2 空值不再建条目 —— 没写的字段直接继承克隆源（m06646）

`Get-AirNewEntryTemplate` 生成的模板现在是三层：

```
# 说明行（不写入）
cloneFrom = 762    # 必写：组件/数值从 762 复制
aircraftType = f   # 必写：机种
# maxSpeed = 550   # 继承克隆源；要改就删掉行首 #
# maxHp = 800      # 继承克隆源；要改就删掉行首 #
```

写入路径（`Show-NewEntryDialog` 尾部）本来就 `if ($val.Length -eq 0) { continue }`，
再配合「继承值全部是 `#` 注释行」，结果是：**只有用户主动删掉 `#` 并改过的字段才会进表**。
表里不再堆一堆和原版一模一样的数值，插件读不到键时按克隆源原值走，即「直接继承」。

### 30.3 飞机表头补全身份字段

`aircraft.txt` 的「＋按 ID 新建飞机」段现在列出 9 个身份字段（字段名统一 `PadRight(21) + ' '`，
否则 `Parse-Header` 的「两个空格」规则会静默丢字段）：

| 字段 | 说明 |
| --- | --- |
| `cloneFrom` / `cloneOf` | 克隆源零件 ID（两种写法插件都认） |
| `visualId` / `visualOf` | 外观模型零件 ID（空 = 同克隆源） |
| `name` | 新显示名（只影响 UI） |
| `aircraftType` | 机种 f / b / tb / db / r |
| `basePartId` | 库存里挂在哪个母型下（空 = 平铺） |
| `hideCloneRenderers` | 隐藏克隆源自带模型（1=隐藏） |
| `hideFromInventory` | 从库存隐藏（1=隐藏） |

### 30.4 飞机表现在有零件树

原来 `Test-PartsTable` 只认 `weapons` / `radars`，飞机表在左侧树里只有一个空节点，
已有条目（3001 / 3003 …）根本点不开 → 这也是「看不到克隆/模型字段」的原因之一。

改动：

- `Test-PartsTable` 增加 `aircraft`；
- `Get-CatalogIds` 对 aircraft 额外枚举 `_part_defaults.txt` 里所有 `part.<id>.aircraftType` 的 ID，
  所以没配过的原版飞机也会列出来（需要先按 F3 导出过一次原版值）；
- `Build-PartNodes` 对 aircraft 按 `Get-AirTypeKeyFromPart` 分类：战斗机 / 轰炸机 / 鱼雷机 / 俯冲轰炸机 / 侦察机 / 未分类；
- 新增 `Get-FieldsForPart($id,$cat)`：飞机表不分武器类别，把 6 个分节的字段合并去重后逐条列出，
  这样点开 869 就能看到 `basePartId`、`maxSpeed` … 全部可填字段（42 行）；
- 详情面板给飞机多打一行 `机种： …`。

### 30.5 事故记录：补丁误截表尾（已全量恢复）

补丁 v6 假设「＋按 ID 新建飞机」是 aircraft.txt 的最后一节，于是 `IndexOf` 到文件尾整段替换，
把文件末尾的 41 行数据（3001 / 3002 / 3003 / 869 / 870 / global.*）全删了。
已从同目录 `aircraft.txt.bak` 恢复全部 41 行并逐键校验；另把 15 行「22:08 那次保存前存在、
现在表里没有」的行（多为自动补齐误写到 `global.` 下的 `global.cloneFrom` / `global.name` 之类）
以注释形式补在文件末尾，需要时删掉 `#` 即可。

**教训**：改表头只替换「表头那一段」，不要一路截到文件尾；表头之后永远跟着数据行。

### 30.6 验证

`-SelfTest` / `-TestEntry` / `-TestSave` / `-TestDelete` 全 exit 0；`-Probe` 新增飞机段输出：

```
飞机表: 类别 1 个
  未分类（没有 aircraftType 数据）（6 个，已配 6）
选中飞机零件: ● 869 · 佩特利亚可夫 Pe-8 重型轰炸机（100kg FAB-100 高爆航弹*24）
  → 表格行数: 42
    [869] 原型零件 ID / basePartId  原版=  值=871
    [869] 最大速度 / maxSpeed  原版=  值=
```

进游戏按一次 F3（`_part_defaults.txt` 目前 0 条 `aircraftType`、0 条 `warheadType`），
飞机就会自动按机种分组、原版值列也会有数据。
'@ -replace "`r`n", "`n"

$enc = New-Object Text.UTF8Encoding($false)
[IO.File]::AppendAllText($readme, ($sec -replace "`n", "`r`n"), $enc)
Copy-Item $readme '<旧项目根>\README.md' -Force
"README: " + (Get-Item $readme).Length + " bytes"
"game README: " + (Get-Item '<旧项目根>\README.md').Length + " bytes"
