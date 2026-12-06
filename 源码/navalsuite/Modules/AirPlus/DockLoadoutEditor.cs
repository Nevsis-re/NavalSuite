using System;
using System.Collections.Generic;
using BepInEx;
using UnityEngine;

namespace NavalSuite.Modules.AirPlus
{
    /// <summary>
    /// 船坞内的「挂载编辑器」v3（F8）——按**当前这艘舰**工作：
    ///
    ///   * 只列出本舰现有的飞机（甲板上的 + 机库里未放出的），每架一个格子
    ///   * 格子里按该飞机真实挂点数画方块，颜色区分弹药
    ///   * 左侧 3D 预览（预制体渲染，机库里的飞机也能看），拖动旋转
    ///   * 刷涂：选弹药 + 选挂点序号 → 在格子上按住左键划过 → 松手写入「本舰额外存档」
    ///   * 保存舰船时会自动把本舰挂载写进 &lt;舰名&gt;.navalsuite.xml，并在原生存档里加标记
    /// </summary>
    internal static class DockLoadoutEditor
    {
        private const int WindowId = 19527;
        private const int MaxSlots = 24;
        private const int PreviewLayer = 30;
        private const string LogTag = "[挂载编辑器] ";

        private static bool _open;
        private static Rect _rect = new Rect(180f, 50f, 1080f, 680f);
        private static bool _fontTried;
        private static Font _font;

        private static List<Aircraft_Rts> _planes = new List<Aircraft_Rts>();
        private static List<AmmoDef> _ammo;
        private static readonly Dictionary<string, Color> _colors = new Dictionary<string, Color>(StringComparer.OrdinalIgnoreCase);
        private static int _selected;
        private static Vector2 _gridScroll;
        private static string _search = "";
        private static string _status = "";
        private static float _statusTime;
        private static int _menuSlot = -1;
        private static Rect _menuRect;
        private static Vector2 _menuScroll;
        private static float _refreshAt;
        private const int MenuWindowId = 19528;

        private static string _brushAmmo;
        private static bool _brushPicked;
        private static int _brushSlot;
        private static bool _brushActive;
        private static int _brushTouched;

        private const int PalettePerPage = 12;
        private static int _palettePage;
        private static readonly Dictionary<string, AmmoDef> _defById = new Dictionary<string, AmmoDef>(StringComparer.OrdinalIgnoreCase);

        // 预览
        private static Camera _previewCam;
        private static RenderTexture _previewRt;
        private static GameObject _previewGo;
        private static Vector3 _previewEuler = new Vector3(12f, 150f, 0f);
        private static bool _previewDragging;
        private static float _previewYaw;

        /// <summary>挂载编辑器是否打开。</summary>
        internal static bool IsOpen { get { return _open; } }

        /// <summary>初始化挂载编辑器。</summary>
        internal static void Init() { }

        /// <summary>绘制挂载编辑器并处理 F8 开关。</summary>
        internal static void DrawGui()
        {
            Builder_Camera bc = Builder_Camera.instance;
            if (bc == null || bc.parent == null)
            {
                if (_open) Close();
                return;
            }

            Event e = Event.current;
            if (e != null && e.type == EventType.KeyDown && e.keyCode == KeyCode.F8 && !e.control && !e.alt)
            {
                Toggle();
                e.Use();
            }

            if (!_open) return;

            if (_font == null && !_fontTried)
            {
                _fontTried = true;
                try
                {
                    _font = Font.CreateDynamicFontFromOSFont(
                        new string[] { "Microsoft YaHei", "SimHei", "Noto Sans CJK SC", "Arial Unicode MS" }, 13);
                }
                catch (Exception) { _font = null; }
            }

            GUISkin oldSkin = GUI.skin;
            GUI.skin = NavalSuite.VanillaSkin.Skin;
            try
            {
                DrawPreview();
                _rect = GUI.Window(WindowId, _rect, DrawWindow, "挂载编辑器 · 本舰飞机（F8 关闭）");
                if (_menuSlot >= 0 && _menuSlot < MaxSlots)
                {
                    _menuRect = GUI.Window(MenuWindowId, _menuRect, DrawAmmoMenuWindow, "选弹药");
                }
                HandleBrushRelease();
            }
            finally
            {
                GUI.skin = oldSkin;
            }
        }

        private static void Toggle()
        {
            if (_open) { Close(); return; }
            _open = true;
            EnsureAmmo();
            RefreshPlanes(true);
            Select(_selected);
        }

