$ErrorActionPreference = 'Stop'
function Replace-Once([string]$src, [string]$old, [string]$new, [string]$tag) {
    $old = $old.Replace([string][char]13 + [string][char]10, [string][char]10)
    $new = $new.Replace([string][char]13 + [string][char]10, [string][char]10)
    $n = ([regex]::Matches($src, [regex]::Escape($old))).Count
    if ($n -ne 1) { throw ("锚点命中 {0} 次（应为 1）：{1}" -f $n, $tag) }
    Write-Host ("ok: " + $tag)
    return $src.Replace($old, $new)
}

$root = '<开发工作区>'

# ---------- 1) SupplyAura：供应舰光环回补弹药量 ----------
$f1 = Join-Path $root 'navalsuite\Modules\AirPlus\SupplyAura.cs'
$t1 = [IO.File]::ReadAllText($f1)
$old1 = @'
            if (missileAdded > 0)
            {
'@
$new1 = @'
            // 舰炮 / 防空炮 / 近防炮 / 鱼雷的弹药量（原版没有弹药字段，见 Modules\Weapons\AmmoMagazine.cs）
            int gunAdded = 0;
            try
            {
                gunAdded = NavalSuite.Modules.Weapons.AmmoMagazine.RefillShip(ship, AmmoFraction);
            }
            catch (Exception e2)
            {
                Suite.Log.LogWarning("[补给] 回补弹药量失败（已忽略）: " + e2.Message);
            }

            if (missileAdded > 0)
            {
'@
$t1 = Replace-Once $t1 $old1 $new1 'SupplyAura-insert'

$old2 = @'
            if (missileAdded > 0 || dcAdded > 0)
            {
                Suite.Log.LogInfo("[补给] " + ship.name + " 备弹恢复：导弹管 " + missileAdded + " 个、深弹 " + dcAdded + " 个");
            }
'@
$new2 = @'
            if (missileAdded > 0 || dcAdded > 0 || gunAdded > 0)
            {
                Suite.Log.LogInfo("[补给] " + ship.name + " 备弹恢复：导弹管 " + missileAdded + " 个、深弹 " + dcAdded + " 个、火炮/鱼雷 " + gunAdded + " 门");
            }
'@
$t1 = Replace-Once $t1 $old2 $new2 'SupplyAura-log'
[IO.File]::WriteAllText($f1, $t1, (New-Object System.Text.UTF8Encoding($true)))
Write-Host ("written: " + $f1)

# ---------- 2) Suite.cs：初始化 + 热重载 ----------
$f2 = Join-Path $root 'navalsuite\Core\Suite.cs'
$t2 = [IO.File]::ReadAllText($f2)
$old3 = @'
            NavalSuite.Modules.AirPlus.SupplyAura.Init();
'@
$new3 = @'
            NavalSuite.Modules.AirPlus.SupplyAura.Init();
            try { NavalSuite.Modules.Weapons.AmmoMagazine.Init(); }
            catch (Exception ex) { Log.LogWarning("[NavalSuite] AmmoMagazine.Init 失败: " + ex.Message); }
'@
$t2 = Replace-Once $t2 $old3 $new3 'Suite-init'

$old4 = @'
            Log.LogInfo("[NavalSuite] 配置已重载（" + DateTime.Now.ToString("HH:mm:ss") + "）");
'@
$new4 = @'
            try { NavalSuite.Modules.Weapons.AmmoMagazine.OnReload(); }
            catch (Exception ex) { Log.LogError("[NavalSuite] AmmoMagazine.OnReload 失败: " + ex); }
            Log.LogInfo("[NavalSuite] 配置已重载（" + DateTime.Now.ToString("HH:mm:ss") + "）");
'@
$t2 = Replace-Once $t2 $old4 $new4 'Suite-reload'
[IO.File]::WriteAllText($f2, $t2, (New-Object System.Text.UTF8Encoding($true)))
Write-Host ("written: " + $f2)

# ---------- 3) Tables.cs：World 表头文档 ----------
$f3 = Join-Path $root 'navalsuite\Core\Tables.cs'
$t3 = [IO.File]::ReadAllText($f3)
$old5 = '#   global.explosionRangeMul'
$idx = $t3.IndexOf($old5)
if ($idx -lt 0) { throw '找不到 World 表头 explosionRangeMul 行' }
$lineStart = $t3.LastIndexOf([string][char]10, $idx) + 1
$insert = '#   global.ammoMagazineEnabled    弹药量：1=舰炮/防空炮/近防炮/鱼雷有备弹，打空不能开火（只有供应舰能补）；0=原版无限弹药' + [string][char]10
$t3 = $t3.Insert($lineStart, $insert)
Write-Host 'ok: Tables-doc'
[IO.File]::WriteAllText($f3, $t3, (New-Object System.Text.UTF8Encoding($true)))
Write-Host ("written: " + $f3)
