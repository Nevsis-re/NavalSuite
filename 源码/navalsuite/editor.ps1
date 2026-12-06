# Naval Suite 配置表编辑器 v2（Windows Forms）
# - 左侧：表 → 零件类别 → 零件（按零件 ID 分层）
# - 右侧：选中零件的「所有能改的选项」都列出来（没填的以空值行显示，可直接填）
# - 每行都有来源/百科建议值；底部始终显示完整说明，文字不截断
# 用法：双击 配置表编辑器.cmd，或
#   powershell -ExecutionPolicy Bypass -STA -File editor.ps1 [-Dir <配置表目录>]
#
# ---------------- 弹药目录 / 挂点映射（插件内二级菜单使用，编辑器不建树） ----------------
# ammo.txt      ammo.<弹药ID>.kind = bomb|torpedo|rocket|mg
#               另有 name / damage / penetration / bulletType / count / speed / caliber /
#               range / height / attackRange（米）/ salvo / rpm
#               （rocket 复用炸弹挂点：attackRange>0 时 ACS 侧按火箭齐射发射）
# aircraft.txt  <零件ID>.hardpoint.<序号> = <弹药ID>    序号从 0 开始，对应挂点按钮顺序
#               <零件ID>.loadout = <预设ID>             整机套用一套预设（可选）
#               loadout.<预设ID>.hardpoint.<序号> = <弹药ID>
# loadouts.txt  玩家在游戏里「二级挂载菜单」选的值，优先级最高；插件自动写，一般不用手改
# demo 飞机     空基导弹 ID 形如 demo.asm.<飞机ID> / demo.aam.* / demo.asw.* / demo.gtorpedo.*
# 说明：这些键不是左侧树里的「零件 ID」，编辑器不把它们编进树；
#       要手工改请直接编辑 txt——每张表的表头注释里有完整字段说明。
param(
    [string]$Dir = '',
    [switch]$SelfTest,
    [switch]$Probe,
    [switch]$AutoFill,
    [switch]$TestSave,
    [switch]$TestEntry,
    [switch]$TestDelete,
    [switch]$MountTest
)

# 默认配置目录：脚本所在目录\BepInEx\config\NavalSuite（编辑器被安装进游戏根目录时）。
# 不写死任何本机路径；也可以用 -Dir 指定别的配置目录。
if ([string]::IsNullOrEmpty($Dir)) {
    $scriptDir = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $PSCommandPath }
    $Dir = Join-Path $scriptDir 'BepInEx\config\NavalSuite'
}

# WinForms 需要 STA 线程，powershell 默认是 MTA —— 不是 STA 就自己重启一份
if (-not $SelfTest -and -not $AutoFill -and -not $TestSave -and -not $TestEntry -and -not $TestDelete -and -not $MountTest -and [Threading.Thread]::CurrentThread.GetApartmentState() -ne 'STA') {
    $argList = @('-STA', '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$PSCommandPath`"", '-Dir', "`"$Dir`"")
    Start-Process -FilePath (Get-Process -Id $PID).Path -ArgumentList $argList
    return
}

Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
[System.Windows.Forms.Application]::EnableVisualStyles()

$script:lines = @()
$script:dataRows = @()
$script:currentFile = $null
$script:dirty = $false
$script:hasBom = $false
$script:eol = "`r`n"
$script:partIndex = @{}
$script:partValues = @{}
$script:sections = @()
$script:tableCounts = @{}

# ---------------- 表名（中文）与常用字段 ----------------
$script:TableNames = [ordered]@{
    'weapons'  = '武器（发射架/舰炮/鱼雷/深弹）'
    'missiles' = '导弹机制（齐射/轮次/拦截）'
    'radars'   = '雷达与视野（对空/对海）'
    'ai'       = '僚机与 AI（接管组/油门）'
    'aircraft' = '飞机本体（克隆/性能/投放）'
    'ammo'     = '弹药目录（ammo.txt · 弹药定义）'
    'loadouts' = '飞机挂载（挂点→弹药 · 挂载编辑器）'
    'chaff'    = '干扰弹发射器（chaff.txt · fa18）'
    'datalink' = 'fa18 数据链 / 雷达（datalink.txt）'
    'features' = '功能开关（features.txt）'
    'perks'    = '舰长技能'
    'hidden'   = '隐藏零件'
    'parts'    = '零件数据覆盖'
    'world'    = '全局开关'
}
$script:TableOrder = @('features', 'weapons', 'missiles', 'radars', 'ai', 'aircraft', 'ammo', 'loadouts', 'chaff', 'datalink', 'perks', 'hidden', 'parts', 'world')

# ammo.txt / loadouts.txt 的表头是插件生成的纯 # 注释（没有【分节】），
# 编辑器这边补一份字段清单，让「新建条目」也能按「字段 = 值」模板生成。
$script:DocFieldsSpec = @{
    'ammo' = @(
        @('kind', '弹药类型：bomb 炸弹 / torpedo 鱼雷 / rocket 火箭弹 / missile 导弹 / mg 机枪（必填）')
        @('name', '显示名（挂载菜单与 tooltip 用）')
        @('damage', '伤害')
        @('penetration', '穿甲（毫米，bomb / rocket 用）')
        @('bulletType', '弹种：HE / AP / SAP（bomb / rocket 用）')
        @('count', '每个挂点的弹药数（bomb / rocket）')
        @('salvo', '火箭弹每次齐射发数（rocket）')
        @('attackRange', '火箭弹开火距离（米；1 米 = 2 引擎单位）')
        @('speed', '鱼雷航速 / 火箭弹初速；rocket 写 0 = 用 ACS 默认 250')
        @('caliber', '鱼雷口径')
        @('range', '鱼雷射程')
        @('height', '投雷高度')
        @('rpm', '机枪射速（mg；不写则回退 speed）')
        @('nation', '国家 / 阵营（可选；留空 = 通用）')
    )
    'loadouts' = @(
        @('ammoList', '按挂点顺序的弹药 ID 列表，逗号分隔（例：ammo.torpedo,ammo.ffar）；写入后这一行是「<零件ID> = 这串值」')
    )
    'chaff' = @(
        @('enabled', '总开关：1 = fa18 干扰弹可用，0 = 关闭')
        @('perRounds', '每轮干扰弹数量（按深弹备弹 × 这个系数算总容量）')
        @('rackCount', '每座发射器的外观挂点数量（只影响视觉）')
        @('visuals', '是否给发射器/自定义发射器零件生成外观挂点（1/0）')
        @('roundsDefault', '没在 launcher.<ID> 里单独配置时，每座发射器的默认备弹轮数')
        @('launcherIds', '额外算作干扰弹发射器的零件 ID，逗号分隔（留空 = 只用深弹发射器）')
        @('deployKey', '投弹热键名（如 B / V / G；留空 = 用 BepInEx 配置里的热键）')
        @('rounds', '（launcher.<零件ID>.rounds）这座发射器的备弹轮数')
        @('chaff', '（launcher.<零件ID>.chaff）这座发射器每轮几发')
        @('rack', '（launcher.<零件ID>.rack）这座发射器的外观挂点数量')
    )
    'datalink' = @(
        @('enabled', '总开关：1 = 插件接管 fa18 数据链/雷达判定，0 = 完全不干预')
        @('tickInterval', '刷新间隔（秒），默认 0.5')
        @('logInterval', '统计日志间隔（秒），默认 30')
        @('maxPushedTargets', '每轮最多把几个目标写进 fa18 的 RadarTargets（0 = 不推）')
        @('pushTargets', '是否把插件看到的目标写进航空雷达表 RadarTargets（1/0）')
        @('pushContacts', '是否把舰船接触写进 RadarContacts（1/0）')
        @('useRadarGain', '三波段距离是否乘雷达增益（1/0；0 = 固定基准距离）')
        @('bandLongMeters', '飞机雷达波段基准距离（米），默认 10000')
        @('bandMediumMeters', '舰船雷达波段基准距离（米），默认 5000')
        @('bandShortMeters', '导弹雷达波段基准距离（米），默认 1000')
        @('mediumBandGivesVision', '中波段命中是否等於「看见」（1/0）')
        @('asmLaunchMinMeters', '反舰导弹最小发射距离（米），默认 1500')
        @('aamLaunchMinMeters', '空空导弹最小发射距离（米），默认 3000')
        @('requireFireControlRadar', '信息链前置：玩家舰上要有火控雷达才生效（1/0，默认 1）')
        @('fireControlRadarIds', '火控雷达零件 ID，逗号分隔；留空 = 按零件名关键字判定')
        @('fireControlKeywords', '零件名里含这些词就算火控雷达（默认 火控,Fire Control,FCR,GFCS,射击指挥仪）')
    )
    'features' = @(
        @('enabled', '开关：1 = 启用，0 = 关闭（module.* 是模块级；其余是细分功能）')
    )
}

$script:FieldHints = @{
    'weapons' = @('missileMaxRange', 'minRange', 'missleMaxSpeed', 'missleJetSpeed', 'missleAcceleration',
                  'maxGForce', 'interceptionRate', 'damage', 'explosionRadius', 'boosterSpiltTime',
                  'startManeuverTime', 'animTime', 'animYaw', 'animPitch', 'animRoll',
                  'tubeReloadTime', 'shotsPerLoad', 'aimRotate', 'aimYawSpeed', 'aimYawLimit',
                  'aimPitch', 'aimPitchSpeed', 'aimPitchMin', 'aimPitchMax', 'aimReturn',
                  'bulletSpeed', 'maxRange', 'heDamage', 'apDamage', 'spreadX', 'spreadY',
                  'reloadTime', 'traverseSpeed', 'verticleTraverse', 'aaSpread', 'aaDamage', 'caliber',
                  'torpedoSpeed', 'loadTime', 'cruiseHeight',
                  'MuzzleSpeed', 'Depth', 'SpreadXDegs', 'SpreadYDegs', 'MagazineCapacity')
    'missiles' = @('salvoFire', 'rateLimit', 'requireFireControl', 'fireControlRadarIds', 'roundTimeout',
                   'dynamicInterception', 'speedPenaltyBase', 'minInterceptionRate',
                   'antiFlyObjectInterval', 'selfHitIgnore')
    'radars'   = @('role', 'rangeAA', 'rangeAS', 'rangeMeter', 'rangeS', 'rangeX', 'visionMeters', 'attackRadiusMul', 'attackRadiusMeters')
    'ai'       = @('wingmanPartIds', 'defaultDistance', 'defaultBearing', 'panelKey', 'rescanIntervalFrames',
                   'arrivedRadius', 'throttleFullDistance', 'throttleCruise', 'squadronAttackRange',
                   'useBackgroundThreading', 'syncFormationFollow', 'partIds', 'takeAim', 'takeMissile',
                   'followFighter', 'followBomber', 'followTorpedo', 'followDiveBomber', 'followRecon')
    'aircraft' = @('cloneOf', 'basePartId', 'bombName', 'bombDamage', 'bombPenetration', 'bombCount',
                   'releaseDistance', 'followDistance', 'followBearing')
    'world'    = @('wikiDefaults', 'wikiAutoFill', 'explosionEnabled', 'explosionRules', 'visionEnabled',
                   'visionAffectsUI', 'visionAffectsAI', 'visionAffectsLock', 'bareVisionMeters',
                   'limitWeaponRange', 'aircraftVisionCapMeters', 'perfShareMaterials', 'perfInstancing',
                   'perfOnlyInBuilder')
}

# 字段英文名 → 中文短名（表格里「字段（中文）」列用；没收录的回退成英文名）
$script:FieldZh = @{
    # 射程 / 装填 / 伤害
    'maxRange' = '最大射程'; 'minRange' = '最小射程'
    'rangeMeters' = '射程（米）'; 'rangeMul' = '射程倍率'; 'rangeAA' = '对空范围'; 'rangeAS' = '对海范围'
    'reloadTime' = '装填时间'; 'tubeReloadTime' = '单管装填时间'
    'shotsPerLoad' = '装填前发射数'; 'loadTime' = '装填时间'; 'rateLimit' = '射速上限'
    'damage' = '伤害'; 'heDamage' = '高爆伤害'; 'apDamage' = '穿甲伤害'
    'aaDamage' = '防空伤害'; 'damageMul' = '伤害倍率'; 'maxDamage' = '最大伤害'; 'minDamage' = '最小伤害'
    'explosionRadius' = '爆炸半径'; 'firepower' = '火力'
    # 弹道 / 散布 / 转速
    'bulletSpeed' = '炮弹速度'; 'MuzzleSpeed' = '出膛速度'; 'EngineMuzzleSpeed' = '出膛速度'
    'spreadX' = '水平散布'; 'spreadY' = '垂直散布'; 'aaSpread' = '防空散布'
    'SpreadXDegs' = '水平散布（度）'; 'SpreadYDegs' = '垂直散布（度）'
    'traverseSpeed' = '水平转速'; 'verticleTraverse' = '垂直转速'; 'caliber' = '口径'
    'MagazineCapacity' = '弹仓容量'; 'capacity' = '容量'; 'Depth' = '下潜深度'
    # 鱼雷 / 导弹
    'torpedoSpeed' = '鱼雷航速'; 'cruiseHeight' = '鱼雷定深（负=水下）'
    'missileMaxRange' = '导弹射程'; 'missleMaxSpeed' = '导弹最高速'; 'missleJetSpeed' = '出管初速'
    'missleAcceleration' = '导弹加速度'; 'maxGForce' = '最大过载'; 'interceptionRate' = '拦截率'
    'minInterceptionRate' = '最低拦截率'; 'boosterSpiltTime' = '助推器分离'; 'startManeuverTime' = '开始机动'
    'salvoFire' = '齐射'; 'roundTimeout' = '齐射超时'; 'requireFireControl' = '需要火控'
    'fireControlRadarIds' = '火控雷达 ID'; 'dynamicInterception' = '动态拦截'
    'speedPenaltyBase' = '速度惩罚基数'; 'antiFlyObjectInterval' = '反导间隔'; 'selfHitIgnore' = '自伤忽略'
    # 全局开关（world.txt）
    'separateModParts' = '模组零件数值分离'
    'enableClonedAircraft' = '生成配置表克隆机'
    'attackSquadronMerge' = 'A 中队（攻击机混编）'
    'datalinkCompat' = '数据链兼容（fa18 demo）'
    'datalinkPushContacts' = '数据链推送雷达接触'
    'heliAircraftIds' = '直升机零件 ID'
    'heliVisionMeters' = '直升机视野（米）'
    'visualRangeMeters' = '目视剪影距离（米）'
    'wingmanUseDatalink' = '僚机使用数据链'
    'ammoMagazineEnabled' = '弹药量系统'
    # 干扰弹发射器（chaff.txt）
    'perRounds' = '每轮干扰弹数'; 'rackCount' = '外观挂点数'; 'visuals' = '外观挂点开关'
    'roundsDefault' = '默认备弹轮数'; 'launcherIds' = '额外发射器零件 ID'; 'deployKey' = '投弹热键'
    'rounds' = '备弹轮数'; 'chaff' = '每轮发数'; 'rack' = '外观挂点数'
    # fa18 数据链 / 雷达（datalink.txt）
    'tickInterval' = '刷新间隔（秒）'; 'logInterval' = '日志间隔（秒）'
    'maxPushedTargets' = '最多推送目标数'; 'pushTargets' = '推送航空雷达表'
    'pushContacts' = '推送舰船接触表'; 'useRadarGain' = '距离乘雷达增益'
    'bandLongMeters' = '长波段基准距离（米）'; 'bandMediumMeters' = '中波段基准距离（米）'
    'bandShortMeters' = '短波段基准距离（米）'; 'mediumBandGivesVision' = '中波段算视野'
    'asmLaunchMinMeters' = '反舰导弹最小发射距离（米）'; 'aamLaunchMinMeters' = '空空导弹最小发射距离（米）'
    'requireFireControlRadar' = '信息链需要火控雷达（1/0）'
    'fireControlKeywords' = '火控雷达名字关键字'
    # 功能开关（features.txt）
    'enabled' = '开关（1 = 开 / 0 = 关）'
    # 发射架动画 / 瞄准
    'animTime' = '发射前动画'; 'animYaw' = '动画偏航角'; 'animPitch' = '动画俯仰角'; 'animRoll' = '动画横滚角'
    'aimRotate' = '瞄准跟随'; 'aimYawSpeed' = '瞄准转速'; 'aimYawLimit' = '瞄准限位'
    'aimPitch' = '瞄准俯仰'; 'aimPitchSpeed' = '俯仰转速'; 'aimPitchMin' = '俯仰下限'
    'aimPitchMax' = '俯仰上限'; 'aimReturn' = '回正'
    # 雷达 / 视野
    'role' = '雷达角色'; 'visionMeters' = '视野距离'; 'attackRadiusMul' = '攻击半径倍率'
    'attackRadiusMeters' = '攻击半径（米）'; 'attackRadius' = '攻击半径'; 'remoteAttackRadius' = '远程攻击半径'
    # 僚机 / AI
    'wingmanPartIds' = '僚机零件 ID'; 'defaultDistance' = '默认距离'; 'defaultBearing' = '默认方位'
    'panelKey' = '面板按键'; 'rescanIntervalFrames' = '重扫间隔（帧）'; 'arrivedRadius' = '到达半径'
    'throttleFullDistance' = '全油门距离'; 'throttleCruise' = '巡航油门'
    'throttleCruiseDistance' = '巡航距离'; 'throttleStopDistance' = '停车距离'
    'throttleSlewSeconds' = '油门响应'; 'squadronAttackRange' = '中队攻击范围'
    'squadronApproachStandoff' = '接敌保持距离'; 'squadronFormationSpacing' = '编队间距'
    'squadronCapacityUnclamp' = '解除编队上限'; 'useBackgroundThreading' = '后台线程'
    'backgroundThreadSleepMs' = '后台线程休眠'; 'syncFormationFollow' = '同步编队跟随'
    'syncAAState' = '同步防空状态'; 'syncWeaponSwitches' = '同步武器开关'
    'partIds' = '零件 ID 列表'; 'takeAim' = '接管瞄准'; 'takeMissile' = '接管导弹'
    'followFighter' = '跟战斗机'; 'followBomber' = '跟轰炸机'; 'followTorpedo' = '跟鱼雷机'
    'followDiveBomber' = '跟俯冲轰炸机'; 'followRecon' = '跟侦察机'
    # 飞机
    'cloneOf' = '克隆自'; 'basePartId' = '原型零件 ID'; 'visualOf' = '外观来自'
    'aircraftType' = '飞机类型'; 'squadronType' = '中队类型'; 'aircraftVisionCapMeters' = '飞机视野上限'
    'bombName' = '炸弹名'; 'bombType' = '炸弹类型'; 'bombDamage' = '炸弹伤害'
    'bombPenetration' = '炸弹穿深'; 'bombCount' = '炸弹数量'; 'releaseDistance' = '投放距离'
    'bombRadius' = '炸弹爆炸半径'
    # 弹药目录 / 挂点映射（ammo.txt + aircraft.txt hardpoint + loadouts.txt）
    'kind' = '弹药类型'; 'penetration' = '穿甲'; 'bulletType' = '弹种'; 'salvo' = '齐射发数'
    'attackRange' = '攻击距离（米）'; 'rpm' = '射速'; 'height' = '投雷高度'; 'range' = '射程'
    'count' = '数量'; 'speed' = '速度'; 'nation' = '国家'
    'hardpoint' = '挂点'; 'loadout' = '挂点预设'
    # 鱼雷（舰载 + 航空鱼雷）
    'torpedoName' = '鱼雷名称'; 'torpedoCaliber' = '鱼雷口径'; 'torpedoRange' = '鱼雷射程'
    'torpedoHeight' = '投雷高度'; 'torpedoDamage' = '鱼雷伤害'
    # 飞机（克隆 / 五类机种）
    'cloneFrom' = '复制自零件'; 'visualId' = '外观用零件'; 'name' = '新名称'
    'hideFromInventory' = '从库存隐藏'; 'foldable' = '可折翼'
    'takeOffWay' = '起飞方式'; 'landingWay' = '降落方式'; 'normalPitch' = '引擎音调'
    'torDeployDistance' = '投雷开始距离'; 'torpedoDivision' = '鱼雷扇面角'
    'bombingErrorX' = '投弹横向误差'; 'bombingErrorY' = '投弹纵向误差'
    'followDistance' = '伴飞距离'; 'followBearing' = '伴飞方位'; 'airCombatAmmo' = '空战弹药'
    'climbRate' = '爬升率'; 'maxSpeed' = '最大速度'; 'takeoffRun' = '起飞滑跑'
    'formationHeight' = '编队高度'; 'formationSpacingX' = '编队横向间距'; 'formationSpacingZ' = '编队纵向间距'
    'strafeDeployDistance' = '扫射投放距离'; 'strafeRange' = '扫射射程'; 'strafeWidth' = '扫射宽度'
    'remoteBomberIds' = '远程轰炸机 ID'; 'remoteBombName' = '远程炸弹名'; 'remoteBombType' = '远程炸弹类型'
    'remoteBombCount' = '远程炸弹数'; 'remoteBombDamage' = '远程炸弹伤害'
    'remoteBombPenetration' = '远程炸弹穿深'; 'hideCloneRenderers' = '隐藏克隆渲染'
    # 零件 / 技能
    'armor' = '装甲'; 'density' = '密度'; 'volume' = '体积'; 'maxHp' = '最大血量'; 'cost' = '费用'
    'type' = '类型'; 'hidden' = '隐藏'; 'applyHiddenList' = '应用隐藏列表'
    'armorAnyPart' = '所有零件装甲'; 'armorSoundVolume' = '装甲音效音量'
    'maneuverability' = '机动'; 'modifiers' = '修正'; 'mutuallyExclusive' = '互斥'; 'dependencies' = '依赖'
    # 全局 / 性能
    'wikiDefaults' = '百科默认值'; 'wikiAutoFill' = '百科自动填'; 'vanillaDefaults' = '原版数值'
    'vanillaDefaultsAutoScan' = '自动扫描原版'; 'explosionEnabled' = '爆炸'
    'explosionRules' = '爆炸规则'; 'visionEnabled' = '视野'; 'visionAffectsUI' = 'UI 受视野限制'
    'visionAffectsAI' = 'AI 受视野限制'; 'visionAffectsLock' = '锁定受视野限制'
    'bareVisionMeters' = '裸视距离'; 'limitWeaponRange' = '限制武器射程'
    'perfShareMaterials' = '共享材质'; 'perfInstancing' = '实例化'; 'perfOnlyInBuilder' = '仅船坞内'
    'perfDockShadowOff' = '船坞关阴影'; 'waveDisableReadBack' = '关闭回读'
    'dockMergeMinParts' = '合批零件门槛'; 'perfDockIdleSeconds' = '合批空闲等待'
    'waveFourierSize' = '傅里叶尺寸'; 'waveGpu' = '波浪 GPU'; 'waveMinShaderLevel' = '最低着色器级别'
    'layoutRebuildInterval' = '布局重建间隔'; 'textCache' = '文本缓存'; 'tmpTextCache' = 'TMP 文本缓存'
    'uguiCache' = 'UGUI 缓存'; 'interval' = '间隔'
    'explosionRangeMul' = '爆炸半径倍率'; 'pathfindBounds' = '寻路网格尺寸'
}

# 大小写敏感的同名字段（深水炸弹 / 舰炮用大写开头），PS 哈希表默认不分大小写，单独放一张表
$script:FieldZhExact = New-Object 'System.Collections.Hashtable' ([StringComparer]::Ordinal)
$script:FieldZhExact['MaxRange'] = '最大射程'
$script:FieldZhExact['ReloadTime'] = '装填时间'
$script:FieldZhExact['Damage'] = '伤害'
$script:FieldZhExact['Depth'] = '下潜深度'

function Get-FieldZh([string] $prop) {
    if (-not $prop) { return '' }
    $p = $prop
    if ($p.Contains('.')) { $p = $p.Substring($p.LastIndexOf('.') + 1) }
    # loadouts 的 <零件ID>.hardpoint.<序号> 里「序号」是纯数字，给个中文名
    if ($script:currentTableName -eq 'loadouts' -and $p -match '^\d+$') { return '挂点序号' }
    if ($script:FieldZhExact.ContainsKey($p)) { return $script:FieldZhExact[$p] }
    if ($script:FieldZh.ContainsKey($p)) { return $script:FieldZh[$p] }
    return $p
}

# ammo / loadouts 没有【分节】表头，用内置字段清单给「新建条目」用
function Get-DocFields([string]$table) {
    $out = New-Object System.Collections.Generic.List[object]
    if (-not $script:DocFieldsSpec.ContainsKey($table)) { return , $out }
    foreach ($x in $script:DocFieldsSpec[$table]) {
        if ($null -eq $x) { continue }
        $out.Add([pscustomobject]@{ Name = "$($x[0])"; Doc = "$($x[1])" })
    }
    return , $out
}

# 类别（partdump 里的）→ 表头里的分节名，用来判断"这个零件能改哪些字段"
$script:CatToSection = @{
    'asm'     = '导弹发射架'
    'sam'     = '导弹发射架'
    'gun'     = '舰炮'
    'ciws'    = '舰炮'
    'aa'      = '舰炮'
    'torpedo' = '鱼雷'
    'depth'   = '深水炸弹'
    'radar'   = '雷达'
}
$script:CatLabel = @{
    'asm' = '发射架（反舰导弹）'; 'sam' = '发射架（防空导弹）'
    'gun' = '舰炮'; 'ciws' = '近防炮'; 'aa' = '防空炮'
    'torpedo' = '鱼雷'; 'depth' = '深水炸弹'; 'radar' = '雷达'
    'other' = '其他零件'
    'f' = '战斗机'; 'b' = '轰炸机'; 'tb' = '鱼雷机'; 'db' = '俯冲轰炸机'; 'r' = '侦察机'
    'unknown' = '未分类（没有 aircraftType 数据）'
}

function Get-TableLabel([string] $file) {
    $name = [IO.Path]::GetFileNameWithoutExtension($file)
    if ($script:TableNames.Contains($name)) { return $script:TableNames[$name] }
    return $name
}

# ---------------- 解析 / 回写（保真：BOM、换行、注释、行序） ----------------
function Parse-File([string]$path) {
    $bytes = [IO.File]::ReadAllBytes($path)
    $script:hasBom = ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF)
    $text = [IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)
    $crlf = [regex]::Matches($text, "`r`n").Count
    $lf = [regex]::Matches($text, "`n").Count
    $script:eol = if ($crlf -gt ($lf / 2)) { "`r`n" } else { "`n" }
    $script:lines = $text -split "`r?`n"
    if ($script:lines.Count -gt 0 -and $script:lines[$script:lines.Count - 1] -eq '') {
        $script:lines = @($script:lines[0..($script:lines.Count - 2)])
    }
    $script:dataRows = @()
    for ($i = 0; $i -lt $script:lines.Count; $i++) {
        $l = $script:lines[$i].Trim()
        if ($l.Length -eq 0 -or $l.StartsWith('#') -or $l.StartsWith('//') -or $l.StartsWith(';') -or $l.StartsWith('[')) { continue }
        if ($l -match '^([^=\s]+)\s*=\s*(.*)$') {
            $script:dataRows += [pscustomobject]@{ Line = $i; Id = $Matches[1]; Value = $Matches[2] }
        }
    }
}

