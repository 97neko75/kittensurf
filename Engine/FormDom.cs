namespace Kit;

public sealed partial class Document
{
    public string controlValue(int id)
    {
        var n = NodeFor(id);
        return n.Tag == "option" ? Forms.Option(n) : Forms.Value(n);
    }

    public void setControlValue(int id, string value)
    {
        if (value.Length > 65536) throw new ArgumentException("表单值过长");
        Forms.SetValue(NodeFor(id), value);
        dirty();
    }

    public void checkControl(int id, bool state)
    {
        Forms.Check(NodeFor(id), state);
        dirty();
    }

    public int controlOwner(int id) => Id(Forms.Owner(NodeFor(id)));
    public string controls(int id) => ListIds(Forms.Controls(NodeFor(id)));
    public string options(int id) => ListIds(NodeFor(id).Tree().Where(n => n.Tag == "option"));
    public bool selected(int id)
    {
        var n = NodeFor(id);
        return Forms.Ancestor(n, "select") is { } select
            ? Forms.Selected(select).Contains(n) : n.Attr.ContainsKey("selected");
    }
    public void selectOption(int id, bool state)
    {
        var option = NodeFor(id);
        var select = Forms.Ancestor(option, "select");
        if (state && select != null) select.SelectionCleared = false;
        if (select != null && !select.Attr.ContainsKey("multiple") && state)
        {
            select.Attr.Remove("value");
            foreach (var other in Forms.Options(select)) other.Attr.Remove("selected");
        }
        if (state) option.Attr["selected"] = "";
        else option.Attr.Remove("selected");
        dirty();
    }
    public void selectIndex(int id, int index)
    {
        var n = NodeFor(id);
        var options = n.Tree().Where(o => o.Tag == "option").ToArray();
        n.Attr.Remove("value");
        n.SelectionCleared = index < 0 || index >= options.Length;
        for (int i = 0; i < options.Length; i++)
            if (i == index) options[i].Attr["selected"] = "";
            else options[i].Attr.Remove("selected");
        dirty();
    }
    public string validationMessage(int id) => Forms.Problem(NodeFor(id)) ?? "";
    public bool validControl(int id)
    {
        var node = NodeFor(id);
        return node.Tag == "form" ? Forms.Controls(node).All(n => Forms.Problem(n) == null) : Forms.Problem(node) == null;
    }
    public void customValidity(int id, string value)
    {
        if (value.Length > 65536) throw new ArgumentException("验证文本过长");
        NodeFor(id).CustomValidity = value;
        dirty();
    }
}
