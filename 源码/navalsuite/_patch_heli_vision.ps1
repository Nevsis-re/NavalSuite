$ErrorActionPreference = 'Stop'
$f = '<开发工作区>\navalsuite\Modules\Radar\RadarModule.cs'
$text = [IO.File]::ReadAllText($f)

function Replace-Once([string]$src, [string]$old, [string]$new, [string]$tag) {
    $old = $old.Replace([string][char]13 + [string][char]10, [string][char]10)
    $new = $new.Replace([string][char]13 + [string][char]10, [string][char]10)
    $n = ([regex]::Matches($src, [regex]::Escape($old))).Count
    if ($n -ne 1) { throw ("锚点命中 {0} 次（应为 1）：{1}" -f $n, $tag) }
    Write-Host ("ok: " + $tag)
    return $src.Replace($old, $new)
}

# 1) 字段
$oldField = @'
        // 机种视野：飞机也能像雷达一样给所在舰船提供视野（米）
        private static readonly Dictionary<string, float> _sqVision = new Dictionary<string, float>(System.StringComparer.OrdinalIgnoreCase);
'@
$newField = @'
        // 机种视野：飞机也能像雷达一样给所在舰船提供视野（米）
        private static readonly Dictionary<string, float> _sqVision = new Dictionary<string, float>(System.StringComparer.OrdinalIgnoreCase);
        // 直升机视野：同一机种里的直升机（预警/反潜直升机）看得更远，key 同上
        private static readonly Dictionary<string, float> _sqVisionHeli = new Dictionary<string, float>(System.StringComparer.OrdinalIgnoreCase);
        // 直升机零件 ID 集合（global.heliAircraftIds）+ 名称兜底判定的缓存
        private static readonly HashSet<string> _heliIds = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, bool> _heliMemo = new Dictionary<string, bool>(System.StringComparer.OrdinalIgnoreCase);
'@
$text = Replace-Once $text $oldField $newField '字段'

# 2) SeedDefaults
$oldSeed = @'
            Cfg.SetDefault("squadron", "Reconnaissance.visionMeters", "20000",
                "侦察机给所在舰船提供的视野（米，0=不提供；超过 global.aircraftVisionCapMeters 会收口）");
'@
$newSeed = @'
            Cfg.SetDefault("squadron", "Reconnaissance.visionMeters", "32000",
                "侦察机（非直升机）给所在舰船提供的视野（米，0=不提供；超过 global.aircraftVisionCapMeters 会收口）");
            Cfg.SetDefault("squadron", "Reconnaissance.heliVisionMeters", "185000",
                "侦察直升机（名称含「直升」，或 ID 在 global.heliAircraftIds 里）给所在舰船提供的视野（米，0=用普通侦察机视野）");
            Cfg.SetDefault("global", "heliAircraftIds", "217,690,692,879,1005,1323",
                "直升机零件 ID（逗号分隔）：判断「直升机侦察视野」用，名称里带「直升」的也会自动算");
'@
$text = Replace-Once $text $oldSeed $newSeed 'SeedDefaults'

# 3) Read() 清理
$oldClear = @'
            _sqVision.Clear();
            AircraftVisionCap = 20000f;
'@
$newClear = @'
            _sqVision.Clear();
            _sqVisionHeli.Clear();
            _heliIds.Clear();
            _heliMemo.Clear();
            AircraftVisionCap = 20000f;
'@
$text = Replace-Once $text $oldClear $newClear 'Read-Clear'

# 4) global.heliAircraftIds 解析
$oldCap = @'
                // 飞机视野上限
                if (e.Id.Equals("global", System.StringComparison.OrdinalIgnoreCase) &&
                    e.Prop.Equals("aircraftVisionCapMeters", System.StringComparison.OrdinalIgnoreCase))
'@
$newCap = @'
                // 直升机零件 ID 集合
                if (e.Id.Equals("global", System.StringComparison.OrdinalIgnoreCase) &&
                    e.Prop.Equals("heliAircraftIds", System.StringComparison.OrdinalIgnoreCase))
                {
                    _heliIds.Clear();
                    string rawIds = e.Value;
                    if (!string.IsNullOrEmpty(rawIds))
                    {
                        string[] parts = rawIds.Split(new char[] { ',', ';', ' ', '\t' }, System.StringSplitOptions.RemoveEmptyEntries);
                        for (int p = 0; p < parts.Length; p++)
                        {
                            _heliIds.Add(parts[p].Trim());
                        }
                    }
                    continue;
                }

                // 飞机视野上限
                if (e.Id.Equals("global", System.StringComparison.OrdinalIgnoreCase) &&
                    e.Prop.Equals("aircraftVisionCapMeters", System.StringComparison.OrdinalIgnoreCase))
