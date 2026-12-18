using System.Text.Json;

namespace Kit;

public sealed partial class Document
{
    sealed record Mutation(int seq, string type, int target, int[] ancestors, string? attributeName,
        string? oldValue, int[] added, int[] removed, int previousSibling, int nextSibling);
    readonly List<Mutation> mutations = [];
    bool tracking;
    int mutationSequence;
    internal bool HasMutations => mutations.Count != 0;
    public int mutationVersion() => mutationSequence;
    public void trackMutations(bool enabled)
    {
        tracking = enabled;
        if (!enabled) mutations.Clear();
    }
    public string takeMutations()
    {
        string result = JsonSerializer.Serialize(mutations);
        mutations.Clear();
        return result;
    }
    void Changed(string type, Node target, string? attribute = null, string? old = null,
        IEnumerable<Node>? added = null, IEnumerable<Node>? removed = null, Node? previous = null, Node? next = null)
    {
        if (!tracking || mutations.Count >= 2048) return;
        List<int> ancestors = [];
        for (Node? p = target; p != null; p = p.Parent) ancestors.Add(IdFor(p));
        mutations.Add(new(++mutationSequence, type, IdFor(target), ancestors.ToArray(), attribute, old,
            added?.Select(IdFor).ToArray() ?? [], removed?.Select(IdFor).ToArray() ?? [], Id(previous), Id(next)));
    }
    void InsertTracked(Node parent, Node child, int index)
    {
        var oldParent = child.Parent;
        styleDirty(parent);
        styleDirty(oldParent);
        styleDirty(child, true);
        var oldChildren = oldParent?.Children.ToArray() ?? [];
        var additions = child.Tag == "#fragment" ? child.Children.ToArray() : new[] { child };
        parent.Insert(child, index);
        if (oldParent != null && child.Tag != "#fragment")
        {
            int at = Array.IndexOf(oldChildren, child);
            Changed("childList", oldParent, removed: [child],
                previous: at > 0 ? oldChildren[at - 1] : null, next: at + 1 < oldChildren.Length ? oldChildren[at + 1] : null);
        }
        int pos = additions.Length == 0 ? -1 : parent.Children.IndexOf(additions[0]);
        if (pos >= 0)
            Changed("childList", parent, added: additions, previous: pos > 0 ? parent.Children[pos - 1] : null,
                next: pos + additions.Length < parent.Children.Count ? parent.Children[pos + additions.Length] : null);
    }
    void RemoveTracked(Node child)
    {
        var parent = child.Parent;
        if (parent == null) return;
        styleDirty(parent);
        styleDirty(child, true);
        int at = parent.Children.IndexOf(child);
        Changed("childList", parent, removed: [child], previous: at > 0 ? parent.Children[at - 1] : null,
            next: at + 1 < parent.Children.Count ? parent.Children[at + 1] : null);
        child.Remove();
    }
}
