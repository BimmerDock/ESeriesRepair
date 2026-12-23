namespace ESeriesRepair.Core.Pages;

public static class PageLinks
{
    /// <summary>The links of a page with their text, in the order of the page, each once.</summary>
    public static IReadOnlyList<Text> Of(Page page) => Texts(page.Blocks).Where(t => t.Link != null).DistinctBy(t => t.Link, StringComparer.OrdinalIgnoreCase).ToList();

    static IEnumerable<Text> Texts(IEnumerable<Block> blocks) => blocks.SelectMany(block => block switch
    {
        Heading h => h.Texts,
        Paragraph p => p.Texts,
        ListBlock l => l.Items.SelectMany(i => i.Label.Concat(Texts(i.Blocks))),
        Step s => Texts(s.Pictures.Concat(s.Content)),
        Notice n => n.Title.Concat(Texts(n.Blocks)),
        Group g => Texts(g.Blocks),
        Table t => t.Rows.SelectMany(r => r.Cells).SelectMany(c => Texts(c.Blocks)),
        _ => [],
    });
}
