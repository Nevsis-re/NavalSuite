# 原版 UI 组件（NaS 开发库）

这两个文件是 NaSFoundation 随包提供的「原版面板 UI 组件」，把游戏自己的界面预制体（`Image_BuildTools`
面板、`Image_Button` 按钮、`Image_text` 文本、`Image_Toggle` 开关、`InputField` 输入框）封装成可以直接
new 出来的控件，所以做出来的面板和游戏里的「设置 / 建造工具」长得一模一样（同一套圆角、底色、字体、
描边、悬停高亮、橙色按下色）。

- `VanillaUi.cs` —— uGUI 版组件库：`CreatePanel / Label / Button / Toggle / Input / Place / SetTip`
- `VanillaSkin.cs` —— IMGUI 版皮肤：给还会用 `GUI.Window / GUILayout` 的旧面板套原版配色与字体

## 用法

1. 在启动器「开发库」页点「安装开发库」，这里的三项会复制到 `BepInEx\NaSDev\refs\`；
2. 或直接点「生成模板工程」：模板里会带 `ui\VanillaUi.cs`、`ui\VanillaSkin.cs`、`UiExample.cs`，
   `build.ps1` 已经把中文注释里的引用与 Unity UI 模块加好了；
3. 自己的代码里（同一个程序集内，`internal` 直接可用）：

```csharp
private VanillaUi.Panel _panel;

_panel = VanillaUi.CreatePanel("我的面板", 320f, 120f, 420f, 260f, delegate { /* 关闭回调 */ });
if (_panel != null)
{
    VanillaUi.Label(_panel, 12f, 30f, 396f, 22f, "原版字体与配色的文本", 13);
    VanillaUi.Toggle(_panel, 12f, 60f, 260f, 24f, "一个原版开关", true, delegate (bool on) { /* … */ });
    VanillaUi.Input(_panel, 12f, 92f, 240f, 26f, "可编辑文本", delegate (string v) { /* … */ });
    VanillaUi.Button(_panel, 12f, 130f, 140f, 30f, "原版按钮", delegate { /* … */ });
}
```

坐标按 1920×1080、左上角原点给，`VanillaUi.Place` 内部会换算成锚点 `(0,1)` 的 `anchoredPosition`。

## 注意

- 组件库要求游戏里已经存在 `UI_ModifyPanel.Instance` 与 `Builder_Camera.instance.multiSelectWindow`
  （也就是在船坞里）；在主菜单里调用会返回 `null`，请等到进了船坞再建面板。
- 克隆出来的控件上会带着原版的 `UguiAutoTranslation` / `TranslationInfo` 自动翻译组件，`VanillaUi`
  已经自动禁用并销毁，所以中文文案不会被改回原 key；如果你自己 new 文本，也记得这样处理。
- 用 `VanillaSkin.Skin` 只影响 `GUI.*` 的 IMGUI 绘制：用法是
  `GUISkin old = GUI.skin; GUI.skin = VanillaSkin.Skin; … GUI.skin = old;`，别直接改全局 `GUI.skin.font`。
- 这些源码可以任意复制进你自己的 mod 工程（编进你自己的 dll），不会和 NavalSuite 冲突；也可以直接引用
  `VanillaUi.LogHook = msg => Logger.LogInfo(msg);` 把日志接到你自己的 logger 上。
