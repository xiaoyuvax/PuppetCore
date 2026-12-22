using System.ComponentModel;
using System.Reflection;
using Puppet.Core.Serialization;

namespace Puppet.Core.WinForms
{
    /// <summary>
    /// WinForm 窗体控件树遍历与控件操作扩展。
    /// 提供 DescribeControls（控件能力描述）和 InvokeControl（控件操作）。
    /// 除 Control 树外，还枚举 ToolStrip/MenuStrip/StatusStrip 里的 ToolStripItem（工具栏按钮、菜单项
    /// 都不是 Control，纯控件树遍历不到——实测盲区：tsbUpload 这类工具栏按钮对 /agent/control 不可见）。
    /// </summary>
    public static class FormAgentExtensions
    {
        /// <summary>枚举窗体所有可操作控件及其状态（Control 树 + ToolStripItem）</summary>
        public static string DescribeControls(this IPuppet form)
        {
            if (form is not Control root) return Json.Serialize(new { ok = false, err = "not a form" });

            var controls = WalkControlTree(root).Select(c => new
            {
                name = c.Name,
                text = c.Text,
                type = c.GetType().Name,
                enabled = c.Enabled,
                visible = c.Visible,
                bounds = new { x = c.Bounds.X, y = c.Bounds.Y, w = c.Bounds.Width, h = c.Bounds.Height },
                capabilities = GetControlCapabilities(c)
            });

            var items = WalkToolStripItems(root, root).Select(i => new
            {
                name = i.Name,
                text = i.Text,
                type = i.GetType().Name,
                enabled = i.Enabled,
                visible = i.Visible,
                bounds = new { x = i.Bounds.X, y = i.Bounds.Y, w = i.Bounds.Width, h = i.Bounds.Height },
                capabilities = GetItemCapabilities(i)
            });

            // 两段匿名类型结构相同 → 同一类型，可合并进同一个 controls 数组
            return Json.Serialize(new { ok = true, controls = controls.Concat(items) });
        }

        /// <summary>Describe a registered UI root that is disconnected from the owner's Control tree.</summary>
        public static string DescribeAuxiliaryUiRoot(this IPuppet form, string rootName)
        {
            if (form is not Control owner) return Json.Serialize(new { ok = false, err = "not a form" });
            var root = PuppetAuxiliaryUiRoots.Resolve(owner, rootName);
            if (root == null) return Json.Serialize(new { ok = false, err = "auxiliary root not found", root = rootName });
            if (root.InvokeRequired)
                return (string)root.Invoke(new Func<string>(() => DescribeAuxiliaryRootCore(rootName, root)));
            return DescribeAuxiliaryRootCore(rootName, root);
        }

        /// <summary>List all auxiliary UI roots registered for a form.</summary>
        public static string DescribeAuxiliaryUiRoots(this IPuppet form)
        {
            if (form is not Control owner) return Json.Serialize(new { ok = false, err = "not a form" });
            var roots = PuppetAuxiliaryUiRoots.Snapshot(owner).Select(entry => RootState(entry.Name, entry.Root));
            return Json.Serialize(new { ok = true, roots });
        }

        /// <summary>Read the registered auxiliary root or a named child control/menu item.</summary>
        public static string GetAuxiliaryUiState(this IPuppet form, string rootName, string controlName = null)
        {
            if (form is not Control owner) return Json.Serialize(new { ok = false, err = "not a form" });
            var root = PuppetAuxiliaryUiRoots.Resolve(owner, rootName);
            if (root == null) return Json.Serialize(new { ok = false, err = "auxiliary root not found", root = rootName });
            if (string.IsNullOrWhiteSpace(controlName))
                return Json.Serialize(new { ok = true, root = RootState(rootName, root) });
            return GetControlStateFromRoot(root, controlName);
        }

        /// <summary>Operate on a named control or ToolStripItem in a registered auxiliary root.</summary>
        public static string InvokeAuxiliaryUiControl(this IPuppet form, string rootName, string controlName,
            string action, object value = null)
        {
            if (form is not Control owner) return Json.Serialize(new { ok = false, err = "not a form" });
            var root = PuppetAuxiliaryUiRoots.Resolve(owner, rootName);
            if (root == null) return Json.Serialize(new { ok = false, err = "auxiliary root not found", root = rootName });
            if (root.InvokeRequired)
                return (string)root.Invoke(new Func<string>(() => InvokeControlFromRoot(root, controlName, action, value)));
            return InvokeControlFromRoot(root, controlName, action, value);
        }

