using Kit;
using System.Drawing.Drawing2D;
namespace Kittensurf;

sealed partial class Surface
{
    TextBox? editor;
    Node? editing;
    string original = "";
    readonly Dictionary<Node, (string? value, bool check, bool selected)> defaults = [];
    internal bool CheckEditor()
    {
        if (Document?.Dom.Find("title") is not { } input || !Activate(input) || editor == null)
            return false;
        editor.Text = "星云";
        EndEdit(true);
        return Document.Dom.Find("name")?.Content == "星云";
    }
    public bool Editing => editor?.Focused == true;
    void PaintField(Graphics g, Draw d, RectangleF rect)
    {
        var n = d.Node;
        using var format = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        if (Forms.Kind(n) is "submit" or "button" or "reset")
            format.Alignment = StringAlignment.Center;
        if (n.Tag == "textarea")
        {
            format.FormatFlags = 0;
            format.LineAlignment = StringAlignment.Near;
        }
        using var brush = new SolidBrush(Forms.Disabled(n) || Forms.Value(n) == "" && n["placeholder"] != "" ? Color.Gray : Parse(d.Style.Get("color"), Color.Black));
        rect.Inflate(-7 * Zoom, -2 * Zoom);
        if (rect.Width > 0 && rect.Height > 0)
            g.DrawString(Forms.Caption(n), Face(d.Style), brush, rect, format);
    }
    void PlaceEditor()
    {
        if (editor == null || editing == null || Scene == null)
            return;
        int index = Scene.Items.FindIndex(x => x.Node == editing);
        var d = index < 0 ? null : Scene.At(index, clock.Elapsed.TotalMilliseconds).item;
        if (d == null)
        {
            EndEdit(false);
            return;
        }
        editor.Font = Face(d.Style);
        editor.Bounds = Rectangle.Round(new(d.X * Zoom + 2, (d.Y - Offset) * Zoom + 2, Math.Max(10, d.W * Zoom - 4), Math.Max(16, d.H * Zoom - 4)));
    }
    void EndEdit(bool commit)
    {
        if (editor == null || editing == null)
            return;
        var box = editor;
        var n = editing;
        editing = null;
        editor = null;
        if (!commit)
        {
            n.Attr["value"] = original;
            if (box.Focused)
                Document?.Dispatch(n, "input");
        }
        n.Focused = false;
        box.Dispose();
        Document?.Dispatch(n, "blur");
        if (commit && original != Forms.Value(n))
            Document?.Dispatch(n, "change");
        ClearCanvas();
        Invalidate();
    }
    void Submit(Node n, bool reset = false)
    {
        if (Document == null || Forms.Owner(n) is not { } form)
            return;
        if (reset)
        {
            foreach (var (field, state) in defaults)
            {
                if (Forms.Owner(field.Tag == "option" ? Forms.Ancestor(field, "select") ?? field : field) != form)
                    continue;
                if (state.value == null)
                    field.Attr.Remove("value");
                else
                    field.Attr["value"] = state.value;
                if (field.Tag == "option")
                {
                    if (state.selected)
                        field.Attr["selected"] = "";
                    else
                        field.Attr.Remove("selected");
                }
                else
                    Forms.Check(field, state.check);
            }
            Document.Dispatch(form, "reset");
            ClearCanvas();
            Reflow();
            return;
        }
        try
        {
            Document.Dispatch(form, "submit");
            if (Document.DefaultPrevented)
            {
                ClearCanvas();
                Reflow();
                return;
            }
            if (Document.Url.Scheme is not ("http" or "https"))
                return;
            if (Forms.Field(n) && n["name"] == "" && form["action"] == "" && !form.Tree().Any(x => Forms.Field(x) && x["name"] != ""))
                throw new InvalidDataException("此表单没有指定提交字段，可能需要网站脚本。");
            Follow?.Invoke(Forms.Submit(Document.BaseUrl, form, n).AbsoluteUri, false);
        }
        catch (InvalidDataException ex) { MessageBox.Show(this, ex.Message, "kittensurf"); }
    }
    bool Activate(Node target)
    {
        if (Document == null)
            return false;
        var n = Forms.Ancestor(target, "button") ?? target;
        if (!Forms.Field(n) && n.Tag != "button" && Forms.Ancestor(n, "a") == null && Forms.Ancestor(n, "label") is { } label)
            n = (label["for"] != "" ? Document.Dom.Find(label["for"]) : label.Tree().FirstOrDefault(Forms.Field)) ?? n;
        if (!Forms.Field(n) && n.Tag != "button")
            return false;
        if (Forms.Disabled(n))
            return true;
        var page = Document;
        void Changed()
        {
            if (page != Document)
                return;
            page.Dispatch(n, "input");
            page.Dispatch(n, "change");
            ClearCanvas();
            Reflow();
        }
        switch (Forms.Kind(n))
        {
            case "reset":
                Submit(n, true);
                break;
            case "submit":
            case "button":
                if (page.Click(n))
                {
                    ClearCanvas();
                    Reflow();
                }
                if (!page.DefaultPrevented && Forms.Kind(n) == "submit")
                    Submit(n);
                break;
            case "checkbox":
            case "radio":
                bool previous = n.Attr.ContainsKey("checked");
                var priorRadio = Forms.Kind(n) == "radio" && n["name"] != "" ? page.Dom.Tree().FirstOrDefault(c => Forms.Kind(c) == "radio" && Forms.Owner(c) == Forms.Owner(n) && c["name"] == n["name"] && c.Attr.ContainsKey("checked")) : null;
                Forms.Check(n, Forms.Kind(n) == "radio" || !previous);
                page.Click(n);
                if (page.DefaultPrevented)
                {
                    Forms.Check(n, previous);
                    if (priorRadio != null)
                        Forms.Check(priorRadio, true);
                    Reflow();
                }
                else
                    Changed();
                break;
            case "select":
                var menu = new ContextMenuStrip();
                foreach (var option in Forms.Options(n).Take(500))
                {
                    var item = new ToolStripMenuItem(option.Content.Replace("&", "&&")) { Checked = Forms.Selected(n).Contains(option) };
                    item.Click += (_, _) =>
                    {
                        if (n.Attr.ContainsKey("multiple"))
                        {
                            if (!option.Attr.Remove("selected"))
                                option.Attr["selected"] = "";
                        }
                        else
                            Forms.SetValue(n, Forms.Option(option));
                        Changed();
                    };
                    menu.Items.Add(item);
                }
                if (menu.Items.Count == 0)
                {
                    menu.Dispose();
                    break;
                }
                menu.Closed += (_, _) => menu.Dispose();
                menu.Show(Cursor.Position);
                break;
            case "text":
            case "search":
            case "url":
            case "email":
            case "textarea":
            case "tel":
            case "number":
                EndEdit(true);
                editing = n;
                original = Forms.Value(n);
                var box = editor = new TextBox { Text = original, Multiline = n.Tag == "textarea", ReadOnly = n.Attr.ContainsKey("readonly"), MaxLength = int.TryParse(n["maxlength"], out var max) ? Math.Clamp(max, 1, 8192) : 8192 };
                Controls.Add(box);
                PlaceEditor();
                box.BringToFront();
                n.Focused = true;
                box.Focus();
                page.Dispatch(n, "focus");
                if (page.Sheet.UsesFocus)
                    Reflow();
                box.SelectAll();
                box.TextChanged += (_, _) =>
                {
                    if (editing != n)
                        return;
                    n.Attr["value"] = box.Text;
                    if (page.Dispatch(n, "input") || n.Attr.ContainsKey("required") || n.Attr.ContainsKey("pattern") || Forms.Kind(n) is "number" or "email" or "url")
                    {
                        ClearCanvas();
                        Reflow();
                    }
                };
                box.LostFocus += (_, _) => { if (editor == box) { EndEdit(true); Reflow(); } };
                box.KeyDown += (_, e) =>
                {
                    if (e.KeyCode == Keys.Escape || e.KeyCode == Keys.Enter && !box.Multiline)
                    {
                        e.SuppressKeyPress = true;
                        EndEdit(e.KeyCode == Keys.Enter);
                        Focus();
                        Reflow();
                        if (e.KeyCode == Keys.Enter)
                            Submit(n);
                    }
                };
                break;
        }
        return true;
    }
    protected override bool ProcessDialogKey(Keys key)
    {
        if ((key & Keys.KeyCode) == Keys.Tab && (key & Keys.Control) == 0 && Scene != null)
        {
            var fields = Scene.Items.Where(d => Forms.Field(d.Node) && !Forms.Disabled(d.Node) && Forms.Kind(d.Node) is "text" or "search" or "email" or "url" or "textarea" or "number" or "tel").ToList();
            if (fields.Count > 0)
            {
                int i = fields.FindIndex(d => d.Node == editing);
                int next = (key & Keys.Shift) == 0 ? i + 1 : i < 0 ? fields.Count - 1 : i - 1;
                var d = fields[(next + fields.Count) % fields.Count];
                EndEdit(true);
                ScrollTo((int)d.Y - 60);
                Activate(d.Node);
                return true;
            }
        }
        return base.ProcessDialogKey(key);
    }
}
