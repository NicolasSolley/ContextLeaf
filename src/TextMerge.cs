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

    internal readonly record struct Change(int Line,int Start,int End);

    // Match unchanged lines as anchors. Inserted lines do not light up the
    // remainder of the page, even with several disjoint edits in a single save.
    internal static IEnumerable<Change> CompareLines(string[] old,string[] next,int[] carry)
    {
        int first=0, a=old.Length, b=next.Length;
        while(first<a && first<b && old[first]==next[first]) { carry[first]=first; first++; }
        if(first==a && first==b) yield break;
        while(a>first && b>first && old[a-1]==next[b-1]) { a--; b--; carry[b]=a; }
        if(first==b)
        {
            if(next.Length>0)
            {
                int line=Math.Min(first,next.Length-1);
                int at=first==next.Length ? next[line].Length : 0;
                yield return new(line,at,at);
            }
            yield break;
        }
        var anchors=new Dictionary<string,Queue<int>>();
        for(int i=first;i<a;i++)
        {
            if(!anchors.TryGetValue(old[i],out var positions)) anchors[old[i]]=positions=new();
            positions.Enqueue(i);
        }
        int prev=first, start=first;
        for(int i=first;i<=b;i++)
        {
            int anchor=a;
            if(i<b)
            {
                if(!anchors.TryGetValue(next[i],out var positions)) continue;
                while(positions.Count>0 && positions.Peek()<prev) positions.Dequeue();
                if(positions.Count==0) continue;
                anchor=positions.Dequeue();
                carry[i]=anchor;
            }
            for(int j=start;j<i;j++)
            {
                if(i-start==anchor-prev)
                {
                    var diff=Difference(old[prev+j-start],next[j]);
                    yield return new(j,diff.Start,diff.Start+diff.Insert.Length);
                }
                else yield return new(j,0,next[j].Length);
            }
            prev=anchor+1;
            start=i+1;
        }
    }

    // Store positions only. Rebase earlier unread lines when another save
    // inserts or removes text above them, using the same anchors as the editor.
    internal static int[] UnreadLines(string? before,string after,int[]? unread)
    {
        var next=after.ReplaceLineEndings("\n").Split('\n');
        if(before==null) return Enumerable.Range(0,next.Length).ToArray();
        var carry=new int[next.Length];
        Array.Fill(carry,-1);
        var changed=CompareLines(before.ReplaceLineEndings("\n").Split('\n'),next,carry)
            .Select(change=>change.Line).ToHashSet();
        if(unread is { Length:>0 })
        {
            var prior=unread.ToHashSet();
            for(int line=0;line<carry.Length;line++)
                if(carry[line]>=0 && prior.Contains(carry[line])) changed.Add(line);
        }
        return changed.Order().ToArray();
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