function Split-Entry([string]$l) {
    $note = ''
    $hash = -1
    for ($i = 0; $i -lt $l.Length; $i++) {
        if ($l[$i] -eq '#' -or ($l[$i] -eq '/' -and $i + 1 -lt $l.Length -and $l[$i + 1] -eq '/')) { $hash = $i; break }
    }
    if ($hash -ge 0) { $note = $l.Substring($hash).TrimStart('#', '/', ' ', "`t"); $l = $l.Substring(0, $hash) }
    $id = ''; $prop = ''; $value = ''
    if ($l -match '^\s*([^=\s]+?)\s*=\s*(.*?)\s*$') {
        $left = $Matches[1]; $value = $Matches[2]
        $dot = $left.LastIndexOf('.')
        if ($dot -gt 0) { $id = $left.Substring(0, $dot); $prop = $left.Substring($dot + 1) } else { $id = $left; $prop = '' }
    }
    [pscustomobject]@{ Id = $id; Prop = $prop; Value = $value; Note = $note }
}

# ---------------- 表头分节解析：拿到"每类零件能改哪些字段 + 字段说明" ----------------
function Parse-Header([string]$path) {
    $script:sections = @()
    $common = New-Object System.Collections.Generic.List[object]
    $cur = $null
    foreach ($raw in [IO.File]::ReadAllLines($path)) {
        $t = $raw.Trim()
        if (-not $t.StartsWith('#')) {
            if ($t.Length -gt 0 -and -not $t.StartsWith('[')) { break }
            continue
        }
        $body = $t.TrimStart('#').Trim()
        if ($body.Length -eq 0) { continue }

        # 【分节名】
        $m = [regex]::Match($body, '^【(.+?)】')
        if ($m.Success) {
            $cur = [pscustomobject]@{ Name = $m.Groups[1].Value; Fields = New-Object System.Collections.Generic.List[object] }
            $script:sections += $cur
            continue
        }

        # 字段 + 说明：field   说明文字（2 个以上空格、= 或 ：分隔）
        $fm = [regex]::Match($body, '^([A-Za-z_][A-Za-z0-9_\.]*)\s*(?:[=:：]\s*|\s{2,})(.+)$')
        if (-not $fm.Success) {
            # 一行多个字段名： "bulletSpeed maxRange heDamage apDamage"
            if ($body -match '^[A-Za-z_][A-Za-z0-9_]*(\s+[A-Za-z_][A-Za-z0-9_]*)+$') {
                foreach ($tok in ($body -split '\s+')) {
                    if ($tok.Length -eq 0) { continue }
                    $it = [pscustomobject]@{ Name = $tok; Full = $tok; Doc = '' }
                    if ($null -ne $cur) { $cur.Fields.Add($it) } else { $common.Add($it) }
                }
            }
            continue
        }
        $fname = $fm.Groups[1].Value
        $ftext = $fm.Groups[2].Value.Trim()
        $dot = $fname.LastIndexOf('.')
        $short = if ($dot -gt 0) { $fname.Substring($dot + 1) } else { $fname }
        $item = [pscustomobject]@{ Name = $short; Full = $fname; Doc = $ftext }
        if ($null -ne $cur) { $cur.Fields.Add($item) } else { $common.Add($item) }
    }
    if ($common.Count -gt 0) {
        $script:sections = @([pscustomobject]@{ Name = '通用'; Fields = $common }) + $script:sections
    }
}

function Get-SectionFields([string] $category) {
    $want = $null
    if ($category -and $script:CatToSection.ContainsKey($category)) { $want = $script:CatToSection[$category] }
    $out = New-Object System.Collections.Generic.List[object]
    foreach ($s in $script:sections) {
        if ($s.Name -eq '通用' -or $null -eq $want -or $s.Name -eq $want) {
            foreach ($f in $s.Fields) { $out.Add($f) }
        }
    }
    $seen = @{}
    $uniq = New-Object System.Collections.Generic.List[object]
    foreach ($f in $out) {
        if ($seen.ContainsKey($f.Name)) { continue }
        $seen[$f.Name] = 1
        $uniq.Add($f)
    }
    return $uniq
}

# ---------------- 零件目录（_part_index.txt / _part_values.txt） ----------------
function Load-Catalogs {
    $script:partIndex = @{}
    $script:partValues = @{}
    if (-not $script:currentDir) { return }

    $pi = Join-Path $script:currentDir '_part_index.txt'
    if (Test-Path $pi) {
        foreach ($l in [IO.File]::ReadAllLines($pi)) {
            $t = $l.Trim()
            if (-not $t.StartsWith('#')) { continue }
            $t = $t.TrimStart('#').Trim()
            $i = $t.IndexOf(' = ')
            if ($i -le 0) { continue }
            $id = $t.Substring(0, $i).Trim()
            if ($id -notmatch '^\d+$') { continue }
            $segs = $t.Substring($i + 3).Split('|')
            $zh = $segs[0].Trim()
            $en = if ($segs.Count -ge 2) { $segs[1].Trim() } else { '' }
            $cat = if ($segs.Count -ge 3) { $segs[2].Trim() } else { '' }
            $model = if ($segs.Count -ge 4) { $segs[3].Trim() } else { '' }
            $typeName = ''
            $warhead = ''
            for ($si = 4; $si -lt $segs.Count; $si++) {
                $s = $segs[$si].Trim()
                if ($s.StartsWith('model:')) { $typeName = $s.Substring(6).Trim() }
                elseif ($s.StartsWith('warhead:')) { $warhead = $s.Substring(8).Trim() }
            }
            $has = -not ($model -eq '' -or $model -eq '(no wiki data)')
            $script:partIndex[$id] = [pscustomobject]@{
                Id = $id; Zh = $zh; En = $en; Cat = $cat; Model = $model; HasData = $has
                TypeName = $typeName; Warhead = $warhead
                IsRef = $model.StartsWith('[按口径')
            }
        }
    }

    $pv = Join-Path $script:currentDir '_part_values.txt'
    if (Test-Path $pv) {
        foreach ($l in [IO.File]::ReadAllLines($pv)) {
            $t = $l.Trim()
            if (-not $t.StartsWith('#')) { $t = '#' + $t }
            $t = $t.TrimStart('#').Trim()
            $eq = $t.IndexOf('=')
            if ($eq -le 0) { continue }
            $key = $t.Substring(0, $eq).Trim()
            $val = $t.Substring($eq + 1).Trim()
            $hash = $val.IndexOf('#')
            if ($hash -ge 0) { $val = $val.Substring(0, $hash).Trim() }
            if (-not $key.StartsWith('part.')) { continue }
            $rest = $key.Substring(5)
            $dot = $rest.LastIndexOf('.')
            if ($dot -le 0) { continue }
            $id = $rest.Substring(0, $dot)
            $field = $rest.Substring($dot + 1)
            if (-not $script:partValues.ContainsKey($id)) { $script:partValues[$id] = @{} }
            $script:partValues[$id][$field] = $val
        }
    }

    Load-PartDefaults
}

function Get-PartName([string] $id) {
    if ($id -and $script:partIndex.ContainsKey($id)) {
        $p = $script:partIndex[$id]
        if ($p.Zh) { return $p.Zh }
        if ($p.En) { return $p.En }
    }
    return ''
}

function Get-PartCat([string] $id) {
    if ($id -and $script:partIndex.ContainsKey($id)) { return $script:partIndex[$id].Cat }
    return ''
}

# 百科值 → 该字段的建议值（带单位换算），只做能确定的换算
function Get-Suggest([string] $id, [string] $field) {
    if (-not $id -or -not $script:partValues.ContainsKey($id)) { return '' }
    $v = $script:partValues[$id]
    $cat = Get-PartCat $id
    $ref = if ($v.ContainsKey('__ref')) { '（同口径参考）' } else { '' }
    switch ($field) {
        'maxRange' {
            if ($v.ContainsKey('range_km')) { return "百科 $($v['range_km']) km → 可填 $([double]$v['range_km'] * 1000) 米$ref" }
        }
        'missileMaxRange' {
            if ($v.ContainsKey('range_km')) { return "百科 $($v['range_km']) km → 可填 $($v['range_km'])（该字段就是 km）$ref" }
        }
        'reloadTime' {
            if ($v.ContainsKey('rate_rpm')) {
                $rpm = [double]$v['rate_rpm']
                if ($rpm -gt 0) { return "百科 $($v['rate_rpm']) 发/分 → 可填 $([math]::Round(60 / $rpm, 2)) 秒" }
            }
        }
        'caliber' {
            if ($v.ContainsKey('caliber_mm')) { return "百科 $($v['caliber_mm']) mm" }
        }
        'damage' {
            if ($v.ContainsKey('warhead_kg')) { return "战斗部 $($v['warhead_kg']) kg" }
        }
        'interceptionRate' {
            if ($v.ContainsKey('intercept_pct')) { return "百科拦截率 $($v['intercept_pct'])%$ref" }
        }
        'missleMaxSpeed' {
            if ($v.ContainsKey('speed_mach')) { return "百科 $($v['speed_mach']) 马赫" }
        }
        default {
            if ($v.ContainsKey($field)) { return "百科 $($v[$field])$ref" }
        }
    }
    return ''
}

# ---------------- 自检（不开界面） ----------------
# 原版数值：由插件（F3 或首次自动）导出到 _part_defaults.txt，键是 "part.<id>.<字段> = 值"
function Load-PartDefaults {
    $script:partDefaults = @{}
    if (-not $script:currentDir) { return }
    $f = Join-Path $script:currentDir '_part_defaults.txt'
    if (-not (Test-Path $f)) { return }
    foreach ($l in [IO.File]::ReadAllLines($f)) {
        $t = $l.Trim()
        if ($t.Length -eq 0) { continue }
        if ($t.StartsWith('#')) { $t = $t.TrimStart('#').Trim() }
        $eq = $t.IndexOf('=')
        if ($eq -le 0) { continue }
        $key = $t.Substring(0, $eq).Trim()
        $val = $t.Substring($eq + 1).Trim()
        $h = $val.IndexOf('#')
        if ($h -ge 0) { $val = $val.Substring(0, $h).Trim() }
        if (-not $key.StartsWith('part.')) { continue }
        $script:partDefaults[$key.Substring(5)] = $val
    }
}

function Get-Vanilla([string]$id, [string]$prop) {
    if (-not $script:partDefaults) { return '' }
    if (-not $id -or -not $prop) { return '' }
    $k = "$id.$prop"
    if ($script:partDefaults.ContainsKey($k)) { return $script:partDefaults[$k] }
    return ''
}
# ================= 自动补齐 =================
# 目标：打开编辑器时，把"网页抓到的百科数值"和"游戏里的原版数值"里
#       还没进配置表的部分补进去，并且**每个零件 ID 只补一次**（记在 _autofill.txt）。

function Get-GameDir {
    if (-not $script:currentDir) { return '' }
    try { return [IO.Path]::GetFullPath((Join-Path $script:currentDir '..\..\..')) } catch { return '' }
}

# 网页数据的两份聚合文件不存在就跑一次脚本（脚本已在部署时放到 <游戏目录>\tools\）
function Ensure-Pipeline {
    if (-not $script:currentDir) { return }
    $needIdx = -not (Test-Path (Join-Path $script:currentDir '_part_values.txt'))
    $needWiki = -not (Test-Path (Join-Path $script:currentDir '_wiki_defaults.txt'))

    # 原版数值是进游戏后才导出的，比索引新就说明是刚导出的（里面多了 warheadType），
    # 这时候要重跑一次 part_index，发射架才能按真实弹头分成反舰 / 防空。
    $idxFile = Join-Path $script:currentDir '_part_index.txt'
    $defFile = Join-Path $script:currentDir '_part_defaults.txt'
    if (-not $needIdx -and (Test-Path $idxFile) -and (Test-Path $defFile)) {
        $tIdx = (Get-Item -LiteralPath $idxFile).LastWriteTime
        $tDef = (Get-Item -LiteralPath $defFile).LastWriteTime
        if ($tDef -gt $tIdx.AddSeconds(2)) {
            Write-Verbose "原版数值比零件索引新，重新生成索引"
            $needIdx = $true
        }
    }

    if (-not ($needIdx -or $needWiki)) { return }

    $game = Get-GameDir
    $ps = (Get-Process -Id $PID).Path
    if ($needWiki) {
        $s = Join-Path $game 'tools\mode_fill.ps1'
        if (Test-Path $s) { try { & $ps -NoProfile -ExecutionPolicy Bypass -File $s -Quiet | Out-Null } catch { } }
    }
    if ($needIdx) {
        $s = Join-Path $game 'tools\part_index.ps1'
        if (Test-Path $s) { try { & $ps -NoProfile -ExecutionPolicy Bypass -File $s -Quiet | Out-Null } catch { } }
    }
    Load-Catalogs
}

function Get-AutoFillDone {
    $set = @{}
    if (-not $script:currentDir) { return $set }
    $f = Join-Path $script:currentDir '_autofill.txt'
    if (-not (Test-Path $f)) { return $set }
    foreach ($l in [IO.File]::ReadAllLines($f)) {
        $x = $l.Trim().TrimStart('#').Trim()
        if ($x -match '^\d+$') { $set[$x] = 1 }
    }
    return $set
}

function Save-AutoFillDone($set) {
    if (-not $script:currentDir) { return }
    $f = Join-Path $script:currentDir '_autofill.txt'
    $ids = @($set.Keys) | Sort-Object { [int]$_ }
    $out = New-Object System.Collections.Generic.List[string]
    $out.Add('# 已自动补齐过的零件 ID（每个 ID 只补一次；删掉某行就会重新补它）')
    $out.Add('# 想全部重来：点工具条「重做全部」，或直接删掉本文件。')
    foreach ($id in $ids) { $out.Add("# $id") }
    [IO.File]::WriteAllText($f, (($out -join "`r`n") + "`r`n"), (New-Object Text.UTF8Encoding($false)))
}

# 百科数值 → 该字段可直接写入的数字
function Get-SuggestValue([string]$id, [string]$field) {
    if (-not $id -or -not $script:partValues.ContainsKey($id)) { return '' }
    $v = $script:partValues[$id]
    switch ($field) {
        'maxRange'         { if ($v.ContainsKey('range_km'))     { return ([double]$v['range_km'] * 1000).ToString('0.###') } }
        'missileMaxRange'  { if ($v.ContainsKey('range_km'))     { return ([double]$v['range_km']).ToString('0.###') } }
        'reloadTime'       { if ($v.ContainsKey('rate_rpm'))     { $r = [double]$v['rate_rpm']; if ($r -gt 0) { return ([math]::Round(60 / $r, 2)).ToString('0.##') } } }
        'caliber'          { if ($v.ContainsKey('caliber_mm'))   { return ([double]$v['caliber_mm']).ToString('0.###') } }
        'damage'           { }   # warhead_kg 不能直接当 damage（原版鱼叉 20709 / 221 kg），不自动填
        'interceptionRate' { if ($v.ContainsKey('intercept_pct')){ return ([double]$v['intercept_pct']).ToString('0.###') } }
        'missleMaxSpeed'   { if ($v.ContainsKey('speed_mach'))   { return [math]::Round(([double]$v['speed_mach']) * 340, 0).ToString() } }   # 马赫 → m/s（1 马赫 = 340 m/s）
        'rangeAA'          { if ($v.ContainsKey('range_aa_km'))  { return ([double]$v['range_aa_km'] * 1000).ToString('0.###') } }
        'rangeAS'          { if ($v.ContainsKey('range_as_km'))  { return ([double]$v['range_as_km'] * 1000).ToString('0.###') } }
        'rangeMeter'       { if ($v.ContainsKey('range_as_km'))  { return [math]::Round(([double]$v['range_as_km'] * 1000) * 1.6, 0).ToString() } }   # 米波：波长最长、看得最远
        'rangeS'           { if ($v.ContainsKey('range_as_km'))  { return ([double]$v['range_as_km'] * 1000).ToString('0.###') } }                    # S 波段：对海探测距离
        'rangeX'           { if ($v.ContainsKey('range_as_km'))  { return [math]::Round(([double]$v['range_as_km'] * 1000) * 0.55, 0).ToString() } }  # X：最近但能锁定
        'role' {
            $aa = if ($v.ContainsKey('range_aa_km')) { [double]$v['range_aa_km'] } else { 0 }
            $as = if ($v.ContainsKey('range_as_km')) { [double]$v['range_as_km'] } else { 0 }
            if ($aa -gt 0 -and $as -gt 0) { return 'BOTH' }
            if ($aa -gt 0) { return 'AA' }
            if ($as -gt 0) { return 'AS' }
        }
        default            { if ($v.ContainsKey($field)) { return "$($v[$field])" } }
    }
    return ''
}

# 表里已经写了哪些 "id.prop"
function Get-TableKeys([string]$path) {
    $set = @{}
    if (-not (Test-Path $path)) { return $set }
    foreach ($l in [IO.File]::ReadAllLines($path)) {
        $e = Split-Entry $l
        if ($e.Id.Length -eq 0 -or $e.Prop.Length -eq 0) { continue }
        $set["$($e.Id).$($e.Prop)"] = 1
    }
    return $set
}

function Add-TableLines([string]$path, $lines) {
    if ($lines.Count -eq 0) { return }
    $bytes = [IO.File]::ReadAllBytes($path)
    $hasBom = ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF)
    $text = [IO.File]::ReadAllText($path)
    $crlf = [regex]::Matches($text, "`r`n").Count
    $lf = [regex]::Matches($text, "`n").Count
    $eol = if ($crlf -gt ($lf / 2)) { "`r`n" } else { "`n" }
    $sb = New-Object System.Text.StringBuilder
    [void]$sb.Append($text.TrimEnd())
    [void]$sb.Append($eol)
    foreach ($l in $lines) { [void]$sb.Append($l); [void]$sb.Append($eol) }
    [IO.File]::WriteAllText($path, $sb.ToString(), (New-Object Text.UTF8Encoding($hasBom)))
}