        private static void Close()
        {
            _open = false;
            _menuSlot = -1;
            _brushActive = false;
            DestroyPreview();
            if (_previewRt != null)
            {
                _previewRt.Release();
                UnityEngine.Object.Destroy(_previewRt);
                _previewRt = null;
            }
            if (_previewCam != null)
            {
                UnityEngine.Object.Destroy(_previewCam.gameObject);
                _previewCam = null;
            }
        }

        private static void EnsureAmmo()
        {
            if (_ammo != null) return;
            _ammo = new List<AmmoDef>();
            _defById.Clear();
            Dictionary<string, AmmoDef> best = new Dictionary<string, AmmoDef>(StringComparer.OrdinalIgnoreCase);
            foreach (AmmoDef d in AmmoCatalog.AllDefs)
            {
                if (d == null) continue;
                if (d.Kind == AmmoKind.None) continue;
                if (d.IsDemo) continue;
                _defById[d.Id] = d;
                string key = DedupeKey(d);
                AmmoDef prev;
                if (best.TryGetValue(key, out prev))
                {
                    // 名称只差「x2 / ×4 / *5」这类数量的，视为同一种，保留数量大的那条（m14572）
                    if (CountOf(d) > CountOf(prev)) best[key] = d;
                    continue;
                }
                best[key] = d;
            }
            foreach (AmmoDef d in best.Values) _ammo.Add(d);
            _ammo.Sort(delegate (AmmoDef x, AmmoDef y)
            {
                int kx = CatKey(x), ky = CatKey(y);
                if (kx != ky) return kx.CompareTo(ky);
                return string.Compare(x.DisplayName, y.DisplayName, StringComparison.OrdinalIgnoreCase);
            });
            _palettePage = Mathf.Clamp(_palettePage, 0, Mathf.Max(0, (_ammo.Count - 1) / PalettePerPage));
            if (NavalSuite.Suite.Log != null) NavalSuite.Suite.Log.LogInfo(LogTag + "弹药列表已整理：" + _ammo.Count + " 种（按 AP/HE/SAP/鱼雷/火箭/导弹 分类排序，去掉只差「x几」的重名条目）");
        }

        private static string DedupeKey(AmmoDef d)
        {
            return d.Kind + "|" + NormName(d.DisplayName) + "|" + d.Damage.ToString("0.###") + "|" +
                   d.Penetration.ToString("0.###") + "|" + d.BulletType + "|" + d.Speed.ToString("0.##");
        }

        /// <summary>去掉名字末尾的「x2 / ×4 / *5」数量后缀。</summary>
        private static string NormName(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Trim();
            int end = s.Length;
            while (end > 0 && char.IsWhiteSpace(s[end - 1])) end--;
            int cut = end;
            while (cut > 0 && char.IsDigit(s[cut - 1])) cut--;
            if (cut < end && cut > 0)
            {
                char m = s[cut - 1];
                if (m == 'x' || m == 'X' || m == '×' || m == '*')
                {
                    cut--;
                    while (cut > 0 && char.IsWhiteSpace(s[cut - 1])) cut--;
                    s = s.Substring(0, cut);
                }
            }
            return s.Trim();
        }

        private static int CountOf(AmmoDef d)
        {
            int c = Mathf.Max(1, d.Count);
            string s = (d.DisplayName ?? "").Trim();
            int end = s.Length;
            int cut = end;
            while (cut > 0 && char.IsDigit(s[cut - 1])) cut--;
            if (cut < end && cut > 0)
            {
                char m = s[cut - 1];
                if (m == 'x' || m == 'X' || m == '×' || m == '*')
                {
                    int parsed;
                    if (int.TryParse(s.Substring(cut, end - cut), out parsed)) c = Mathf.Max(c, parsed);
                }
            }
            return c;
        }

        // 分类顺序：AP 灰 → HE 黄 → SAP 红 → 火箭 紫 → 导弹 绿 → 鱼雷 蓝 → 机枪 → 其它
        private static int CatKey(AmmoDef d)
        {
            switch (d.Kind)
            {
                case AmmoKind.Bomb:
                    if (d.BulletType == Weapon_Bullet.BulletType.AP) return 10;
                    if (d.BulletType == Weapon_Bullet.BulletType.HE) return 11;
                    if (d.BulletType == Weapon_Bullet.BulletType.SAP) return 12;
                    return 13;
                case AmmoKind.Rocket: return 20;
                case AmmoKind.Missile: return 30;
                case AmmoKind.Aam: return 31;
                case AmmoKind.Torpedo: return 40;
                case AmmoKind.MachineGun: return 50;
                default: return 90;
            }
        }