        /// <summary>Capture a registered auxiliary root with the WinForms control renderer, not the desktop.</summary>
        public static byte[] CaptureAuxiliaryUiRoot(this IPuppet form, string rootName)
        {
            if (form is not Control owner) throw new InvalidOperationException("not a form");
            var root = PuppetAuxiliaryUiRoots.Resolve(owner, rootName)
                ?? throw new InvalidOperationException("auxiliary root not found");
            if (root.InvokeRequired)
                return (byte[])root.Invoke(new Func<byte[]>(() => CaptureControl(root)));
            return CaptureControl(root);
        }

        private static string DescribeAuxiliaryRootCore(string name, Control root)
        {
            var controls = WalkControlTree(root).Select(c => new
            {
                name = c.Name, text = c.Text, type = c.GetType().Name, enabled = c.Enabled, visible = c.Visible,
                bounds = new { x = c.Bounds.X, y = c.Bounds.Y, w = c.Bounds.Width, h = c.Bounds.Height },
                capabilities = GetControlCapabilities(c)
            });
            var items = WalkToolStripItems(root, root).Select(i => new
            {
                name = i.Name, text = i.Text, type = i.GetType().Name, enabled = i.Enabled, visible = i.Visible,
                bounds = new { x = i.Bounds.X, y = i.Bounds.Y, w = i.Bounds.Width, h = i.Bounds.Height },
                capabilities = GetItemCapabilities(i)
            });
            return Json.Serialize(new { ok = true, root = RootState(name, root), controls = controls.Concat(items) });
        }

        private static object RootState(string name, Control root) => new
        {
            name, text = root.Text, type = root.GetType().Name, enabled = root.Enabled, visible = root.Visible,
            bounds = new { x = root.Bounds.X, y = root.Bounds.Y, w = root.Bounds.Width, h = root.Bounds.Height }
        };

        private static string GetControlStateFromRoot(Control root, string controlName)
        {
            var ctrl = FindControl(root, controlName);
            if (ctrl != null)
                return Json.Serialize(new { ok = true, name = ctrl.Name, text = ctrl.Text, type = ctrl.GetType().Name,
                    enabled = ctrl.Enabled, visible = ctrl.Visible,
                    bounds = new { x = ctrl.Bounds.X, y = ctrl.Bounds.Y, w = ctrl.Bounds.Width, h = ctrl.Bounds.Height } });
            var item = FindToolStripItem(root, root, controlName);
            return item == null
                ? Json.Serialize(new { ok = false, err = "control not found" })
                : Json.Serialize(new { ok = true, name = item.Name, text = item.Text, type = item.GetType().Name,
                    enabled = item.Enabled, visible = item.Visible, checkedState = CheckedStateOf(item) });
        }

        private static string InvokeControlFromRoot(Control root, string controlName, string action, object value)
        {
            if (string.IsNullOrWhiteSpace(controlName))
                return InvokeControlCore(root, action, value);
            var ctrl = FindControl(root, controlName);
            if (ctrl != null) return InvokeControlCore(ctrl, action, value);
            var item = FindToolStripItem(root, root, controlName);
            return item == null
                ? Json.Serialize(new { ok = false, err = "control not found" })
                : InvokeToolStripItemCore(item, action);
        }

        private static byte[] CaptureControl(Control control)
        {
            if (control.Width <= 0 || control.Height <= 0)
                throw new InvalidOperationException("control size is empty");
            using var bitmap = new Bitmap(control.Width, control.Height);
            control.DrawToBitmap(bitmap, new Rectangle(0, 0, control.Width, control.Height));
            using var stream = new MemoryStream();
            bitmap.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
            return stream.ToArray();
        }