# 真正的补齐：weapons / radars 两张表，每个零件 ID 只处理一次
function Invoke-AutoFill([bool]$Force, [bool]$DryRun) {
    $res = [pscustomobject]@{ Ids = 0; Rows = 0; Tables = @(); Done = 0 }
    if (-not $script:currentDir) { return $res }

    $done = Get-AutoFillDone
    if ($Force -and -not $DryRun) { $done = @{} }

    foreach ($tab in @('weapons', 'radars')) {
        $path = Join-Path $script:currentDir ($tab + '.txt')
        if (-not (Test-Path $path)) { continue }
        $tableName = $tab
        $cats = if ($tab -eq 'weapons') { @('asm', 'sam', 'gun', 'ciws', 'aa', 'torpedo', 'depth') } else { @('radar') }

        Parse-Header $path
        $keys = Get-TableKeys $path
        $newLines = New-Object System.Collections.Generic.List[string]
        $ids = @($script:partIndex.Keys | Where-Object { $cats -contains $script:partIndex[$_].Cat } |
                 Sort-Object { [int]$_ })
        foreach ($id in $ids) {
            if ($done.ContainsKey($id)) { continue }
            $cat = Get-PartCat $id
            $fields = Get-SectionFields $cat
            $addedHere = 0
            foreach ($f in $fields) {
                $k = "$id.$($f.Name)"
                if ($keys.ContainsKey($k)) { continue }
                $val = Get-SuggestValue $id $f.Name
                if ($val -eq '') { continue }
                $newLines.Add("$k = $val    # 自动补齐（百科）")
                $keys[$k] = 1
                $addedHere++
            }
            $res.Ids++
            if (-not $DryRun) { $done[$id] = 1 }
        }
        if ($newLines.Count -gt 0 -and -not $DryRun) {
            Add-TableLines $path $newLines
            $res.Rows += $newLines.Count
            $res.Tables += "$tab(+$($newLines.Count))"
        } elseif ($newLines.Count -gt 0 -and $DryRun) {
            $res.Rows += $newLines.Count
            $res.Tables += "$tab(dry+$($newLines.Count))"
        }
    }

    if (-not $DryRun) {
        Save-AutoFillDone $done
        $res.Done = $done.Count
    }
    return $res
}

if ($SelfTest) {
    if (-not [IO.Directory]::Exists($Dir)) { "缺少目录: $Dir"; exit 1 }
    $script:currentDir = $Dir
    foreach ($f in [IO.Directory]::GetFiles($Dir, '*.txt') | Sort-Object) {
        Parse-File $f
        $dataCount = 0; $bad = 0
        $isLoadouts = ([IO.Path]::GetFileNameWithoutExtension($f) -eq 'loadouts')
        foreach ($d in $script:dataRows) {
            $e = Split-Entry $script:lines[$d.Line]
            # loadouts 允许紧凑写法 <飞机ID> = <弹药ID>,...（没有字段名，Prop 为空是合法的）
            if ($e.Id.Length -eq 0 -or ($e.Prop.Length -eq 0 -and -not $isLoadouts)) { $bad++; "  [无法拆分] $($script:lines[$d.Line])" }
            $dataCount++
        }
        "$([IO.Path]::GetFileName($f)): 行数=$($script:lines.Count) 数据=$dataCount 异常=$bad"
        $tmp = [IO.Path]::GetTempFileName()
        [IO.File]::WriteAllText($tmp, (($script:lines -join $script:eol) + $script:eol), (New-Object Text.UTF8Encoding($script:hasBom)))
        $same = (([IO.File]::ReadAllText($tmp) -replace "`r","") -eq ([IO.File]::ReadAllText($f) -replace "`r",""))
        "    回写一致性: $same"
        Remove-Item $tmp -Force
    }
    # 目录/分节统计
    $script:currentDir = $Dir
    Load-Catalogs
    "零件目录: $($script:partIndex.Count) 个零件，$($script:partValues.Count) 个有百科数值"
    foreach ($f in [IO.Directory]::GetFiles($Dir, '*.txt') | Sort-Object) {
        Parse-File $f
        Parse-Header $f
        $names = @()
        foreach ($s in $script:sections) { $names += ("$($s.Name)($($s.Fields.Count))") }
        "  分节: $([IO.Path]::GetFileName($f)) → $($names -join ', ')"
    }

    # 用武器表做一次"可选项 + 建议值"的样例输出（和界面走同一套函数）
    $wf = Join-Path $Dir 'weapons.txt'
    if (Test-Path $wf) {
        Parse-File $wf
        Parse-Header $wf
        $gun = Get-SectionFields 'gun'
        "样例: 舰炮可改字段 $($gun.Count) 个 → " + (($gun | ForEach-Object { $_.Name }) -join ', ')
        "样例: 发射架可改字段 $((Get-SectionFields 'asm').Count) 个"
        "样例: 211.maxRange 建议 → " + (Get-Suggest '211' 'maxRange')
        "样例: 211.reloadTime 建议 → " + (Get-Suggest '211' 'reloadTime')
        "样例: 249.missileMaxRange 建议 → " + (Get-Suggest '249' 'missileMaxRange')
        "原版数值: $($script:partDefaults.Count) 条  (211.maxRange 原版 = '" + (Get-Vanilla '211' 'maxRange') + "')"
        $script:currentDir = $Dir
        $dry = Invoke-AutoFill $false $true
        "自动补齐(dry-run): 待处理零件 $($dry.Ids) 个，可补 $($dry.Rows) 行  已补过 $((Get-AutoFillDone).Count) 个  表: $($dry.Tables -join ', ')"
        "补齐样例: " + (Get-SuggestValue '211' 'maxRange') + " / " + (Get-SuggestValue '249' 'missileMaxRange')
        "样例: 211 原版/建议 → 原版 " + (Get-Vanilla '211' 'maxRange') + " / " + (Get-Suggest '211' 'maxRange')
        # 中文字段名覆盖率：表里出现过的字段里还有哪些没配中文
        $used = @{}
        foreach ($t in $script:TableOrder) {
            $f2 = Join-Path $Dir ($t + '.txt')
            if (-not (Test-Path $f2)) { continue }
            Parse-File $f2
            foreach ($d in $script:dataRows) {
                $e2 = Split-Entry $script:lines[$d.Line]
                if ($e2.Prop) { $used[$e2.Prop] = 1 }
            }
        }
        $miss = @()
        foreach ($p in ($used.Keys | Sort-Object)) {
            $zh = Get-FieldZh $p
            if ($zh -eq $p) { $miss += $p }
        }
        "中文字段名: 已收录 $($script:FieldZh.Count) 个，表内用到 $($used.Count) 个，缺中文 $($miss.Count) 个" + $(if ($miss.Count) { " → " + ($miss -join ', ') } else { '' })
        "样例: maxRange → " + (Get-FieldZh 'maxRange') + " / 13433415.missileMaxRange → " + (Get-FieldZh '13433415.missileMaxRange') + " / global.salvoFire → " + (Get-FieldZh 'global.salvoFire')

        # 型号 / 弹头：型号取零件名里 [] 的整段内容，弹头来自插件导出的 warheadType
        foreach ($tid in @('249', '274', '290')) {
            if (-not $script:partIndex.ContainsKey($tid)) { continue }
            $tp = $script:partIndex[$tid]
            $war = if ($tp.Warhead) { $tp.Warhead } else { '(还没导出，按型号文本判断)' }
            "型号/弹头: $tid 类别=" + (Get-PartCat $tid) + " 型号=" + $tp.TypeName + " 弹头=" + $war
        }
    }
    exit 0
}

# ---------------- 界面 ----------------
$form = New-Object Windows.Forms.Form
$form.Text = 'Naval Suite 配置表编辑器'
$form.Size = New-Object Drawing.Size(1380, 860)
$form.StartPosition = 'CenterScreen'
$form.MinimumSize = New-Object Drawing.Size(1020, 620)
$form.Font = New-Object Drawing.Font('Microsoft YaHei UI', 9)

$tool = New-Object Windows.Forms.ToolStrip
$tool.GripStyle = 'Hidden'
$tool.Font = New-Object Drawing.Font('Microsoft YaHei UI', 9)
$btnSave = New-Object Windows.Forms.ToolStripButton('保存 (Ctrl+S)')
$btnReload = New-Object Windows.Forms.ToolStripButton('重新载入 (F5)')
$btnCheck = New-Object Windows.Forms.ToolStripButton('校验')
$btnIndex = New-Object Windows.Forms.ToolStripButton('型号索引')
$btnFillVanilla = New-Object Windows.Forms.ToolStripButton('填入原版值')
$btnAutoFill = New-Object Windows.Forms.ToolStripButton('自动补齐')
$btnAutoFill.ToolTipText = '把还没配过的零件按百科数据补一行（每个零件只补一次）'
$btnAutoFillAll = New-Object Windows.Forms.ToolStripButton('重做全部')
$btnAutoFillAll.ToolTipText = '清掉"已补齐"记录，下次自动补齐会重新处理所有零件'
$chkAutoFill = New-Object Windows.Forms.ToolStripButton('打开自动补齐')
$chkAutoFill.CheckOnClick = $true
$chkAutoFill.Checked = $true
$chkAutoFill.ToolTipText = '勾选=每次打开编辑器自动补齐未处理过的零件；取消=只在点「自动补齐」时补'
$btnFillVanilla.ToolTipText = '把选中行（或当前行）的值列填成原版数值'
$chkAllParts = New-Object Windows.Forms.ToolStripButton('显示全部零件')
$chkAllParts.CheckOnClick = $true
$chkAllParts.ToolTipText = '连装饰/飞机/引擎/模块这些非武器零件也列出来'
$btnAddRow = New-Object Windows.Forms.ToolStripButton('新建条目')
$btnAddRow.ToolTipText = '新建一个条目：先选类型（哪张表 / 哪一类零件），填零件 ID，字段自动准备好，只填值'
$btnDelRow = New-Object Windows.Forms.ToolStripButton('删除条目')
$btnDelRow.ToolTipText = '删掉当前零件（或手填 ID）在这张表里的全部条目，删之前先备份 .bak'
$btnFolder = New-Object Windows.Forms.ToolStripButton('打开目录')
$btnMount = New-Object Windows.Forms.ToolStripButton('挂载编辑器…')
$btnSource = New-Object Windows.Forms.ToolStripButton('来源统计 / 导出原版')
$btnSource.ToolTipText = '统计当前配置里原版 / 插件生成 / MOD 零件行数，并可导出只含原版的配置副本（打包用）'
$btnCleanMod = New-Object Windows.Forms.ToolStripButton('导出 MOD 并清理配置')
$btnCleanMod.ToolTipText = '把配置表里所有 MOD 零件行导出到 data\mod_parts（先备份整目录），再从现用配置里删除这些行'
$btnMount.ToolTipText = '按飞机编号给 10 个挂点选弹药（飞机本体参数在「飞机本体」页）'
$lblFind = New-Object Windows.Forms.ToolStripLabel('筛选')
$txtFind = New-Object Windows.Forms.ToolStripTextBox
$txtFind.Width = 200
$chkOnlyFilled = New-Object Windows.Forms.ToolStripButton('只看已填')
$chkOnlyFilled.CheckOnClick = $true
$lblPath = New-Object Windows.Forms.ToolStripLabel('')
$lblPath.Alignment = 'Right'
[void]$tool.Items.AddRange(@($btnSave, $btnReload, $btnCheck, $btnAddRow, $btnDelRow, $btnFillVanilla, $btnAutoFill, $btnAutoFillAll, $chkAutoFill, $chkAllParts, $btnIndex, $btnMount, $btnSource, $btnCleanMod, $btnFolder, (New-Object Windows.Forms.ToolStripSeparator), $lblFind, $txtFind, $chkOnlyFilled, $lblPath))

$mainSplit = New-Object Windows.Forms.SplitContainer
$mainSplit.Dock = 'Fill'
$mainSplit.SplitterDistance = 380
$mainSplit.Panel1MinSize = 240

$tree = New-Object Windows.Forms.TreeView
$tree.Dock = 'Fill'
$tree.HideSelection = $false
$tree.ShowLines = $true
$tree.ShowPlusMinus = $true
$tree.ShowRootLines = $false
$tree.FullRowSelect = $false
$tree.ItemHeight = 22
$tree.Font = New-Object Drawing.Font('Microsoft YaHei UI', 9)

$rightSplit = New-Object Windows.Forms.SplitContainer
$rightSplit.Dock = 'Fill'
$rightSplit.Orientation = 'Horizontal'
$rightSplit.SplitterDistance = 520
$rightSplit.Panel2MinSize = 120

$grid = New-Object Windows.Forms.DataGridView
$grid.Dock = 'Fill'
$grid.AllowUserToAddRows = $false
$grid.AllowUserToDeleteRows = $false
$grid.AllowUserToResizeRows = $false
$grid.RowHeadersVisible = $false
$grid.AutoSizeColumnsMode = 'None'
$grid.ColumnHeadersHeightSizeMode = 'AutoSize'
$grid.SelectionMode = 'FullRowSelect'
$grid.MultiSelect = $false
$grid.EditMode = 'EditOnEnter'
$grid.BackgroundColor = [Drawing.Color]::White
$grid.GridColor = [Drawing.Color]::FromArgb(215, 215, 215)
$grid.Font = New-Object Drawing.Font('Microsoft YaHei UI', 9)
$grid.DefaultCellStyle.Font = New-Object Drawing.Font('Microsoft YaHei UI', 9)
$grid.ColumnHeadersDefaultCellStyle.Font = New-Object Drawing.Font('Microsoft YaHei UI', 9)
$grid.DefaultCellStyle.WrapMode = 'False'
$grid.RowTemplate.Height = 24

function New-Col([string]$name, [int]$width, [string]$align) {
    $c = New-Object Windows.Forms.DataGridViewTextBoxColumn
    $c.HeaderText = $name
    $c.Width = $width
    $c.MinimumWidth = [math]::Max(60, [int]($width * 0.6))
    $c.SortMode = 'NotSortable'
    if ($align) { $c.DefaultCellStyle.Alignment = $align }
    return $c
}
[void]$grid.Columns.Add((New-Col '零件 ID' 88 'MiddleLeft'))
[void]$grid.Columns.Add((New-Col '字段' 210 'MiddleLeft'))
$cDef = New-Col '原版值' 110 'MiddleLeft'
$cDef.ReadOnly = $true
$cDef.DefaultCellStyle.BackColor = [Drawing.Color]::FromArgb(243, 243, 238)
$cDef.DefaultCellStyle.ForeColor = [Drawing.Color]::FromArgb(70, 70, 70)
[void]$grid.Columns.Add($cDef)
$cVal = New-Col '值（覆盖）' 140 'MiddleLeft'
$cVal.DefaultCellStyle.BackColor = [Drawing.Color]::FromArgb(250, 252, 255)
[void]$grid.Columns.Add($cVal)
[void]$grid.Columns.Add((New-Col '来源 / 百科建议' 330 'MiddleLeft'))
$cNote = New-Col '注释' 280 'MiddleLeft'
$cNote.AutoSizeMode = 'Fill'
[void]$grid.Columns.Add($cNote)

# 第 7 列：字段中文名。只用于显示，单元格索引不变：
#   0 零件 ID / 1 字段（英文）/ 2 原版值 / 3 值 / 4 来源 / 5 注释 / 6 字段（中文）
$cZh = New-Col '字段（中文）' 130 'MiddleLeft'
$cZh.DefaultCellStyle.ForeColor = [Drawing.Color]::FromArgb(30, 60, 130)
[void]$grid.Columns.Add($cZh)

# 显示顺序：零件 ID / 字段（中文）/ 原版值 / 值 / 来源 / 注释 / 字段（英文，往后放）
$cProp = $grid.Columns[1]
$cProp.HeaderText = '字段（英文）'
$cProp.Width = 185
$cProp.DefaultCellStyle.ForeColor = [Drawing.Color]::FromArgb(125, 125, 125)
$cZh.DisplayIndex = 1
$cProp.DisplayIndex = 6

$detail = New-Object Windows.Forms.TextBox
$detail.Dock = 'Fill'
$detail.Multiline = $true
$detail.ReadOnly = $true
$detail.ScrollBars = 'Vertical'
$detail.WordWrap = $true
$detail.BackColor = [Drawing.Color]::FromArgb(250, 250, 245)
$detail.Font = New-Object Drawing.Font('Microsoft YaHei UI', 9)
$detail.BorderStyle = 'FixedSingle'

$status = New-Object Windows.Forms.StatusStrip
$lblStatus = New-Object Windows.Forms.ToolStripStatusLabel('')
$lblPart = New-Object Windows.Forms.ToolStripStatusLabel('')
$lblPart.Spring = $true
$lblPart.TextAlign = 'MiddleRight'
[void]$status.Items.AddRange(@($lblStatus, $lblPart))

$rightSplit.Panel1.Controls.Add($grid)
$rightSplit.Panel2.Controls.Add($detail)
$mainSplit.Panel1.Controls.Add($tree)
$mainSplit.Panel2.Controls.Add($rightSplit)
$form.Controls.Add($mainSplit)
$form.Controls.Add($tool)
$form.Controls.Add($status)

# ---------------- 行 / 选择状态 ----------------
$script:currentTableName = ''
$script:showAllParts = $false
$script:selectedId = ''
$script:selectedCat = ''

function Update-Status {
    $dup = 0
    $seen = @{}
    foreach ($row in $grid.Rows) {
        if ($row.IsNewRow) { continue }
        $k = "$($row.Cells[0].Value).$($row.Cells[1].Value)"
        if ($seen.ContainsKey($k)) { $dup++ } else { $seen[$k] = 1 }
    }
    $flag = if ($script:dirty) { '   ● 未保存' } else { '' }
    $rows = 0
    foreach ($row in $grid.Rows) { if (-not $row.IsNewRow -and "$($row.Cells[3].Value)".Trim().Length -gt 0) { $rows++ } }
    $lblStatus.Text = "文件 $($script:lines.Count) 行 / 表里 $($script:dataRows.Count) 条 / 当前已填 $rows 行   重复键 $dup$flag"
    if ($script:selectedId) {
        $nm = Get-PartName $script:selectedId
        $lblPart.Text = if ($nm) { "零件 $($script:selectedId) · $nm" } else { "零件 $($script:selectedId)" }
    } elseif ($script:selectedCat) {
        $lblPart.Text = "类别 $($script:selectedCat)"
    } else {
        $lblPart.Text = ''
    }
}

function Show-Detail([string]$text) { $detail.Text = $text }

function Clear-Grid {
    $grid.Rows.Clear()
    $script:selectedId = ''
}

function Add-Row([string]$id, [string]$prop, [string]$vanilla, [string]$value, [string]$source, [string]$note, [int]$line, [bool]$ghost) {
    $zh = Get-FieldZh $prop
    # loadouts 的紧凑写法 <飞机ID> = <弹药ID>,... 没有字段名，中文列给个说明
    if ($zh.Length -eq 0 -and $script:currentTableName -eq 'loadouts' -and "$value".Length -gt 0) { $zh = '挂载弹药（按挂点顺序）' }
    $idx = $grid.Rows.Add($id, $prop, $vanilla, $value, $source, $note, $zh)
    $row = $grid.Rows[$idx]
    $row.Tag = $line
    if ($ghost) {
        $row.DefaultCellStyle.ForeColor = [Drawing.Color]::FromArgb(105, 105, 105)
        $row.Cells[6].Style.ForeColor = [Drawing.Color]::FromArgb(40, 70, 140)
        $row.Cells[1].Style.ForeColor = [Drawing.Color]::FromArgb(150, 150, 150)
        $row.Cells[3].Style.BackColor = [Drawing.Color]::FromArgb(255, 252, 240)
    }
    return $row
}



# 一张表的全部数据行
function Get-IdClass([int]$id) {
    if ($id -ge 0 -and $id -le 1578) { return '原版' }
    if ($id -ge 2992 -and $id -le 3004) { return '插件生成' }
    return '模组'
}

function Measure-DataSources {
    $result = @{}
    foreach ($file in (Get-ChildItem $script:currentDir -File -Filter '*.txt' | Where-Object { $_.Name -notlike '_*' -and $_.Name -notlike '*.bak*' })) {
        $c = @{ '原版' = 0; '插件生成' = 0; '模组' = 0 }
        foreach ($line in [IO.File]::ReadAllLines($file.FullName, [Text.Encoding]::UTF8)) {
            $id = -1
            if ($line -match '^\s*(\d{1,10})\s*[\.=]') { $id = [int]$Matches[1] }
            elseif ($line -match '^\s*part\.(\d{1,10})\.') { $id = [int]$Matches[1] }
            if ($id -ge 0) { $c[(Get-IdClass $id)]++ }
        }
        $result[$file.Name] = $c
    }
    return $result
}

function Show-SourceStats {
    try {
        $stats = Measure-DataSources
        $sb = New-Object System.Text.StringBuilder
        [void]$sb.AppendLine('各表零件行来源统计（原版 0..1578 / 插件生成 2992..3004 / 其余=模组）')
        [void]$sb.AppendLine('')
        $tot = @{ '原版' = 0; '插件生成' = 0; '模组' = 0 }
        foreach ($k in ($stats.Keys | Sort-Object)) {
            $c = $stats[$k]
            if (($c['原版'] + $c['插件生成'] + $c['模组']) -eq 0) { continue }
            foreach ($kk in @('原版','插件生成','模组')) { $tot[$kk] += $c[$kk] }
            [void]$sb.AppendLine(('{0,-16} 原版 {1,5}   插件 {2,4}   模组 {3,5}' -f $k, $c['原版'], $c['插件生成'], $c['模组']))
        }
        [void]$sb.AppendLine('')
        [void]$sb.AppendLine(('合计：原版 {0} 行 / 插件生成 {1} 行 / 模组 {2} 行' -f $tot['原版'], $tot['插件生成'], $tot['模组']))
        [void]$sb.AppendLine('')
        [void]$sb.AppendLine('点「确定」后导出只含原版的配置副本（游戏目录\_vanilla-config\NavalSuite，打包用）。')
        [void][Windows.Forms.MessageBox]::Show($sb.ToString(), '数据来源统计', [Windows.Forms.MessageBoxButtons]::OKCancel, [Windows.Forms.MessageBoxIcon]::Information) | Out-Null
        $gameRoot = Split-Path (Split-Path (Split-Path $script:currentDir -Parent) -Parent) -Parent
        $tool = Join-Path $gameRoot 'tools\split_part_data.ps1'
        if (Test-Path $tool) {
            $p = Start-Process powershell -ArgumentList @('-NoProfile','-ExecutionPolicy','Bypass','-File', $tool, '-ConfigDir', $script:currentDir, '-DistDir', (Join-Path $gameRoot '_vanilla-config\NavalSuite')) -PassThru -WindowStyle Hidden
            $p.WaitForExit()
            [void][Windows.Forms.MessageBox]::Show(("已导出原版配置副本到：`r`n" + (Join-Path $gameRoot '_vanilla-config\NavalSuite')), '完成', [Windows.Forms.MessageBoxButtons]::OK, [Windows.Forms.MessageBoxIcon]::Information)
        } else {
            [void][Windows.Forms.MessageBox]::Show("未找到 $tool", '提示', [Windows.Forms.MessageBoxButtons]::OK, [Windows.Forms.MessageBoxIcon]::Warning)
        }
    } catch {
        [void][Windows.Forms.MessageBox]::Show("统计失败: $($_.Exception.Message)", '错误', [Windows.Forms.MessageBoxButtons]::OK, [Windows.Forms.MessageBoxIcon]::Error)
    }
}