        private static string CatShort(AmmoDef d)
        {
            switch (d.Kind)
            {
                case AmmoKind.Bomb:
                    if (d.BulletType == Weapon_Bullet.BulletType.AP) return "AP";
                    if (d.BulletType == Weapon_Bullet.BulletType.HE) return "HE";
                    if (d.BulletType == Weapon_Bullet.BulletType.SAP) return "SAP";
                    return "炸弹";
                case AmmoKind.Rocket: return "火箭";
                case AmmoKind.Missile: return "ASM";
                case AmmoKind.Aam: return "AAM";
                case AmmoKind.Torpedo: return "鱼雷";
                case AmmoKind.MachineGun: return "机枪";
                default: return "其它";
            }
        }

        private static Builder_Camera Builder { get { return Builder_Camera.instance; } }

        private static void RefreshPlanes(bool force)
        {
            if (!force && Time.realtimeSinceStartup - _refreshAt < 2f) return;
            _refreshAt = Time.realtimeSinceStartup;
            _planes = ExtraSave.PlanesOf(Builder);
            if (_selected >= _planes.Count) _selected = Mathf.Max(0, _planes.Count - 1);
        }

        private static Aircraft_Rts Current
        {
            get
            {
                if (_planes == null || _planes.Count == 0) return null;
                if (_selected < 0 || _selected >= _planes.Count) return null;
                return _planes[_selected];
            }
        }

        private static int SlotsOf(Aircraft_Rts ac)
        {
            if (ac == null || ac.airWeapons == null) return 0;
            return Mathf.Min(MaxSlots, ac.airWeapons.Length);
        }

        private static string PlaneId(Aircraft_Rts ac)
        {
            if (ac == null) return "?";
            try
            {
                PartAttribute pa = ac.GetComponent<PartAttribute>();
                if (pa != null && !string.IsNullOrEmpty(pa.Id)) return pa.Id;
            }
            catch (Exception) { }
            return ac.name;
        }

        private static string PlaneName(Aircraft_Rts ac)
        {
            string id = PlaneId(ac);
            try
            {
                TranslationEngine trans = TranslationEngine.Instance;
                if (trans != null)
                {
                    string s = trans.Trans["n" + id];
                    if (!string.IsNullOrEmpty(s) && s != "n" + id) return s;
                }
            }
            catch (Exception) { }
            return id;
        }

        private static string SlotOf(Aircraft_Rts ac, int slot)
        {
            Dictionary<int, string> map = ExtraSave.LoadoutOf(ac);
            string v;
            if (map != null && map.TryGetValue(slot, out v)) return v;
            return null;
        }

        private static void Select(int index)
        {
            if (_planes == null || _planes.Count == 0) { _selected = 0; return; }
            _selected = Mathf.Clamp(index, 0, _planes.Count - 1);
            ShowPreview(PlaneId(Current));
            if (_brushSlot >= SlotsOf(Current)) _brushSlot = 0;
        }

        private static Color ColorFor(string ammoId)
        {
            if (string.IsNullOrEmpty(ammoId)) return new Color(0.28f, 0.28f, 0.30f, 1f);
            Color c;
            if (_colors.TryGetValue(ammoId, out c)) return c;
            AmmoDef d;
            if (!_defById.TryGetValue(ammoId, out d))
            {
                EnsureAmmo();
                _defById.TryGetValue(ammoId, out d);
            }
            if (d != null) c = ColorForDef(d);
            else
            {
                int h0 = 0;
                for (int i = 0; i < ammoId.Length; i++) h0 = unchecked(h0 * 31 + ammoId[i]);
                c = Color.HSVToRGB(Mathf.Abs(h0 % 360) / 360f, 0.45f, 0.8f);
            }
            _colors[ammoId] = c;
            return c;
        }

