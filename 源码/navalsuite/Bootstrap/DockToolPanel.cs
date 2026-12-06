using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEngine.UI;

namespace NavalSuite
{
    /// <summary>
    /// 船坞工具面板（m17581 需求，m17848 重做）。
    ///
    /// 上一版是“自己摆一个竖排文本按钮面板”，不符合原版观感。这一版改成原版的做法：
    ///   - 在顶部原版工具栏 Image_BuildTool 里插入一个和“建造工具”同款的原版按钮（克隆 Button_BuildTools，
    ///     60x60、CornerPanelRadius_12px_Fill、下方小字标签），位置紧跟在“建造工具”后面；
    ///   - 点它弹出面板；面板直接克隆原版“建造工具”面板（Image_BuildTools / Builder_Camera.multiSelectWindow），
    ///     复用它的标题、关闭按钮、左上角 Logo 和图标按钮模板（Button_Mirror / Button_Left 那一套），
    ///     所以字体、描边、圆角、悬停色、间距全是原版的；
    ///   - 面板挂在原版工具栏所在的 HideGroup1 下，原版把工具栏藏起来时一起藏；
    ///     另外打开“设置 / 编队 / 航空器 / 仓库 / 帮助”这些原版浮层时主动隐藏，避免和它们叠在一起。
    ///
    /// 功能仍然只是“打开/切换”，实际逻辑在各工具里：
    ///   白模导出（F10）、彩模导入（F11）、画线填充、飞机/弹药模型导入（F7）、已选数量显示、开发者工具条。
    ///
    /// F6 收起 / 展开；离开船坞自动销毁。
    /// </summary>
    internal static class DockToolPanel
    {
        private const string LogTag = "[船坞工具] ";
        private const string ToggleName = "Button_NavalSuiteTools";
        private const float PanelWidth = 286f;
        private const float PanelHeight = 178f;
        private const string PosFileName = "dock_panel_pos.txt";    // m21288：记住面板拖到哪了

        private static readonly Vector2 DefaultPos = new Vector2(-470f, -640f);

        private static GameObject _panel;
        private static GameObject _toggleButton;
        private static bool _visible;
        private static bool _warned;
        private static float _nextBuildTry;
        private static Text _countLabel;
        private static Text _qualityLabel;

        private static Text _toggleLabel;

        private static string _lastSig;

        /// <summary>在船坞内处理热键与面板显示。</summary>
        internal static void Tick()
        {
            try
            {
                Builder_Camera bc = Builder_Camera.instance;
                bool inDock = bc != null && bc.parent != null;

                if (!inDock)
                {
                    DestroyAll();
                    return;
                }

                if (Input.GetKeyDown(KeyCode.F6) || InjectedKeys.Tap(KeyCode.F6)) Toggle();

                if (_panel == null || _toggleButton == null)
                {
                    if (Time.unscaledTime < _nextBuildTry) return;
                    _nextBuildTry = Time.unscaledTime + 1f;
                    Build(bc);
                    return;
                }

                RefreshVisible();
            }
            catch (Exception ex)
            {
                if (!_warned)
                {
                    _warned = true;
                    Warn("面板异常（后续同类错误不再重复打印）：" + ex);
                }
            }
        }

        private static void Toggle()
        {
            _visible = !_visible;
            if (_panel != null) RefreshVisible();
            Log(_visible ? "面板已展开（F6 / 工具栏「工具」按钮收起）。" : "面板已收起（F6 / 工具栏「工具」按钮展开）。");
        }

        private static void Build(Builder_Camera bc)
        {
            Transform toolbarButton = FindToolbarButton();
            if (toolbarButton == null) return;              // 工具栏还没就绪
            Transform panelTemplate = bc != null ? bc.multiSelectWindow : null;
            if (panelTemplate == null) return;              // 建造工具面板还没就绪

            BuildToggleButton(toolbarButton);
            BuildPanel(panelTemplate);

            _visible = false;
            RefreshVisible();
            Log("船坞工具已接入原版工具栏：Image_BuildTool 里多了「工具」按钮（和建造工具同款 60x60 原版按钮），"
                + "面板克隆自原版建造工具面板（标题/关闭/Logo/图标按钮都是原版预制体）。");
            LogEnvironment();
        }

        private static Transform FindToolbarButton()
        {
            GameObject go = GameObject.Find("Button_BuildTools");
            return go != null ? go.transform : null;
        }