function Show-CleanModDialog {
    try {
        $ans = [Windows.Forms.MessageBox]::Show(
            ("把配置表里所有 MOD 零件行导出到 data\mod_parts，并从现用配置里删除这些行。`r`n`r`n" +
             "· 原版（ID 0..1578）与插件生成（2992..3004）的行不会动`r`n" +
             "· 动手前会把整个配置目录备份到 data\mod_parts\backup_<时间>`r`n" +
             "· 导入的 MOD 卸载后，这些数值行不会再覆盖别的零件`r`n`r`n继续？"),
            '导出 MOD 零件并清理配置', [Windows.Forms.MessageBoxButtons]::OKCancel, [Windows.Forms.MessageBoxIcon]::Warning)
        if ($ans -ne [Windows.Forms.DialogResult]::OK) { return }

        $gameRoot = Split-Path (Split-Path (Split-Path $script:currentDir -Parent) -Parent) -Parent
        $tool = Join-Path $gameRoot 'tools\export_mod_parts.ps1'
        if (-not (Test-Path $tool)) {
            [void][Windows.Forms.MessageBox]::Show("未找到 $tool", '提示', [Windows.Forms.MessageBoxButtons]::OK, [Windows.Forms.MessageBoxIcon]::Warning)
            return
        }
        $outDir = Join-Path $gameRoot 'data\mod_parts'

        $ps = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
        if (-not (Test-Path $ps)) { $ps = 'powershell.exe' }
        $out = & $ps -NoProfile -ExecutionPolicy Bypass -File $tool -ConfigDir $script:currentDir -OutDir $outDir -Apply 2>&1 | Out-String
        $tail = ($out -split "`r?`n" | Where-Object { $_.Trim().Length -gt 0 } | Select-Object -Last 22) -join "`r`n"
        $msg = "已执行：`r`n$tail`r`n`r`n导出目录：$outDir`r`n`r`n现在重新载入配置表吗？（刚才删掉的行不会显示）"
        $ans2 = [Windows.Forms.MessageBox]::Show($msg, '清理完成', [Windows.Forms.MessageBoxButtons]::OKCancel, [Windows.Forms.MessageBoxIcon]::Information)
        if ($ans2 -eq [Windows.Forms.DialogResult]::OK) { $btnReload.PerformClick() }
    } catch {
        [void][Windows.Forms.MessageBox]::Show("导出/清理失败: $($_.Exception.Message)", '错误', [Windows.Forms.MessageBoxButtons]::OK, [Windows.Forms.MessageBoxIcon]::Error)
    }
}

function Show-TableRows {
    Clear-Grid
    $grid.Rows.Clear()
    foreach ($d in $script:dataRows) {
        $e = Split-Entry $script:lines[$d.Line]
        $nm = Get-PartName $e.Id
        $src = if ($nm) { $nm } else { '' }
        [void](Add-Row $e.Id $e.Prop (Get-Vanilla $e.Id $e.Prop) $e.Value $src $e.Note $d.Line $false)
    }
    Apply-Filter
    Update-Status
    $hint = ''
    if ($script:currentTableName -eq 'aircraft') { $hint = "`r`n`r`n本页只编辑飞机本体（克隆源、机种、性能、投放/鱼雷/炸弹参数）。挂点与弹药请用工具条「挂载编辑器…」。" }
    elseif ($script:currentTableName -eq 'loadouts') { $hint = "`r`n`r`n挂载建议用工具条「挂载编辑器…」：选飞机编号 → 逐个挂点选弹药，保存时自动写入本表（<飞机ID>.hardpoint.<序号> = <弹药ID>）。" }
    elseif ($script:currentTableName -eq 'ammo') { $hint = "`r`n`r`n这里定义弹药本身（kind = bomb / torpedo / rocket / missile）；把弹药挂到飞机上请用工具条「挂载编辑器…」。" }
    Show-Detail ("表：" + (Get-TableLabel $script:currentFile) + "`r`n`r`n左侧按「类别 → 零件」展开，选中某个零件后这里会列出它能改的全部字段。" + $hint + "`r`n`r`n" + (Get-HeaderTextBlock))
}

function Get-HeaderTextBlock {
    $sb = New-Object System.Text.StringBuilder
    $n = 0
    foreach ($l in $script:lines) {
        $t = $l.Trim()
        if ($t.StartsWith('#')) { [void]$sb.AppendLine($t); $n++; if ($n -ge 40) { break } }
        elseif ($t.Length -gt 0 -and -not $t.StartsWith('[')) { break }
    }
    return $sb.ToString()
}

# 某个零件：已填的行 + 该类型可填但还没填的字段（空值行）
# 飞机表的分节是按机种的，不是按类别：把全部分节的字段合并去重，逐条列给这个零件
function Get-FieldsForPart([string]$id, [string]$cat) {
    if ($script:currentTableName -ne 'aircraft') { return (Get-SectionFields $cat) }
    $out = New-Object System.Collections.Generic.List[object]
    $seen = @{}
    foreach ($s in $script:sections) {
        foreach ($fd in $s.Fields) {
            if ($null -eq $fd) { continue }
            if ("$($fd.Name)".Length -eq 0) { continue }
            if ($seen.ContainsKey($fd.Name)) { continue }
            $seen[$fd.Name] = 1
            $out.Add($fd)
        }
    }
    return , $out
}

function Show-PartRows([string]$id) {
    $grid.Rows.Clear()
    $script:selectedId = $id
    $script:selectedCat = ''
    $cat = Get-PartCat $id
    $nm = Get-PartName $id
    $have = @{}

    foreach ($d in $script:dataRows) {
        $e = Split-Entry $script:lines[$d.Line]
        if ($e.Id -ne $id) { continue }
        $have[$e.Prop] = 1
        $src = Get-Suggest $id $e.Prop
        [void](Add-Row $e.Id $e.Prop (Get-Vanilla $e.Id $e.Prop) $e.Value $src $e.Note $d.Line $false)
    }

    foreach ($f in (Get-FieldsForPart $id $cat)) {
        if ($have.ContainsKey($f.Name)) { continue }
        if (-not $chkOnlyFilled.Checked) {
            $sug = Get-Suggest $id $f.Name
            [void](Add-Row $id $f.Name (Get-Vanilla $id $f.Name) '' $sug $f.Doc -1 $true)
        }
    }

    Apply-Filter
    Update-Status

    $sb = New-Object System.Text.StringBuilder
    if ($nm) { [void]$sb.AppendLine("零件 $id  ·  $nm") } else { [void]$sb.AppendLine("零件 $id") }
    if ($cat) {
        $lab = if ($script:CatLabel.ContainsKey($cat)) { $script:CatLabel[$cat] } else { $cat }
        [void]$sb.AppendLine("类别： $lab")
    }
    if ($script:currentTableName -eq 'aircraft') {
        $ak = Get-AirTypeKeyFromPart $id
        if ($ak.Length -gt 0 -and $script:CatLabel.ContainsKey($ak)) {
            [void]$sb.AppendLine("机种： $($script:CatLabel[$ak])（$ak）")
        } else {
            [void]$sb.AppendLine('机种： 未分类（_part_defaults.txt 里没有这个零件的 aircraftType；进游戏按 F3 导出一次就有了）')
        }
        [void]$sb.AppendLine('挂载（挂点 → 弹药）已经拆到独立的「飞机挂载」页：工具条「挂载编辑器…」里按飞机编号配置。')
    }
    if ($script:partIndex.ContainsKey($id)) {
        $p = $script:partIndex[$id]
        if ($p.TypeName) { [void]$sb.AppendLine("型号： $($p.TypeName)    （零件名里 [] 的整段内容）") }
        if ($p.Warhead) {
            $wname = switch ($p.Warhead) {
                'AA' { 'AA（防空）' }
                'HE' { 'HE（高爆·反舰）' }
                'AP' { 'AP（穿甲·反舰）' }
                'SemiAp' { 'SemiAp（半穿甲·反舰）' }
                default { $p.Warhead }
            }
            [void]$sb.AppendLine("弹头： $wname")
        }
        if ($p.Model) {
            $tag = if ($p.HasData) { '百科匹配：' } else { '百科匹配：（无）' }
            [void]$sb.AppendLine("$tag$($p.Model)")
        }
    }
    [void]$sb.AppendLine('')
    [void]$sb.AppendLine('灰色行 = 这个零件能改、但表里还没写的字段；填上值再保存就会新增一行。')
    [void]$sb.AppendLine('「来源 / 百科建议」列会给出换算后的建议值，仅供参考。')
    Show-Detail $sb.ToString()
}

# 某个类别下的所有零件（只显示已填的行）
function Show-CatRows([string]$cat) {
    $grid.Rows.Clear()
    $script:selectedId = ''
    $script:selectedCat = $cat
    foreach ($d in $script:dataRows) {
        $e = Split-Entry $script:lines[$d.Line]
        if ((Get-PartCat $e.Id) -ne $cat) { continue }
        $nm = Get-PartName $e.Id
        [void](Add-Row $e.Id $e.Prop (Get-Vanilla $e.Id $e.Prop) $e.Value $nm $e.Note $d.Line $false)
    }
    Apply-Filter
    Update-Status
    $rows = 0
    foreach ($d in $script:dataRows) {
        $e = Split-Entry $script:lines[$d.Line]
        if ((Get-PartCat $e.Id) -eq $cat) { $rows++ }
    }
    $lab = if ($script:CatLabel.ContainsKey($cat)) { $script:CatLabel[$cat] } else { $cat }
    Show-Detail ("类别：$lab`r`n本表里这类零件共 $rows 条配置。`r`n在左侧展开该类别，点具体零件可以看到它能改的全部字段。")
}

function Apply-Filter {
    $kw = $txtFind.Text.Trim()
    foreach ($row in $grid.Rows) {
        if ($row.IsNewRow) { continue }
        $show = $true
        if ($kw -ne '') {
            $show = $false
            foreach ($cell in $row.Cells) {
                if ("$($cell.Value)".IndexOf($kw, [StringComparison]::OrdinalIgnoreCase) -ge 0) { $show = $true; break }
            }
        }
        if ($show -and $chkOnlyFilled.Checked) {
            $show = "$($row.Cells[3].Value)".Trim().Length -gt 0
        }
        $row.Visible = [bool]$show
    }
}

# ---------------- 左侧树 ----------------
function Get-IdsInTable {
    $set = New-Object System.Collections.Generic.List[string]
    $seen = @{}
    foreach ($d in $script:dataRows) {
        $e = Split-Entry $script:lines[$d.Line]
        if ($e.Id.Length -eq 0) { continue }
        if ($seen.ContainsKey($e.Id)) { continue }
        $seen[$e.Id] = 1
        $set.Add($e.Id)
    }
    return , $set
}

# 这张表该列出哪些零件：
#   weapons -> 所有武器类零件（舰炮/近防/发射架/鱼雷/深弹），没配过的也要能选中
#   radars  -> 所有雷达零件
#   其它表   -> 只列出表里已经出现的 ID（它们不是"按零件类别"配置的）
function Get-CatalogIds([string]$tableName) {
    $set = New-Object System.Collections.Generic.List[string]
    $seen = @{}
    foreach ($d in $script:dataRows) {
        $e = Split-Entry $script:lines[$d.Line]
        if ($e.Id.Length -eq 0) { continue }
        if ($seen.ContainsKey($e.Id)) { continue }
        $seen[$e.Id] = 1
        $set.Add($e.Id)
    }

    $wantCats = @()
    if ($tableName -eq 'weapons') { $wantCats = @('asm', 'sam', 'gun', 'ciws', 'aa', 'torpedo', 'depth') }
    elseif ($tableName -eq 'radars') { $wantCats = @('radar') }

    if ($script:showAllParts -and $wantCats.Count -gt 0) { $wantCats = @($wantCats + @('(other)')) }
    if ($wantCats.Count -gt 0) {
        foreach ($id in $script:partIndex.Keys) {
            $c = $script:partIndex[$id].Cat
            if ($wantCats -notcontains $c) { continue }
            if ($seen.ContainsKey($id)) { continue }
            $seen[$id] = 1
            $set.Add($id)
        }
    }
    # 飞机表：把所有导出过 aircraftType 的原版飞机也列出来（不管配没配），方便逐架改
    if ($tableName -eq 'aircraft') {
        foreach ($k in $script:partDefaults.Keys) {
            if ($k -notmatch '\.aircraftType$') { continue }
            $aid = $k.Substring(0, $k.Length - 13)
            if ($aid.Length -eq 0) { continue }
            if ($seen.ContainsKey($aid)) { continue }
            $seen[$aid] = 1
            $set.Add($aid)
        }
    }
    return , $set
}

function Build-PartNodes($catNode, [string]$file) {
    $catNode.Nodes.Clear()
    $tableName = [IO.Path]::GetFileNameWithoutExtension($file)
    $ids = Get-CatalogIds $tableName

    $configured = @{}
    foreach ($d in $script:dataRows) {
        $e = Split-Entry $script:lines[$d.Line]
        if ($e.Id.Length -gt 0) { $configured[$e.Id] = 1 }
    }

    $byCat = @{}
    foreach ($id in $ids) {
        $c = Get-PartCat $id
        if ($tableName -eq 'aircraft') {
            $ak = Get-AirTypeKeyFromPart $id
            if ($ak.Length -gt 0) { $c = $ak } else { $c = 'unknown' }
        }
        if (-not $c) { $c = 'other' }
        if (-not $byCat.ContainsKey($c)) { $byCat[$c] = New-Object System.Collections.Generic.List[string] }
        $byCat[$c].Add($id)
    }
    foreach ($key in ($byCat.Keys | Sort-Object)) {
        $lab = if ($script:CatLabel.ContainsKey($key)) { $script:CatLabel[$key] } else { $key }
        $nCfg = 0
        foreach ($id in $byCat[$key]) { if ($configured.ContainsKey($id)) { $nCfg++ } }
        $cn = New-Object Windows.Forms.TreeNode("$lab（$($byCat[$key].Count) 个，已配 $nCfg）")
        $cn.Tag = @{ K = 'cat'; Cat = $key }
        $cn.ForeColor = [Drawing.Color]::FromArgb(30, 60, 120)
        foreach ($id in ($byCat[$key] | Sort-Object { if ($_ -match '^\d+$') { [int]$_ } else { [int]::MaxValue } }, { $_ })) {
            $nm = Get-PartName $id
            $mark = if ($configured.ContainsKey($id)) { '● ' } else { '○ ' }
            $text = if ($nm) { "$mark$id · $nm" } else { "$mark$id" }
            $n = New-Object Windows.Forms.TreeNode($text)
            $n.Tag = @{ K = 'part'; Id = $id }
            if (-not $configured.ContainsKey($id)) { $n.ForeColor = [Drawing.Color]::FromArgb(120, 120, 120) }
            [void]$cn.Nodes.Add($n)
        }
        [void]$catNode.Nodes.Add($cn)
    }
}

# ammo.txt / loadouts.txt 是插件新增的表：文件不存在时表树里根本不会出现这两个节点，
# 这里按插件的表头格式先建一份带中文说明 + 注释示例的模板（示例都是注释，不会直接改游戏数值）。
function Ensure-AmmoTables {
    if (-not [IO.Directory]::Exists($Dir)) { return }
    $dir = $Dir

    $ammoPath = Join-Path $dir 'ammo.txt'
    if (-not (Test-Path $ammoPath)) {
        $t = @(
            '# ============================================================'
            '# ammo.txt —— 飞机弹药目录（挂点能选的弹药都定义在这里）'
            '# ------------------------------------------------------------'
            '# 写法：ammo.<弹药ID>.<字段> = 值'
            '#   弹药ID 自己起名（英文/数字/下划线），例如 ffar / bomb / torpedo'
            '#   挂点映射写在 aircraft.txt 或 loadouts.txt：'
            '#     <零件ID>.hardpoint.<序号> = <弹药ID>  或  <零件ID> = <弹药ID>,<弹药ID>,...'
            '#'
            '# 通用字段（下面是注释示例，要用就删掉行首的 #）：'
            '#   kind          必填，弹药类型：bomb 炸弹 / torpedo 鱼雷 / rocket 火箭弹 / missile 导弹 / mg 机枪'
            '#   name          显示名（挂载菜单、tooltip 用）'
            '#   damage        伤害'
            '#   penetration   穿甲（毫米，bomb / rocket 用）'
            '#   bulletType    弹种：HE / AP / SAP（bomb / rocket 用）'
            '#   count         每个挂点的弹药数（bomb / rocket）'
            '#   salvo         火箭弹每次齐射发数（rocket）'
            '#   attackRange   火箭弹开火距离（米；1 米 = 2 引擎单位，插件自动换算）'
            '#   speed         鱼雷航速 / 火箭弹初速（引擎单位；rocket 写 0 = 用 ACS 默认 250）'
            '#   caliber       鱼雷口径'
            '#   range         鱼雷射程'
            '#   height        投雷高度'
            '#   rpm           机枪射速（mg，不写则回退 speed）'
            '#'
            '# 示例：'
            '#   ammo.bomb.kind = bomb'
            '#   ammo.bomb.name = 普通航空炸弹'
            '#   ammo.bomb.damage = 500'
            '#   ammo.bomb.penetration = 60'
            '#   ammo.bomb.bulletType = HE'
            '#   ammo.bomb.count = 2'
            '#   ammo.torpedo.kind = torpedo'
            '#   ammo.torpedo.damage = 5000'
            '#   ammo.ffar.kind = rocket'
            '#   ammo.ffar.attackRange = 7400'
            '#   ammo.ffar.salvo = 4'
            '#'
            '# 说明：没在 ammo.txt 里定义的挂点映射会被忽略（日志里有一条 warning），'
            '#       飞机保持原版挂载，不会被清空。'
            '# ============================================================'
        ) -join "`r`n"
        [IO.File]::WriteAllText($ammoPath, $t + "`r`n", (New-Object Text.UTF8Encoding($false)))
    }

    $loadoutsPath = Join-Path $dir 'loadouts.txt'
    if (-not (Test-Path $loadoutsPath)) {
        $t = @(
            '# ============================================================'
            '# loadouts.txt —— 玩家挂载选择（插件自动写，一般不用手改）'
            '# ------------------------------------------------------------'
            '# 新写法：<飞机零件ID> = <弹药ID>,<弹药ID>,...  按顺序挂到 0,1,2... 号挂点'
            '# 旧写法：<零件ID>.hardpoint.<序号> = <弹药ID>  插件「二级挂载菜单」自动写入，优先级最高'
            '#   序号从 0 开始，对应中队面板里挂点按钮的顺序'
            '#   弹药ID 见 ammo.txt（demo 飞机的空基导弹 ID 形如 demo.asm.<飞机ID>）'
            '#'
            '# 示例（注释掉的，需要就删掉行首的 #）：'
            '#   3004 = ammo.torpedo,ammo.ffar'
            '#   3004.hardpoint.0 = ammo.torpedo'
            '#   58314.hardpoint.0 = demo.asm.58314'
            '#'
            '# 想恢复 aircraft.txt 里的默认挂载：删掉对应行，进游戏按 F5 重载。'
            '# ============================================================'
        ) -join "`r`n"
        [IO.File]::WriteAllText($loadoutsPath, $t + "`r`n", (New-Object Text.UTF8Encoding($false)))
    }
}

