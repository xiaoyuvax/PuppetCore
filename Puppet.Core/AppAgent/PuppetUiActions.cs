using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Puppet.Core.Describe;

namespace Puppet.Core.AppAgent
{
    /// <summary>UI 窗口态（跨平台语义：WinForms FormWindowState / WPF WindowState / 浏览器窗口）。</summary>
    public enum PuppetWindowState
    {
        /// <summary>正常（非最大化/最小化）。</summary>
        Normal,
        /// <summary>最大化。</summary>
        Maximized,
        /// <summary>最小化。</summary>
        Minimized
    }

    /// <summary>一个显示器的信息（跨平台：WinForms Screen / WPF SystemParameters / 浏览器 screen）。</summary>
    public sealed class PuppetScreen
    {
        /// <summary>设备名（如 \\.\DISPLAY1）。</summary>
        public string DeviceName { get; init; }
        /// <summary>是否主显示器。</summary>
        public bool Primary { get; init; }
        /// <summary>屏幕边界（物理像素）。</summary>
        public int X { get; init; }
        /// <summary>屏幕边界（物理像素）。</summary>
        public int Y { get; init; }
        /// <summary>屏幕宽（物理像素）。</summary>
        public int Width { get; init; }
        /// <summary>屏幕高（物理像素）。</summary>
        public int Height { get; init; }
        /// <summary>工作区（去掉任务栏等）。</summary>
        public int WorkX { get; init; }
        /// <summary>工作区（去掉任务栏等）。</summary>
        public int WorkY { get; init; }
        /// <summary>工作区宽。</summary>
        public int WorkWidth { get; init; }
        /// <summary>工作区高。</summary>
        public int WorkHeight { get; init; }
        /// <summary>该屏的 Windows/系统缩放比（96 DPI = 1.0）；DIP 换算与跨屏摆放用。未提供时按 1.0。</summary>
        public double Scale { get; init; } = 1.0;
    }

    /// <summary>
    /// UI 元素能力（几何 + 可见性/可用性）。坐标语义由适配器定义：
    /// WinForms 的 Form.Bounds 是屏幕坐标，Control.Bounds 是父容器坐标。
    /// 由平台包（WinForms/WPF/Web）实现，或由宿主自行实现。
    /// </summary>
    public interface IPuppetUiElement
    {
        /// <summary>元素左上角 X（坐标语义由适配器定义）。</summary>
        int X { get; }
        /// <summary>元素左上角 Y。</summary>
        int Y { get; }
        /// <summary>元素宽。</summary>
        int Width { get; }
        /// <summary>元素高。</summary>
        int Height { get; }
        /// <summary>是否可见。</summary>
        bool Visible { get; set; }
        /// <summary>是否可用（Enabled）。</summary>
        bool Enabled { get; set; }
        /// <summary>移动元素到 (x, y)。</summary>
        void Move(int x, int y);
        /// <summary>缩放元素到 (width, height)。</summary>
        void Resize(int width, int height);
        /// <summary>同时设置位置与大小。</summary>
        void SetBounds(int x, int y, int width, int height);
        /// <summary>把键盘焦点移到该元素。</summary>
        void Focus();
    }

    /// <summary>
    /// 窗口能力（Form / Window / 浏览器窗口）：在 UI 元素之上加窗口态 / 激活 / 置顶 / 标题 / 透明度 / 关闭。
    /// </summary>
    public interface IPuppetWindow : IPuppetUiElement
    {
        /// <summary>窗口态（Normal/Maximized/Minimized）。</summary>
        PuppetWindowState WindowState { get; set; }
        /// <summary>是否置顶（常驻最前）。</summary>
        bool TopMost { get; set; }
        /// <summary>窗口标题。</summary>
        string Title { get; set; }
        /// <summary>窗口不透明度（0.0 全透明 ~ 1.0 不透明）。</summary>
        double Opacity { get; set; }
        /// <summary>激活（前置）窗口。</summary>
        void Activate();
        /// <summary>关闭窗口。</summary>
        void Close();
    }