        /// <summary>工具栏上插入「工具」按钮：克隆原版 Button_BuildTools，保证尺寸、贴图、布局组行为一致。</summary>
        private static void BuildToggleButton(Transform template)
        {
            Transform toolbar = template.parent;
            if (toolbar == null) return;

            GameObject go = UnityEngine.Object.Instantiate(template.gameObject, toolbar, false);
            go.name = ToggleName;
            go.SetActive(true);
            go.transform.SetSiblingIndex(template.GetSiblingIndex() + 1);

            // 去掉快捷键角标，换成自己的小字标签
            Transform key = go.transform.Find("Image_Key");
            if (key != null) UnityEngine.Object.Destroy(key.gameObject);
            _toggleLabel = SetChildText(go.transform, "Text", "工具");
            StripAutoTranslations(go);
            FixZigTip(go, "工具");
            // 原版按钮的 label 可能被本地化组件/其它脚本再写回，这里把所有还带「建造工具」的文本一起改掉
            Text[] labels = go.GetComponentsInChildren<Text>(true);
            for (int i = 0; i < labels.Length; i++)
            {
                if (labels[i] != null && labels[i].text != null && labels[i].text.Contains("建造工具"))
                {
                    labels[i].text = "工具";
                    if (_toggleLabel == null) _toggleLabel = labels[i];
                }
            }
            Log("工具栏按钮标签写入结果：\"" + (_toggleLabel != null ? _toggleLabel.text : "(没找到 Text)") + "\"（共 " + labels.Length + " 个 Text）");

            Button button = go.GetComponent<Button>();
            if (button == null) button = go.GetComponentInChildren<Button>(true);
            if (button != null) ClearPersistentClicks(button);
            // m21622：不再挂 UnityEvent 监听，直接让 EventSystem 派发到我们的组件
            NativeClick.Attach(go, Toggle);

            _toggleButton = go;
        }