# chaff.txt / datalink.txt 是「fa18 适配」的两张新表（m15474）：文件不存在时建一份纯说明模板，
# 表树里才会出现这两个节点（真正生效的默认值在插件里，模板全是注释，不改游戏数值）。
function Ensure-Fa18Tables {
    if (-not [IO.Directory]::Exists($Dir)) { return }
    $dir = $Dir

    $chaffPath = Join-Path $dir 'chaff.txt'
    if (-not (Test-Path $chaffPath)) {
        $t = @(
            '# ============================================================' 
            '# chaff.txt —— fa18 干扰弹发射器（m15474）'
            '# ------------------------------------------------------------' 
            '# 只在使用 fa18 demo（NAModToolCore）时生效；原版机制下这段不参与战斗。'
            '# 写法：global.<字段> = 值   /   launcher.<零件ID>.<字段> = 值'
            '#' 
            '# global 字段（注释示例，要用就删掉行首的 #）：' 
            '#   enabled        总开关 1/0'
            '#   perRounds      每轮干扰弹数（总容量 = 深弹备弹 × 这个系数），默认 8'
            '#   rackCount      每座发射器的外观挂点数量，默认 8'
            '#   visuals        是否生成外观挂点 1/0'
            '#   roundsDefault  没单独配置时每座发射器的默认备弹轮数，默认 1'
            '#   launcherIds    额外算作干扰弹发射器的零件 ID（逗号分隔）'
            '#   deployKey      投弹热键名（B / V / G…；留空 = 用 BepInEx 配置里的热键）'
            '#' 
            '# launcher.<零件ID> 字段：'
            '#   rounds         这座发射器的备弹轮数'
            '#   chaff          这座发射器每轮发数'
            '#   rack           这座发射器的外观挂点数量'
            '#' 
            '# 示例：'
            '#   global.enabled = 1'
            '#   global.perRounds = 8'
            '#   global.deployKey = B'
            '#   launcher.1204.rounds = 3'
            '#   launcher.1204.chaff = 8'
            '# ============================================================' 
        ) -join "`r`n"
        [IO.File]::WriteAllText($chaffPath, $t + "`r`n", (New-Object Text.UTF8Encoding($false)))
    }

    $dlPath = Join-Path $dir 'datalink.txt'
    if (-not (Test-Path $dlPath)) {
        $t = @(
            '# ============================================================' 
            '# datalink.txt —— fa18 数据链 / 雷达 / 导弹发射适配（m15474）'
            '# ------------------------------------------------------------' 
            '# 只在使用 fa18 demo 时生效；关掉 enabled 后插件完全不干预 fa18 的雷达判定。'
            '# 写法：global.<字段> = 值'
            '#' 
            '#   enabled              总开关 1/0'
            '#   tickInterval         刷新间隔（秒），默认 0.5'
            '#   logInterval          统计日志间隔（秒），默认 30'
            '#   maxPushedTargets     每轮最多把几个目标写进 fa18 的 RadarTargets（0 = 不推）'
            '#   pushTargets          是否把插件看到的目标写进航空雷达表 1/0'
            '#   pushContacts         是否把舰船接触写进 RadarContacts 1/0'
            '#   useRadarGain         三波段距离是否乘雷达增益 1/0（0 = 固定基准距离）'
            '#   bandLongMeters       飞机雷达波段基准距离（米），默认 10000'
            '#   bandMediumMeters     舰船雷达波段基准距离（米），默认 5000'
            '#   bandShortMeters      导弹雷达波段基准距离（米），默认 1000'
            '#   mediumBandGivesVision 中波段命中是否算「看见」 1/0'
            '#   asmLaunchMinMeters   反舰导弹最小发射距离（米），默认 1500'
            '#   aamLaunchMinMeters   空空导弹最小发射距离（米），默认 3000'
            '#   requireFireControlRadar 信息链前置：玩家舰上要有火控雷达才生效 1/0（默认 1）'
            '#   fireControlRadarIds  火控雷达零件 ID，逗号分隔；留空 = 按零件名关键字判定'
            '#   fireControlKeywords  零件名含这些词就算火控雷达（默认 火控,Fire Control,FCR,GFCS,射击指挥仪）'
            '#' 
            '# 示例：'
            '#   global.bandLongMeters = 12000'
            '#   global.bandMediumMeters = 6000'
            '#   global.pushContacts = 0'
            '# ============================================================' 
        ) -join "`r`n"
        [IO.File]::WriteAllText($dlPath, $t + "`r`n", (New-Object Text.UTF8Encoding($false)))
    }
}
# features.txt 是全局功能开关表（m15734）：文件不存在时建一份全开的模板。
function Ensure-FeaturesTable {
    $path = Join-Path $Dir 'features.txt'
    if (Test-Path $path) { return }
    $t = @(
        '# ============================================================',
        '# features.txt —— 全局功能开关（默认全开）',
        '# ------------------------------------------------------------',
        '# 写法：<功能名>.enabled = 1/0     1 = 开，0 = 关',
        '# module.* 是模块级开关（整个模块不初始化、不挂钩补丁）；其余是细分功能。',
        '# 父模块关掉时，子功能一并失效；删掉某行 = 恢复默认（开）。',
        '# 改完按 F5：Tick / 界面立即生效；补丁是否挂钩在启动时决定，要重启游戏。',
        '# ============================================================',
        '',
        '# ---- 模块级 ----',
        'module.weapons.enabled = 1',
        'module.missiles.enabled = 1',
        'module.radar.enabled = 1',
        'module.wingman.enabled = 1',
        'module.airplus.enabled = 1',
        'module.builder.enabled = 1',
        'module.tactics.enabled = 1',
        'module.perf.enabled = 1',
        'module.ui.enabled = 1',
        '',
        '# ---- 细分功能 ----',
        'vision.enabled = 1',
        'datalink.enabled = 1',
        'ammo.enabled = 1',
        'loadoutEditor.enabled = 1',
        'modelImport.enabled = 1',
        'whiteModel.enabled = 1',
        'coloredModel.enabled = 1',
        'cavity.enabled = 1',
        'lineFill.enabled = 1',
        'multiSelect.enabled = 1',
        'shipCombine.enabled = 1',
        'perf.render.enabled = 1',
        'perf.builder.enabled = 1',
        'aircraftClone.enabled = 1',
        'ammoExtract.enabled = 1',
        'supply.enabled = 1',
        'squadron20.enabled = 1',
        'attackSquadron.enabled = 1',
        'rtsControl.enabled = 1',
        'partData.enabled = 1',
        'versionTag.enabled = 1',
        'fa18.chaff.enabled = 1'
    ) -join "`r`n"
    [IO.File]::WriteAllText($path, $t + "`r`n", (New-Object Text.UTF8Encoding($false)))
}
function Refresh-Tree {
    $tree.BeginUpdate()
    $tree.Nodes.Clear()
    if (-not [IO.Directory]::Exists($Dir)) {
        [void][Windows.Forms.MessageBox]::Show("找不到配置表目录：`r`n$Dir", 'Naval Suite')
        $tree.EndUpdate()
        return
    }
    # ammo.txt / loadouts.txt 不存在就先建示例模板，否则下面不会给它们建树节点
    Ensure-AmmoTables
    Ensure-Fa18Tables
    Ensure-FeaturesTable
    $files = [IO.Directory]::GetFiles($Dir, '*.txt') | Sort-Object
    $root = New-Object Windows.Forms.TreeNode('配置表')
    $root.Tag = @{ K = 'root' }
    foreach ($name in $script:TableOrder) {
        $f = Join-Path $Dir ($name + '.txt')
        if (-not (Test-Path $f)) { continue }
        $tn = New-Object Windows.Forms.TreeNode("$($script:TableNames[$name])")
        $tn.Tag = @{ K = 'table'; Path = $f }
        [void]$root.Nodes.Add($tn)
    }
    foreach ($f in $files) {
        $n = [IO.Path]::GetFileNameWithoutExtension($f)
        if ($script:TableOrder -contains $n) { continue }
        # 下划线开头的是自动生成的参考文件（_part_index / _part_values / _wiki_defaults），
        # 不是手改的配置表，不放进树里（用工具条「型号索引」查看）
        if ($n.StartsWith('_')) { continue }
        $tn = New-Object Windows.Forms.TreeNode("$n")
        $tn.Tag = @{ K = 'table'; Path = $f }
        [void]$root.Nodes.Add($tn)
    }
    [void]$tree.Nodes.Add($root)
    $root.Expand()
    $tree.EndUpdate()
    # 窗体还没显示时设 SelectedNode 不一定触发 AfterSelect，这里显式把第一张表装好
    if ($root.Nodes.Count -gt 0) {
        $first = $root.Nodes[0]
        $tree.SelectedNode = $first
        Load-Table $first.Tag.Path
        if (Test-PartsTable $first.Tag.Path) { Build-PartNodes $first $first.Tag.Path }
        $first.Expand()
    }
}

# 只有武器表和雷达表是"按零件配置"的，其它表是按节/全局键，左侧不必再往下分层
function Test-PartsTable([string]$path) {
    $n = [IO.Path]::GetFileNameWithoutExtension($path)
    return ($n -eq 'weapons' -or $n -eq 'radars' -or $n -eq 'aircraft')
}

function Load-Table([string]$path) {
    Parse-File $path
    Parse-Header $path
    $script:currentFile = $path
    $script:currentTableName = [IO.Path]::GetFileNameWithoutExtension($path)
    $script:dirty = $false
    $form.Text = "Naval Suite 配置表编辑器 - $(Get-TableLabel $path)"
    $lblPath.Text = "$([IO.Path]::GetFileName($path))"
    Show-TableRows
}

$script:currentDir = $Dir

$tree.add_AfterSelect({
    $node = $tree.SelectedNode
    if ($null -eq $node -or $null -eq $node.Tag) { return }
    $tag = $node.Tag
    switch ($tag.K) {
        'table' {
            Load-Table $tag.Path
            if ((Test-PartsTable $tag.Path) -and $node.Nodes.Count -eq 0) { Build-PartNodes $node $tag.Path }
            $node.Expand()
        }
        'cat' {
            Show-CatRows $tag.Cat
        }
        'part' {
            if (-not $script:currentFile) { return }
            Show-PartRows $tag.Id
        }
    }
})

$tree.add_NodeMouseDoubleClick({
    $node = $tree.SelectedNode
    if ($null -ne $node -and $null -ne $node.Tag -and $node.Tag.K -eq 'table') {
        Build-PartNodes $node $node.Tag.Path
        $node.Expand()
    }
})

$grid.add_SelectionChanged({
    if ($grid.CurrentRow -eq $null) { return }
    $row = $grid.CurrentRow
    $id = "$($row.Cells[0].Value)".Trim()
    $prop = "$($row.Cells[1].Value)".Trim()
    $sb = New-Object System.Text.StringBuilder
    $nm = Get-PartName $id
    if ($nm) { [void]$sb.AppendLine("$id · $nm") } else { [void]$sb.AppendLine($id) }
    if ($prop) {
        $zh = Get-FieldZh $prop
        if ($zh -and $zh -ne $prop) { [void]$sb.AppendLine("字段： $zh（$prop）") } else { [void]$sb.AppendLine("字段： $prop") }
    }
    $doc = ''
    foreach ($s in $script:sections) {
        foreach ($f in $s.Fields) { if ($f.Name -eq $prop) { $doc = $f.Doc; break } }
        if ($doc) { break }
    }
    if ($doc) { [void]$sb.AppendLine("说明： $doc") }
    $sug = Get-Suggest $id $prop
    if ($sug) { [void]$sb.AppendLine("参考： $sug") }
    $note = "$($row.Cells[5].Value)".Trim()
    if ($note) { [void]$sb.AppendLine("注释： $note") }
    [void]$sb.AppendLine('')
    $def = "$($row.Cells[2].Value)".Trim()
    $cur = "$($row.Cells[3].Value)".Trim()
    [void]$sb.AppendLine("原版值： " + $(if ($def) { $def } else { '（无记录）' }))
    [void]$sb.AppendLine("当前值： " + $(if ($cur) { "$cur（已覆盖原版）" } else { '（未覆盖，游戏里用原版值）' }))
    Show-Detail $sb.ToString()
})

# ---------------- 过滤器 ----------------
$txtFind.add_TextChanged({ Apply-Filter })
$chkOnlyFilled.add_Click({ Apply-Filter })

# 手动改了英文字段名时，同步刷新中文名列
$grid.add_CellEndEdit({
    if ($grid.CurrentRow -eq $null) { return }
    try {
        $p = "$($grid.CurrentRow.Cells[1].Value)".Trim()
        $grid.CurrentRow.Cells[6].Value = Get-FieldZh $p
    } catch { }
})

# ---------------- 保存 ----------------
function Save-Table {
    if (-not $script:currentFile) { return }
    $grid.EndEdit()
    $byLine = @{}      # 行号 -> 新文本；$null 表示删掉这一行
    $added = New-Object System.Collections.Generic.List[string]
    $touched = 0
    foreach ($row in $grid.Rows) {
        if ($row.IsNewRow) { continue }
        $id = "$($row.Cells[0].Value)".Trim()
        $prop = "$($row.Cells[1].Value)".Trim()
        $val = "$($row.Cells[3].Value)".Trim()
        $note = "$($row.Cells[5].Value)".Trim()
        if ($id.Length -eq 0) { continue }
        $lineNo = if ($null -ne $row.Tag) { [int]$row.Tag } else { -1 }
        $text = if ($prop.Length -gt 0) { "$id.$prop = $val" } else { "$id = $val" }
        if ($note.Length -gt 0) { $text = "$text    # $note" }
        if ($lineNo -ge 0) {
            # 已有行：值清空 = 删掉这一行
            if ($val.Length -eq 0 -and $prop.Length -gt 0) { $byLine[$lineNo] = $null }
            else { $byLine[$lineNo] = $text }
            $touched++
        }
        elseif ($val.Length -gt 0) { $added.Add($text) }
    }

    # 关键：只改表格里出现过的行，其余行（按零件/按类别视图时别的零件）原样保留。
    # 旧版这里会把没显示的数据行直接丢掉，导致“数值莫名丢失”。
    $out = New-Object System.Collections.Generic.List[string]
    for ($i = 0; $i -lt $script:lines.Count; $i++) {
        if ($byLine.ContainsKey($i)) {
            $t = $byLine[$i]
            if ($null -ne $t) { $out.Add($t) }
        }
        else { $out.Add($script:lines[$i]) }
    }
    foreach ($a in $added) { $out.Add($a) }

    # 存盘前留一份 .bak，万一还被弄坏可以立刻恢复
    $bak = $script:currentFile + '.bak'
    try { [IO.File]::WriteAllBytes($bak, [IO.File]::ReadAllBytes($script:currentFile)) } catch { }
    [IO.File]::WriteAllText($script:currentFile, (($out -join $script:eol) + $script:eol), (New-Object Text.UTF8Encoding($script:hasBom)))
    $sel = $script:selectedId
    Load-Table $script:currentFile
    Refresh-Tree
    if ($sel) {
        $found = Find-PartNode $sel
        if ($found) { $tree.SelectedNode = $found }
    }
    $lblStatus.Text = "已保存： $([IO.Path]::GetFileName($script:currentFile))（改动 $touched 行 / 新增 $($added.Count) 行）"
}

# 删掉某个零件 ID 在这张表里的全部条目（表里所有 <id>.<字段> 行），删之前先备份 .bak
function Remove-TableEntries([string]$path, [string]$id) {
    if (-not (Test-Path $path)) { return 0 }
    $bytes = [IO.File]::ReadAllBytes($path)
    $hasBom = ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF)
    $text = [IO.File]::ReadAllText($path)
    $crlf = [regex]::Matches($text, "`r`n").Count
    $lf = [regex]::Matches($text, "`n").Count
    $eol = if ($crlf -gt ($lf / 2)) { "`r`n" } else { "`n" }
    $out = New-Object System.Collections.Generic.List[string]
    $removed = 0
    foreach ($l in [regex]::Split($text, "\r?\n")) {
        $t = $l.Trim()
        if ($t.Length -gt 0 -and -not $t.StartsWith('#')) {
            $e = Split-Entry $t
            if ($e.Id.Length -gt 0 -and $e.Id -eq $id) { $removed++; continue }
        }
        $out.Add($l)
    }
    if ($removed -eq 0) { return 0 }
    [IO.File]::WriteAllBytes($path + '.bak', $bytes)
    $body = (($out -join $eol).TrimEnd()) + $eol
    [IO.File]::WriteAllText($path, $body, (New-Object Text.UTF8Encoding($hasBom)))
    return $removed
}

function Get-CurrentPartId {
    if ($script:selectedId) { return [string]$script:selectedId }
    if ($grid.CurrentRow) {
        $s = "$($grid.CurrentRow.Cells[0].Value)".Trim()
        if ($s.Length -gt 0) { return $s }
    }
    return ''
}

function Invoke-DeleteEntry {
    if (-not $script:currentFile) { [void][Windows.Forms.MessageBox]::Show('先在左边选一张表', '删除条目'); return }
    $id = Get-CurrentPartId
    if ($id.Length -eq 0) {
        $id = Ask-Text '删除条目' '要删除哪个零件 ID 的全部条目？' ''
        if ($null -eq $id) { return }
    }
    $id = ("$id").Trim()
    if ($id.Length -eq 0) { return }
    $keys = Get-TableKeys $script:currentFile
    $cnt = 0
    foreach ($k in $keys.Keys) { if ("$k".StartsWith($id + '.')) { $cnt++ } }
    if ($cnt -eq 0) { [void][Windows.Forms.MessageBox]::Show("$(Split-Path -Leaf $script:currentFile) 里没有 $id 的条目", '删除条目'); return }
    $msg = "要从 $(Split-Path -Leaf $script:currentFile) 删掉 $id 的 $cnt 条条目吗？`r`n`r`n（删之前会先备份一份 .bak）"
    $r = [Windows.Forms.MessageBox]::Show($msg, '删除条目', [Windows.Forms.MessageBoxButtons]::YesNo, [Windows.Forms.MessageBoxIcon]::Question)
    if ($r -ne [Windows.Forms.DialogResult]::Yes) { return }
    $n = Remove-TableEntries $script:currentFile $id
    Load-Table $script:currentFile
    Refresh-Tree
    $lblStatus.Text = "已删除 $id 的 $n 条条目（$(Split-Path -Leaf $script:currentFile)，备份 .bak）"
}

function Find-PartNode([string]$id) {
    $stack = New-Object System.Collections.Generic.Stack[object]
    foreach ($n in $tree.Nodes) { $stack.Push($n) }
    while ($stack.Count -gt 0) {
        $n = $stack.Pop()
        if ($null -ne $n.Tag -and $n.Tag.K -eq 'part' -and $n.Tag.Id -eq $id) { return $n }
        foreach ($c in $n.Nodes) { $stack.Push($c) }
    }
    return $null
}

# ---------------- 按钮 ----------------
$btnSave.add_Click({ Save-Table })

$btnReload.add_Click({
    if ($script:dirty) {
        $r = [Windows.Forms.MessageBox]::Show('当前有未保存的修改，仍然重新载入？', 'Naval Suite', 'YesNo', 'Warning')
        if ($r -ne 'Yes') { return }
    }
    Load-Catalogs
    if ($script:currentFile) { Load-Table $script:currentFile }
    Refresh-Tree
})

$btnCheck.add_Click({
    $sb = New-Object System.Text.StringBuilder
    $seen = @{}
    foreach ($row in $grid.Rows) {
        if ($row.IsNewRow) { continue }
        $id = "$($row.Cells[0].Value)".Trim()
        $prop = "$($row.Cells[1].Value)".Trim()
        if ($id.Length -eq 0) { [void]$sb.AppendLine('有空 ID 的行'); continue }
        if ($prop.Length -eq 0) { [void]$sb.AppendLine("ID $id 的字段为空") }
        $k = "$id.$prop"
        if ($seen.ContainsKey($k)) { [void]$sb.AppendLine("重复键：$k") } else { $seen[$k] = 1 }
        if ($id.Contains('(')) { [void]$sb.AppendLine("建议去掉对象名后缀：$k") }
        if ($prop -match '[^\w\.]') { [void]$sb.AppendLine("字段名含可疑字符：$prop") }
    }
    if ($sb.Length -eq 0) { [void][Windows.Forms.MessageBox]::Show('校验通过，没有发现问题。', 'Naval Suite') }
    else { [void][Windows.Forms.MessageBox]::Show($sb.ToString(), '校验结果') }
})

# ---------------- 新增条目（给零件加字段 / 加新零件） ----------------
# ---------------- 新建条目：先选类型 → 填零件 ID → 自动准备该类型的全部字段 ----------------
$script:typeCache = @{}

# 把所有配置表 + 它们的分节列成「类型」清单（每种类型自带字段表）
# 某一类条目「零件 ID」该填什么：飞机是按机种整类调的，ID 就是 type.f / type.b / …
# ---- 新建飞机：先问「克隆自哪个零件」「用哪个模型」，再用克隆源的原版值把字段填好 ----
# 每类飞机能改的字段（和 aircraft.txt 的分节对应；不适用这一类的字段一律不列）
$script:AirCommon = @('maxSpeed','maxHp','climbRate','takeoffRun','capacity','maneuverability','firepower','normalPitch','foldable','takeOffWay','landingWay')
$script:AirExtra = @{
    'f'  = @('attackRadius','airCombatAmmo','strafeWidth','strafeRange','strafeDeployDistance')
    'b'  = @('attackRadius','bombingErrorX','bombingErrorY','bombName','bombType','bombDamage','bombPenetration','bombCount','bombRadius','releaseDistance')
    'tb' = @('attackRadius','torDeployDistance','torpedoDivision','torpedoName','torpedoSpeed','torpedoCaliber','torpedoRange','torpedoHeight','torpedoDamage')
    'db' = @('attackRadius','bombingErrorX','bombingErrorY','strafeWidth','strafeRange','strafeDeployDistance','bombName','bombType','bombDamage','bombPenetration','bombCount','bombRadius','releaseDistance')
    'r'  = @('attackRadius')
}

function Get-PartDefault([string]$id, [string]$field) {
    if ($null -eq $script:partDefaults -or $id.Length -eq 0) { return '' }
    $k = "$id.$field"
    if ($script:partDefaults.ContainsKey($k)) { return "$($script:partDefaults[$k])" }
    return ''
}

# 从 _part_defaults.txt 导出的 aircraftType 反推机种代号（Fighter / Bomber / TorpedoBomber / DiveBomber / Reconnaissance）
function Get-AirTypeKeyFromPart([string]$id) {
    $at = Get-PartDefault $id 'aircraftType'
    if ($at.Length -eq 0) { return '' }
    switch -Regex ($at.Trim()) {
        '^f' { return 'f' }
        '^b' { return 'b' }
        '^t' { return 'tb' }
        '^d' { return 'db' }
        '^r' { return 'r' }
    }
    return ''
}

function Get-AirFieldsForKey([string]$key) {
    $list = New-Object System.Collections.Generic.List[string]
    foreach ($f in $script:AirCommon) { $list.Add($f) }
    if ($key.Length -gt 0 -and $script:AirExtra.ContainsKey($key)) {
        foreach ($f in $script:AirExtra[$key]) { $list.Add($f) }
    }
    return $list
}

function Ask-Text([string]$caption, [string]$label, [string]$default) {
    $f = New-Object Windows.Forms.Form
    $f.Text = $caption
    $f.Size = New-Object Drawing.Size(470, 200)
    $f.StartPosition = 'CenterParent'
    $f.FormBorderStyle = 'FixedDialog'
    $f.MaximizeBox = $false
    $f.MinimizeBox = $false
    $f.Font = New-Object Drawing.Font('Microsoft YaHei UI', 9)
    $l = New-Object Windows.Forms.Label
    $l.Text = $label
    $l.Location = New-Object Drawing.Point(14, 12)
    $l.Size = New-Object Drawing.Size(430, 42)
    $f.Controls.Add($l)
    $t = New-Object Windows.Forms.TextBox
    $t.Location = New-Object Drawing.Point(16, 58)
    $t.Size = New-Object Drawing.Size(420, 24)
    $t.Text = $default
    $f.Controls.Add($t)
    $ok = New-Object Windows.Forms.Button
    $ok.Text = '确定'
    $ok.DialogResult = 'OK'
    $ok.Location = New-Object Drawing.Point(250, 104)
    $ok.Size = New-Object Drawing.Size(88, 30)
    $f.Controls.Add($ok)
    $no = New-Object Windows.Forms.Button
    $no.Text = '取消'
    $no.DialogResult = 'Cancel'
    $no.Location = New-Object Drawing.Point(348, 104)
    $no.Size = New-Object Drawing.Size(88, 30)
    $f.Controls.Add($no)
    $f.AcceptButton = $ok
    $f.CancelButton = $no
    if ($f.ShowDialog($form) -ne 'OK') { return $null }
    return $t.Text.Trim()
}