    /// <summary>
    /// DIP 几何能力（可选，由平台包实现）：Agent 按 **DIP**（96 DPI 逻辑像素）传坐标，
    /// 实现方按**目标屏自己的缩放比**换算，跨屏 DPI 不同时不会把主屏系数套到别的屏上。
    /// 坐标参考系：窗口 = 目标屏工作区左上角；控件 = 父容器左上角（screen 忽略）。
    /// 不支持时（未实现本接口）框架不发布 DIP action，避免发布无法兑现的能力。
    /// </summary>
    public interface IPuppetUiDpi
    {
        /// <summary>按 DIP 移动；screen = Screens 里的屏索引，-1 = 当前屏。</summary>
        OperationResult MoveDip(int x, int y, int screen);

        /// <summary>按 DIP 缩放（保持位置，用元素自身所在屏/容器的缩放比）。</summary>
        OperationResult ResizeDip(int width, int height);

        /// <summary>按 DIP 同时设置位置与大小；screen 决定用哪块屏的缩放比。</summary>
        OperationResult SetBoundsDip(int x, int y, int width, int height, int screen);
    }

    /// <summary>
    /// 截屏能力：把自身（窗口/元素）当前绘制结果渲染为 PNG 产物。
    /// 这是**应用侧自身的映像**——只读取本程序已绘制的像素，不捕获桌面、不读取其他窗口、
    /// 不遮挡任何界面，因此与用户操作互不干扰；多屏环境下也不会产生整屏尺寸的巨图。
    /// 由平台包实现（WinForms / WPF 等），或由宿主自行实现。
    /// </summary>
    public interface IPuppetCapture
    {
        /// <summary>
        /// 截取像素为 PNG 产物。
        /// region 语义：x/y 相对该元素左上角；width/height &lt;= 0 表示整个元素。
        /// </summary>
        PuppetArtifact Capture(int x, int y, int width, int height);
    }

    /// <summary>
    /// B 面「UI 基础 action」：由 Puppet.Core 定义**能力抽象**（UI 无关），平台包注入解析器把实例
    /// 适配为 <see cref="IPuppetUiElement"/> / <see cref="IPuppetWindow"/>；框架据此**自动 Actionize**
    /// （宿主无需逐窗体声明）。无 UI 能力的类型不受影响（Actionize 依旧完整，只是没有几何类基础 action）。
    /// 原则：**仅 GUI 才有的基础操作默认 Actionize**。
    /// 与 UI 平台无关——WinForms（Form/Control）、WPF（Window/FrameworkElement）、Web（DOM rect / CSS display / fullscreen）
    /// 都可提供适配。
    /// 另提供 A 面**合成方法**（UI 基础 action + <see cref="CaptureAction"/>，1.3.1 起）：经 <see cref="DescribeSynthetic"/> 进 /agent/describe、
    /// 经 <see cref="InvokeSynthetic"/> 由 /agent/invoke 分派（探测用途，刻意不进 B 面 manifest）。
    /// </summary>
    public static class PuppetUiActions
    {
        /// <summary>平台包注入：实例 → UI 元素能力（返回 null 表示该实例无 UI 能力）。</summary>
        public static Func<object, IPuppetUiElement> UiElementResolver { get; set; }

        /// <summary>平台包注入：实例 → 窗口能力（返回 null 表示非窗口）。</summary>
        public static Func<object, IPuppetWindow> WindowResolver { get; set; }

        /// <summary>宿主注入：关闭前确认（owner, text, caption）→ 是否继续；未注入时按安全默认（false）拒绝。</summary>
        public static Func<object, string, string, bool> Confirm { get; set; }

        /// <summary>平台包注入：枚举显示器（供 Agent 了解单屏/多屏环境）。未注入则不提供屏幕 state。</summary>
        public static Func<IReadOnlyList<PuppetScreen>> ScreensProvider { get; set; }

        /// <summary>平台包注入：实例 → 截屏能力（返回 null 表示该实例不支持截屏，A 面不提供 <see cref="CaptureAction"/>）。</summary>
        public static Func<object, IPuppetCapture> CaptureResolver { get; set; }