'@
$text = Replace-Once $text $oldCap $newCap 'heliAircraftIds'

# 5) 机种键分派
$oldDisp = @'
            else if (key.Equals("visionMeters", System.StringComparison.OrdinalIgnoreCase) ||
                     key.Equals("vision", System.StringComparison.OrdinalIgnoreCase)) _sqVision[type] = v;
'@
$newDisp = @'
            else if (key.Equals("heliVisionMeters", System.StringComparison.OrdinalIgnoreCase) ||
                     key.Equals("heliVision", System.StringComparison.OrdinalIgnoreCase)) _sqVisionHeli[type] = v;
            else if (key.Equals("visionMeters", System.StringComparison.OrdinalIgnoreCase) ||
                     key.Equals("vision", System.StringComparison.OrdinalIgnoreCase)) _sqVision[type] = v;
'@
$text = Replace-Once $text $oldDisp $newDisp '机种键分派'

$oldWarn = '（可用 visionMeters / attackRadiusMeters / attackRadiusMul）'
$newWarn = '（可用 visionMeters / heliVisionMeters / attackRadiusMeters / attackRadiusMul）'
$text = Replace-Once $text $oldWarn $newWarn '未知键提示'

# 6) SquadronVision + 直升机判定
$oldSv = @'
        public static float SquadronVision(Squadron sq)
        {
            if (sq == null || _sqVision.Count == 0) return 0f;
            string key = sq.squadronType.ToString();
            float v;
            if (!_sqVision.TryGetValue(key, out v) || v <= 0f) return 0f;
            if (AircraftVisionCap > 0f && v > AircraftVisionCap) v = AircraftVisionCap;
            return v;
        }
'@
$newSv = @'
        public static float SquadronVision(Squadron sq)
        {
            if (sq == null) return 0f;
            string key = sq.squadronType.ToString();
            if (string.IsNullOrEmpty(key)) return 0f;

            // 直升机侦察机（预警/反潜直升机）用单独一套更大的视野
            float v;
            if (_sqVisionHeli.Count > 0 && _sqVisionHeli.TryGetValue(key, out v) && v > 0f && HasHelicopter(sq))
            {
                if (AircraftVisionCap > 0f && v > AircraftVisionCap) v = AircraftVisionCap;
                return v;
            }

            if (_sqVision.Count == 0) return 0f;
            if (!_sqVision.TryGetValue(key, out v) || v <= 0f) return 0f;
            if (AircraftVisionCap > 0f && v > AircraftVisionCap) v = AircraftVisionCap;
            return v;
        }

        /// <summary>这个中队里有没有直升机（先按 ID 集合，再按名称/翻译兜底）。</summary>
        public static bool HasHelicopter(Squadron sq)
        {
            if (sq == null) return false;
            List<Aircraft_Rts> list = sq.planeList;
            if (list == null || list.Count == 0) return false;
            for (int i = 0; i < list.Count; i++)
            {
                Aircraft_Rts ac = list[i];
                if (ac == null) continue;
                if (IsHelicopterId(ac.gameObject.name)) return true;
            }
            return false;
        }

        /// <summary>按零件 ID（GameObject 名）判断是不是直升机。</summary>
        public static bool IsHelicopterId(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            bool cached;
            if (_heliMemo.TryGetValue(id, out cached)) return cached;

            bool result = _heliIds.Contains(id);
            if (!result) result = LooksLikeHelicopter(TranslatedName(id));
            _heliMemo[id] = result;
            return result;
        }

        private static bool LooksLikeHelicopter(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            if (name.IndexOf("\u76f4\u5347", System.StringComparison.Ordinal) >= 0) return true;   // 直升
            if (name.IndexOf("helicopter", System.StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        /// <summary>取零件本地化名（取不到返回空串）。</summary>
        private static string TranslatedName(string id)
        {
            try
            {
                if (TranslationEngine.Instance == null) return "";
                string s = TranslationEngine.Instance.Trans["n" + id];
                return s ?? "";
            }
            catch
            {
                return "";
            }
        }
'@
$text = Replace-Once $text $oldSv $newSv 'SquadronVision'

# 7) Initialize 日志里带上直升机视野条数
$oldLog = '_sqVision.Count + " 条，飞机视野上限 "'
$newLog = '_sqVision.Count + " 条（直升机 " + _sqVisionHeli.Count + " 条），飞机视野上限 "'
$text = Replace-Once $text $oldLog $newLog 'Initialize 日志'

[IO.File]::WriteAllText($f, $text, (New-Object System.Text.UTF8Encoding($true)))
Write-Host ("written: " + $f + "  " + $text.Length + " chars")
