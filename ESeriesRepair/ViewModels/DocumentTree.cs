using ESeriesRepair.Core.Library;
using ESeriesRepair.Localization;
using ESeriesRepair.Mvvm;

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
                .Select(g => new TreeNode(g.Key, Labels.Group(g.Key), names.GetValueOrDefault(g.Key) ?? Loc.T("Tree.Unnamed"), null, Leaves(g), expanded)).ToList();
            children.AddRange(Leaves(main.Where(d => d.Group.Length < 4)));
            roots.Add(new TreeNode(main.Key, main.Key, names.GetValueOrDefault(main.Key) ?? "", null, children, expanded));
        }
        var others = Leaves(byMain[NoGroup]);
        // Workshop equipment has no groups at all
        if (roots.Count == 0)
            return others;
        if (others.Count > 0)
            roots.Add(new TreeNode(NoGroup, "", Loc.T("Tree.NoGroup"), null, others, expanded));
        return roots;

        List<TreeNode> Leaves(IEnumerable<Document> list) => list.OrderBy(d => d.Number.Length == 0).ThenBy(d => d.Number, StringComparer.Ordinal).ThenBy(d => d.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(d => d.Variant, StringComparer.Ordinal).ThenBy(d => d.Key, StringComparer.Ordinal)
            .Select(d => new TreeNode(d.Key, Labels.Number(d.Number), d.Variant.Length > 0 ? $"{d.Title} · {d.Variant}" : d.Title, d, [], expanded)).ToList();
    }
}
