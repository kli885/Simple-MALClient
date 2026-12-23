using System.Collections.ObjectModel;

namespace SimpleMALClient.Controls;

/// <summary>Updates the list behind a grid in place, so the grid keeps its scroll position and unchanged cards.</summary>
public static class ListSync
{
    /// <summary>Past this many changes it's cheaper to give the grid a new list.</summary>
    private const int MaxSteps = 60;

    /// <summary>
    /// Makes <paramref name="shown"/> match <paramref name="target"/>. Returns false, changing nothing, if they
    /// differ too much for that to be worthwhile.
    /// </summary>
    public static bool TryUpdate<T>(ObservableCollection<T> shown, IReadOnlyList<T> target) where T : class
    {
        // Work the steps out on a copy first, then replay them on the real list.
        var copy = shown.ToList();
        var steps = new List<Action>();
        var wanted = target.ToHashSet();

        for (var i = copy.Count - 1; i >= 0; i--)
        {
            if (wanted.Contains(copy[i])) continue;
            var index = i;
            copy.RemoveAt(index);
            steps.Add(() => shown.RemoveAt(index));
            if (steps.Count > MaxSteps) return false;
        }

        for (var i = 0; i < target.Count; i++)
        {
            var item = target[i];
            if (i < copy.Count && ReferenceEquals(copy[i], item)) continue;
            var to = i;
            var from = i < copy.Count ? copy.IndexOf(item, i) : -1;
            if (from >= 0)
            {
                copy.RemoveAt(from);
                steps.Add(() => shown.Move(from, to));
            }
            else
            {
                steps.Add(() => shown.Insert(to, item));
            }
            copy.Insert(to, item);
            if (steps.Count > MaxSteps) return false;
        }

        while (copy.Count > target.Count) // only if the old list had duplicates
        {
            copy.RemoveAt(copy.Count - 1);
            steps.Add(() => shown.RemoveAt(shown.Count - 1));
        }

        foreach (var step in steps) step();
        return true;
    }
}
