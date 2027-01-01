namespace Notes;

// A conservative three-way merge. Treat each writer's changes as a single
// replacement span. Never guess an ordering for competing insertions.
internal static class TextMerge
{
    internal readonly record struct Edit(int Start, int End, string Insert)
    {
        internal string Apply(string text) => text[..Start] + Insert + text[End..];
        internal int Map(int caret) => caret <= Start ? caret :
            caret >= End ? caret + Insert.Length - (End-Start) : Start + Math.Min(caret-Start,Insert.Length);
    }

    internal static Edit Difference(string before, string after)
    {
        int from = 0, a = before.Length, b = after.Length;
        while (from < a && from < b && before[from] == after[from]) from++;
        while (a > from && b > from && before[a-1] == after[b-1]) { a--; b--; }
        return new Edit(from,a,after[from..b]);
    }

    internal static bool TryMerge(string original, string local, string other, out string result)
    {
        if (local == original || local == other) { result = other; return true; }
        if (other == original) { result = local; return true; }
        var first = Difference(original,local);
        var second = Difference(original,other);
        if (second.Start < first.Start) (first,second) = (second,first);
        if (first.End > second.Start || first.Start == second.Start)
        {
            result = local;
            return false;
        }
        result = first.Apply(second.Apply(original));
        return true;
    }
}