# 「＋按 ID 新建飞机」的模板：身份字段 + 这类飞机的全部字段，值取克隆源的原版值
# 新建飞机的模板：身份字段写死；数值全部以 # 注释列出（不写入表 = 直接继承克隆源）
function Get-AirNewEntryTemplate([string]$cloneId, [string]$visualId, [string]$sectionKey = '') {
    $key = $sectionKey
    if ($key.Length -eq 0) { $key = Get-AirTypeKeyFromPart $cloneId }
    $sb = New-Object System.Text.StringBuilder
    [void]$sb.AppendLine('# 新建飞机：上面填「克隆源 ID」「外观模型 ID」，这里只需要改你想改的行。')
    [void]$sb.AppendLine('# 下面 # 开头的行只是「克隆源的原版值」参考，不会写进表 —— 没写的字段直接继承克隆源。')
    [void]$sb.AppendLine('# 想让某个字段和克隆源不同，就把那一行行首的 # 删掉，再改成你的值。')
    [void]$sb.AppendLine("cloneFrom = $cloneId    # 从哪个原版零件复制组件（也认 cloneOf）")
    if ($visualId.Length -gt 0 -and $visualId -ne $cloneId) {
        [void]$sb.AppendLine("visualId = $visualId    # 外观换用这个零件的模型（也认 visualOf）")
    } else {
        [void]$sb.AppendLine('# visualId =    # 想换外观模型：删掉行首 #，写上零件 ID')
    }
    if ($key.Length -gt 0) {
        [void]$sb.AppendLine("aircraftType = $key    # 机种：f 战斗机 / b 轰炸机 / tb 鱼雷机 / db 俯冲轰炸机 / r 侦察机")
    } else {
        [void]$sb.AppendLine('aircraftType =    # 机种必填：f / b / tb / db / r（克隆源没有 aircraftType 原版值时）')
    }
    [void]$sb.AppendLine('')
    foreach ($f in (Get-AirFieldsForKey $key)) {
        $v = Get-PartDefault $cloneId $f
        $doc = Get-FieldZh $f
        if ($v.Length -gt 0) {
            [void]$sb.AppendLine(("# {0} = {1}    # {2}（继承克隆源；要改就删掉行首 #）" -f $f, $v, $doc))
        } else {
            [void]$sb.AppendLine(("# {0} =    # {1}（克隆源没有这项原版值；要写就删掉行首 #）" -f $f, $doc))
        }
    }
    return $sb.ToString().TrimEnd()
}
function Get-DefaultIdFor([string]$table, [string]$section) {
    if ($table -eq 'aircraft') {
        if ($section -match '^(F|B|TB|DB|R)\s') { return ('type.' + $Matches[1].ToLower()) }
        return ''
    }
    # 弹药 ID 必须带 ammo. 前缀，这里先填好前缀，用户接着写 ID 即可
    if ($table -eq 'ammo') { return 'ammo.' }
    return ''
}

function Get-TypeList {
    $out = New-Object System.Collections.Generic.List[object]
    foreach ($name in $script:TableOrder) {
        $file = Join-Path $Dir ($name + '.txt')
        if (-not (Test-Path $file)) { continue }
        if (-not $script:typeCache.ContainsKey($name)) {
            $save = $script:sections
            Parse-Header $file
            $script:typeCache[$name] = @($script:sections)
            $script:sections = $save
        }
        $label = if ($script:TableNames.Contains($name)) { $script:TableNames[$name] } else { $name }
        $secs = @($script:typeCache[$name])
        # ammo / loadouts 的表头没有【分节】，用内置字段清单兜底（否则新建条目给不出字段模板）
        if ($secs.Count -eq 0 -and $script:DocFieldsSpec.ContainsKey($name)) {
            $docFields = Get-DocFields $name
            if ($docFields.Count -gt 0) {
                $secs = @([pscustomobject]@{ Name = "$($script:TableNames[$name])"; Fields = $docFields })
            }
        }
        if ($secs.Count -eq 0) { $secs = @([pscustomobject]@{ Name = '通用'; Fields = @() }) }
        foreach ($s in $secs) {
            $fields = New-Object System.Collections.Generic.List[object]
            # 注意：PS 5.1 对「从属性拿到的 List[object]」用 @() 会直接抛 ArgumentException，这里必须直接遍历
            foreach ($fd in $s.Fields) {
                if ($null -eq $fd) { continue }
                if ("$($fd.Name)".Length -gt 0) { $fields.Add($fd) }
            }
            $out.Add([pscustomobject]@{
                Table      = $name
                File       = $file
                TableLabel = $label
                Section    = $s.Name
                Fields     = $fields
                DefaultId  = (Get-DefaultIdFor $name $s.Name)
                Text       = ("{0} ｜ {1}（{2} 个字段）" -f $label, $s.Name, $fields.Count)
            })
        }
    }
    if ($script:currentFile) { Parse-Header $script:currentFile }
    return $out
}

# 按类型生成「字段 =      # 说明」模板，用户只填等号后面
function Get-EntryTemplate($type) {
    $sb = New-Object System.Text.StringBuilder
    foreach ($fd in $type.Fields) {
        $doc = "$($fd.Doc)"
        if ($doc.Length -eq 0) { $doc = Get-FieldZh $fd.Name }
        [void]$sb.AppendLine(("{0} =    # {1}" -f $fd.Name, $doc))
    }
    if ($type.Fields.Count -eq 0) {
        [void]$sb.AppendLine('# 这张表没有字段清单，自己按 「字段 = 值」 写')
        [void]$sb.AppendLine('')
        [void]$sb.AppendLine('')
    }
    return $sb.ToString().TrimEnd()
}

# 把一个零件的若干字段写进表：已有的键就地覆盖，没有的追加到文件末尾
function Set-TableEntries([string]$path, [string]$id, $pairs, [string]$note) {
    $bytes = [IO.File]::ReadAllBytes($path)
    $hasBom = ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF)
    $text = [IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)
    $crlf = [regex]::Matches($text, "`r`n").Count
    $lf = [regex]::Matches($text, "`n").Count
    $eol = if ($crlf -gt ($lf / 2)) { "`r`n" } else { "`n" }
    $lines = New-Object System.Collections.Generic.List[string]
    foreach ($l in ($text -split "`r?`n")) { $lines.Add($l) }
    while ($lines.Count -gt 0 -and $lines[$lines.Count - 1].Trim().Length -eq 0) { $lines.RemoveAt($lines.Count - 1) }

    $setCount = 0
    $addCount = 0
    $isLoadouts = ([IO.Path]::GetFileNameWithoutExtension($path) -eq 'loadouts')
    foreach ($p in $pairs) {
        # loadouts 紧凑写法：直接把「弹药列表」写成 <飞机ID> = <弹药ID>,...（没有字段名）
        $compact = ($isLoadouts -and "$($p.Name)" -eq 'ammoList')
        $key = if ($compact) { "$id" } else { "$id.$($p.Name)" }
        $newLine = "$key = $($p.Value)"
        if ($note.Length -gt 0) { $newLine = "$newLine    # $note" }
        $found = -1
        for ($i = 0; $i -lt $lines.Count; $i++) {
            $t = $lines[$i].Trim()
            if ($t -match '^([^=\s]+)\s*=' -and $Matches[1] -eq $key) { $found = $i; break }
        }
        if ($found -ge 0) { $lines[$found] = $newLine; $setCount++ }
        else { $lines.Add($newLine); $addCount++ }
    }

    $sb = New-Object System.Text.StringBuilder
    foreach ($l in $lines) { [void]$sb.Append($l); [void]$sb.Append($eol) }
    [IO.File]::WriteAllText($path, $sb.ToString(), (New-Object Text.UTF8Encoding($hasBom)))
    return [pscustomobject]@{ Set = $setCount; Added = $addCount }
}

# ---------------- 飞机挂载编辑器（飞机本体与挂载拆开编辑） ----------------
# 读 ammo.txt：ammo.<弹药ID>.<字段> = 值 → 弹药表 + 原始顺序
function Get-AmmoCatalog {
    $path = Join-Path $Dir 'ammo.txt'
    $cat = @{}
    $order = New-Object System.Collections.Generic.List[string]
    if (-not (Test-Path $path)) { return [pscustomobject]@{ Items = $cat; Order = $order } }
    foreach ($l in [IO.File]::ReadAllLines($path, [Text.Encoding]::UTF8)) {
        $t = $l.Trim()
        if ($t.Length -eq 0 -or $t.StartsWith('#')) { continue }
        if ($t -notmatch '^ammo\.([A-Za-z0-9_\-]+)\.([A-Za-z0-9_]+)\s*=\s*(.*?)\s*(?:#.*)?$') { continue }
        $aid = $Matches[1]; $fld = $Matches[2]; $val = $Matches[3]
        if (-not $cat.ContainsKey($aid)) {
            $cat[$aid] = @{}
            $order.Add($aid)
        }
        $cat[$aid][$fld] = $val
    }
    return [pscustomobject]@{ Items = $cat; Order = $order }
}

function Get-AmmoKindLabel([string]$kind) {
    switch ($kind) {
        'bomb'    { return '炸弹' }
        'torpedo' { return '鱼雷' }
        'rocket'  { return '火箭弹' }
        'missile' { return '导弹' }
        'mg'      { return '机枪' }
    }
    return $kind
}

function Get-AmmoSummaryText($def) {
    if ($null -eq $def) { return '' }
    $parts = New-Object System.Collections.Generic.List[string]
    $parts.Add((Get-AmmoKindLabel "$($def['kind'])"))
    if ($def.ContainsKey('name') -and "$($def['name'])".Length -gt 0) { $parts.Add("$($def['name'])") }
    if ($def.ContainsKey('damage')) { $parts.Add("伤害 $($def['damage'])") }
    if ($def.ContainsKey('count')) { $parts.Add("每挂点 x$($def['count'])") }
    if ($def.ContainsKey('salvo')) { $parts.Add("齐射 $($def['salvo'])") }
    if ($def.ContainsKey('attackRange')) { $parts.Add("攻击距离 $($def['attackRange']) 米") }
    return ($parts -join ' · ')
}

# 读任意配置表里某个 <ID>.<字段> 的值（带回退）
function Get-ConfigValue([string]$file, [string]$id, [string]$field) {
    $path = Join-Path $Dir $file
    if (-not (Test-Path $path)) { return '' }
    $key = "$id.$field"
    foreach ($l in [IO.File]::ReadAllLines($path, [Text.Encoding]::UTF8)) {
        $t = $l.Trim()
        if ($t.Length -eq 0 -or $t.StartsWith('#')) { continue }
        if ($t -notmatch '^([^=\s]+)\s*=\s*(.*?)\s*(?:#.*)?$') { continue }
        if ($Matches[1] -eq $key) { return $Matches[2] }
    }
    return ''
}

# 所有能挂载的飞机：_part_defaults 里导出过 aircraftType 的原版飞机 + aircraft.txt 里配过的
function Get-AircraftIdsForLoadout {
    $out = New-Object System.Collections.Generic.List[string]
    $seen = @{}
    if ($script:partDefaults) {
        foreach ($k in @($script:partDefaults.Keys)) {
            if ($k -notmatch '^(.+)\.aircraftType$') { continue }
            $id = $Matches[1]
            if ($id -notmatch '^\d+$') { continue }
            if ($seen.ContainsKey($id)) { continue }
            $seen[$id] = 1
            $out.Add($id)
        }
    }
    $airPath = Join-Path $Dir 'aircraft.txt'
    if (Test-Path $airPath) {
        foreach ($l in [IO.File]::ReadAllLines($airPath, [Text.Encoding]::UTF8)) {
            $t = $l.Trim()
            if ($t.Length -eq 0 -or $t.StartsWith('#') -or $t.StartsWith('[')) { continue }
            if ($t -notmatch '^([^=\s]+)\s*=') { continue }
            $id = $Matches[1]
            if ($id.Contains('.')) { $id = $id.Substring(0, $id.IndexOf('.')) }
            if ($id -notmatch '^\d+$') { continue }
            if ($seen.ContainsKey($id)) { continue }
            $seen[$id] = 1
            $out.Add($id)
        }
    }
    return ,$out
}

# 机种代号：优先 _part_defaults 的原版导出值，其次 aircraft.txt 里的 aircraftType
function Get-AirTypeKeyForUi([string]$id) {
    $k = Get-AirTypeKeyFromPart $id
    if ($k.Length -gt 0) { return $k }
    $v = Get-ConfigValue 'aircraft.txt' $id 'aircraftType'
    if ($v.Length -eq 0) { return '' }
    switch -Regex ($v.Trim()) {
        '^f' { return 'f' }
        '^b' { return 'b' }
        '^t' { return 'tb' }
        '^d' { return 'db' }
        '^r' { return 'r' }
    }
    return ''
}

# 读一架飞机的挂载：支持 <ID> = a,b,... 紧凑行 与 <ID>.hardpoint.<n> = a 两种写法
function Get-LoadoutSlots([string]$id) {
    $slots = @{}
    $path = Join-Path $Dir 'loadouts.txt'
    if (-not (Test-Path $path)) { return $slots }
    $prefix = "$id.hardpoint."
    foreach ($l in [IO.File]::ReadAllLines($path, [Text.Encoding]::UTF8)) {
        $t = $l.Trim()
        if ($t.Length -eq 0 -or $t.StartsWith('#')) { continue }
        if ($t -notmatch '^([^=\s]+)\s*=\s*(.*?)\s*(?:#.*)?$') { continue }
        $key = $Matches[1]; $val = $Matches[2]
        if ($key -eq $id) {
            $pieces = $val -split ','
            for ($i = 0; $i -lt $pieces.Length; $i++) {
                $a = $pieces[$i].Trim()
                if ($a.Length -gt 0) { $slots[$i] = $a }
            }
        } elseif ($key.StartsWith($prefix)) {
            $idxText = $key.Substring($prefix.Length)
            if ($idxText -match '^\d+$' -and $val.Length -gt 0) { $slots[[int]$idxText] = $val }
        }
    }
    return $slots
}

# 一次读出 loadouts.txt 里所有飞机的挂载（列表里用 ◆N 标出已配置的飞机）
function Get-AllLoadouts {
    $all = @{}
    $path = Join-Path $Dir 'loadouts.txt'
    if (-not (Test-Path $path)) { return $all }
    foreach ($l in [IO.File]::ReadAllLines($path, [Text.Encoding]::UTF8)) {
        $t = $l.Trim()
        if ($t.Length -eq 0 -or $t.StartsWith('#')) { continue }
        if ($t -notmatch '^([^=\s]+)\s*=\s*(.*?)\s*(?:#.*)?$') { continue }
        $key = $Matches[1]; $val = $Matches[2]
        $id = $key
        $idx = -1
        $pos = $key.IndexOf('.hardpoint.')
        if ($pos -gt 0) {
            $id = $key.Substring(0, $pos)
            $idxText = $key.Substring($pos + 11)
            if ($idxText -match '^\d+$') { $idx = [int]$idxText }
        }
        if (-not $all.ContainsKey($id)) { $all[$id] = @{} }
        if ($idx -ge 0) {
            if ($val.Length -gt 0) { $all[$id][$idx] = $val }
        } else {
            $pieces = $val -split ','
            for ($i = 0; $i -lt $pieces.Length; $i++) {
                $a = $pieces[$i].Trim()
                if ($a.Length -gt 0) { $all[$id][$i] = $a }
            }
        }
    }
    return $all
}

# 写一架飞机的挂载：先删掉它已有的紧凑行与 hardpoint 行，再按挂点逐条写回
function Save-LoadoutSlots([string]$id, $slots, [int]$count) {
    $path = Join-Path $Dir 'loadouts.txt'
    if (-not (Test-Path $path)) { Ensure-AmmoTables }
    if (-not (Test-Path $path)) { return 0 }
    $bytes = [IO.File]::ReadAllBytes($path)
    $hasBom = ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF)
    $text = [IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)
    $keep = New-Object System.Collections.Generic.List[string]
    $prefix = "$id.hardpoint."
    foreach ($l in ($text -split "`r?`n")) {
        $t = $l.Trim()
        if ($t.Length -gt 0 -and -not $t.StartsWith('#')) {
            if ($t -match '^([^=\s]+)\s*=') {
                $key = $Matches[1]
                if ($key -eq $id -or $key.StartsWith($prefix)) { continue }
            }
        }
        $keep.Add($l)
    }
    while ($keep.Count -gt 0 -and $keep[$keep.Count - 1].Trim().Length -eq 0) { $keep.RemoveAt($keep.Count - 1) }
    $n = 0
    for ($i = 0; $i -lt $count; $i++) {
        $a = ''
        if ($slots.ContainsKey($i)) { $a = "$($slots[$i])" }
        if ($a.Length -eq 0) { continue }
        $keep.Add("$id.hardpoint.$i = $a    # 由「挂载编辑器」写入")
        $n++
    }
    $sb = New-Object System.Text.StringBuilder
    foreach ($l in $keep) { [void]$sb.Append($l); [void]$sb.Append("`r`n") }
    [IO.File]::WriteAllText($path, $sb.ToString(), (New-Object Text.UTF8Encoding($hasBom)))
    return $n
}

function Refresh-LoadoutList($state) {
    $kw = $state.Search.Text.Trim()
    $typeWanted = ''
    if ($state.TypeFilter.SelectedIndex -gt 0) {
        $typeWanted = @('f', 'b', 'tb', 'db', 'r')[$state.TypeFilter.SelectedIndex - 1]
    }
    $cur = New-Object System.Collections.Generic.List[string]
    foreach ($id in $state.All) {
        $tk = Get-AirTypeKeyForUi $id
        if ($typeWanted.Length -gt 0 -and $tk -ne $typeWanted) { continue }
        if ($kw.Length -gt 0) {
            $nm = Get-PartName $id
            $hay = "$id $nm $tk"
            if ($hay.IndexOf($kw, [StringComparison]::OrdinalIgnoreCase) -lt 0) { continue }
        }
        $cur.Add($id)
    }
    $state.Current = $cur
    $state.List.BeginUpdate()
    $state.List.Items.Clear()
    $allLoadouts = Get-AllLoadouts
    foreach ($id in $cur) {
        $tk = Get-AirTypeKeyForUi $id
        $lab = ''
        if ($tk.Length -gt 0 -and $script:CatLabel.ContainsKey($tk)) { $lab = " [$($script:CatLabel[$tk])]" }
        $nm = Get-PartName $id
        $text = "$id"
        if ($nm) { $text = "$id · $nm" }
        $mark = '○ '
        if ($allLoadouts.ContainsKey($id) -and $allLoadouts[$id].Count -gt 0) {
            $mark = "◆$($allLoadouts[$id].Count) "
        }
        [void]$state.List.Items.Add("$mark$text$lab")
    }
    $state.List.EndUpdate()
    $state.CountLabel.Text = "共 $($cur.Count) 架"
    if ($cur.Count -gt 0) {
        $state.Track.Maximum = $cur.Count - 1
        $state.List.SelectedIndex = 0
        $state.Track.Value = 0
        $state.Track.Enabled = $true
        Update-LoadoutEditorView $state
    } else {
        $state.Track.Maximum = 1
        $state.Track.Value = 0
        $state.Track.Enabled = $false
        $state.Title.Text = '（没有匹配的飞机）'
        $state.Summary.Text = ''
    }
}

function Update-LoadoutEditorView($state) {
    if ($state.Syncing) { return }
    $state.Syncing = $true
    try {
        $i = $state.List.SelectedIndex
        if ($i -lt 0 -or $i -ge $state.Current.Count) { return }
        if ($state.Track.Value -ne $i) { $state.Track.Value = $i }
        $id = $state.Current[$i]
        $tk = Get-AirTypeKeyForUi $id
        $tl = '未分类'
        if ($tk.Length -gt 0 -and $script:CatLabel.ContainsKey($tk)) { $tl = $script:CatLabel[$tk] }
        $state.Title.Text = "飞机 $id · $(Get-PartName $id)（$tl）"
        $slots = Get-LoadoutSlots $id
        $sum = New-Object System.Collections.Generic.List[string]
        for ($k = 0; $k -lt 10; $k++) {
            $cmb = $state.Combos[$k]
            $hint = $state.Hints[$k]
            $cur = ''
            if ($slots.ContainsKey($k)) { $cur = "$($slots[$k])" }
            $sel = 0
            $missing = $false
            if ($cur.Length -gt 0) {
                for ($j = 1; $j -lt $cmb.Items.Count; $j++) {
                    $itemId = "$($cmb.Items[$j].Id)"
                    if ($itemId -eq $cur -or $itemId -eq "ammo.$cur") { $sel = $j; break }
                }
                if ($sel -eq 0) { $missing = $true }
            }
            $cmb.SelectedIndex = $sel
            if ($sel -gt 0) {
                $hint.Text = Get-AmmoSummaryText $cmb.Items[$sel].Def
                $sum.Add("挂点$k=$($cmb.Items[$sel].Id)")
            } elseif ($missing) {
                $hint.Text = "ammo.txt 里没有 $cur"
            } else {
                $hint.Text = ''
            }
        }
        if ($sum.Count -gt 0) { $state.Summary.Text = '挂载：' + ($sum -join '，') }
        else { $state.Summary.Text = '挂载：未配置（继承 aircraft.txt 里的默认挂载）' }
    } finally {
        $state.Syncing = $false
    }
}

