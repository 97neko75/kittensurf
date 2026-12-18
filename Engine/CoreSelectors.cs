namespace Kit;

public partial class Css
{
    public sealed class CoreSelector
    {
        internal sealed record Compound(string? Tag, string[] Ids, string[] Classes, bool Direct);
        readonly Compound[] parts;
        internal CoreSelector(Compound[] parts) => this.parts = parts;
        static bool MatchCompound(Node node, Compound part)
        {
            if (!node.Element || node.Tag == "root") return false;
            if (part.Tag != null && !(Foreign.Namespace(node) == "" ? node.Tag.Equals(part.Tag, StringComparison.OrdinalIgnoreCase) : Foreign.Name(node).Equals(part.Tag, StringComparison.Ordinal))) return false;
            if (part.Ids.Any(id => node["id"] != id)) return false;
            var classes = node["class"].Split(new[] {' ', '\t', '\r', '\n', '\f'}, StringSplitOptions.RemoveEmptyEntries);
            return part.Classes.All(c => classes.Contains(c, StringComparer.Ordinal));
        }
        public bool Matches(Node node)
        {
            if (!MatchCompound(node, parts[^1])) return false;
            // Propagate reachable ancestors, retaining alternatives for mixed combinators.
            var current = new HashSet<Node> { node };
            for (int i = parts.Length - 1; i > 0; i--)
            {
                var next = new HashSet<Node>();
                var visited = new HashSet<Node>();
                foreach (var candidate in current)
                    for (var parent = candidate.Parent; parent != null; parent = parent.Parent)
                    {
                        if (!visited.Add(parent)) break;
                        if (MatchCompound(parent, parts[i - 1])) next.Add(parent);
                        if (parts[i].Direct) break;
                    }
                if (next.Count == 0) return false;
                current = next;
            }
            return true;
        }
    }
    public static CoreSelector? ParseCoreSelector(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        int i = 0;
        bool Space(char c) => c is ' ' or '\t' or '\r' or '\n' or '\f';
        bool SkipSpace() { int start = i; while (i < text.Length && Space(text[i])) i++; return i != start; }
        bool Start(char c) => char.IsAsciiLetter(c) || c == '_' || c >= 128;
        bool Name(char c) => Start(c) || char.IsAsciiDigit(c) || c == '-';
        string? ReadName()
        {
            int start = i;
            if (i < text.Length && text[i] == '-') i++;
            if (i >= text.Length || !(Start(text[i]) || (i > start && text[i] == '-'))) return null;
            i++;
            while (i < text.Length && Name(text[i])) i++;
            return text[start..i];
        }
        var parts = new List<CoreSelector.Compound>();
        SkipSpace();
        bool direct = false;
        while (i < text.Length)
        {
            string? tag = null;
            var ids = new List<string>();
            var classes = new List<string>();
            if (text[i] is not ('.' or '#')) { tag = ReadName(); if (tag == null) return null; }
            while (i < text.Length && text[i] is '.' or '#')
            {
                char prefix = text[i++];
                var name = ReadName();
                if (name == null) return null;
                (prefix == '#' ? ids : classes).Add(name);
            }
            parts.Add(new(tag, ids.ToArray(), classes.ToArray(), direct));
            bool space = SkipSpace();
            if (i == text.Length) break;
            direct = text[i] == '>';
            if (direct) { i++; SkipSpace(); if (i == text.Length) return null; }
            else if (!space) return null;
        }
        return parts.Count == 0 ? null : new CoreSelector(parts.ToArray());
    }
    public static IEnumerable<Node> QueryCoreAll(Node root, string? selector)
    {
        var parsed = ParseCoreSelector(selector);
        return parsed == null ? Enumerable.Empty<Node>() : root.DocumentTree().Where(parsed.Matches);
    }
}