        /// <summary>
        /// 弹药配色（m14572）：AP 灰 / HE 黄 / SAP 红 / 鱼雷 蓝 / 火箭 紫 / 导弹 绿，
        /// 同一类里用 4 档明度区分不同弹药。
        /// </summary>
        private static Color ColorForDef(AmmoDef d)
        {
            float hue;
            float sat;
            switch (d.Kind)
            {
                case AmmoKind.Torpedo: hue = 0.58f; sat = 0.85f; break;
                case AmmoKind.Rocket: hue = 0.78f; sat = 0.72f; break;
                case AmmoKind.Missile: hue = 0.36f; sat = 0.90f; break;   // ASM 深绿
                case AmmoKind.Aam: hue = 0.30f; sat = 0.55f; break;       // AAM 浅绿
                case AmmoKind.MachineGun: hue = 0.10f; sat = 0.22f; break;
                case AmmoKind.Bomb:
                    switch (d.BulletType)
                    {
                        case Weapon_Bullet.BulletType.AP: hue = 0f; sat = 0f; break;
                        case Weapon_Bullet.BulletType.SAP: hue = 0f; sat = 0.82f; break;
                        default: hue = 0.13f; sat = 0.86f; break;
                    }
                    break;
                default: hue = 0.55f; sat = 0.45f; break;
            }

            int h = 0;
            string id = d.Id ?? "";
            for (int i = 0; i < id.Length; i++) h = unchecked(h * 31 + id[i]);
            // ASM 深绿、AAM 浅绿：同类之间再用明度区分具体是哪一发
            float[] vals;
            if (d.Kind == AmmoKind.Missile) vals = new float[] { 0.40f, 0.50f, 0.60f, 0.70f };
            else if (d.Kind == AmmoKind.Aam) vals = new float[] { 0.80f, 0.87f, 0.94f, 1.00f };
            else vals = new float[] { 0.60f, 0.73f, 0.86f, 0.99f };
            float v = vals[Mathf.Abs(h) % vals.Length];
            if (sat <= 0.01f) return new Color(v, v, v, 1f);
            return Color.HSVToRGB(hue, sat, v);
        }

        private static void Fill(Rect r, Color c)
        {
            Color old = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = old;
        }

        private static void DrawWindow(int id)
        {
            RefreshPlanes(false);
            Aircraft_Rts cur = Current;

            // 顶部
            GUILayout.BeginHorizontal();
            GUILayout.Label("搜索", GUILayout.Width(36));
            string ns = GUILayout.TextField(_search ?? "", GUILayout.Width(110));
            if (ns != _search) { _search = ns; _gridScroll = Vector2.zero; }
            GUILayout.Space(6);
            GUILayout.Label("本舰飞机 " + _planes.Count + " 架（含机库 " + CountHangar() + "）", GUILayout.Width(180));
            GUILayout.Label("刷涂：" + (_brushPicked ? (_brushAmmo == null ? "不配置" : AmmoLabel(_brushAmmo)) : "未选弹药") +
                            " → 第 " + _brushSlot + " 号", GUILayout.Width(240));
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("写入本舰额外存档", GUILayout.Width(150))) SaveShipExtra();
            if (GUILayout.Button("关闭", GUILayout.Width(60))) { Close(); return; }
            GUILayout.EndHorizontal();

            // 弹药调色板（按类型分色 + 分页，能选到全部弹药；m14572）
            EnsureAmmo();
            int total = _ammo != null ? _ammo.Count : 0;
            int pages = Mathf.Max(1, (total + PalettePerPage - 1) / PalettePerPage);
            _palettePage = Mathf.Clamp(_palettePage, 0, pages - 1);

            GUILayout.BeginHorizontal();
            GUILayout.Label("弹药", GUILayout.Width(36));
            if (GUILayout.Button("不配置", GUILayout.Width(60))) { _brushAmmo = null; _brushPicked = true; }
            if (GUILayout.Button("◀", GUILayout.Width(24))) _palettePage = Mathf.Max(0, _palettePage - 1);
            GUILayout.Label("第 " + (_palettePage + 1) + "/" + pages + " 页 · 共 " + total + " 种", GUILayout.Width(150));
            if (GUILayout.Button("▶", GUILayout.Width(24))) _palettePage = Mathf.Min(pages - 1, _palettePage + 1);
            GUILayout.Label("灰=AP 黄=HE 红=SAP 蓝=鱼雷 紫=火箭 深绿=ASM 浅绿=AAM（明度区分同类）", GUILayout.Width(360));
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            int from = _palettePage * PalettePerPage;
            int to = Mathf.Min(total, from + PalettePerPage);
            for (int i = from; i < to; i++)
            {
                AmmoDef d = _ammo[i];
                Color old = GUI.backgroundColor;
                bool picked = _brushPicked && string.Equals(_brushAmmo, d.Id, StringComparison.OrdinalIgnoreCase);
                GUI.backgroundColor = picked ? Color.white : ColorForDef(d);
                if (GUILayout.Button(CatShort(d) + " " + Short(d.DisplayName), GUILayout.Width(96)))
                {
                    _brushAmmo = d.Id;
                    _brushPicked = true;
                }
                GUI.backgroundColor = old;
            }
            GUILayout.EndHorizontal();