        // ---- action 名（稳定契约）----
        /// <summary>移动 UI 元素到 (x, y)。</summary>
        public const string MoveAction = "MoveAction";
        /// <summary>缩放 UI 元素到 (width, height)。</summary>
        public const string ResizeAction = "ResizeAction";
        /// <summary>同时设置位置与大小。</summary>
        public const string SetBoundsAction = "SetBoundsAction";
        /// <summary>设置 UI 元素可见性。</summary>
        public const string SetVisibleAction = "SetVisibleAction";
        /// <summary>设置 UI 元素可用性。</summary>
        public const string SetEnabledAction = "SetEnabledAction";
        /// <summary>设置窗口状态（max/min/normal）。</summary>
        public const string SetWindowStateAction = "SetWindowStateAction";
        /// <summary>激活（前置）窗口。</summary>
        public const string ActivateAction = "ActivateAction";
        /// <summary>关闭窗口。</summary>
        public const string CloseWindowAction = "CloseWindowAction";
        /// <summary>把键盘焦点移到 UI 元素。</summary>
        public const string FocusAction = "FocusAction";
        /// <summary>设置窗口置顶（常驻最前）。</summary>
        public const string SetTopMostAction = "SetTopMostAction";
        /// <summary>设置窗口标题。</summary>
        public const string SetTitleAction = "SetTitleAction";
        /// <summary>设置窗口不透明度（0.0~1.0）。</summary>
        public const string SetOpacityAction = "SetOpacityAction";
        /// <summary>按 DIP 移动（跨屏 DPI 各用各的系数；需适配器实现 <see cref="IPuppetUiDpi"/>）。</summary>
        public const string MoveDipAction = "MoveDipAction";
        /// <summary>按 DIP 缩放（保持位置）。</summary>
        public const string ResizeDipAction = "ResizeDipAction";
        /// <summary>按 DIP 同时设置位置与大小。</summary>
        public const string SetBoundsDipAction = "SetBoundsDipAction";
        /// <summary>截取自身像素为 PNG（A 面合成方法；非实例成员，刻意不进 B 面 manifest）。</summary>
        public const string CaptureAction = "CaptureAction";

        internal const string GroupName = "UI";

        /// <summary>该实例适用的 UI 基础 action 清单（无 UI 能力返回空）。供 Actionize 追加到 manifest。</summary>
        public static List<ActionizePolicy.ActionMember> ForInstance(object instance)
        {
            var list = new List<ActionizePolicy.ActionMember>();
            if (instance == null) return list;

            bool hasElement = UiElementResolver?.Invoke(instance) != null;
            bool hasWindow = WindowResolver?.Invoke(instance) != null;
            if (!hasElement && !hasWindow) return list;

            if (hasElement)
            {
                list.Add(Base(MoveAction, "移动 UI 元素到 (x, y)（坐标语义见适配器：窗口为屏幕坐标，控件为父容器坐标）",
                    P("x", "integer", "目标 X"), P("y", "integer", "目标 Y")));
                list.Add(Base(ResizeAction, "缩放 UI 元素到 (width, height)",
                    P("width", "integer", "目标宽"), P("height", "integer", "目标高")));
                list.Add(Base(SetBoundsAction, "同时设置位置与大小",
                    P("x", "integer", "目标 X"), P("y", "integer", "目标 Y"),
                    P("width", "integer", "目标宽"), P("height", "integer", "目标高")));
                list.Add(Base(SetVisibleAction, "设置 UI 元素可见性", P("visible", "boolean", "是否可见")));
                list.Add(Base(SetEnabledAction, "设置 UI 元素可用性", P("enabled", "boolean", "是否可用")));
                list.Add(Base(FocusAction, "把键盘焦点移到该 UI 元素"));
            }
            if (hasWindow)
            {
                list.Add(Base(SetWindowStateAction, "设置窗口状态", P("state", "string", "max | min | normal")));
                list.Add(Base(ActivateAction, "激活（前置）窗口"));
                list.Add(Base(SetTopMostAction, "设置窗口置顶（常驻最前）", P("on", "boolean", "true=置顶；false=取消置顶")));
                list.Add(Base(SetTitleAction, "设置窗口标题", P("title", "string", "新标题")));
                list.Add(Base(SetOpacityAction, "设置窗口不透明度", P("opacity", "number", "0.0 全透明 ~ 1.0 不透明")));
                list.Add(Base(CloseWindowAction, "关闭窗口",
                    P("confirm", "boolean", "true=直接关闭；false/null=需用户确认（Agent 上下文按安全默认取消）", required: false)));
            }

            // DIP 几何（可选能力）：只有适配器实现了 IPuppetUiDpi 才发布，避免发布兑现不了的动作
            if (UiElementResolver?.Invoke(instance) is IPuppetUiDpi)
            {
                list.Add(Base(MoveDipAction,
                    "按 DIP 移动（96 DPI 逻辑像素）。x/y 相对目标屏工作区左上角；跨屏 DPI 不同时用目标屏自己的缩放比，"
                    + "不要拿主屏系数套别的屏。先读 Screens state 拿各屏 scale 与 work 区",
                    P("x", "integer", "目标 X（DIP）"), P("y", "integer", "目标 Y（DIP）"),
                    P("screen", "integer", "目标屏索引（见 Screens）；省略/-1 = 当前屏", required: false)));
                list.Add(Base(ResizeDipAction,
                    "按 DIP 缩放（保持位置，用元素所在屏/容器的缩放比）",
                    P("width", "integer", "目标宽（DIP）"), P("height", "integer", "目标高（DIP）")));
                list.Add(Base(SetBoundsDipAction,
                    "按 DIP 同时设置位置与大小；x/y 相对 screen 的工作区左上角，宽高按该屏缩放比换算",
                    P("x", "integer", "目标 X（DIP）"), P("y", "integer", "目标 Y（DIP）"),
                    P("width", "integer", "目标宽（DIP）"), P("height", "integer", "目标高（DIP）"),
                    P("screen", "integer", "目标屏索引（见 Screens）；省略/-1 = 当前屏", required: false)));
            }
            return list;
        }