        /// <summary>面板：克隆原版建造工具面板，保留标题/关闭/Logo，用它的图标按钮模板排成网格。</summary>
        private static void BuildPanel(Transform template)
        {
            Transform parent = template.parent;
            if (parent == null) parent = template;

            GameObject panel = UnityEngine.Object.Instantiate(template.gameObject, parent, false);
            panel.name = "Image_NavalSuiteTools";
            panel.SetActive(true);
            StripAutoTranslations(panel);

            // 先取图标按钮模板与几张原版小图标贴图，再清空内容区
            Transform content = FindDeep(panel.transform, "Image_Content_Mirror");
            Transform iconTemplate = content != null ? FindIconTemplate(content) : null;
            Sprite[] icons = CollectIconSprites(content);

            // 先把图标按钮复制一份放到场景外，内容区马上会被删掉
            GameObject proto = null;
            if (iconTemplate != null)
            {
                proto = UnityEngine.Object.Instantiate(iconTemplate.gameObject);
                proto.name = "NavalSuiteToolProto";
                proto.SetActive(false);
                proto.hideFlags = HideFlags.HideInHierarchy;
            }

            // 保留标题 / 关闭 / Logo，其余原版子物体（内容区、滚动区等）全部删掉
            for (int i = panel.transform.childCount - 1; i >= 0; i--)
            {
                Transform child = panel.transform.GetChild(i);
                string n = child.name;
                if (n == "Text_Title" || n == "Image_Logo" || n == "Button_Close") continue;
                UnityEngine.Object.Destroy(child.gameObject);
            }

            Text titleLabel = SetChildText(panel.transform, "Text_Title", "船坞工具");
            Log("面板标题写入结果：\"" + (titleLabel != null ? titleLabel.text : "(没找到 Text_Title)") + "\"，子物体数=" + panel.transform.childCount);

            Transform close = panel.transform.Find("Button_Close");
            if (close != null)
            {
                Button cb = close.GetComponent<Button>();
                if (cb != null) ClearPersistentClicks(cb);
                NativeClick.Attach(close.gameObject, Toggle);
            }

            RectTransform rt = (RectTransform)panel.transform;
            rt.anchorMin = new Vector2(1f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(1f, 1f);
            // 紧贴在“建造工具”面板左侧，顶端对齐（建造工具在 (-232,-186)，宽 223.9）
            rt.anchoredPosition = LoadPos();
            rt.sizeDelta = new Vector2(PanelWidth, PanelHeight);
            SetupDrag(panel, rt);

            GameObject grid = new GameObject("Content", typeof(RectTransform), typeof(GridLayoutGroup));
            grid.transform.SetParent(panel.transform, false);
            RectTransform grt = (RectTransform)grid.transform;
            grt.anchorMin = new Vector2(0f, 0f);
            grt.anchorMax = new Vector2(1f, 1f);
            grt.offsetMin = new Vector2(10f, 10f);
            grt.offsetMax = new Vector2(-10f, -46f);

            GridLayoutGroup glg = grid.GetComponent<GridLayoutGroup>();
            glg.cellSize = new Vector2(62f, 52f);
            glg.spacing = new Vector2(4f, 4f);
            glg.padding = new RectOffset(4, 4, 4, 4);
            glg.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            glg.constraintCount = 4;
            glg.childAlignment = TextAnchor.UpperLeft;

            Transform protoT = proto != null ? proto.transform : null;
            if (protoT == null) Warn("原版图标按钮模板没找到，面板会用兜底按钮。");

            // 用原版图标贴图里语义最接近的几张，找不到再退回模板图标
            Sprite iconWhite = PickIcon(icons, 0, "grid_quater", "edit");
            Sprite iconColor = PickIcon(icons, 1, "edit", "grid_quater");
            Sprite iconLine = PickIcon(icons, 2, "tools-cross-settings-symbol-for-interface", "grid_quater");
            Sprite iconPlane = PickIcon(icons, 3, "aeroplane2", "StandartIcon_26");
            Sprite iconCount = PickIcon(icons, 4, "UISprite", "StandartIcon_26");
            Sprite iconDev = PickIcon(icons, 5, "tools-cross-settings-symbol-for-interface", "edit");
            Sprite iconQuality = PickIcon(icons, 6, "StandartIcon_26", "UISprite");
            Sprite iconFold = PickIcon(icons, 7, "NaviIcon_24", "StandartIcon_26");

            AddToolButton(grid.transform, protoT, iconWhite, "白模", () => Modules.Builder.WhiteModelExport.OpenWindow());
            AddToolButton(grid.transform, protoT, iconColor, "彩模", () => Modules.Builder.ColoredModel.OpenWindow());
            AddToolButton(grid.transform, protoT, iconLine, "线填充", () => Modules.Builder.LineFillTool.OpenWindow());
            AddToolButton(grid.transform, protoT, iconPlane, "机模", () => Modules.AirPlus.AircraftModelImport.OpenWindow());
            _countLabel = AddToolButton(grid.transform, protoT, iconCount, CountText(), () =>
            {
                Modules.Builder.BuilderMultiSelect.ShowSelectionCount = !Modules.Builder.BuilderMultiSelect.ShowSelectionCount;
                RefreshCountLabel();
            });
            AddToolButton(grid.transform, protoT, iconDev, "开发者条", EnsureDevToolbar);
            _qualityLabel = AddToolButton(grid.transform, protoT, iconQuality, QualityText(), () =>
            {
                NavalSuite.Modules.Perf.RenderQualityBoost.Toggle();
                RefreshQualityLabel();
            });
            AddToolButton(grid.transform, protoT, iconFold, "收起", Toggle);

            if (proto != null) UnityEngine.Object.Destroy(proto);

            _panel = panel;
        }

        private static Text AddToolButton(Transform parent, Transform proto, Sprite icon,
            string label, Action action)
        {
            GameObject go = null;
            Text text = null;

            if (proto != null)
            {
                go = UnityEngine.Object.Instantiate(proto.gameObject, parent, false);
                go.hideFlags = HideFlags.None;
                go.name = "Tool_" + label;
                go.SetActive(true);
                text = go.transform.Find("Text") != null ? go.transform.Find("Text").GetComponent<Text>() : go.GetComponentInChildren<Text>(true);
                Transform key = go.transform.Find("Image_Key");
                if (key != null) UnityEngine.Object.Destroy(key.gameObject);
                Transform img = go.transform.Find("Image");
                if (img != null && icon != null)
                {
                    Image image = img.GetComponent<Image>();
                    if (image != null) image.sprite = icon;
                }
            }
            else
            {
                // 兜底：至少保持原版面板里的按钮尺寸与可点
                go = new GameObject("Tool_" + label, typeof(RectTransform), typeof(Image), typeof(Button));
                go.transform.SetParent(parent, false);
                Image image = go.GetComponent<Image>();
                image.color = new Color(0.16f, 0.19f, 0.24f, 0.95f);
                GameObject textGo = new GameObject("Text", typeof(RectTransform), typeof(Text));
                textGo.transform.SetParent(go.transform, false);
                text = textGo.GetComponent<Text>();
                text.font = Resources.GetBuiltinResource<Font>("Arial.ttf");
                RectTransform trt = (RectTransform)textGo.transform;
                trt.anchorMin = Vector2.zero;
                trt.anchorMax = Vector2.one;
                trt.offsetMin = Vector2.zero;
                trt.offsetMax = Vector2.zero;
                text.alignment = TextAnchor.MiddleCenter;
            }

            if (text != null)
            {
                StripAutoTranslations(go);
                FixZigTip(go, label);
                text.text = label;
                text.fontSize = 10;
                text.color = new Color(0.86f, 0.9f, 0.95f, 1f);
                text.alignment = TextAnchor.MiddleCenter;
                text.raycastTarget = false;
            }
            Log("按钮「" + label + "」：text=" + (text == null ? "NULL" : "\"" + text.text + "\"") + "，proto=" + (proto == null ? "NULL" : proto.name));

            Button button = go.GetComponent<Button>();
            if (button == null) button = go.GetComponentInChildren<Button>(true);
            if (button != null) ClearPersistentClicks(button);
            // m21622：原生指针回调，不再往 UnityEvent 里塞监听
            NativeClick.Attach(go, action);

            return text;
        }

        // ---------------------------------------------------------------
        // m21288：拖动 / 位置记忆 / 去掉原版持久监听器
        // ---------------------------------------------------------------

        /// <summary>
        /// 清掉 Button 上的「持久监听器」（Inspector 里挂的 onClick）。
        /// UnityEvent.RemoveAllListeners() 只删脚本添加的监听，Inspector 里的持久监听删不掉，
        /// 于是我们克隆出来的「工具」按钮点下去还会顺带执行原版「建造工具」的 MultiSelectWindowToggle，
        /// 表现就是“打开工具面板会把建造工具面板关掉、还会影响建造工具里的按钮”。
        /// 这里直接把 m_OnClick 换成一个空事件，持久监听一起消失。
        /// </summary>
        private static void ClearPersistentClicks(Button button)
        {
            // 实现统一放在 Core\NativeClick.cs，模块与启动器共用一套
            NativeClick.ClearPersistent(button);
        }

        /// <summary>给面板挂拖动：按住面板空白处或标题即可拖走，位置记在 BepInEx\config\NavalSuite\dock_panel_pos.txt。</summary>
        private static void SetupDrag(GameObject panel, RectTransform rt)
        {
            try
            {
                if (panel == null || rt == null) return;

                Image bg = panel.GetComponent<Image>();
                if (bg != null) bg.raycastTarget = true;

                // 标题/Logo 默认也吃射线，会把拖动事件截走，这里让它们透传
                Transform title = panel.transform.Find("Text_Title");
                if (title != null)
                {
                    Text t = title.GetComponent<Text>();
                    if (t != null) t.raycastTarget = false;
                }
                Transform logo = panel.transform.Find("Image_Logo");
                if (logo != null)
                {
                    Image im = logo.GetComponent<Image>();
                    if (im != null) im.raycastTarget = false;
                }

                PanelDrag drag = panel.GetComponent<PanelDrag>();
                if (drag == null) drag = panel.AddComponent<PanelDrag>();
                drag.Target = rt;
                drag.OnMoved = SavePos;
                Log("面板支持拖动：按住面板空白处或标题就能移动，位置会记在 " + PosFileName + "。");
            }
            catch (Exception ex)
            {
                Warn("面板拖动初始化失败：" + ex.Message);
            }
        }

        private static Vector2 LoadPos()
        {
            try
            {
                string path = Path.Combine(Suite.TableDir, PosFileName);
                if (!File.Exists(path)) return DefaultPos;
                string[] parts = File.ReadAllText(path).Trim().Split(',');
                if (parts.Length != 2) return DefaultPos;
                float x, y;
                if (float.TryParse(parts[0].Trim(), out x) && float.TryParse(parts[1].Trim(), out y))
                {
                    return new Vector2(x, y);
                }
            }
            catch (Exception) { }
            return DefaultPos;
        }

        private static void SavePos(Vector2 pos)
        {
            try
            {
                string path = Path.Combine(Suite.TableDir, PosFileName);
                File.WriteAllText(path, pos.x.ToString("0.#") + "," + pos.y.ToString("0.#"));
            }
            catch (Exception) { }
        }

        private static Sprite PickIcon(Sprite[] icons, int fallbackIndex, params string[] names)
        {
            Sprite[] all = Resources.FindObjectsOfTypeAll<Sprite>();
            for (int n = 0; n < names.Length; n++)
            {
                for (int i = 0; i < all.Length; i++)
                {
                    if (all[i] != null && all[i].name == names[n]) return all[i];
                }
            }
            if (icons != null && icons.Length > 0) return icons[fallbackIndex % icons.Length];
            return null;
        }

        private static Transform FindIconTemplate(Transform content)        {
            string[] names = { "Button_Mirror", "Button_Left", "Button_Front", "Button_TopView" };
            for (int i = 0; i < names.Length; i++)
            {
                Transform t = FindDeep(content, names[i]);
                if (t != null) return t;
            }
            Button any = content.GetComponentInChildren<Button>(true);
            return any != null ? any.transform : null;
        }

        private static Sprite[] CollectIconSprites(Transform content)
        {
            List<Sprite> list = new List<Sprite>();
            if (content == null) return list.ToArray();

            string[] names = { "Button_Mirror", "Button_ShowPlane", "Button_Left", "Button_Front",
                               "Button_TopView", "Button_LocateEdgeCube", "LocationIcons_5", "Button_CounterweightTrim" };
            for (int i = 0; i < names.Length; i++)
            {
                Transform t = FindDeep(content, names[i]);
                if (t == null) continue;
                Transform img = t.Find("Image");
                if (img == null) continue;
                Image image = img.GetComponent<Image>();
                if (image != null && image.sprite != null) list.Add(image.sprite);
            }
            return list.ToArray();
        }

        /// <summary>面板可见性：用户开着 + 原版没有浮层挡着。</summary>
        private static void RefreshVisible()
        {
            bool show = _visible && !VanillaModalOpen();
            if (_panel != null && _panel.activeSelf != show) _panel.SetActive(show);
            if (_toggleLabel != null && _toggleLabel.text != "工具") _toggleLabel.text = "工具";
            RefreshQualityLabel();

            string sig = Signature();
            if (sig != _lastSig)
            {
                _lastSig = sig;
                Log("原版浮层状态：" + sig + "（面板" + (show ? "显示" : "隐藏") + "）");
            }
        }

        private static string Signature()
        {
            return "仓库=" + BaseOpened(UI_InventoryPanel.Instance)
                 + " 编队=" + BaseOpened(UI_SquadronPanel.Instance)
                 + " 航空器=" + BaseOpened(UI_AircraftPanel.Instance);
        }

        /// <summary>是否有原版模态面板打开。</summary>
        internal static bool ModalOpen()
        {
            try
            {
                if (DockModal.Open()) return true;
                
            }
            catch (Exception) { }
            return false;
        }

        private static bool VanillaModalOpen()
        {
            return ModalOpen();
        }

        private static bool BaseOpened(UI_BasePanel panel)
        {
            try { return panel != null && panel.opened; } catch (Exception) { return false; }
        }

        /// <summary>开发者工具条（左上 Build: 1926 那排圆形图标，Zig_DeveloperCanvas）。不显示时这里可以把它拉出来。</summary>
        private static void EnsureDevToolbar()
        {
            try
            {
                GameObject dev = FindDevCanvas();
                if (dev == null)
                {
                    Warn("没找到游戏自带的开发者画布（Zig_DeveloperCanvas），当前场景可能确实没有这个对象。");
                    return;
                }

                if (!dev.activeSelf) dev.SetActive(true);
                CanvasGroup group = dev.GetComponent<CanvasGroup>();
                if (group != null)
                {
                    group.alpha = 1f;
                    group.interactable = true;
                    group.blocksRaycasts = true;
                }

                bool expanded = false;
                if (dev != null)
                {
                    Component c = dev.GetComponent(dev.GetType());
                    if (c == null)
                    {
                        MonoBehaviour[] all = dev.GetComponents<MonoBehaviour>();
                        for (int i = 0; i < all.Length; i++)
                        {
                            if (all[i] != null && all[i].GetType().Name == "Zig_DeveloperCanvas") { c = all[i]; break; }
                        }
                    }
                    if (c != null)
                    {
                        System.Reflection.MethodInfo m = c.GetType().GetMethod("SetToolbarExpanded",
                            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                        if (m != null)
                        {
                            try { m.Invoke(c, new object[] { true }); expanded = true; } catch (Exception) { }
                        }
                    }
                }

                Log("开发者工具条：" + DescribeDev(dev) + (expanded ? "，已展开工具条" : ""));
            }
            catch (Exception ex)
            {
                Warn("拉出开发者工具条失败：" + ex.Message);
            }
        }

        private static void LogEnvironment()
        {
            try
            {
                GameObject dev = FindDevCanvas();
                Log("当前分辨率 " + Screen.width + "x" + Screen.height + "；开发者画布：" + DescribeDev(dev));
            }
            catch (Exception) { }
        }

        private static string DescribeDev(GameObject dev)
        {
            if (dev == null) return "没有找到";
            CanvasGroup group = dev.GetComponent<CanvasGroup>();
            string alpha = group != null ? group.alpha.ToString("F2") : "无CanvasGroup";
            string active = dev.activeInHierarchy ? "激活" : "未激活";
            return "找到（" + active + "，alpha=" + alpha + "）";
        }

        private static GameObject FindDevCanvas()
        {
            MonoBehaviour[] all = Resources.FindObjectsOfTypeAll<MonoBehaviour>();
            for (int i = 0; i < all.Length; i++)
            {
                MonoBehaviour mb = all[i];
                if (mb == null) continue;
                if (mb.GetType().Name == "Zig_DeveloperCanvas") return mb.gameObject;
            }
            return null;
        }

        private static string CountText()
        {
            return Modules.Builder.BuilderMultiSelect.ShowSelectionCount ? "已选数" : "已选关";
        }

        /// <summary>刷新已选数量文本。</summary>
        internal static void RefreshCountLabel()
        {
            if (_countLabel != null) _countLabel.text = CountText();
        }

        private static string QualityText()
        {
            try
            {
                return NavalSuite.Modules.Perf.RenderQualityBoost.Enabled
                    ? "画质 " + NavalSuite.Modules.Perf.RenderQualityBoost.Describe()
                    : "画质 关";
            }
            catch { return "画质"; }
        }

        /// <summary>刷新画质文本。</summary>
        internal static void RefreshQualityLabel()
        {
            if (_qualityLabel != null) _qualityLabel.text = QualityText();
        }

        private static Transform FindDeep(Transform root, string name)
        {
            if (root == null) return null;
            if (root.name == name) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform found = FindDeep(root.GetChild(i), name);
                if (found != null) return found;
            }
            return null;
        }

        /// <summary>克隆来的原版 Text 上挂着 UguiAutoTranslation / TranslationInfo，会按原文案自动回写，必须摘掉。</summary>
        private static void FixZigTip(GameObject go, string text)
        {
            try
            {
                UI_ZigButton zig = go.GetComponent<UI_ZigButton>();
                if (zig == null) zig = go.GetComponentInChildren<UI_ZigButton>(true);
                if (zig != null)
                {
                    zig.tip = text;
                    zig.needTranslation = false;
                }
            }
            catch (Exception) { }
        }

        private static void StripAutoTranslations(GameObject root)
        {
            if (root == null) return;
            MonoBehaviour[] comps = root.GetComponentsInChildren<MonoBehaviour>(true);
            for (int i = 0; i < comps.Length; i++)
            {
                MonoBehaviour c = comps[i];
                if (c == null) continue;
                string n = c.GetType().Name;
                if (n == "UguiAutoTranslation" || n == "TranslationInfo" || n == "UI_ToolTipProvider")
                {
                    c.enabled = false;
                    UnityEngine.Object.Destroy(c);
                }
            }
        }

        private static Text SetChildText(Transform root, string childName, string text)
        {
            Transform child = root.Find(childName);
            if (child == null) child = FindDeep(root, childName);
            if (child == null) return null;
            Text label = child.GetComponent<Text>();
            if (label == null) label = child.GetComponentInChildren<Text>(true);
            if (label != null) label.text = text;
            return label;
        }

        private static void DestroyAll()
        {
            if (_panel != null) { UnityEngine.Object.Destroy(_panel); _panel = null; }
            if (_toggleButton != null) { UnityEngine.Object.Destroy(_toggleButton); _toggleButton = null; }
            _countLabel = null;
            _qualityLabel = null;
            _toggleLabel = null;
            _visible = false;
            _lastSig = null;
        }

        private static void Log(string message)
        {
            if (Suite.Log != null) Suite.Log.LogInfo(LogTag + message);
        }

        private static void Warn(string message)
        {
            if (Suite.Log != null) Suite.Log.LogWarning(LogTag + message);
        }
    }
}
