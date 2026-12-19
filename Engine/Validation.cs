using System.Globalization;
using System.Text.RegularExpressions;

namespace Kit;

public static partial class Forms
{
    static Node Root(Node n)
    {
        while (n.Parent != null)
            n = n.Parent;
        return n;
    }
    public static Node? Owner(Node n)
    {
        if (!n.Attr.ContainsKey("form"))
            return Ancestor(n, "form");
        return n["form"] != "" && Root(n).Find(n["form"]) is { Tag: "form" } form ? form : null;
    }
    public static IEnumerable<Node> Controls(Node form) => Root(form).Tree().Where(n => (Field(n) || n.Tag == "button") && Owner(n) == form && Ancestor(n, "template") == null && Ancestor(n, "datalist") == null);
    public static bool Disabled(Node n)
    {
        if (n.Attr.ContainsKey("disabled"))
            return true;
        if (n.Tag == "option" && n.Parent is { Tag: "optgroup" } group && group.Attr.ContainsKey("disabled"))
            return true;
        for (var parent = n.Parent; parent != null; parent = parent.Parent)
        {
            if (parent.Tag != "fieldset" || !parent.Attr.ContainsKey("disabled"))
                continue;
            var legend = parent.Children.FirstOrDefault(c => c.Tag == "legend");
            if (legend == null || !legend.Tree().Contains(n))
                return true;
        }
        return false;
    }
    public static IEnumerable<Node> Options(Node n) => n.Tree().Where(x => x.Tag == "option" && !Disabled(x));
    public static IEnumerable<Node> Selected(Node n)
    {
        if (n.SelectionCleared) return [];
        var list = Options(n);
        if (n.Attr.ContainsKey("multiple"))
            return list.Where(x => x.Attr.ContainsKey("selected"));
        var chosen = n.Attr.ContainsKey("value") ? list.FirstOrDefault(x => Option(x) == n["value"]) :
            list.LastOrDefault(x => x.Attr.ContainsKey("selected")) ?? list.FirstOrDefault();
        return chosen == null ? [] : [chosen];
    }
    public static void SetValue(Node n, string value)
    {
        if (n.Tag == "select")
        {
            bool found = false;
            foreach (var option in Options(n))
            {
                if (!found && Option(option) == value)
                {
                    option.Attr["selected"] = "";
                    found = true;
                }
                else
                    option.Attr.Remove("selected");
            }
            n.SelectionCleared = !found;
            n.Attr["value"] = found ? value : "";
        }
        else
            n.Attr["value"] = value;
    }
    static readonly Regex Email = new(@"^[^\s@,]+@[^\s@,]+$", RegexOptions.NonBacktracking);
    static bool Number(string text, out double value) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
    public static string? Problem(Node n)
    {
        if (!Field(n) || Disabled(n) || Kind(n) is "button" or "submit" or "reset" or "hidden")
            return null;
        string kind = Kind(n), v = Value(n);
        if (n.Attr.ContainsKey("readonly") && kind is "text" or "email" or "url" or "search" or "textarea" or "number" or "tel")
            return null;
        if (n.CustomValidity != "")
            return n.CustomValidity;
        bool required = n.Attr.ContainsKey("required");
        if (kind == "radio")
        {
            var controls = Owner(n) is { } form ? Controls(form) : Root(n).Tree().Where(c => Owner(c) == null);
            var group = controls.Where(c => Kind(c) == "radio" && !Disabled(c) && (c == n || n["name"] != "" && c["name"] == n["name"])).ToArray();
            return group.Any(c => c.Attr.ContainsKey("required")) && !group.Any(c => c.Attr.ContainsKey("checked")) ? "请选择一项" : null;
        }
        if (kind == "checkbox")
            return required && !n.Attr.ContainsKey("checked") ? "请勾选此项" : null;
        if (kind == "select" && n.Attr.ContainsKey("multiple"))
            return required && !Selected(n).Any() ? "请至少选择一项" : null;
        if (v == "")
            return required ? "请填写必填项" : null;
        if (kind == "email" && (n.Attr.ContainsKey("multiple") ? v.Split(',').Any(x => !Email.IsMatch(x.Trim())) : !Email.IsMatch(v)))
            return "请输入有效邮箱";
        if (kind == "url" && !Uri.TryCreate(v, UriKind.Absolute, out _))
            return "请输入完整网址";
        if (kind == "number")
        {
            if (!Number(v, out var num))
                return "请输入数字";
            bool hasMin = Number(n["min"], out var min);
            if (hasMin && num < min || Number(n["max"], out var max) && num > max)
                return "数字超出范围";
            if (n["step"] != "any")
            {
                double step = Number(n["step"], out var k) && k > 0 ? k : 1;
                var diff = (num - (hasMin ? min : 0)) / step;
                if (!double.IsFinite(diff) || Math.Abs(diff - Math.Round(diff)) > 1e-8)
                    return "数字不符合步长";
            }
        }
        if (kind is "text" or "search" or "url" or "tel" or "email" or "textarea")
        {
            if (int.TryParse(n["minlength"], out int shortest) && v.Length < shortest)
                return "输入过短";
            if (int.TryParse(n["maxlength"], out int longest) && longest >= 0 && v.Length > longest)
                return "输入过长";
            if (n.Attr.ContainsKey("pattern") && n["pattern"].Length <= 256 && kind != "textarea")
                try
                {
                    if (!Regex.IsMatch(v, @"\A(?:" + n["pattern"] + @")\z", RegexOptions.NonBacktracking, TimeSpan.FromMilliseconds(30)))
                        return "格式不符合要求";
                }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException or RegexMatchTimeoutException) { }
        }
        return null;
    }
}