        /// <summary>
        /// 合成 state：屏幕环境（仅 UI 能力实例；ScreensProvider 未注入则不提供）。
        /// Agent 据此知道单屏/多屏及各屏几何，从而把窗口摆到指定屏幕。
        /// </summary>
        internal static List<ActionizePolicy.StateMember> StatesForInstance(object instance)
        {
            var list = new List<ActionizePolicy.StateMember>();
            if (instance == null || ScreensProvider == null) return list;
            if (UiElementResolver?.Invoke(instance) == null && WindowResolver?.Invoke(instance) == null) return list;

            list.Add(new ActionizePolicy.StateMember
            {
                Name = "ScreenCount",
                Desc = "显示器数量（1=单屏，>1=多屏）",
                TypeName = "integer",
                Source = "base",
                ValueProvider = _ => ScreensProvider()?.Count ?? 0
            });
            list.Add(new ActionizePolicy.StateMember
            {
                Name = "Screens",
                Desc = "显示器列表：索引、设备名、边界、工作区、主屏标记（Agent 据此定位目标屏幕）",
                TypeName = "string",
                Source = "base",
                ValueProvider = _ => FormatScreens(ScreensProvider())
            });
            return list;
        }

        /// <summary>A 面查询合成 state（GUI 实例的 ScreenCount/Screens 等）：命中即返回当前值与类型名。</summary>
        public static bool TryGetSyntheticState(object instance, string path, out object value, out string typeName)
        {
            value = null;
            typeName = null;
            if (instance == null || string.IsNullOrEmpty(path) || path.IndexOf('.') >= 0) return false;
            var state = StatesForInstance(instance)
                .FirstOrDefault(s => string.Equals(s.Name, path, StringComparison.Ordinal));
            if (state == null) return false;
            value = state.ValueProvider?.Invoke(instance);
            typeName = state.TypeName == "integer" ? typeof(int).FullName
                : state.TypeName == "number" ? typeof(double).FullName
                : typeof(string).FullName;
            return true;
        }

        private static string FormatScreens(IReadOnlyList<PuppetScreen> screens)
        {
            if (screens == null || screens.Count == 0) return "";
            return string.Join("; ", screens.Select((s, i) =>
                $"[{i}] {s.DeviceName} scale={s.Scale:0.##} bounds={s.X},{s.Y},{s.Width}x{s.Height} " +
                $"work={s.WorkX},{s.WorkY},{s.WorkWidth}x{s.WorkHeight}{(s.Primary ? " primary" : "")}"));
        }