            // 左列：预览 + 选中飞机
            GUILayout.BeginHorizontal();
            GUILayout.BeginVertical(GUILayout.Width(330));
            DrawPreviewImage(310f, 210f);
            GUILayout.Label("拖动预览可旋转（机库里未放出的飞机也能看）", GUILayout.Width(320));
            if (cur == null)
            {
                GUILayout.Label("本舰还没有飞机：先在船坞/机库里放飞机，或加载一艘带飞机的舰船。", GUILayout.Width(320));
            }
            else
            {
                GUILayout.Label("选中 #" + SafeIndex(cur) + " · " + PlaneId(cur) + " · " + PlaneName(cur), GUILayout.Width(320));
                int sc = SlotsOf(cur);
                GUILayout.Label("挂点 " + sc + " 个" + (cur.inHangar ? " · 在机库" : ""), GUILayout.Width(320));

                // 机种（m14572：刷挂载也能改飞机类型；只影响这架实例，保存时写进额外存档）
                GUILayout.BeginHorizontal();
                GUILayout.Label("机种", GUILayout.Width(34));
                for (int t = 0; t < ExtraSave.AllTypes.Length; t++)
                {
                    Aircraft_Rts.AircraftType ty = ExtraSave.AllTypes[t];
                    bool active = ExtraSave.EffectiveType(cur) == ty;
                    Color oldBg = GUI.backgroundColor;
                    GUI.backgroundColor = active ? Color.yellow : Color.white;
                    if (GUILayout.Button(TypeShort(ty), GUILayout.Width(36)))
                    {
                        ExtraSave.SetType(cur, ty.ToString());
                        _status = "机种 → " + TypeNameZh(ty);
                        _statusTime = Time.realtimeSinceStartup;
                    }
                    GUI.backgroundColor = oldBg;
                }
                GUILayout.Label(ExtraSave.TypeOf(cur) == null ? "（原版）" : "（已覆盖）", GUILayout.Width(60));
                GUILayout.EndHorizontal();

                GUILayout.BeginHorizontal();
                GUILayout.Label("刷点", GUILayout.Width(34));
                for (int i = 0; i < Mathf.Max(1, sc); i++)
                {
                    Color old = GUI.backgroundColor;
                    GUI.backgroundColor = i == _brushSlot ? Color.yellow : Color.white;
                    if (GUILayout.Button(i.ToString(), GUILayout.Width(26))) _brushSlot = i;
                    GUI.backgroundColor = old;
                    if ((i + 1) % 9 == 0) { GUILayout.EndHorizontal(); GUILayout.BeginHorizontal(); GUILayout.Label("", GUILayout.Width(34)); }
                }
                GUILayout.EndHorizontal();

                GUILayout.Space(4);
                GUILayout.Label("这架飞机的挂点（点按钮选弹药）", GUILayout.Width(320));
                for (int i = 0; i < Mathf.Max(1, sc); i++)
                {
                    GUILayout.BeginHorizontal();
                    GUILayout.Label("挂点 " + i, GUILayout.Width(54));
                    GUILayout.Box(Texture2D.whiteTexture, GUILayout.Width(16), GUILayout.Height(16));
                    Fill(GUILayoutUtility.GetLastRect(), ColorFor(SlotOf(cur, i)));
                    string curAmmo = SlotOf(cur, i);
                    if (GUILayout.Button(string.IsNullOrEmpty(curAmmo) ? "（保持原版）" : AmmoLabel(curAmmo), GUILayout.Width(176)))
                        ShowAmmoMenu(i);
                    if (!string.IsNullOrEmpty(curAmmo) && GUILayout.Button("×", GUILayout.Width(22)))
                    {
                        ExtraSave.SetSlot(cur, i, null);
                        _status = "挂点 " + i + " 已清空（本舰）";
                    }
                    GUILayout.EndHorizontal();
                }
                if (GUILayout.Button("立即应用到这架（本舰）")) ExtraSave.ApplyStored(cur);
            }
            GUILayout.EndVertical();