        /// <summary>执行控件操作（Click/SetText/SelectIndex/Toggle/Rows 等）。
        /// 控件树找不到时回落到 ToolStripItem（工具栏按钮/菜单项都不是 Control，需单独寻址）。</summary>
        /// <param name="form">目标窗体</param>
        /// <param name="controlName">控件名或 ToolStripItem 名</param>
        /// <param name="action">操作类型：click/settext/select/toggle/getvalue/setvalue/gettext/rows</param>
        /// <param name="value">操作值</param>
        public static string InvokeControl(this IPuppet form, string controlName, string action, object value = null)
        {
            if (form is not Control root) return Json.Serialize(new { ok = false, err = "not a form" });
            var ctrl = FindControl(root, controlName);
            if (ctrl == null)
            {
                var item = FindToolStripItem(root, root, controlName);
                if (item == null) return Json.Serialize(new { ok = false, err = "control not found" });
                if (root.InvokeRequired)
                    return (string)root.Invoke(new Func<string>(() => InvokeToolStripItemCore(item, action)));
                return InvokeToolStripItemCore(item, action);
            }

            if (ctrl.InvokeRequired)
                return (string)ctrl.Invoke(new Func<string>(() => InvokeControlCore(ctrl, action, value)));
            return InvokeControlCore(ctrl, action, value);
        }

        /// <summary>获取指定控件或 ToolStripItem 的运行时状态</summary>
        public static string GetControlState(this IPuppet form, string controlName)
        {
            if (form is not Control root) return Json.Serialize(new { ok = false, err = "not a form" });
            var ctrl = FindControl(root, controlName);
            if (ctrl == null)
            {
                var item = FindToolStripItem(root, root, controlName);
                if (item == null) return Json.Serialize(new { ok = false, err = "control not found" });
                return Json.Serialize(new
                {
                    ok = true,
                    name = item.Name,
                    text = item.Text,
                    type = item.GetType().Name,
                    enabled = item.Enabled,
                    visible = item.Visible,
                    checkedState = CheckedStateOf(item)
                });
            }
            return Json.Serialize(new
            {
                ok = true,
                name = ctrl.Name,
                text = ctrl.Text,
                type = ctrl.GetType().Name,
                enabled = ctrl.Enabled,
                visible = ctrl.Visible,
                bounds = new { x = ctrl.Bounds.X, y = ctrl.Bounds.Y, w = ctrl.Bounds.Width, h = ctrl.Bounds.Height }
            });
        }

        private static IEnumerable<Control> WalkControlTree(Control parent)
        {
            foreach (Control c in parent.Controls)
            {
                var field = parent.GetType().GetField(c.Name,
                    BindingFlags.NonPublic | BindingFlags.Instance);
                if (field?.GetCustomAttribute<PuppetIgnoreAttribute>() != null) continue;

                yield return c;
                foreach (var child in WalkControlTree(c)) yield return child;
            }
        }

        /// <summary>遍历所有 ToolStrip（MenuStrip/ToolStrip/StatusStrip 同根）里的条目，含 DropDown 子项。
        /// [PuppetIgnore] 按「声明该字段的类型」与 root 两级判定（Designer 把条目字段声明在 Form 上，
        /// UserControl 自带工具栏时声明在 UserControl 上）。</summary>
        private static IEnumerable<ToolStripItem> WalkToolStripItems(Control root, Control parent)
        {
            if (parent is ToolStrip rootStrip)
                foreach (ToolStripItem item in rootStrip.Items)
                {
                    if (IsPuppetIgnored(root, rootStrip, item)) continue;
                    yield return item;
                    foreach (var child in WalkToolStripItemChildren(item)) yield return child;
                }
            foreach (Control c in parent.Controls)
            {
                if (c is ToolStrip ts)
                    foreach (ToolStripItem i in ts.Items)
                    {
                        if (IsPuppetIgnored(root, ts, i)) continue;
                        yield return i;
                        foreach (var d in WalkToolStripItemChildren(i)) yield return d;
                    }
                foreach (var d in WalkToolStripItems(root, c)) yield return d;
            }
        }

        private static IEnumerable<ToolStripItem> WalkToolStripItemChildren(ToolStripItem item)
        {
            if (item is not ToolStripDropDownItem dd) yield break;
            foreach (ToolStripItem child in dd.DropDownItems)
            {
                yield return child;
                foreach (var d in WalkToolStripItemChildren(child)) yield return d;
            }
        }

