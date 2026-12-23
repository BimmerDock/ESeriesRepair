using ESeriesRepair.Core.Library;
using ESeriesRepair.Localization;
using ESeriesRepair.Mvvm;
using ESeriesRepair.Services;

namespace ESeriesRepair.ViewModels;

/// <summary>A main group, a subgroup, or a document.</summary>
/// <param name="path">Tells the group again in the tree of another car.</param>
public sealed class TreeNode(string path, string code, string title, Document? document, IReadOnlyList<TreeNode> children, HashSet<string> expanded) : ObservableObject
{
    public string Code => code;

    public string Title => title;

    public Document? Document => document;

    public IReadOnlyList<TreeNode> Children => children;

    public bool IsGroup => document == null;

    public bool IsExpanded
    {
        get => IsGroup && expanded.Contains(path);
        set
        {
            if (IsGroup && (value ? expanded.Add(path) : expanded.Remove(path)))
                OnPropertyChanged();
        }
    }

    public override string ToString() => $"{code} {title}".Trim();
}

/// <summary>The symptoms with what there is to read for the chosen car; those without anything are left out.</summary>
static class SymptomTree
{
    /// <param name="count">How many documents are in it, each counted once.</param>
    public static IReadOnlyList<TreeNode> Of(IReadOnlyList<Symptom> symptoms, ILookup<int, Document> documents, Func<Document, bool> take, HashSet<string> expanded, out int count)
    {
        var children = symptoms.ToLookup(s => s.Parent);
        var all = new HashSet<Document>();
        var tree = Below(0, all);
        count = all.Count;
        return tree;

        List<TreeNode> Below(int parent, HashSet<Document> found)
        {
            var nodes = new List<TreeNode>();
            foreach (var symptom in children[parent])
            {
                var own = new HashSet<Document>(documents[symptom.Id].Where(take));
                var leaves = DocumentTree.Leaves(own, expanded);
                var groups = Below(symptom.Id, own);
                if (own.Count == 0)
                    continue;
                nodes.Add(new TreeNode(PathOf(symptom), "", $"{symptom.Name} ({own.Count})", null, [.. groups, .. leaves], expanded));
                found.UnionWith(own);
            }
            return nodes;
        }
    }

    public const string PathStart = "symptom ";

    public static string PathOf(Symptom symptom) => $"{PathStart}{symptom.Id}";

    /// <summary>Those with something to read for the car; the ones with the most come first.</summary>
    public static IReadOnlyList<SymptomItem> Items(IReadOnlyList<Symptom> symptoms, IEnumerable<Symptom> found, ILookup<int, Document> documents, Func<Document, bool> take, int most)
    {
        var children = symptoms.ToLookup(s => s.Parent);
        var byId = symptoms.ToDictionary(s => s.Id);
        return found.Select(s => (Symptom: s, Count: Within(s).Where(take).Distinct().Count())).Where(s => s.Count > 0).OrderByDescending(s => s.Count).Take(most)
            .Select(s => new SymptomItem(s.Symptom, $"{s.Symptom.Name} ({s.Count})", string.Join(" › ", Above(s.Symptom)))).ToList();

        IEnumerable<Document> Within(Symptom symptom) => documents[symptom.Id].Concat(children[symptom.Id].SelectMany(Within));

        IEnumerable<string> Above(Symptom symptom)
        {
            var names = new List<string>();
            while (byId.TryGetValue(symptom.Parent, out symptom!))
                names.Insert(0, symptom.Name);
            return names;
        }
    }
}

/// <summary>What the reader began, marked or wrote to, for the chosen car.</summary>
static class OwnTree
{
    /// <summary>The keys as they are now, for another thread.</summary>
    internal sealed record Keys(IReadOnlyList<StartedJob> Begun, IReadOnlyList<string> Starred, IReadOnlyList<string> Written, IReadOnlyList<string> Tools);

    public static readonly string[] Paths = ["Own.Begun", "Own.Starred", "Own.Written", "Own.Tools"];