            // 右列：飞机网格
            _gridScroll = GUILayout.BeginScrollView(_gridScroll);
            GUILayout.BeginHorizontal();
            int col = 0;
            for (int i = 0; i < _planes.Count; i++)
            {
                Aircraft_Rts ac = _planes[i];
                if (ac == null || !MatchFilter(ac)) continue;
                DrawPlaneCell(i, ac);
                if (++col % 4 == 0) { GUILayout.EndHorizontal(); GUILayout.BeginHorizontal(); }
            }
            if (_planes.Count == 0)
            {
                GUILayout.Label("（没有飞机）");
            }
            GUILayout.EndHorizontal();
            GUILayout.EndScrollView();
            GUILayout.EndHorizontal();

            GUILayout.Label(!string.IsNullOrEmpty(_status) && Time.realtimeSinceStartup - _statusTime < 8f
                ? _status
                : "说明：这里的改动只作用于当前这艘舰，保存舰船时写入 <舰名>.navalsuite.xml；原版存档保持可读。");
            GUI.DragWindow(new Rect(0, 0, 10000, 22));
        }

        private static int SafeIndex(Aircraft_Rts ac)
        {
            try { return ac.aircraftIndex; } catch (Exception) { return -1; }
        }

        private static int CountHangar()
        {
            int n = 0;
            for (int i = 0; i < _planes.Count; i++)
            {
                try { if (_planes[i] != null && _planes[i].inHangar) n++; } catch (Exception) { }
            }
            return n;
        }

        private static bool MatchFilter(Aircraft_Rts ac)
        {
            if (string.IsNullOrEmpty(_search)) return true;
            string s = _search.ToLowerInvariant();
            return (PlaneId(ac) ?? "").ToLowerInvariant().Contains(s) ||
                   (PlaneName(ac) ?? "").ToLowerInvariant().Contains(s);
        }

        private static void DrawPlaneCell(int i, Aircraft_Rts ac)
        {
            int sc = SlotsOf(ac);
            GUILayout.BeginVertical(GUI.skin.box, GUILayout.Width(168), GUILayout.Height(80));
            Color old = GUI.backgroundColor;
            if (i == _selected) GUI.backgroundColor = new Color(0.55f, 0.75f, 1f);
            string label = "#" + SafeIndex(ac) + " [" + ExtraSave.TypeShortName(ac) + "] · " + PlaneId(ac) + "\n" + Short(PlaneName(ac)) + (ac.inHangar ? " [机库]" : "");
            if (GUILayout.Button(label, GUILayout.Height(32))) Select(i);
            GUI.backgroundColor = old;

            GUILayout.BeginHorizontal();
            if (sc <= 0)
            {
                GUILayout.Label("（无挂点）", GUILayout.Width(150));
            }
            else
            {
                for (int k = 0; k < sc; k++)
                {
                    GUILayout.Box(Texture2D.whiteTexture, GUILayout.Width(12), GUILayout.Height(18));
                    Rect r = GUILayoutUtility.GetLastRect();
                    Fill(r, ColorFor(SlotOf(ac, k)));
                    if (_brushActive && r.Contains(Event.current.mousePosition)) ApplyBrush(ac);
                    if ((k + 1) % 12 == 0) { GUILayout.EndHorizontal(); GUILayout.BeginHorizontal(); }
                }
            }
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();
        }

        private static string TypeShort(Aircraft_Rts.AircraftType ty)
        {
            switch (ty)
            {
                case Aircraft_Rts.AircraftType.Bomber: return "B";
                case Aircraft_Rts.AircraftType.DiveBomber: return "DB";
                case Aircraft_Rts.AircraftType.TorpedoBomber: return "TB";
                case Aircraft_Rts.AircraftType.Fighter: return "F";
                case Aircraft_Rts.AircraftType.Reconnaissance: return "R";
                case Aircraft_Rts.AircraftType.AirDemonstration: return "DM";
                default: return "?";
            }
        }

        private static string TypeNameZh(Aircraft_Rts.AircraftType ty)
        {
            switch (ty)
            {
                case Aircraft_Rts.AircraftType.Bomber: return "轰炸机";
                case Aircraft_Rts.AircraftType.DiveBomber: return "俯冲轰炸机";
                case Aircraft_Rts.AircraftType.TorpedoBomber: return "鱼雷机";
                case Aircraft_Rts.AircraftType.Fighter: return "战斗机";
                case Aircraft_Rts.AircraftType.Reconnaissance: return "侦察机";
                case Aircraft_Rts.AircraftType.AirDemonstration: return "表演机";
                default: return ty.ToString();
            }
        }

