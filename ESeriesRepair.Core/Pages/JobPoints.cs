using System.Security.Cryptography;
using System.Text;
using ESeriesRepair.Core.Library;

namespace ESeriesRepair.Core.Pages;

/// <summary>
/// What can be ticked off on a page: the steps of a job, or the lines of an inspection sheet with those below them. Each has a key made of its own
/// words, so that it is found again on the page of another car, and after the library was read in anew.
/// </summary>
public static class JobPoints
{
    /// <returns>By the <see cref="Step"/> or <see cref="ListItem"/> of the page itself; empty: there is nothing to tick off.</returns>
    public static IReadOnlyDictionary<object, string> Of(Page page, DocumentKind kind)
    {
        var points = kind switch
        {
            DocumentKind.Repair => Steps(page.Blocks, "").ToList(),
            DocumentKind.Inspection => Lines(page.Blocks, "").ToList(),
            _ => [],
        };
        var keys = new Dictionary<object, string>(ReferenceEqualityComparer.Instance);
        // A single step is the whole job
        if (points.Count < 2)
            return keys;
        var same = new Dictionary<string, int>();
        foreach (var (point, text) in points)
        {
            string key = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..12];
            int count = same[key] = same.GetValueOrDefault(key) + 1;
            keys[point] = count == 1 ? key : $"{key}-{count}";
        }
        return keys;
    }

    static IEnumerable<(object Point, string Text)> Steps(IEnumerable<Block> blocks, string condition)
    {
        foreach (var block in blocks.Where(IsForCar))
        {
            string own = condition + Condition(block.Part);
            if (block is Group group)
            {
                foreach (var step in Steps(group.Blocks, own))
                    yield return step;
            }
            // A warning alone is nothing to do
            else if (block is Step step && (step.Pictures.Count > 0 || step.Content.Any(b => b is not Notice)))
                yield return (step, own + TextOf(step));
        }
    }

    static IEnumerable<(object Point, string Text)> Lines(IEnumerable<Block> blocks, string condition)
    {
        foreach (var block in blocks.Where(IsForCar))
        {
            string own = condition + Condition(block.Part);
            if (block is Group group)
            {
                foreach (var line in Lines(group.Blocks, own))
                    yield return line;
            }
            else if (block is ListBlock list)
            {
                foreach (var item in list.Items)
                {
                    string text = own + Text(item.Label) + TextOf(item.Blocks);
                    yield return (item, text);
                    // "Check the acid level" below "Battery"
                    foreach (var line in Lines(item.Blocks, text))
                        yield return line;
                }
            }
        }
    }

    /// <summary>What is only shown in grey is not to be done.</summary>
    static bool IsForCar(Block block) => block.Part?.Verdict?.State != PartState.Other;

    static string Condition(PartMark? part) => part == null ? "" : $"[{part.Id} {part.Condition}]";

    static string TextOf(Step step) => string.Concat(step.Pictures.OfType<Picture>().Select(p => p.Name + "|")) + TextOf(step.Content);

    /// <summary>Without what is not for every car: it can be on the page or not.</summary>
    static string TextOf(IEnumerable<Block> blocks) => string.Concat(blocks.Where(b => b.Part == null).Select(b => b switch
    {
        Heading h => Text(h.Texts),
        Paragraph p => Text(p.Texts),
        Notice n => Text(n.Title) + TextOf(n.Blocks),
        ListBlock l => string.Concat(l.Items.Select(i => Text(i.Label) + TextOf(i.Blocks))),
        Table t => string.Concat(t.Rows.Where(r => r.Part == null).SelectMany(r => r.Cells).Select(c => TextOf(c.Blocks))),
        Group g => TextOf(g.Blocks),
        _ => "",
    }));

    static string Text(IEnumerable<Text> texts) => string.Join(' ', string.Concat(texts.Where(t => !t.Style.HasFlag(TextStyle.Caption)).Select(t => t.Value)).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) + "|";
}