        /// <summary>执行 UI 基础 action；返回 null 表示 actionName 不是 UI 基础 action。</summary>
        public static OperationResult Execute(object instance, string actionName, IDictionary<string, object> args)
        {
            args ??= new Dictionary<string, object>();
            var element = UiElementResolver?.Invoke(instance);
            var window = WindowResolver?.Invoke(instance);

            int Int(string k) => Convert.ToInt32(args.TryGetValue(k, out var v) && v != null ? v : 0);
            int IntOr(string k, int fallback) =>
                args.TryGetValue(k, out var v) && v != null ? Convert.ToInt32(v) : fallback;
            bool Bool(string k) => args.TryGetValue(k, out var v) && v is bool b && b;

            switch (actionName)
            {
                case MoveAction:
                    if (element == null) return OperationResult.Failure("该实例不支持 UI 元素操作");
                    element.Move(Int("x"), Int("y"));
                    return OperationResult.Success($"已移动到 ({element.X}, {element.Y})", Geometry(element));

                case ResizeAction:
                    if (element == null) return OperationResult.Failure("该实例不支持 UI 元素操作");
                    if (Int("width") <= 0 || Int("height") <= 0) return OperationResult.Failure("宽高必须为正整数");
                    element.Resize(Int("width"), Int("height"));
                    return OperationResult.Success($"已缩放到 {element.Width}×{element.Height}", Geometry(element));

                case SetBoundsAction:
                    if (element == null) return OperationResult.Failure("该实例不支持 UI 元素操作");
                    if (Int("width") <= 0 || Int("height") <= 0) return OperationResult.Failure("宽高必须为正整数");
                    element.SetBounds(Int("x"), Int("y"), Int("width"), Int("height"));
                    return OperationResult.Success($"已设为 ({element.X}, {element.Y}, {element.Width}×{element.Height})", Geometry(element));

                case SetVisibleAction:
                    if (element == null) return OperationResult.Failure("该实例不支持 UI 元素操作");
                    element.Visible = Bool("visible");
                    return OperationResult.Success($"可见性已设为 {element.Visible}");

                case SetEnabledAction:
                    if (element == null) return OperationResult.Failure("该实例不支持 UI 元素操作");
                    element.Enabled = Bool("enabled");
                    return OperationResult.Success($"可用性已设为 {element.Enabled}");

                case SetWindowStateAction:
                    if (window == null) return OperationResult.Failure("该实例不是窗口");
                    string state = (args.TryGetValue("state", out var sv) ? sv?.ToString() : "")?.Trim().ToLowerInvariant();
                    switch (state)
                    {
                        case "max" or "maximize" or "maximized" or "最大化":
                            window.WindowState = PuppetWindowState.Maximized; break;
                        case "min" or "minimize" or "minimized" or "最小化":
                            window.WindowState = PuppetWindowState.Minimized; break;
                        case "normal" or "restore" or "restored" or "还原" or "正常":
                            window.WindowState = PuppetWindowState.Normal; break;
                        default:
                            return OperationResult.Failure($"未知窗口状态「{state}」（可用 max/min/normal）");
                    }
                    return OperationResult.Success($"窗口状态已设为 {window.WindowState}", Geometry(element));

                case ActivateAction:
                    if (window == null) return OperationResult.Failure("该实例不是窗口");
                    window.Activate();
                    return OperationResult.Success("窗口已激活");

                case CloseWindowAction:
                    if (window == null) return OperationResult.Failure("该实例不是窗口");
                    bool? confirm = args.TryGetValue("confirm", out var cv) && cv is bool cb ? cb : (bool?)null;
                    if (confirm == false) return OperationResult.Failure("已取消关闭");
                    if (confirm != true)
                    {
                        bool proceed = Confirm != null && Confirm(instance, "确定关闭该窗口吗？", "关闭窗口");
                        if (!proceed) return OperationResult.Failure("需用户确认：请先征得用户同意再传 confirm=true");
                    }
                    window.Close();
                    return OperationResult.Success("窗口已关闭");

                case FocusAction:
                    if (element == null) return OperationResult.Failure("该实例不支持 UI 元素操作");
                    element.Focus();
                    return OperationResult.Success("已聚焦该 UI 元素");

                case SetTopMostAction:
                    if (window == null) return OperationResult.Failure("该实例不是窗口");
                    window.TopMost = Bool("on");
                    return OperationResult.Success($"置顶已设为 {window.TopMost}");

                case SetTitleAction:
                    if (window == null) return OperationResult.Failure("该实例不是窗口");
                    window.Title = args.TryGetValue("title", out var tv) ? tv?.ToString() : null;
                    return OperationResult.Success($"窗口标题已设为「{window.Title}」");

                case SetOpacityAction:
                    if (window == null) return OperationResult.Failure("该实例不是窗口");
                    double op = args.TryGetValue("opacity", out var ov) && ov != null ? Convert.ToDouble(ov) : 1.0;
                    if (op < 0 || op > 1) return OperationResult.Failure("opacity 必须在 0.0~1.0 之间");
                    window.Opacity = op;
                    return OperationResult.Success($"窗口不透明度已设为 {window.Opacity:0.##}");

                case MoveDipAction:
                case ResizeDipAction:
                case SetBoundsDipAction:
                {
                    if (element is not IPuppetUiDpi dip)
                        return OperationResult.Failure("该实例不支持 DIP 几何操作");
                    if (actionName == ResizeDipAction)
                    {
                        if (Int("width") <= 0 || Int("height") <= 0) return OperationResult.Failure("宽高必须为正");
                        return dip.ResizeDip(Int("width"), Int("height"));
                    }
                    if (actionName == MoveDipAction)
                        return dip.MoveDip(Int("x"), Int("y"), IntOr("screen", -1));
                    if (Int("width") <= 0 || Int("height") <= 0) return OperationResult.Failure("宽高必须为正");
                    return dip.SetBoundsDip(Int("x"), Int("y"), Int("width"), Int("height"), IntOr("screen", -1));
                }

                default:
                    return null;
            }
        }