        private static string[] GetControlCapabilities(Control c)
        {
            if (c is CheckBox) return new[] { "check", "toggle", "checked" };
            if (c is ComboBox) return new[] { "gettext", "select", "items" };
            if (c is NumericUpDown) return new[] { "getvalue", "setvalue" };
            if (c is PropertyGrid) return new[] { "rows" };
            if (c is MenuStrip) return new[] { "items", "click" };
            if (c is TreeView) return new[] { "nodes", "select", "expand", "collapse" };
            if (c is DataGridView) return new[] { "rows", "cells", "select" };
            if (c is Button) return new[] { "click", "enabled" };
            if (c is TextBoxBase) return new[] { "gettext", "settext", "readonly" };
            return new[] { "gettext" };
        }

        private static string[] GetItemCapabilities(ToolStripItem i)
        {
            if (i is ToolStripMenuItem) return new[] { "click", "gettext", "checked" };
            if (i is ToolStripButton) return new[] { "click", "gettext" };
            return new[] { "gettext" };
        }

        private static object CheckedStateOf(ToolStripItem item) =>
            item is ToolStripMenuItem mi ? mi.Checked :
            item is ToolStripButton btn ? btn.Checked : (object)null;

        private static bool IsPuppetIgnored(Control root, ToolStrip owner, ToolStripItem item)
        {
            const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;
            return owner?.GetType().GetField(item.Name, F)?.GetCustomAttribute<PuppetIgnoreAttribute>() != null
                || root.GetType().GetField(item.Name, F)?.GetCustomAttribute<PuppetIgnoreAttribute>() != null;
        }

        private static Control FindControl(Control parent, string name)
        {
            foreach (Control c in parent.Controls)
            {
                if (c.Name == name) return c;
                var child = FindControl(c, name);
                if (child != null) return child;
            }
            return null;
        }

        /// <summary>在所有 ToolStrip 容器里递归查找条目（工具栏按钮/菜单项/下拉子项），找不到返回 null</summary>
        private static ToolStripItem FindToolStripItem(Control root, Control parent, string name)
        {
            if (parent is ToolStrip rootStrip)
                foreach (ToolStripItem item in rootStrip.Items)
                    if (FindToolStripItemRecursive(item, name) is ToolStripItem hit && !IsPuppetIgnored(root, rootStrip, hit))
                        return hit;
            foreach (Control c in parent.Controls)
            {
                if (c is ToolStrip ts)
                    foreach (ToolStripItem i in ts.Items)
                        if (FindToolStripItemRecursive(i, name) is ToolStripItem hit && !IsPuppetIgnored(root, ts, hit))
                            return hit;
                var found = FindToolStripItem(root, c, name);
                if (found != null) return found;
            }
            return null;
        }

        private static ToolStripItem FindToolStripItemRecursive(ToolStripItem item, string name)
        {
            if (item == null) return null;
            if (item.Name == name) return item;
            if (item is not ToolStripDropDownItem dd) return null;
            foreach (ToolStripItem child in dd.DropDownItems)
                if (FindToolStripItemRecursive(child, name) is ToolStripItem hit) return hit;
            return null;
        }

        private static string InvokeToolStripItemCore(ToolStripItem item, string action)
        {
            try
            {
                switch (action)
                {
                    case "click":
                        if (!item.Enabled) return Json.Serialize(new { ok = false, err = "item disabled" });
                        item.PerformClick();
                        return Json.Serialize(new { ok = true, clicked = item.Name });
                    case "gettext":
                        return Json.Serialize(new { ok = true, name = item.Name, text = item.Text, enabled = item.Enabled, checkedState = CheckedStateOf(item) });
                    default:
                        return Json.Serialize(new { ok = false, err = $"unsupported action '{action}' on {item.GetType().Name} {item.Name}" });
                }
            }
            catch (Exception ex)
            {
                return Json.Serialize(new { ok = false, err = ex.Message });
            }
        }

        private static string InvokeControlCore(Control ctrl, string action, object value)
        {
            try
            {
                switch (ctrl)
                {
                    case Button btn when action == "click":
                        btn.PerformClick();
                        return Json.Serialize(new { ok = true });
                    case TextBoxBase tb when action == "settext":
                        tb.Text = value?.ToString();
                        return Json.Serialize(new { ok = true });
                    case ComboBox cb when action == "select":
                        cb.SelectedIndex = Convert.ToInt32(value);
                        return Json.Serialize(new { ok = true });
                    case CheckBox cbx when action == "toggle":
                        cbx.Checked = !cbx.Checked;
                        return Json.Serialize(new { ok = true, @checked = cbx.Checked });
                    case CheckBox cbx2 when action == "check":
                        cbx2.Checked = Convert.ToBoolean(value);
                        return Json.Serialize(new { ok = true, @checked = cbx2.Checked });
                    case NumericUpDown nud when action == "setvalue":
                        nud.Value = Convert.ToDecimal(value);
                        return Json.Serialize(new { ok = true });
                    case PropertyGrid pg when action == "rows":
                        return ReadPropertyGridRows(pg);
                    default:
                        return Json.Serialize(new { ok = false, err = $"unsupported action '{action}' on {ctrl.GetType().Name}" });
                }
            }
            catch (Exception ex)
            {
                return Json.Serialize(new { ok = false, err = ex.Message });
            }
        }