        private static void ApplyBrush(Aircraft_Rts ac)
        {
            if (!_brushActive || ac == null) return;
            ExtraSave.SetSlot(ac, _brushSlot, _brushAmmo);
            _brushTouched++;
            _status = "刷涂中…已扫过 " + _brushTouched + " 格（松手写入）";
        }

        private static void HandleBrushRelease()
        {
            Event e = Event.current;
            if (e == null) return;
            if (e.type == EventType.MouseDown && e.button == 0)
            {
                _brushActive = true;
                return;
            }
            if (e.type != EventType.MouseUp || e.button != 0) return;
            _brushActive = false;
            if (_brushTouched == 0) return;
            _brushTouched = 0;
            SaveShipExtra();
        }

        private static void SaveShipExtra()
        {
            try
            {
                ExtraSave.SaveForCurrentShip(Builder);
                _status = "已写入本舰额外存档（" + (Game.shipName ?? "?") + ".navalsuite.xml）";
                _statusTime = Time.realtimeSinceStartup;
            }
            catch (Exception ex)
            {
                _status = "写入失败: " + ex.Message;
                _statusTime = Time.realtimeSinceStartup;
            }
        }

        private static string Short(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Length <= 12 ? s : s.Substring(0, 12);
        }

        private static string AmmoLabel(string ammoId)
        {
            AmmoDef d = AmmoCatalog.GetAmmo(ammoId);
            if (d == null) return ammoId;
            return d.KindLabel + "·" + Short(d.DisplayName);
        }

        private static void ShowAmmoMenu(int slot)
        {
            _menuSlot = slot;
            _menuScroll = Vector2.zero;
            _menuRect = new Rect(Event.current.mousePosition.x + 12f, Event.current.mousePosition.y + 12f, 430f, 340f);
        }

        private static void DrawAmmoMenuWindow(int id)
        {
            Aircraft_Rts cur = Current;
            GUILayout.Label("挂点 " + _menuSlot + "（只改本舰这架飞机）");
            _menuScroll = GUILayout.BeginScrollView(_menuScroll, GUILayout.Height(260));
            if (GUILayout.Button("（保持原版 / 清空）"))
            {
                if (cur != null) ExtraSave.SetSlot(cur, _menuSlot, null);
                _menuSlot = -1;
            }
            if (_ammo != null)
            {
                for (int i = 0; i < _ammo.Count; i++)
                {
                    AmmoDef d = _ammo[i];
                    Color old = GUI.backgroundColor;
                    GUI.backgroundColor = ColorFor(d.Id);
                    string label = d.KindLabel + " · " + d.DisplayName +
                                   "  (伤 " + d.Damage.ToString("0") + " · 穿 " + d.Penetration.ToString("0") + ")";
                    if (GUILayout.Button(label))
                    {
                        if (cur != null) ExtraSave.SetSlot(cur, _menuSlot, d.Id);
                        _status = "挂点 " + _menuSlot + " → " + d.Id;
                        _statusTime = Time.realtimeSinceStartup;
                        _menuSlot = -1;
                        GUI.backgroundColor = old;
                        break;
                    }
                    GUI.backgroundColor = old;
                }
            }
            GUILayout.EndScrollView();
            if (GUILayout.Button("取消")) _menuSlot = -1;
            GUI.DragWindow(new Rect(0, 0, 10000, 20));
        }

        // ================= 3D 预览 =================

        private static void EnsurePreviewCam()
        {
            if (_previewCam != null) return;
            GameObject go = new GameObject("NavalSuite_LoadoutPreviewCam");
            go.hideFlags = HideFlags.HideAndDontSave;
            _previewCam = go.AddComponent<Camera>();
            _previewCam.enabled = false;
            _previewCam.clearFlags = CameraClearFlags.SolidColor;
            _previewCam.backgroundColor = new Color(0.10f, 0.12f, 0.16f, 1f);
            _previewCam.cullingMask = 1 << PreviewLayer;
            _previewCam.fieldOfView = 26f;
            _previewCam.allowHDR = false;
            _previewCam.allowMSAA = true;
            go.transform.position = new Vector3(0f, -20000f, 0f);
            _previewCam.transform.position = go.transform.position + new Vector3(0f, 0f, -20f);
            _previewCam.transform.LookAt(go.transform.position);
            if (_previewRt == null)
                _previewRt = new RenderTexture(384, 256, 16, RenderTextureFormat.ARGB32);
        }