        // ---- A 面合成方法桥（/agent/describe · /agent/invoke）----
        // describe 与 invoke 共用同一份参数顺序表（A 面按位置绑定），改这里两处同时生效。

        private static readonly (string Name, string Summary)[] CaptureParams =
        {
            ("x", "区域左上角 X（相对该元素左上角）；省略 = 0"),
            ("y", "区域左上角 Y（相对该元素左上角）；省略 = 0"),
            ("width", "区域宽；<=0 或省略 = 整个元素"),
            ("height", "区域高；<=0 或省略 = 整个元素")
        };

        /// <summary>A 面 describe 合成成员：该实例可提供的框架合成方法（无截屏能力返回空表）。</summary>
        public static List<MethodDesc> DescribeSynthetic(object instance)
        {
            var list = new List<MethodDesc>();
            if (instance == null) return list;

            // UI 基础 action（1.3.1 起进 A 面 describe：与 B 面同一份 ForInstance 清单，执行走 Execute）
            foreach (var ba in ForInstance(instance))
                list.Add(new MethodDesc
                {
                    Name = ba.Name,
                    ReturnType = typeof(OperationResult).FullName,
                    Summary = ba.Desc,
                    SummarySource = InfoSource.PuppetDescription,
                    Parameters = (ba.Params ?? new List<ActionizePolicy.ParamInfo>()).Select(p => new ParamDesc
                    {
                        Name = p.Name,
                        Type = p.Type,
                        Summary = p.Desc,
                        SummarySource = InfoSource.PuppetDescription,
                        IsOptional = !p.Required
                    }).ToList()
                });

            if (CaptureResolver?.Invoke(instance) == null) return list;
            list.Add(new MethodDesc
            {
                Name = CaptureAction,
                ReturnType = typeof(PuppetArtifact).FullName,
                Summary = "截取本窗口/元素当前绘制结果为 PNG（应用侧自身映像：不捕获桌面、不遮挡界面、不与用户操作冲突；"
                        + "多屏下也不会产生整屏尺寸大图）。返回 base64 图像，解码即得 PNG。",
                SummarySource = InfoSource.PuppetDescription,
                Parameters = CaptureParams.Select(p => new ParamDesc
                {
                    Name = p.Name,
                    Type = typeof(int).FullName,
                    Summary = p.Summary,
                    SummarySource = InfoSource.PuppetDescription,
                    IsOptional = true
                }).ToList()
            });
            return list;
        }