function Show-LoadoutEditor {
    $catalog = Get-AmmoCatalog
    $ids = Get-AircraftIdsForLoadout
    if ($ids.Count -eq 0) {
        [void][Windows.Forms.MessageBox]::Show('aircraft.txt / _part_defaults.txt 里没有飞机，无法编辑挂载。', '挂载编辑器')
        return
    }
    $choices = New-Object System.Collections.Generic.List[object]
    $choices.Add([pscustomobject]@{ Id = ''; Def = $null; Text = '（保持原版 / 不配置）' })
    foreach ($aid in $catalog.Order) {
        $def = $catalog.Items[$aid]
        $nm = ''
        if ($def.ContainsKey('name')) { $nm = "$($def['name'])" }
        $text = "ammo.$aid"
        if ($nm.Length -gt 0) { $text = "$text · $nm" }
        $text = "$text · $(Get-AmmoKindLabel "$($def['kind'])")"
        $choices.Add([pscustomobject]@{ Id = "ammo.$aid"; Def = $def; Text = $text })
    }

    $dlg = New-Object Windows.Forms.Form
    $dlg.Text = '飞机挂载编辑器 — 选飞机编号 → 给每个挂点选弹药（本体参数在「飞机本体」页）'
    $dlg.Size = New-Object Drawing.Size(1030, 700)
    $dlg.MinimumSize = New-Object Drawing.Size(900, 560)
    $dlg.StartPosition = 'CenterParent'
    $dlg.Font = New-Object Drawing.Font('Microsoft YaHei UI', 9)

    $lblSearch = New-Object Windows.Forms.Label
    $lblSearch.Text = '搜索'
    $lblSearch.Location = New-Object Drawing.Point(14, 16)
    $lblSearch.Size = New-Object Drawing.Size(36, 20)
    $dlg.Controls.Add($lblSearch)

    $txtSearch = New-Object Windows.Forms.TextBox
    $txtSearch.Location = New-Object Drawing.Point(56, 13)
    $txtSearch.Size = New-Object Drawing.Size(210, 24)
    $dlg.Controls.Add($txtSearch)

    $lblType = New-Object Windows.Forms.Label
    $lblType.Text = '机种'
    $lblType.Location = New-Object Drawing.Point(14, 48)
    $lblType.Size = New-Object Drawing.Size(36, 20)
    $dlg.Controls.Add($lblType)

    $cmbType = New-Object Windows.Forms.ComboBox
    $cmbType.Location = New-Object Drawing.Point(56, 45)
    $cmbType.Size = New-Object Drawing.Size(210, 24)
    $cmbType.DropDownStyle = 'DropDownList'
    foreach ($t in @('全部机种', '战斗机 (F)', '轰炸机 (B)', '鱼雷机 (TB)', '俯冲轰炸机 (DB)', '侦察机 (R)')) {
        [void]$cmbType.Items.Add($t)
    }
    $cmbType.SelectedIndex = 0
    $dlg.Controls.Add($cmbType)

    $countLabel = New-Object Windows.Forms.Label
    $countLabel.Text = ''
    $countLabel.Location = New-Object Drawing.Point(14, 78)
    $countLabel.Size = New-Object Drawing.Size(252, 20)
    $countLabel.ForeColor = [Drawing.Color]::FromArgb(90, 90, 90)
    $dlg.Controls.Add($countLabel)

    $lst = New-Object Windows.Forms.ListBox
    $lst.Location = New-Object Drawing.Point(14, 100)
    $lst.Size = New-Object Drawing.Size(252, 430)
    $lst.IntegralHeight = $false
    $lst.Anchor = 'Top,Left'
    $dlg.Controls.Add($lst)

    $trk = New-Object Windows.Forms.TrackBar
    $trk.Location = New-Object Drawing.Point(14, 536)
    $trk.Size = New-Object Drawing.Size(252, 34)
    $trk.Minimum = 0
    $trk.Maximum = [Math]::Max(1, $ids.Count - 1)
    $trk.SmallChange = 1
    $trk.LargeChange = 10
    $trk.TickFrequency = [Math]::Max(1, [int]($ids.Count / 10))
    $trk.Anchor = 'Bottom,Left'
    $dlg.Controls.Add($trk)

    $lblTrackHint = New-Object Windows.Forms.Label
    $lblTrackHint.Text = '滑动条沿飞机编号滑动选择'
    $lblTrackHint.Location = New-Object Drawing.Point(14, 586)
    $lblTrackHint.Size = New-Object Drawing.Size(252, 20)
    $lblTrackHint.ForeColor = [Drawing.Color]::FromArgb(120, 120, 120)
    $lblTrackHint.Anchor = 'Bottom,Left'
    $dlg.Controls.Add($lblTrackHint)

    $title = New-Object Windows.Forms.Label
    $title.Text = ''
    $title.Location = New-Object Drawing.Point(286, 14)
    $title.Size = New-Object Drawing.Size(700, 22)
    $title.Font = New-Object Drawing.Font('Microsoft YaHei UI', 10, [Drawing.FontStyle]::Bold)
    $dlg.Controls.Add($title)

    $summary = New-Object Windows.Forms.Label
    $summary.Text = ''
    $summary.Location = New-Object Drawing.Point(286, 40)
    $summary.Size = New-Object Drawing.Size(700, 20)
    $summary.ForeColor = [Drawing.Color]::FromArgb(30, 90, 40)
    $dlg.Controls.Add($summary)

    $combos = New-Object System.Collections.Generic.List[object]
    $hints = New-Object System.Collections.Generic.List[object]
    for ($k = 0; $k -lt 10; $k++) {
        $y = 74 + $k * 46
        $lbl = New-Object Windows.Forms.Label
        $lbl.Text = "挂点 $k"
        $lbl.Location = New-Object Drawing.Point(286, ($y + 3))
        $lbl.Size = New-Object Drawing.Size(60, 20)
        $dlg.Controls.Add($lbl)

        $cmb = New-Object Windows.Forms.ComboBox
        $cmb.Location = New-Object Drawing.Point(350, $y)
        $cmb.Size = New-Object Drawing.Size(300, 24)
        $cmb.DropDownStyle = 'DropDownList'
        $cmb.DisplayMember = 'Text'
        $cmb.ValueMember = 'Id'
        foreach ($c in $choices) { [void]$cmb.Items.Add($c) }
        $cmb.SelectedIndex = 0
        $dlg.Controls.Add($cmb)
        $combos.Add($cmb)

        $hint = New-Object Windows.Forms.Label
        $hint.Text = ''
        $hint.Location = New-Object Drawing.Point(658, ($y + 3))
        $hint.Size = New-Object Drawing.Size(330, 20)
        $hint.ForeColor = [Drawing.Color]::FromArgb(100, 100, 100)
        $dlg.Controls.Add($hint)
        $hints.Add($hint)
    }

    $lblNote = New-Object Windows.Forms.Label
    $lblNote.Text = '说明：弹药在 ammo.txt 定义（kind = bomb/torpedo/rocket/missile），这里选挂点弹药；不配则用原版。'
    $lblNote.Location = New-Object Drawing.Point(286, 538)
    $lblNote.Size = New-Object Drawing.Size(720, 20)
    $lblNote.ForeColor = [Drawing.Color]::FromArgb(120, 120, 120)
    $dlg.Controls.Add($lblNote)

    $btnSaveOne = New-Object Windows.Forms.Button
    $btnSaveOne.Text = '保存这架'
    $btnSaveOne.Location = New-Object Drawing.Point(286, 566)
    $btnSaveOne.Size = New-Object Drawing.Size(100, 32)
    $dlg.Controls.Add($btnSaveOne)

    $btnClear = New-Object Windows.Forms.Button
    $btnClear.Text = '清空挂载'
    $btnClear.Location = New-Object Drawing.Point(394, 566)
    $btnClear.Size = New-Object Drawing.Size(100, 32)
    $dlg.Controls.Add($btnClear)

    $btnCopyType = New-Object Windows.Forms.Button
    $btnCopyType.Text = '复制到同机种全部飞机'
    $btnCopyType.Location = New-Object Drawing.Point(502, 566)
    $btnCopyType.Size = New-Object Drawing.Size(170, 32)
    $dlg.Controls.Add($btnCopyType)

    $status = New-Object Windows.Forms.Label
    $status.Text = ''
    $status.Location = New-Object Drawing.Point(286, 606)
    $status.Size = New-Object Drawing.Size(700, 20)
    $status.ForeColor = [Drawing.Color]::FromArgb(30, 60, 120)
    $dlg.Controls.Add($status)

    $btnClose = New-Object Windows.Forms.Button
    $btnClose.Text = '关闭'
    $btnClose.Location = New-Object Drawing.Point(896, 566)
    $btnClose.Size = New-Object Drawing.Size(100, 32)
    $btnClose.DialogResult = 'Cancel'
    $dlg.Controls.Add($btnClose)
    $dlg.CancelButton = $btnClose

    $state = @{
        All         = $ids
        Current     = (New-Object System.Collections.Generic.List[string])
        List        = $lst
        Track       = $trk
        Combos      = $combos
        Hints       = $hints
        Title       = $title
        Summary     = $summary
        CountLabel  = $countLabel
        Search      = $txtSearch
        TypeFilter  = $cmbType
        Syncing     = $false
        BackupDone  = $false
        Status      = $status
        Dialog      = $dlg
    }
    $script:mountState = $state

    $doBackup = {
        if ($state.BackupDone) { return }
        $path = Join-Path $Dir 'loadouts.txt'
        if (Test-Path $path) {
            $stamp = [DateTime]::Now.ToString('yyyyMMdd_HHmmss')
            Copy-Item -LiteralPath $path -Destination "$path.bak_mount_$stamp" -Force
        }
        $state.BackupDone = $true
    }
    $state.Backup = $doBackup

    $lst.add_SelectedIndexChanged({ if ($script:mountState) { Update-LoadoutEditorView $script:mountState } })
    $trk.add_ValueChanged({
        $st = $script:mountState
        if ($null -eq $st -or $st.Syncing) { return }
        $v = $st.Track.Value
        if ($v -ge 0 -and $v -lt $st.Current.Count -and $st.List.SelectedIndex -ne $v) {
            $st.List.SelectedIndex = $v
        }
    })
    $txtSearch.add_TextChanged({ $st = $script:mountState; if ($null -ne $st -and -not $st.Syncing) { Refresh-LoadoutList $st } })
    $cmbType.add_SelectedIndexChanged({ $st = $script:mountState; if ($null -ne $st -and -not $st.Syncing) { Refresh-LoadoutList $st } })

    $btnSaveOne.add_Click({
        $st = $script:mountState
        if ($null -eq $st) { return }
        $i = $st.List.SelectedIndex
        if ($i -lt 0 -or $i -ge $st.Current.Count) { return }
        & $st.Backup
        $id = $st.Current[$i]
        $slots = @{}
        for ($k = 0; $k -lt 10; $k++) {
            $sel = $st.Combos[$k].SelectedIndex
            if ($sel -gt 0) { $slots[$k] = "$($st.Combos[$k].Items[$sel].Id)" }
        }
        $n = Save-LoadoutSlots $id $slots 10
        $st.Status.Text = "已保存飞机 $id：$n 个挂点（写进 loadouts.txt，进游戏 F5 生效）"
        Update-LoadoutEditorView $st
    })

    $btnClear.add_Click({
        $st = $script:mountState
        if ($null -eq $st) { return }
        $i = $st.List.SelectedIndex
        if ($i -lt 0 -or $i -ge $st.Current.Count) { return }
        & $st.Backup
        $id = $st.Current[$i]
        [void](Save-LoadoutSlots $id @{} 10)
        $st.Status.Text = "已清空飞机 $id 的挂载（继承 aircraft.txt 默认）"
        Update-LoadoutEditorView $st
    })

    $btnCopyType.add_Click({
        $st = $script:mountState
        if ($null -eq $st) { return }
        $i = $st.List.SelectedIndex
        if ($i -lt 0 -or $i -ge $st.Current.Count) { return }
        & $st.Backup
        $srcId = $st.Current[$i]
        $tk = Get-AirTypeKeyForUi $srcId
        if ($tk.Length -eq 0) {
            $st.Status.Text = '这架飞机没有机种信息，无法复制到同机种'
            return
        }
        $slots = @{}
        for ($k = 0; $k -lt 10; $k++) {
            $sel = $st.Combos[$k].SelectedIndex
            if ($sel -gt 0) { $slots[$k] = "$($st.Combos[$k].Items[$sel].Id)" }
        }
        $cnt = 0
        foreach ($id in $st.All) {
            if ($id -eq $srcId) { continue }
            if ((Get-AirTypeKeyForUi $id) -ne $tk) { continue }
            [void](Save-LoadoutSlots $id $slots 10)
            $cnt++
        }
        $st.Status.Text = "已把挂载复制到同机种（$tk）的另外 $cnt 架飞机"
        Update-LoadoutEditorView $st
    })

    $dlg.add_FormClosed({ $script:mountState = $null })

    Refresh-LoadoutList $state
    [void]$dlg.ShowDialog($form)
}

function Show-NewEntryDialog {
    $types = Get-TypeList
    if ($types.Count -eq 0) {
        [void][Windows.Forms.MessageBox]::Show('没有找到可用的配置表。', '新建条目')
        return
    }
    $dlg = New-Object Windows.Forms.Form
    $dlg.Text = '新建条目 — 选类型 → 填 ID → 自动准备字段'
    $dlg.Size = New-Object Drawing.Size(720, 640)
    $dlg.MinimumSize = New-Object Drawing.Size(600, 460)
    $dlg.StartPosition = 'CenterParent'
    $dlg.Font = New-Object Drawing.Font('Microsoft YaHei UI', 9)

    $lbl1 = New-Object Windows.Forms.Label
    $lbl1.Text = '类型'
    $lbl1.Location = New-Object Drawing.Point(14, 16)
    $lbl1.Size = New-Object Drawing.Size(70, 22)
    $dlg.Controls.Add($lbl1)

    $cmbType = New-Object Windows.Forms.ComboBox
    $cmbType.Location = New-Object Drawing.Point(90, 13)
    $cmbType.Size = New-Object Drawing.Size(520, 24)
    $cmbType.DropDownStyle = 'DropDownList'
    $cmbType.Anchor = 'Top,Left,Right'
    foreach ($tp in $types) { [void]$cmbType.Items.Add($tp.Text) }
    $cmbType.SelectedIndex = 0
    $dlg.Controls.Add($cmbType)

    $lbl2 = New-Object Windows.Forms.Label
    $lbl2.Text = '零件 ID'
    $lbl2.Location = New-Object Drawing.Point(14, 52)
    $lbl2.Size = New-Object Drawing.Size(70, 22)
    $dlg.Controls.Add($lbl2)

    $txtId = New-Object Windows.Forms.TextBox
    $txtId.Location = New-Object Drawing.Point(90, 49)
    $txtId.Size = New-Object Drawing.Size(200, 24)
    $dlg.Controls.Add($txtId)
    if ($grid.CurrentRow -ne $null -and -not $grid.CurrentRow.IsNewRow) {
        $txtId.Text = "$($grid.CurrentRow.Cells[0].Value)".Trim()
    }

    $btnCur = New-Object Windows.Forms.Button
    $btnCur.Text = '取当前行 ID'
    $btnCur.Location = New-Object Drawing.Point(300, 48)
    $btnCur.Size = New-Object Drawing.Size(110, 26)
    $dlg.Controls.Add($btnCur)
    $btnCur.add_Click({
        if ($grid.CurrentRow -ne $null -and -not $grid.CurrentRow.IsNewRow) {
            $txtId.Text = "$($grid.CurrentRow.Cells[0].Value)".Trim()
        }
    })

    $btnPrepare = New-Object Windows.Forms.Button
    $btnPrepare.Text = '准备字段'
    $btnPrepare.Location = New-Object Drawing.Point(420, 48)
    $btnPrepare.Size = New-Object Drawing.Size(110, 26)
    $dlg.Controls.Add($btnPrepare)

    $lbl3 = New-Object Windows.Forms.Label
    $lbl3.Text = '字段（只填等号后面；行首 # 的行不会写入 —— 也就是直接继承克隆源）'
    $lbl3.Location = New-Object Drawing.Point(14, 84)
    $lbl3.Size = New-Object Drawing.Size(660, 20)
    $lbl3.ForeColor = [Drawing.Color]::FromArgb(90, 90, 90)
    $dlg.Controls.Add($lbl3)

    $lblClone = New-Object Windows.Forms.Label
    $lblClone.Text = '克隆源 ID'
    $lblClone.Location = New-Object Drawing.Point(14, 114)
    $lblClone.Size = New-Object Drawing.Size(70, 22)
    $lblClone.ForeColor = [Drawing.Color]::FromArgb(30, 80, 140)
    $lblClone.Visible = $false
    $dlg.Controls.Add($lblClone)

    $txtClone = New-Object Windows.Forms.TextBox
    $txtClone.Location = New-Object Drawing.Point(90, 111)
    $txtClone.Size = New-Object Drawing.Size(110, 24)
    $txtClone.Visible = $false
    $dlg.Controls.Add($txtClone)

    $lblVisual = New-Object Windows.Forms.Label
    $lblVisual.Text = '外观模型 ID（可空 = 同克隆源）'
    $lblVisual.Location = New-Object Drawing.Point(214, 114)
    $lblVisual.Size = New-Object Drawing.Size(190, 22)
    $lblVisual.ForeColor = [Drawing.Color]::FromArgb(30, 80, 140)
    $lblVisual.Visible = $false
    $dlg.Controls.Add($lblVisual)

    $txtVisual = New-Object Windows.Forms.TextBox
    $txtVisual.Location = New-Object Drawing.Point(410, 111)
    $txtVisual.Size = New-Object Drawing.Size(110, 24)
    $txtVisual.Visible = $false
    $dlg.Controls.Add($txtVisual)

    $txtBody = New-Object Windows.Forms.TextBox
    $txtBody.Location = New-Object Drawing.Point(14, 142)
    $txtBody.Size = New-Object Drawing.Size(664, 364)
    $txtBody.Multiline = $true
    $txtBody.ScrollBars = 'Both'
    $txtBody.WordWrap = $false
    $txtBody.AcceptsReturn = $true
    $txtBody.Anchor = 'Top,Left,Right,Bottom'
    $txtBody.Font = New-Object Drawing.Font('Consolas', 9.5)
    $dlg.Controls.Add($txtBody)

    $lblNote = New-Object Windows.Forms.Label
    $lblNote.Text = '注释'
    $lblNote.Location = New-Object Drawing.Point(14, 520)
    $lblNote.Size = New-Object Drawing.Size(70, 22)
    $lblNote.Anchor = 'Left,Bottom'
    $dlg.Controls.Add($lblNote)

    $txtNote = New-Object Windows.Forms.TextBox
    $txtNote.Location = New-Object Drawing.Point(90, 517)
    $txtNote.Size = New-Object Drawing.Size(300, 24)
    $txtNote.Text = '手动新增'
    $txtNote.Anchor = 'Left,Bottom'
    $dlg.Controls.Add($txtNote)

    $lblCount = New-Object Windows.Forms.Label
    $lblCount.Text = ''
    $lblCount.Location = New-Object Drawing.Point(400, 520)
    $lblCount.Size = New-Object Drawing.Size(280, 20)
    $lblCount.ForeColor = [Drawing.Color]::FromArgb(30, 110, 60)
    $lblCount.Anchor = 'Right,Bottom'
    $dlg.Controls.Add($lblCount)

    $countFilled = {
        $n = 0
        foreach ($raw in ($txtBody.Text -split "`r?`n")) {
            $line = $raw
            $h = $line.IndexOf('#')
            if ($h -ge 0) { $line = $line.Substring(0, $h) }
            if ($line -match '^\s*([A-Za-z_][A-Za-z0-9_\.]*)\s*=\s*(.*)$') {
                if ($Matches[2].Trim().Length -gt 0) { $n++ }
            }
        }
        $lblCount.Text = "已填 $n 个字段"
    }

    $doPrepare = {
        $i = $cmbType.SelectedIndex
        if ($i -lt 0 -or $i -ge $types.Count) { return }
        $tp = $types[$i]
        # 飞机：对话框上直接有「克隆源 ID」「外观模型 ID」两个输入框
        $sec = "$($tp.Section)"
        $isAir = ($tp.Table -eq 'aircraft')
        $lblClone.Visible = $isAir
        $txtClone.Visible = $isAir
        $lblVisual.Visible = $isAir
        $txtVisual.Visible = $isAir
        if ($isAir) {
            $secKey = ''
            if ($sec -match '^TB\s') { $secKey = 'tb' }
            elseif ($sec -match '^DB\s') { $secKey = 'db' }
            elseif ($sec -match '^F\s') { $secKey = 'f' }
            elseif ($sec -match '^B\s') { $secKey = 'b' }
            elseif ($sec -match '^R\s') { $secKey = 'r' }
            $isNew = $sec.StartsWith([string][char]0xFF0B) -or ("$($txtId.Text)".Trim() -match '^\d+$')
            $clone = "$($txtClone.Text)".Trim()
            $visual = "$($txtVisual.Text)".Trim()
            if ($clone.Length -gt 0) {
                $txtBody.Text = Get-AirNewEntryTemplate $clone $visual $secKey
                if ($isNew -and "$($txtId.Text)".Trim() -match '^type\.') { $txtId.Text = '' }
                & $countFilled
                return
            }
            if ($isNew) {
                $txtBody.Text = '# 新建飞机要填上面的「克隆源 ID」：原版同型飞机的零件 ID（例：762）。' + "`r`n" + '# 外观模型可以留空（默认用克隆源的模型），然后点「准备字段」。' + "`r`n" + '# 想整类调数值（不带具体零件）就用 F / B / TB / DB / R 分节，ID 会自动填 type.f 这种。'
                & $countFilled
                return
            }
        }
        $txtBody.Text = Get-EntryTemplate $tp
        # 飞机是按机种整类调的，ID 直接用 type.f / type.b / …；别的表不动用户填的 ID
        $def = "$($tp.DefaultId)"
        if ($def.Length -gt 0) {
            $cur = $txtId.Text.Trim()
            if ($cur.Length -eq 0 -or $cur -match '^type\.[a-z]+$') { $txtId.Text = $def }
        }
        & $countFilled
    }
    $btnPrepare.add_Click($doPrepare)
    $cmbType.add_SelectedIndexChanged($doPrepare)
    $txtBody.add_TextChanged($countFilled)

    $btnOk = New-Object Windows.Forms.Button
    $btnOk.Text = '写入'
    $btnOk.Location = New-Object Drawing.Point(492, 550)
    $btnOk.Size = New-Object Drawing.Size(88, 32)
    $btnOk.DialogResult = 'OK'
    $btnOk.Anchor = 'Right,Bottom'
    $dlg.Controls.Add($btnOk)

    $btnCancel = New-Object Windows.Forms.Button
    $btnCancel.Text = '取消'
    $btnCancel.Location = New-Object Drawing.Point(590, 550)
    $btnCancel.Size = New-Object Drawing.Size(88, 32)
    $btnCancel.DialogResult = 'Cancel'
    $btnCancel.Anchor = 'Right,Bottom'
    $dlg.Controls.Add($btnCancel)
    $dlg.AcceptButton = $btnOk
    $dlg.CancelButton = $btnCancel

    $dlg.Shown.Add({ & $doPrepare })
    if ($dlg.ShowDialog($form) -ne 'OK') { return }

    $idx = $cmbType.SelectedIndex
    if ($idx -lt 0 -or $idx -ge $types.Count) { return }
    $type = $types[$idx]
    $id = $txtId.Text.Trim()
    if ($id.Length -eq 0) {
        [void][Windows.Forms.MessageBox]::Show('零件 ID 不能为空。', '新建条目')
        return
    }
    $pairs = New-Object System.Collections.Generic.List[object]
    foreach ($raw in ($txtBody.Text -split "`r?`n")) {
        $line = $raw
        $h = $line.IndexOf('#')
        if ($h -ge 0) { $line = $line.Substring(0, $h) }
        if ($line -match '^\s*([A-Za-z_][A-Za-z0-9_\.]*)\s*=\s*(.*)$') {
            $name = $Matches[1]
            $val = $Matches[2].Trim()
            if ($val.Length -eq 0) { continue }
            $pairs.Add([pscustomobject]@{ Name = $name; Value = $val })
        }
    }
    if ($pairs.Count -eq 0) {
        [void][Windows.Forms.MessageBox]::Show('一个值都没填（空值不会写入表）。', '新建条目')
        return
    }
    $note = $txtNote.Text.Trim()
    $r = Set-TableEntries $type.File $id $pairs $note
    Load-Table $type.File
    Show-PartRows $id
    $lblStatus.Text = "已写入 $id（$($type.TableLabel) / $($type.Section)）：新增 $($r.Added) 个字段，覆盖 $($r.Set) 个"
}
$btnIndex.add_Click({
    $idx = Join-Path $script:currentDir '_part_index.txt'
    if (-not (Test-Path $idx)) {
        [void][Windows.Forms.MessageBox]::Show("还没生成型号索引。`r`n在 navalsuite 目录运行 tools\part_index.ps1 或 deploy.ps1。", '型号索引')
        return
    }
    Start-Process notepad.exe -ArgumentList ('"' + $idx + '"')
})

