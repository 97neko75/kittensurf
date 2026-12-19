using System.Globalization;
using System.Text.RegularExpressions;
namespace Kit;

public partial class Css
{
    // Range queries may put the feature on either side of a comparator.
    static readonly Regex RangeQuery = new(@"^(?:(\d*\.?\d+)(px|em|rem)\s*(<=|>=|<|>|=)\s*)?(width|height)(?:\s*(<=|>=|<|>|=)\s*(\d*\.?\d+)(px|em|rem))?$", RegexOptions.NonBacktracking);
    static Func<float, float, bool>? Range(string text)
    {
        var m = RangeQuery.Match(text);
        if (!m.Success)
            return null;
        float Length(int i) => float.TryParse(m.Groups[i].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v * (m.Groups[i + 1].Value == "px" ? 1 : 16) : 0;
        bool Test(float a, string op, float b) => op switch
        {
            "<" => a < b,
            "<=" => a <= b,
            ">" => a > b,
            ">=" => a >= b,
            "=" => a == b,
            _ => true
        };
        float before = Length(1), after = Length(6);
        return (width, height) =>
        {
            float v = m.Groups[4].Value == "width" ? width : height;
            return Test(before, m.Groups[3].Value, v) && Test(v, m.Groups[5].Value, after);
        };
    }
    static void Logical(Style s, Dictionary<string, long> ranks)
    {
        bool rtl = s.Get("direction") == "rtl";
        foreach (string key in s.Keys.ToArray())
        {
            string target = key switch
            {
                "inline-size" => "width",
                "block-size" => "height",
                "min-inline-size" => "min-width",
                "max-inline-size" => "max-width",
                "min-block-size" => "min-height",
                "max-block-size" => "max-height",
                _ => ""
            };
            if (target == "" && (key.StartsWith("margin-") || key.StartsWith("padding-") || key.StartsWith("inset-")))
            {
                int split = key.IndexOf('-');
                string suffix = key[(split + 1)..] switch
                {
                    "inline-start" => rtl ? "right" : "left",
                    "inline-end" => rtl ? "left" : "right",
                    "block-start" => "top",
                    "block-end" => "bottom",
                    _ => ""
                };
                if (suffix != "")
                    target = (key.StartsWith("inset-") ? "" : key[..(split + 1)]) + suffix;
            }
            if (target != "" && ranks.GetValueOrDefault(key) >= ranks.GetValueOrDefault(target))
                s[target] = s[key];
        }
    }
}
public static partial class Tracks
{
    static string[][] Areas(string raw)
    {
        if (raw.Length is 0 or > 8192)
            return [];
        var rows = ComputedValues.Split(raw, ' ').Take(65).Select(t => t.Trim('"', (char)39).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToArray();
        if (rows.Length is 0 or > 64 || rows[0].Length is 0 or > 64 || rows.Any(r => r.Length != rows[0].Length))
            return [];
        return rows;
    }
    // Reserve explicit areas before filling the remaining cells in document order.
    static IEnumerable<Cell> PlaceAreas(string[][] areas, Style[] items, float[] offsets, float gap, bool dense)
    {
        int cols = offsets.Length - 1;
        Dictionary<string, (int row, int col, int span, int rows)> slots = [];
        for (int r = 0; r < areas.Length; r++)
        {
            for (int c = 0; c < cols;)
            {
                int first = c;
                var name = areas[r][c++];
                while (c < cols && areas[r][c] == name)
                    c++;
                if (name.Trim('.') != "" && !slots.ContainsKey(name))
                {
                    int end = r + 1;
                    while (end < areas.Length && Enumerable.Range(first, c - first).All(k => areas[end][k] == name))
                        end++;
                    // A named area must form one rectangle.
                    int total = areas.Sum(line => line.Count(v => v == name));
                    if (total == (end - r) * (c - first))
                        slots[name] = (r, first, c - first, end - r);
                }
            }
        }
        HashSet<int> used = [];
        Cell?[] cells = new Cell?[items.Length];
        Cell Make(int index,int row,int col,int span,int rows=1)
        {
            for(int y=0;y<rows;y++)
                for(int x=0;x<span;x++)used.Add((row+y)*cols+col+x);
            return new(index,row,offsets[col],Math.Max(0,offsets[col+span]-offsets[col]-gap),rows);
        }
        (int? start,int span) Lines(string spec,int tracks)
        {
            var parts=spec.Split('/',StringSplitOptions.TrimEntries);
            int? Line(string value)
            {
                if(!int.TryParse(value,out int n)||n==0)return null;
                n=n>0?n-1:tracks+1+n;
                return n>=0&&n<=tracks?n:null;
            }
            int? start=Line(parts[0]),end=parts.Length>1?Line(parts[1]):null;
            if(start==tracks)start=null;
            int span=1;
            if(parts.Length>1&&parts[1].StartsWith("span ")&&int.TryParse(parts[1][5..],out int length))span=Math.Clamp(length,1,tracks);
            else if(parts[0].StartsWith("span ")&&int.TryParse(parts[0][5..],out length))
            {
                span=Math.Clamp(length,1,tracks);
                if(end.HasValue)start=Math.Max(0,end.Value-span);
            }
            else if(end.HasValue)
            {
                if(start.HasValue)span=Math.Max(1,Math.Abs(end.Value-start.Value));
                else start=Math.Max(0,end.Value-1);
            }
            return(start,span);
        }
        var positions=items.Select(s=>
        {
            string area=s.Get("grid-area");
            if(slots.TryGetValue(area,out var a))
                return ((int?)a.row,(int?)a.col,a.rows,a.span);
            var areaParts=area.Split('/',StringSplitOptions.TrimEntries);
            string Spec(string axis,int startIndex,int endIndex)
            {
                string shorthand=s.Get("grid-"+axis);
                var parts=shorthand.Split('/',StringSplitOptions.TrimEntries);
                string start=s.Get("grid-"+axis+"-start",parts[0]);
                string end=s.Get("grid-"+axis+"-end",parts.Length>1?parts[1]:"");
                if(areaParts.Length==4)
                {
                    if(start=="")start=areaParts[startIndex];
                    if(end=="")end=areaParts[endIndex];
                }
                return start+" / "+end;
            }
            var row=Lines(Spec("row",0,2),256);
            var col=Lines(Spec("column",1,3),cols);
            return(row.start,col.start,row.span,col.span);
        }).ToArray();
        bool Fits(int row,int col,int rows,int span)
        {
            if(row<0||row+rows>256||col<0||col+span>cols)return false;
            for(int y=0;y<rows;y++)
                for(int x=0;x<span;x++)if(used.Contains((row+y)*cols+col+x))return false;
            return true;
        }
        // Definite positions reserve their cells before automatic placement.
        for(int i=0;i<items.Length;i++)
        {
            var (row,col,rows,span)=positions[i];
            if(row.HasValue&&col.HasValue)
                cells[i]=Make(i,row.Value,col.Value,Math.Min(span,cols-col.Value),Math.Min(rows,256-row.Value));
        }
        int cursor=0,autoCursor=0;
        foreach(bool rowFirst in new[]{true,false})
        {
            for(int i=0;i<items.Length;i++)
            {
                if(cells[i]!=null)continue;
                var (row,col,rows,span)=positions[i];
                if(row.HasValue!=rowFirst)continue;
                span=Math.Clamp(span,1,cols);
                if(dense)cursor=0;
                int r=row??(!col.HasValue&&!dense?autoCursor/cols:0),c=col??(!row.HasValue&&!dense?autoCursor%cols:0);
                if(c+span>cols){r++;c=0;}
                int steps=0;
                while(!Fits(r,c,rows,span))
                {
                    if(++steps>65536)throw new InvalidDataException("网格超过布局限制");
                    if(row.HasValue){c++;if(c+span>cols){r=Math.Min(255,r+1);c=0;}}
                    else if(col.HasValue)r++;
                    else{c++;if(c+span>cols){r++;c=0;}}
                    if(r+rows>256)throw new InvalidDataException("网格行数超限");
                }
                cells[i]=Make(i,r,c,span,rows);
                cursor=r*cols+c+span;
                if(!row.HasValue&&!col.HasValue && i+1<items.Length && !dense)
                {
                    // The next automatic item starts after the previous placement.
                    autoCursor=cursor;
                }
            }
            cursor=0;
        }
        return cells.Select(c => c!).OrderBy(c => c.Row);
    }
}