    /// <param name="car">As in <see cref="StartedJob.Car"/>.</param>
    public static Keys Read(OwnNotes notes, string car) => new(notes.Jobs.Where(j => j.Car == car && !j.IsFinished).ToList(),
        notes.Notes.Where(n => n.Value.IsStarred).Select(n => n.Key).ToList(), notes.Notes.Where(n => n.Value.Text.Length > 0).Select(n => n.Key).Union(notes.CarNotes.Where(n => n.Car == car).Select(n => n.Key)).ToList(), notes.Tools.ToList());

    /// <param name="find">A document that is not in this library is left out.</param>
    public static IReadOnlyList<TreeNode> Of(Keys keys, Func<string, Document?> find, Func<Document, bool> take, HashSet<string> expanded, out int count)
    {
        var all = new HashSet<Document>();
        var tree = new List<TreeNode>();
        // The last one that was worked on comes first
        Add(Paths[0], keys.Begun.Select(j => (Document: find(j.Key), Job: j)).Where(j => j.Document != null && take(j.Document))
            .Select(j => new TreeNode("", $"{j.Job.Done.Count}/{j.Job.Total}", $"{Labels.Number(j.Document!.Number)} {j.Document.Title}".Trim(), j.Document, [], expanded)).ToList());
        Add(Paths[1], Leaves(keys.Starred));
        Add(Paths[2], Leaves(keys.Written));
        Add(Paths[3], Leaves(keys.Tools));
        count = all.Count;
        return tree;

        List<TreeNode> Leaves(IEnumerable<string> found) => DocumentTree.Leaves(found.Select(find).OfType<Document>().Where(take), expanded);

        void Add(string path, List<TreeNode> leaves)
        {
            all.UnionWith(leaves.Select(l => l.Document!));
            if (leaves.Count > 0)
                tree.Add(new TreeNode(path, "", $"{Loc.T(path)} ({leaves.Count})", null, leaves, expanded));
        }
    }
}

static class DocumentTree
{
    const string NoGroup = "-";

    /// <param name="expanded">The groups that are open; kept from one tree to the next.</param>
    public static IReadOnlyList<TreeNode> Of(IEnumerable<Document> documents, IReadOnlyDictionary<string, string> names, HashSet<string> expanded)
    {
        var byMain = documents.ToLookup(d => d.Group.Length == 0 ? NoGroup : d.Group[..2]);
        var roots = new List<TreeNode>();
        foreach (var main in byMain.Where(g => g.Key != NoGroup).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var children = main.Where(d => d.Group.Length == 4).GroupBy(d => d.Group).OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => new TreeNode(g.Key, Labels.Group(g.Key), names.GetValueOrDefault(g.Key) ?? Loc.T("Tree.Unnamed"), null, Leaves(g, expanded), expanded)).ToList();
            children.AddRange(Leaves(main.Where(d => d.Group.Length < 4), expanded));
            roots.Add(new TreeNode(main.Key, main.Key, names.GetValueOrDefault(main.Key) ?? "", null, children, expanded));
        }
        var others = Leaves(byMain[NoGroup], expanded);
        // Workshop equipment has no groups at all
        if (roots.Count == 0)
            return others;
        if (others.Count > 0)
            roots.Add(new TreeNode(NoGroup, "", Loc.T("Tree.NoGroup"), null, others, expanded));
        return roots;
    }

    /// <summary>By number, then by title.</summary>
    public static List<TreeNode> Leaves(IEnumerable<Document> list, HashSet<string> expanded) =>
        list.OrderBy(d => d.Number.Length == 0).ThenBy(d => d.Number, StringComparer.Ordinal).ThenBy(d => d.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(d => d.Variant, StringComparer.Ordinal).ThenBy(d => d.Key, StringComparer.Ordinal)
            .Select(d => new TreeNode(d.Key, Labels.Number(d.Number), d.Variant.Length > 0 ? $"{d.Title} · {d.Variant}" : d.Title, d, [], expanded)).ToList();
}