        /// <summary>A 面 invoke 判定：该实例的该方法名是否为框架合成方法（命中才走 <see cref="InvokeSynthetic"/>）。</summary>
        public static bool IsSynthetic(object instance, string methodName)
        {
            if (instance == null) return false;
            if (methodName == CaptureAction) return CaptureResolver?.Invoke(instance) != null;
            return IsUiBaseActionName(methodName)
                && (UiElementResolver?.Invoke(instance) != null || WindowResolver?.Invoke(instance) != null);
        }

        private static bool IsUiBaseActionName(string methodName) => methodName is MoveAction or ResizeAction
            or SetBoundsAction or SetVisibleAction or SetEnabledAction or SetWindowStateAction
            or ActivateAction or CloseWindowAction or FocusAction or SetTopMostAction
            or SetTitleAction or SetOpacityAction or MoveDipAction or ResizeDipAction or SetBoundsDipAction;

        /// <summary>
        /// A 面 invoke 执行框架合成方法（参数位置与 <see cref="DescribeSynthetic"/> 一致；UI 基础 action 返回 OperationResult，CaptureAction 返回产物）。
        /// 返回产物；失败抛异常，由调用方按 A 面既有错误形状（ok/err/stack）返回。调用方须先用 <see cref="IsSynthetic"/> 判定。
        /// </summary>
        public static object InvokeSynthetic(object instance, string methodName, object[] args)
        {
            if (methodName != CaptureAction)
            {
                // UI 基础 action：与 describe 同一份 ForInstance 参数表，A 面按位置绑定后执行（args 为 JSON 反序列化对象，需解包）
                var member = ForInstance(instance).FirstOrDefault(a => a.Name == methodName);
                if (member == null) throw new InvalidOperationException($"该实例不支持此合成方法：{methodName}");
                var bound = new Dictionary<string, object>();
                for (int i = 0; i < (member.Params?.Count ?? 0); i++)
                    if (args != null && i < args.Length && args[i] != null)
                        bound[member.Params[i].Name] = UnwrapJson(args[i]);
                var op = Execute(instance, methodName, bound);
                if (op == null) throw new InvalidOperationException($"该实例不支持此 UI action：{methodName}");
                return op;
            }
            var capture = CaptureResolver?.Invoke(instance);
            if (capture == null) throw new InvalidOperationException("该实例不支持截屏");

            int At(int i)
            {
                if (i >= (args?.Length ?? 0) || args[i] == null) return 0;
                if (args[i] is JsonNode jt) return jt.Deserialize<int>(Serialization.Json.Compact);
                return Convert.ToInt32(args[i]);
            }

            var artifact = capture.Capture(At(0), At(1), At(2), At(3));
            if (artifact == null) throw new InvalidOperationException("截屏适配器未返回图像");
            return artifact;
        }

        private static object UnwrapJson(object v)
        {
            if (v is not JsonNode node) return v;
            // 合成动作的参数按原语类型回填：反序列化成 object 会得到 JsonElement，
            // Bool("on") 这类 `is bool` 判断会静默落到默认值（实测置顶测试因此失败）。
            if (node is JsonValue value)
            {
                if (value.TryGetValue(out bool b)) return b;
                if (value.TryGetValue(out int i)) return i;
                if (value.TryGetValue(out long l)) return l;
                if (value.TryGetValue(out double d)) return d;
                if (value.TryGetValue(out decimal m)) return m;
                if (value.TryGetValue(out string s)) return s;
            }
            return node.Deserialize<object>(Serialization.Json.Compact);
        }

        private static string Geometry(IPuppetUiElement e)
            => e == null ? null : $"{e.X},{e.Y},{e.Width},{e.Height}";

        private static ActionizePolicy.ActionMember Base(string name, string desc, params ActionizePolicy.ParamInfo[] ps)
            => new()
            {
                Name = name,
                Method = null,
                Desc = desc,
                Group = GroupName,
                Params = ps.ToList(),
                Source = "base",
                BaseAction = name
            };

        private static ActionizePolicy.ParamInfo P(string name, string type, string desc, bool required = true)
            => new() { Name = name, Type = type, Desc = desc, Required = required, Sensitive = false };
    }
}
