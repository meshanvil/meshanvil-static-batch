#nullable enable
using System.Collections.Generic;
using System.Linq;

namespace MeshAnvil.StaticBatch;

internal static class CompleteSurfaceGroups
{
    // A node can be retired only when every one of its surfaces has a replacement.
    internal static IReadOnlyList<MergeGroup> Keep(IReadOnlyList<MergeGroup> plan, IReadOnlyList<int> ownerBySurface)
    {
        var surfacesByOwner = Enumerable.Range(0, ownerBySurface.Count)
            .ToLookup(surface => ownerBySurface[surface]);
        var groupBySurface = new Dictionary<int, int>();
        var remaining = new int[plan.Count];
        for (int i = 0; i < plan.Count; i++)
        {
            remaining[i] = plan[i].Ids.Count;
            foreach (int surface in plan[i].Ids)
                groupBySurface.Add(surface, i);
        }

        var excluded = new HashSet<int>();
        var pending = new Queue<int>();
        void Exclude(int owner)
        {
            if (excluded.Add(owner))
                pending.Enqueue(owner);
        }

        foreach (var owner in surfacesByOwner)
        {
            if (owner.Any(surface => !groupBySurface.ContainsKey(surface)))
                Exclude(owner.Key);
        }

        while (pending.TryDequeue(out int owner))
        {
            foreach (int surface in surfacesByOwner[owner])
            {
                if (!groupBySurface.TryGetValue(surface, out int index) || --remaining[index] != 1)
                    continue;
                foreach (int member in plan[index].Ids)
                    Exclude(ownerBySurface[member]);
            }
        }

        var result = new List<MergeGroup>();
        for (int i = 0; i < plan.Count; i++)
        {
            if (remaining[i] >= 2)
                result.Add(plan[i] with { Ids = plan[i].Ids.Where(id => !excluded.Contains(ownerBySurface[id])).ToArray() });
        }
        return result;
    }
}