        private static void ShowPreview(string id)
        {
            DestroyPreview();
            if (string.IsNullOrEmpty(id) || Mod_Manager.instance == null) return;
            if (id == "fa18final") return;
            try
            {
                EnsurePreviewCam();
                GameObject prefab = Mod_Manager.instance.LoadPart(false, id, "");
                if (prefab == null) return;
                _previewGo = UnityEngine.Object.Instantiate(prefab);
                _previewGo.name = "LoadoutPreview_" + id;
                _previewGo.transform.position = new Vector3(0f, -20000f, 0f);
                _previewGo.transform.rotation = Quaternion.identity;
                _previewGo.transform.localScale = Vector3.one;
                SetLayerRecursive(_previewGo, PreviewLayer);
                _previewGo.SetActive(true);
                FramePreview();
                _previewYaw = 0f;
            }
            catch (Exception ex)
            {
                Suite.Log.LogWarning(LogTag + "预览创建失败: " + ex.Message);
                DestroyPreview();
            }
        }

        private static void DestroyPreview()
        {
            if (_previewGo != null)
            {
                UnityEngine.Object.Destroy(_previewGo);
                _previewGo = null;
            }
        }

        private static void SetLayerRecursive(GameObject go, int layer)
        {
            if (go == null) return;
            go.layer = layer;
            Transform t = go.transform;
            for (int i = 0; i < t.childCount; i++) SetLayerRecursive(t.GetChild(i).gameObject, layer);
        }

        private static void FramePreview()
        {
            if (_previewCam == null || _previewGo == null) return;
            Bounds b = new Bounds(_previewGo.transform.position, Vector3.zero);
            Renderer[] rs = _previewGo.GetComponentsInChildren<Renderer>(true);
            bool first = true;
            for (int i = 0; i < rs.Length; i++)
            {
                if (rs[i] == null) continue;
                if (first) { b = rs[i].bounds; first = false; }
                else b.Encapsulate(rs[i].bounds);
            }
            float radius = Mathf.Max(0.5f, b.extents.magnitude);
            float dist = radius / Mathf.Tan(_previewCam.fieldOfView * 0.5f * Mathf.Deg2Rad) * 1.35f;
            _previewCam.transform.position = b.center + new Vector3(0f, dist * 0.10f, -dist);
            _previewCam.transform.LookAt(b.center);
            _previewCam.nearClipPlane = Mathf.Max(0.02f, dist * 0.01f);
            _previewCam.farClipPlane = dist * 10f;
            _previewEuler = _previewCam.transform.eulerAngles;
        }

        private static void DrawPreview()
        {
            if (_previewCam == null || _previewGo == null) return;
            if (Event.current == null || Event.current.type != EventType.Repaint) return;
            Quaternion rot = Quaternion.Euler(_previewEuler.x, _previewEuler.y + _previewYaw, 0f);
            _previewGo.transform.rotation = rot;
            _previewCam.targetTexture = _previewRt;
            _previewCam.Render();
            _previewCam.targetTexture = null;
        }

        private static void DrawPreviewImage(float w, float h)
        {
            Rect r = GUILayoutUtility.GetRect(w, h);
            if (_previewRt != null && _previewGo != null)
            {
                GUI.DrawTexture(r, _previewRt, ScaleMode.ScaleToFit, false);
            }
            else
            {
                Color old = GUI.color;
                GUI.color = new Color(0.15f, 0.16f, 0.2f, 1f);
                GUI.DrawTexture(r, Texture2D.whiteTexture);
                GUI.color = old;
                GUI.Label(new Rect(r.x + 8, r.y + 8, r.width - 16, 40), "（这架没有可预览的预制体）");
            }
            Event e = Event.current;
            if (e == null) return;
            if (e.type == EventType.MouseDown && e.button == 0 && r.Contains(e.mousePosition))
            {
                _previewDragging = true;
                e.Use();
            }
            else if (e.type == EventType.MouseUp && e.button == 0)
            {
                _previewDragging = false;
            }
            else if (e.type == EventType.MouseDrag && _previewDragging)
            {
                _previewYaw += e.delta.x * 0.6f;
                e.Use();
            }
        }
    }
}
