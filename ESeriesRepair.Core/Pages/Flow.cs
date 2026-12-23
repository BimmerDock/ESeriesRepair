using System.Text;

namespace ESeriesRepair.Core.Pages;

/// <summary>Collects the blocks of a part of a page; loose text becomes a paragraph as soon as a block follows.</summary>
sealed class Flow(bool keepBlank = false)
{
    /// <summary>A line break that is meant; those of the file are only spaces.</summary>
    public const char Break = '\v';

    readonly List<Block> blocks = [];
    readonly List<Text> line = [];

    public bool IsLineEmpty => line.All(t => string.IsNullOrWhiteSpace(t.Value));

    public void Add(Text text) => line.Add(text);

    public void Add(Block block)
    {
        EndLine();
        blocks.Add(block);
    }

    public void Add(IEnumerable<Block> added)
    {
        EndLine();
        blocks.AddRange(added);
    }

    public void EndLine(bool isParagraph = false)
    {
        var texts = Tidy(line);
        line.Clear();
        if (texts.Count > 0 || isParagraph && keepBlank)
            blocks.Add(new Paragraph(texts));
    }

    /// <summary>The text collected so far, as a text of its own (a title, a label).</summary>
    public IReadOnlyList<Text> TakeLine()
    {
        var texts = Tidy(line);
        line.Clear();
        return texts;
    }

    public List<Block> End()
    {
        EndLine();
        while (blocks.Count > 0 && blocks[^1] is Paragraph { Texts.Count: 0 })
            blocks.RemoveAt(blocks.Count - 1);
        return blocks;
    }

    /// <summary>One space between words, none at the ends or beside a line break. Hard spaces stay.</summary>
    static List<Text> Tidy(List<Text> source)
    {
        var result = new List<Text>();
        bool space = false, start = true;
        foreach (var text in source)
        {
            if (text.Style.HasFlag(TextStyle.Caption))
            {
                if (space && !start)
                    Append(" ", text with { Style = TextStyle.None, Link = null });
                result.Add(text);
                (space, start) = (false, false);
                continue;
            }
            var value = new StringBuilder();
            foreach (char c in text.Value)
            {
                if (c is ' ' or '\t' or '\r' or '\n')
                {
                    space = true;
                }
                else if (c == Break)
                {
                    value.Append('\n');
                    (space, start) = (false, true);
                }
                else
                {
                    if (space && !start)
                    {
                        // The space belongs to the text before: a link must not begin with one
                        if (value.Length == 0 && result.Count > 0 && result[^1] is { } last && !last.Style.HasFlag(TextStyle.Caption) && last.Link == null)
                            result[^1] = last with { Value = last.Value + ' ' };
                        else if (value.Length == 0 && result.Count > 0)
                            result.Add(new Text(" "));
                        else
                            value.Append(' ');
                    }
                    value.Append(c);
                    (space, start) = (false, false);
                }
            }
            Append(value.ToString(), text);
        }
        // Breaks at the ends say nothing
        while (result.Count > 0 && !result[0].Style.HasFlag(TextStyle.Caption) && result[0].Value.TrimStart('\n') is var first && first != result[0].Value)
            Replace(0, first);
        while (result.Count > 0 && !result[^1].Style.HasFlag(TextStyle.Caption) && result[^1].Value.TrimEnd('\n', ' ') is var end && end != result[^1].Value)
            Replace(result.Count - 1, end);
        return result;

        void Append(string value, Text like)
        {
            if (value.Length == 0)
                return;
            if (result.Count > 0 && result[^1].Style == like.Style && result[^1].Link == like.Link)
                result[^1] = result[^1] with { Value = result[^1].Value + value };
            else
                result.Add(like with { Value = value });
        }

        void Replace(int index, string value)
        {
            if (value.Length == 0)
                result.RemoveAt(index);
            else
                result[index] = result[index] with { Value = value };
        }
    }
}