$chkAllParts.add_Click({ $script:showAllParts = $chkAllParts.Checked; Refresh-Tree })
$btnAddRow.add_Click({ Show-NewEntryDialog })
$btnMount.add_Click({ Show-LoadoutEditor })
$btnSource.add_Click({ Show-SourceStats })
$btnCleanMod.add_Click({ Show-CleanModDialog })
$btnDelRow.add_Click({ Invoke-DeleteEntry })

$btnFillVanilla.add_Click({
    if ($grid.CurrentRow -eq $null) { return }
    $n = 0
    foreach ($row in $grid.SelectedRows) {
        if ($row.IsNewRow) { continue }
        $vid = "$($row.Cells[0].Value)".Trim()
        $fld = "$($row.Cells[1].Value)".Trim()
        $def = Get-Vanilla $vid $fld
        if ($def.Length -gt 0) { $row.Cells[3].Value = $def; $n++ }
    }
    if ($n -eq 0) {
        $row = $grid.CurrentRow
        if (-not $row.IsNewRow) {
            $def = Get-Vanilla ("$($row.Cells[0].Value)".Trim()) ("$($row.Cells[1].Value)".Trim())
            if ($def.Length -gt 0) { $row.Cells[3].Value = $def; $n = 1 }
        }
    }
    if ($n -gt 0) {
        $script:dirty = $true
        Update-Status
        Show-Detail "已把 $n 行填成原版数值（点保存后才会写进配置文件；写进表里的值就成了覆盖）。"
    } else {
        Show-Detail "这些行没有原版数值。`r`n`r`n可能原因：`r`n- 该零件不是原版零件（mod 零件没有原版值）；`r`n- 插件还没导出 _part_defaults.txt（进游戏按 F3 导出一次）；`r`n- 这个字段本身没有原版概念（例如 minRange / tubeReloadTime 是插件新增的）。"
    }
})

function Show-AutoFillResult($r, [string]$when) {
    $msg = "$when：处理零件 $($r.Ids) 个，写入 $($r.Rows) 行"
    if ($r.Tables.Count -gt 0) { $msg += "（$($r.Tables -join ', ')）" }
    $msg += "`r`n已补齐零件记录：$($r.Done) 个（_autofill.txt）"
    if ($r.Rows -eq 0) {
        $msg += "`r`n`r`n没有可补的新数据。可能原因：`r`n- 所有零件上次都补过了（点「重做全部」可重来）；`r`n- 百科数据还没生成（双击 <游戏目录>\生成百科数据.cmd）；`r`n- 这些零件的字段已经全部在表里了。"
    }
    [void][Windows.Forms.MessageBox]::Show($msg, 'Naval Suite')
}

$btnAutoFill.add_Click({
    $r = Invoke-AutoFill $false $false
    Show-AutoFillResult $r '自动补齐'
    if ($r.Rows -gt 0) {
        if ($script:currentFile) { Load-Table $script:currentFile }
        Refresh-Tree
    }
})

$btnAutoFillAll.add_Click({
    $r0 = [Windows.Forms.MessageBox]::Show('清掉"已补齐"记录，并重新把所有零件的百科数值补进表里？`r`n`r`n注意：只补"表里还没有的字段"，已有的值不会被覆盖。', '重做全部', 'YesNo', 'Question')
    if ($r0 -ne 'Yes') { return }
    $r = Invoke-AutoFill $true $false
    Show-AutoFillResult $r '重做全部'
    if ($script:currentFile) { Load-Table $script:currentFile }
    Refresh-Tree
})

$btnFolder.add_Click({ Start-Process explorer.exe -ArgumentList ('"' + $script:currentDir + '"') })

$grid.add_CellValueChanged({ $script:dirty = $true; Update-Status })
$grid.add_CurrentCellDirtyStateChanged({ if ($grid.IsCurrentCellDirty) { $grid.CommitEdit('Commit') } })

$form.add_KeyDown({
    if ($_.Control -and $_.KeyCode -eq 'S') { Save-Table; $_.SuppressKeyPress = $true }
    elseif ($_.KeyCode -eq 'F5') { $btnReload.PerformClick(); $_.SuppressKeyPress = $true }
    elseif ($_.Control -and $_.KeyCode -eq 'F') { $txtFind.Focus(); $_.SuppressKeyPress = $true }
})

$form.add_FormClosing({
    if ($script:dirty) {
        $r = [Windows.Forms.MessageBox]::Show('有未保存的修改，确定关闭？', 'Naval Suite', 'YesNo', 'Warning')
        if ($r -ne 'Yes') { $_.Cancel = $true }
    }
})

# ---------------- 启动 ----------------
Load-Catalogs

if ($TestSave) {
    # 回归测试：在临时副本上"按零件视图改一个值再保存"，确认不会连带删掉别的零件的行
    $tmp = Join-Path ([IO.Path]::GetTempPath()) ('ns_ts_' + [guid]::NewGuid().ToString('N').Substring(0, 8))
    New-Item -ItemType Directory -Path $tmp -Force | Out-Null
    foreach ($f in (Get-ChildItem -Path $Dir -Filter '*.txt' -File)) { Copy-Item $f.FullName $tmp -Force }
    $script:currentDir = $tmp
    try {
        Load-Catalogs
        $weapons = Join-Path $tmp 'weapons.txt'
        Load-Table $weapons
        $before = [ordered]@{}
        foreach ($dr in $script:dataRows) { $before[$dr.Id] = $dr.Value }
        "临时副本: $tmp"
        "保存前数据行: $($before.Count)"

        $pickId = $null
        foreach ($k in $before.Keys) { if ($k -match '^\d+\.') { $pickId = ($k -split '\.')[0]; break } }
        if (-not $pickId) { "表里没有可测的行"; exit 1 }
        Show-PartRows $pickId
        "  零件 $pickId 的视图行数: $($grid.Rows.Count)"
        $filled = $false
        foreach ($row in $grid.Rows) {
            if ($row.IsNewRow) { continue }
            if ("$($row.Cells[0].Value)" -eq $pickId -and "$($row.Cells[3].Value)".Length -eq 0 -and "$($row.Cells[1].Value)".Length -gt 0) {
                $row.Cells[3].Value = '1'
                $filled = $true
                break
            }
        }
        "  在空行填了值: $filled"
        if (-not $filled) { "零件 $pickId 没有空字段可填（不影响判据，继续）" }
        Save-Table

        Load-Table $weapons
        $after = @{}
        foreach ($dr in $script:dataRows) { $after[$dr.Id] = $dr.Value }
        "保存后数据行: $($after.Count)"
        $lost = @($before.Keys | Where-Object { -not $after.ContainsKey($_) })
        "丢失的行: $($lost.Count)"
        foreach ($k in $lost) { "  LOST $k = $($before[$k])" }
        $kept = $before.Count - $lost.Count
        "保留: $kept / $($before.Count)"
    } finally {
        Remove-Item -Path $tmp -Recurse -Force -ErrorAction SilentlyContinue
    }
    if ($lost.Count -gt 0) { exit 1 }
    "OK: 保存不会再弄丢别的零件"
    exit 0
}

if ($TestEntry) {
    # 回归测试：新建条目的三段（类型清单 / 字段模板 / 按 ID 写表）在临时副本上跑一遍
    $tmp = Join-Path ([IO.Path]::GetTempPath()) ('ns_ne_' + [guid]::NewGuid().ToString('N').Substring(0, 8))
    New-Item -ItemType Directory -Path $tmp -Force | Out-Null
    foreach ($f in (Get-ChildItem -Path $Dir -Filter '*.txt' -File)) { Copy-Item $f.FullName $tmp -Force }
    $script:currentDir = $tmp
    # 关键：Get-TypeList / Set-TableEntries 都按 $Dir 拼路径，不把 $Dir 指到临时目录就会写进真实配置表
    $Dir = $tmp
    $ok = $false
    try {
        Load-Catalogs
        Load-Table (Join-Path $tmp 'weapons.txt')
        $types = Get-TypeList
        "类型数: $($types.Count)"
        foreach ($tp in $types) { "  $($tp.Text)" }
        $type = $null
        foreach ($tp in $types) { if ($tp.Section -match '导弹发射架') { $type = $tp; break } }
        if ($type -eq $null) { $type = $types[0] }
        "选中类型: $($type.Text)  文件=$([IO.Path]::GetFileName($type.File))"
        $tpl = Get-EntryTemplate $type
        $tplLines = @($tpl -split "`r?`n")
        "模板行数: $($tplLines.Count)   首行: $($tplLines[0])"
        $pairs = New-Object System.Collections.Generic.List[object]
        $n = 0
        foreach ($raw in $tplLines) {
            $line = $raw
            $h = $line.IndexOf('#')
            if ($h -ge 0) { $line = $line.Substring(0, $h) }
            if ($line -match '^\s*([A-Za-z_][A-Za-z0-9_\.]*)\s*=') {
                $n++
                if ($n -le 3) { $pairs.Add([pscustomobject]@{ Name = $Matches[1]; Value = "$n" }) }
            }
        }
        "准备字段数: $($pairs.Count)"
        $before = @{}
        foreach ($dr in $script:dataRows) { $before[$dr.Id] = $dr.Value }
        "写前数据行: $($before.Count)"
        $r1 = Set-TableEntries $type.File '990001' $pairs '自测'
        "第一次写入: 新增 $($r1.Added) 覆盖 $($r1.Set)"
        $r2 = Set-TableEntries $type.File '990001' $pairs '自测'
        "第二次写入: 新增 $($r2.Added) 覆盖 $($r2.Set)"
        Load-Table $type.File
        $after = @{}
        foreach ($dr in $script:dataRows) { $after[$dr.Id] = $dr.Value }
        "写后数据行: $($after.Count)"
        $lost = @($before.Keys | Where-Object { -not $after.ContainsKey($_) })
        "丢失的行: $($lost.Count)"
        $got = 0
        foreach ($k in $after.Keys) { if ($k -like '990001.*') { $got++ } }
        "新条目的键数: $got"
        $ok = ($r1.Added -eq $pairs.Count) -and ($r2.Added -eq 0) -and ($r2.Set -eq $pairs.Count) -and ($lost.Count -eq 0) -and ($got -eq $pairs.Count)

        # 飞机：五类机种 + 「＋按 ID 新建飞机」= 6 条类型；每类只列这类能改的字段
        $air = $null
        foreach ($tp in $types) { if ($tp.Section -eq 'F 战斗机') { $air = $tp; break } }
        $airNew = $null
        foreach ($tp in $types) { if ($tp.Table -eq 'aircraft' -and "$($tp.Section)".StartsWith([string][char]0xFF0B)) { $airNew = $tp; break } }
        if ($null -eq $air -or $null -eq $airNew) {
            "飞机类型: 没找到「F 战斗机」或「＋按 ID 新建飞机」"
            $ok = $false
        } else {
            $airTypes = @($types | Where-Object { $_.Table -eq 'aircraft' })
            $airTpl = @((Get-EntryTemplate $air) -split "`r?`n")
            $airText2 = $airTpl -join "`n"
            "飞机类型数: $($airTypes.Count)  默认 ID: $($air.DefaultId)  模板行数: $($airTpl.Count)"
            "  飞机类型: $(($airTypes | ForEach-Object { $_.Section }) -join ' / ')"
            $hasStrafe = $airText2.Contains('strafeRange')
            $hasBomb = $airText2.Contains('bombName')
            "  F 模板含扫射字段: $hasStrafe   含炸弹字段(应为 False): $hasBomb"
            $airPairs = New-Object System.Collections.Generic.List[object]
            $m = [regex]::Match($airTpl[0], '^\s*([A-Za-z_][A-Za-z0-9_\.]*)\s*=')
            if ($m.Success) { $airPairs.Add([pscustomobject]@{ Name = $m.Groups[1].Value; Value = '150' }) }
            $ra = Set-TableEntries $air.File $air.DefaultId $airPairs '自测'
            "飞机写入: 新增 $($ra.Added) 覆盖 $($ra.Set)"
            $airText = [IO.File]::ReadAllText($air.File, [Text.Encoding]::UTF8)
            $hasKey = $airText.Contains("type.f.$($m.Groups[1].Value) = 150")
            "飞机键 type.f.$($m.Groups[1].Value) 写入正确: $hasKey"

            # 新建飞机：先问克隆源/模型 → 用克隆源的原版值填模板
            $srcId = ''
            if ($script:partDefaults) {
                foreach ($k in $script:partDefaults.Keys) { if ($k -match '^(\d+)\.aircraftType$') { $srcId = $Matches[1]; break } }
            }
            $newOk = $true
            if ($srcId.Length -eq 0) {
                "  新建飞机模板: 跳过（_part_defaults.txt 还没有 aircraftType，进游戏按 F3 导出后再测）"
            } else {
                $newTpl = @((Get-AirNewEntryTemplate $srcId $srcId) -split "`r?`n")
                $newText = $newTpl -join "`n"
                $newOk = $newText.Contains("cloneFrom = $srcId") -and $newText.Contains('aircraftType = ') -and ($newTpl.Count -ge 12)
                "  新建飞机模板: 克隆源=$srcId  行数=$($newTpl.Count)  首行=$($newTpl[0])"
                "  cloneFrom / aircraftType 齐全: $newOk"
            }
            if (-not ($airTypes.Count -eq 6 -and $air.DefaultId -eq 'type.f' -and $hasStrafe -and (-not $hasBomb) -and $hasKey -and $ra.Added -eq 1 -and $newOk)) { $ok = $false }
        }

        if ($ok) { "OK: 新建条目按 ID 写入、重复写只覆盖、别的零件没被动；飞机五类 + 按 ID 新建飞机模板正常" } else { "FAIL: 写入不符合预期" }
    } finally {
        Remove-Item -Path $tmp -Recurse -Force -ErrorAction SilentlyContinue
    }
    if (-not $ok) { exit 1 }
    exit 0
}

if ($TestDelete) {
    # 回归测试：删除条目只删目标 ID 的行，别的零件不受影响，并且留了 .bak
    $tmp = Join-Path ([IO.Path]::GetTempPath()) ('ns_td_' + [guid]::NewGuid().ToString('N').Substring(0, 8))
    New-Item -ItemType Directory -Path $tmp -Force | Out-Null
    foreach ($f in (Get-ChildItem -Path $Dir -Filter '*.txt' -File)) { Copy-Item $f.FullName $tmp -Force }
    $script:currentDir = $tmp
    try {
        Load-Catalogs
        $weapons = Join-Path $tmp 'weapons.txt'
        Load-Table $weapons
        $before = @{}
        foreach ($dr in $script:dataRows) { $before[$dr.Id] = $dr.Value }
        $ids = @($before.Keys | Where-Object { $_ -match '^\d+\.' } | ForEach-Object { ($_ -split '\.')[0] } | Select-Object -Unique)
        "临时副本: $tmp"
        "保存前数据行: $($before.Count)  零件数: $($ids.Count)"
        if ($ids.Count -lt 2) { "表里零件不够，没法测"; exit 1 }
        $victim = $ids[1]
        $victimRows = @($before.Keys | Where-Object { $_.StartsWith($victim + '.') })
        "删除目标: $victim（$($victimRows.Count) 条）"
        $n = Remove-TableEntries $weapons $victim
        "函数返回删除条数: $n  (期望 $($victimRows.Count))"
        $bakOk = Test-Path ($weapons + '.bak')
        "备份 .bak: $bakOk"
        Load-Table $weapons
        $after = @{}
        foreach ($dr in $script:dataRows) { $after[$dr.Id] = $dr.Value }
        "删除后数据行: $($after.Count)  期望 $($before.Count - $victimRows.Count)"
        $leftVictim = @($after.Keys | Where-Object { $_.StartsWith($victim + '.') })
        "残留目标行: $($leftVictim.Count)"
        $lost = @($before.Keys | Where-Object { -not $_.StartsWith($victim + '.') -and -not $after.ContainsKey($_) })
        "误删其它行: $($lost.Count)"
    } finally {
        Remove-Item -Path $tmp -Recurse -Force -ErrorAction SilentlyContinue
    }
    if ($n -ne $victimRows.Count -or $leftVictim.Count -gt 0 -or -not $bakOk -or $lost.Count -gt 0) { "FAIL: 删除条目行为不符合预期"; exit 1 }
    "OK: 删除条目只删目标零件，且留了 .bak"
    exit 0
}

if ($Probe) {
    # 不开窗，直接调界面用的同一批函数，把树与表格内容 dump 出来
    $order = @()
    foreach ($c in $grid.Columns) { $order += "$($c.DisplayIndex)=$($c.HeaderText)" }
    "列显示顺序: " + (($order | Sort-Object { [int]($_.Split('=')[0]) }) -join ' | ')
    Refresh-Tree
    $root = $tree.Nodes[0]
    "表节点: $($root.Nodes.Count)"
    $weaponsNode = $null
    foreach ($tn in $root.Nodes) {
        Load-Table $tn.Tag.Path
        if (Test-PartsTable $tn.Tag.Path) { Build-PartNodes $tn $tn.Tag.Path }
        $partCount = 0
        foreach ($cn in $tn.Nodes) { $partCount += $cn.Nodes.Count }
        "  $($tn.Text): 表内 $($script:dataRows.Count) 行, 类别 $($tn.Nodes.Count) 个, 零件 $partCount 个"
        if ($tn.Tag.Path -like '*weapons.txt') { $weaponsNode = $tn }
    }
    if ($weaponsNode) {
        Load-Table $weaponsNode.Tag.Path
        "选中 weapons: 类别 $($weaponsNode.Nodes.Count) 个"
        foreach ($cn in $weaponsNode.Nodes) { "  $($cn.Text)" }
        $pick = $null
        foreach ($cn in $weaponsNode.Nodes) {
            foreach ($n in $cn.Nodes) { if ($n.Text.StartsWith('●')) { $pick = $n; break } }
            if ($pick) { break }
        }
        if ($pick) {
            "选中零件: $($pick.Text)"
            Show-PartRows $pick.Tag.Id
            "  → 表格行数: $($grid.Rows.Count)"
            $i = 0
            foreach ($row in $grid.Rows) {
                if ($i -ge 12) { break }
                "    [$($row.Cells[0].Value)] $($row.Cells[6].Value) / $($row.Cells[1].Value)  原版=$($row.Cells[2].Value)  值=$($row.Cells[3].Value)  | $($row.Cells[4].Value)"
                $i++
            }
        }
    }
    $airNode = $null
    foreach ($tn in $root.Nodes) { if ("$($tn.Tag.Path)" -like '*aircraft.txt') { $airNode = $tn } }
    if ($airNode) {
        Load-Table $airNode.Tag.Path
        Build-PartNodes $airNode $airNode.Tag.Path
        "飞机表: 类别 $($airNode.Nodes.Count) 个"
        foreach ($cn in $airNode.Nodes) { "  $($cn.Text)" }
        $apick = $null
        foreach ($cn in $airNode.Nodes) {
            foreach ($n in $cn.Nodes) { if ($n.Text.StartsWith([string][char]0x25CF)) { $apick = $n; break } }
            if ($apick) { break }
        }
        if ($apick) {
            "选中飞机零件: $($apick.Text)"
            Show-PartRows $apick.Tag.Id
            "  → 表格行数: $($grid.Rows.Count)"
            $k = 0
            foreach ($row in $grid.Rows) {
                if ($k -ge 10) { break }
                "    [$($row.Cells[0].Value)] $($row.Cells[6].Value) / $($row.Cells[1].Value)  原版=$($row.Cells[2].Value)  值=$($row.Cells[3].Value)"
                $k++
            }
        }
    }
    exit 0
}

if ($AutoFill) {
    $script:currentDir = $Dir
    Ensure-Pipeline
    $r = Invoke-AutoFill $false $false
    "自动补齐: 处理零件 $($r.Ids) 个, 写入 $($r.Rows) 行, 已记录 $($r.Done) 个"
    if ($r.Tables.Count -gt 0) { "  表: " + ($r.Tables -join ', ') }
    "  原版数值: $($script:partDefaults.Count) 项" + $(if ($script:partDefaults.Count -eq 0) { '  (还没导出：进游戏按 F3)' } else { '' })
    exit 0
}

# 打开时先把缺失的网页数据生成出来，再按需自动补齐
Ensure-Pipeline

# 自动化测试：打开挂载编辑器 1.5 秒后自动关闭（不需要人工点）
if ($MountTest) {
    $t = New-Object Windows.Forms.Timer
    $t.Interval = 1500
    $t.add_Tick({
        if ($script:mountState) {
            $st = $script:mountState
            [Console]::WriteLine("[MountTest] 飞机 $($st.Current.Count) 架；列表 $($st.List.Items.Count) 行；标题=$($st.Title.Text)；挂载=$($st.Summary.Text)；挂点下拉项=$($st.Combos[0].Items.Count)；当前选中=$($st.List.SelectedIndex)")
            [Console]::WriteLine("[MountTest] 布局 client=$($st.Dialog.ClientSize) list=$($st.List.Bounds) track=$($st.Track.Bounds) 自动缩放=$($st.Dialog.AutoScaleFactor)")
            try {
                $bounds = $st.Dialog.Bounds
                $bmp = New-Object Drawing.Bitmap($bounds.Width, $bounds.Height)
                $g = [Drawing.Graphics]::FromImage($bmp)
                $g.CopyFromScreen($bounds.Location, [Drawing.Point]::Empty, $bounds.Size)
                $g.Dispose()
                $png = Join-Path $env:TEMP 'navalsuite_mount_ui.png'
                $bmp.Save($png, [Drawing.Imaging.ImageFormat]::Png)
                $bmp.Dispose()
                [Console]::WriteLine("[MountTest] 截图=$png")
            } catch {
                [Console]::WriteLine("[MountTest] 截图失败: $($_.Exception.Message)")
            }
            try { $st.Dialog.Close() } catch { }
        }
    })
    $t.Start()
    Show-LoadoutEditor
    $t.Stop()
    '[MountTest] 挂载编辑器已打开并自动关闭，无异常'
    exit 0
}

if ($chkAutoFill.Checked) {
    try {
        $af = Invoke-AutoFill $false $false
        if ($af.Rows -gt 0) { "自动补齐: 写入 $($af.Rows) 行" }
    } catch {
        "自动补齐失败: $($_.Exception.Message)"
    }
}

Refresh-Tree
[void]$form.ShowDialog()