        /// <summary>
        /// PropertyGrid 行快照：把网格当前显示的属性行（分类标题行除外）连同每行的下拉候选值导出。
        /// 候选值走 GridEntry.GetPropertyValueList + GetPropertyTextValue —— 与下拉列表实际显示的文本同源，
        /// 因此可直接验证"该属性可调哪些值"，无需真实点开列表（PropertyGridView.PopupEditor 会进
        /// DoModalLoop 模态循环，且列表是独立顶层窗口，DrawToBitmap 截不到）。
        /// shortcut: 依赖 PropertyGridInternal 内部成员名（WinForms 升级改名则 rows 返回 ok:false），
        /// 出现 ok:false 时按新版本内部成员名更新 FindMethod/ReadMember。
        /// </summary>
        private static string ReadPropertyGridRows(PropertyGrid pg)
        {
            try
            {
                var grid = pg.Controls.Cast<Control>()
                    .FirstOrDefault(c => c.GetType().Name == "PropertyGridView");
                if (grid == null) return Json.Serialize(new { ok = false, err = "PropertyGridView not found" });

                var getEntry = FindMethod(grid.GetType(), "GetGridEntryFromRow", typeof(int));
                if (getEntry == null)
                    return Json.Serialize(new { ok = false, err = "GetGridEntryFromRow not found (WinForms internals changed)" });

                var rows = new List<object>();
                for (int i = 0; i < 500; i++)
                {
                    object entry;
                    try { entry = getEntry.Invoke(grid, new object[] { i }); }
                    catch { break; }
                    if (entry == null) break;

                    var entryType = entry.GetType();
                    if (ReadMember(entryType, entry, "PropertyDescriptor") is not PropertyDescriptor pd)
                        continue;   // 分类标题行

                    var enumerable = ReadMember(entryType, entry, "Enumerable") is true;
                    var raw = ReadMember(entryType, entry, "PropertyValue");
                    var values = enumerable
                        ? FindMethod(entryType, "GetPropertyValueList")?.Invoke(entry, null) as object[]
                        : null;

                    rows.Add(new
                    {
                        index = i,
                        label = ReadMember(entryType, entry, "Label") as string,
                        property = pd.Name,
                        type = pd.PropertyType.Name,
                        value = raw?.ToString(),
                        display = enumerable ? TextOf(entryType, entry, raw) : raw?.ToString(),
                        standardValues = values?.Select(v => TextOf(entryType, entry, v)).ToArray()
                    });
                }
                return Json.Serialize(new { ok = true, rows });
            }
            catch (Exception ex)
            {
                return Json.Serialize(new { ok = false, err = ex.InnerException?.Message ?? ex.Message });
            }
        }

        /// <summary>GridEntry.GetPropertyTextValue(object)：下拉列表/网格单元格显示的文本（转换器 ConvertTo 后）。</summary>
        private static string TextOf(Type entryType, object entry, object value)
            => FindMethod(entryType, "GetPropertyTextValue", typeof(object))?.Invoke(entry, new[] { value }) as string
               ?? value?.ToString();

        private static MethodInfo FindMethod(Type type, string name, params Type[] argTypes)
        {
            for (var t = type; t != null; t = t.BaseType)
            {
                var m = t.GetMethod(name,
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly,
                    null, argTypes, null);
                if (m != null) return m;
            }
            return null;
        }

        private static object ReadMember(Type type, object instance, string name)
        {
            for (var t = type; t != null; t = t.BaseType)
            {
                var p = t.GetProperty(name,
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                if (p != null) return p.GetValue(instance);
                var f = t.GetField(name,
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                if (f != null) return f.GetValue(instance);
            }
            return null;
        }
    }
}
