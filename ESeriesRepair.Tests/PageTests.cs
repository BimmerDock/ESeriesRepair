using BimmerDock.Ista;
using ESeriesRepair.Core.Library;
using ESeriesRepair.Core.Pages;

namespace ESeriesRepair.Tests;

/// <summary>Reading pages, with texts that are made up.</summary>
public sealed class PageTests
{
    static string TextOf(IEnumerable<Block> blocks) => string.Join(" / ", blocks.OfType<Paragraph>().Select(p => string.Concat(p.Texts.Select(t => t.Value))));

    static string[] RowsOf(Table table) => table.Rows.Select(r => string.Join(" | ", r.Cells.Select(c => TextOf(c.Blocks)))).ToArray();

    static Page Job(string steps) => PageReader.Read($"<REPAIRMANUALDOCUMENT><PROCESS>{steps}</PROCESS></REPAIRMANUALDOCUMENT>");

    static string Sign(string name) => $"<ILLUSTRATION><GRAPHIC SRC=\"GRCI0000-{name}.png\" LINKID=\"G1\"/></ILLUSTRATION>";

    [Fact]
    public void Lines_of_neighbouring_cells_stay_side_by_side()
    {
        var page = PageReader.Read("""
            <TIGHTENINGTORQUES><TABLE><TGROUP COLS="2"><COLSPEC COLNAME="1" COLWIDTH="60mm"/><COLSPEC COLNAME="2" COLWIDTH="20mm"/><TBODY>
              <ROW><ENTRY><PARAGRAPH>Widget to frame</PARAGRAPH><PARAGRAPH/><PARAGRAPH>Lid to widget</PARAGRAPH></ENTRY>
                   <ENTRY><PARAGRAPH>11 Nm</PARAGRAPH><PARAGRAPH/><PARAGRAPH>7 Nm</PARAGRAPH></ENTRY></ROW>
            </TBODY></TGROUP></TABLE></TIGHTENINGTORQUES>
            """);
        var table = Assert.Single(page.Blocks.OfType<Table>());
        Assert.Equal(["Widget to frame | 11 Nm", " | ", "Lid to widget | 7 Nm"], RowsOf(table));
        Assert.Equal([false, false, true], table.Rows.Select(r => r.Separated));
    }

    [Fact]
    public void Torque_rows_know_their_number_and_cars()
    {
        static string Row(string number, string text, string series, string more = "") => $"<ROW><ENTRY>{(number.Length == 0 ? "" : $"<ADDRESS>{number}</ADDRESS>")}{text}</ENTRY><ENTRY><VALIDITY>{series}</VALIDITY></ENTRY>{more}</ROW>";
        var rows = PageReader.Read($"""
            <TIGHTENINGTORQUES><TABLE><TGROUP COLS="2"><COLSPEC COLNAME="1"/><COLSPEC COLNAME="2"/><TBODY>
              {Row("2AZ", "Widget", "<SERIES>E81</SERIES><SERIES>E82</SERIES>")}{Row("", "", "<SERIES>E90</SERIES><ENGINE>N52B30</ENGINE>")}{Row("", "Something new", "<SERIES>E90</SERIES>")}
            </TBODY></TGROUP></TABLE></TIGHTENINGTORQUES>
            """).Blocks.OfType<Table>().Single().Rows;
        Assert.Equal(["2AZ", "2AZ", null], rows.Select(r => r.Torque?.Number));
        bool[] For(string chassis, string? engine = null) => rows.Take(2).Select(r => r.Torque!.MayBeFor(new VehicleFilter { Chassis = [chassis], Engine = engine })).ToArray();
        Assert.Equal([true, false], For("E82"));
        Assert.Equal([false, true], For("E90", "N52"));
        Assert.Equal([false, false], For("E90", "N43"));
    }

    [Theory]
    [InlineData("E60 / E61", "", "E61", "N52", true, "")]
    [InlineData("E60 / E61", "", "E46", "M54", false, null)]
    [InlineData("E46 Convertible", "", "E46", "M54", true, "E46 Convertible")]
    [InlineData("All, without E46", "", "E39", null, true, "All, without E46")]
    [InlineData("Z3", "", "E46", null, true, "Z3")]
    [InlineData("All", "alle", "E46", "M54", true, "")]
    [InlineData("E46", "S54", "E46", null, true, "S54")]
    [InlineData("E46", "S 54", "E46", "M54", false, null)]
    [InlineData("E46", "except S54", "E46", "M54", true, "except S54")]
    [InlineData("E90", "N47 D20 K1", "E90", "N47", true, "N47 D20 K1")]
    [InlineData("E70M", "S63O 0", "E70", "S63", true, "E70M, S63O 0")]
    public void A_torque_is_only_for_others_when_that_is_sure(string series, string engine, string chassis, string? carEngine, bool isPossible, string? limits)
    {
        var row = new TorqueRow("1AZ", [series], engine.Length > 0 ? [engine] : []);
        var car = new VehicleFilter { Chassis = [chassis], Engine = carEngine };
        Assert.Equal(isPossible, row.MayBeFor(car));
        if (isPossible)
            Assert.Equal(limits, string.Join(", ", row.LimitsFor(car)));
    }

    [Fact]
    public void The_same_screw_without_a_number_is_another_value_for_it()
    {
        static string Row(string number, string text, string engine) => $"<ROW><ENTRY><RELATION><ADDRESS>{number}</ADDRESS><PARAGRAPH>{text}</PARAGRAPH></RELATION></ENTRY><ENTRY><VALIDITY><ENGINE>{engine}</ENGINE></VALIDITY></ENTRY></ROW>";
        var rows = PageReader.Read($"""
            <TIGHTENINGTORQUES><TABLE><TGROUP COLS="2"><COLSPEC COLNAME="1"/><COLSPEC COLNAME="2"/><TBODY>
              {Row("1AZ", "Widget", "N52")}<ROW><ENTRY/><ENTRY><PARAGRAPH>45 degrees</PARAGRAPH></ENTRY></ROW>{Row("", "Widget", "")}{Row("", "Lid", "")}
            </TBODY></TGROUP></TABLE></TIGHTENINGTORQUES>
            """).Blocks.OfType<Table>().Single().Rows;
        Assert.Equal(["1AZ", "1AZ", "1AZ", null], rows.Select(r => r.Torque?.Number));
        // The angle belongs to the first value; the next one is for the other engines
        Assert.Same(rows[0].Torque, rows[1].Torque);
        var other = new VehicleFilter { Chassis = ["E90"], Engine = "N43" };
        Assert.Equal([false, false, true], rows.Take(3).Select(r => r.Torque!.MayBeFor(other)));
    }

    [Theory]
    [InlineData("34 11 2AZ", "2AZ")]
    [InlineData("34\u00A011\u00A012AZ", "12AZ")]
    [InlineData("setpoint value", null)]
    [InlineData("AZ", null)]
    public void A_link_names_the_row_of_the_torque(string link, string? number) => Assert.Equal(number, TorqueRow.NumberIn(link));

    [Fact]
    public void Links_come_in_the_order_of_the_page()
    {
        var page = Job("<OPERATINGSTEP><PARAGRAPH><HOTSPOT LINKID=\"H2\">one</HOTSPOT> and <HOTSPOT LINKID=\"H1\">two</HOTSPOT>, <HOTSPOT LINKID=\"h2\">again</HOTSPOT></PARAGRAPH></OPERATINGSTEP>");
        Assert.Equal(["one", "two"], PageLinks.Of(page).Select(t => t.Value));
    }

    [Fact]
    public void Cells_with_different_numbers_of_lines_are_left_alone()
    {
        var page = PageReader.Read("""
            <TIGHTENINGTORQUES><TABLE><TGROUP COLS="2"><COLSPEC COLNAME="1"/><COLSPEC COLNAME="2"/><TBODY>
              <ROW><ENTRY><PARAGRAPH>Widget</PARAGRAPH><PARAGRAPH>to frame</PARAGRAPH></ENTRY><ENTRY><PARAGRAPH>1</PARAGRAPH><PARAGRAPH>2</PARAGRAPH><PARAGRAPH>3</PARAGRAPH></ENTRY></ROW>
            </TBODY></TGROUP></TABLE></TIGHTENINGTORQUES>
            """);
        Assert.Equal(["Widget / to frame | 1 / 2 / 3"], RowsOf(page.Blocks.OfType<Table>().Single()));
    }

    [Theory]
    [InlineData("WARNUNG", NoticeKind.Warning)]
    [InlineData("ACHTUNG", NoticeKind.Important)]
    [InlineData("HINWEIS", NoticeKind.Note)]
    public void A_sign_beside_plain_text_becomes_a_notice(string sign, NoticeKind kind)
    {
        var step = Assert.IsType<Step>(Assert.Single(Job($"<OPERATINGSTEP>{Sign(sign)}<PARAGRAPH>Mind the widget.</PARAGRAPH></OPERATINGSTEP>").Blocks));
        Assert.Empty(step.Pictures);
        var notice = Assert.IsType<Notice>(Assert.Single(step.Content));
        Assert.Equal((kind, "Mind the widget."), (notice.Kind, TextOf(notice.Blocks)));
    }

    [Fact]
    public void A_sign_makes_a_notice_graver_but_never_milder()
    {
        NoticeKind Kind(string sign, string type) => Job($"<OPERATINGSTEP>{Sign(sign)}<HINT TYPE=\"{type}\"><PARAGRAPH>Mind it.</PARAGRAPH></HINT></OPERATINGSTEP>")
            .Blocks.OfType<Step>().Single().Content.OfType<Notice>().Single().Kind;
        Assert.Equal(NoticeKind.Warning, Kind("WARNUNG", "INFO"));
        Assert.Equal(NoticeKind.Warning, Kind("HINWEIS", "WARNING"));
        Assert.Equal(NoticeKind.Installation, Kind("HINWEIS", "INSTALL"));
    }

    [Fact]
    public void Other_signs_and_pictures_stay()
    {
        var step = Job($"<OPERATINGSTEP>{Sign("ESD")}{Sign("ACHTUNG")}<PARAGRAPH>Touch metal first.</PARAGRAPH></OPERATINGSTEP>").Blocks.OfType<Step>().Single();
        Assert.Equal("GRCI0000-ESD.png", Assert.IsType<Picture>(Assert.Single(step.Pictures)).Name);
    }

    [Theory]
    [InlineData("HINT", "INFO", "Danger of crushing!", NoticeKind.Warning)]
    [InlineData("HINT", "ATTENTION", "Note:", NoticeKind.Important)]
    [InlineData("CAUTION", "", "", NoticeKind.Important)]
    [InlineData("HINT", "", "Recycling:", NoticeKind.Recycling)]
    public void A_notice_is_as_grave_as_its_gravest_word(string element, string type, string title, NoticeKind kind) =>
        Assert.Equal(kind, PageReader.KindOf(element, type, title));

    /// <summary>Two torques in the new format: part 1, and part 2.</summary>
    const string Torques = """
        <t:TIGHTENING_OVERVIEW xmlns:t="a"><t:TITLE>Widgets</t:TITLE>
          <t:INCLUDE_TIGHTENING><t:TIGHTENING VALIDITYID="1" VALIDITYINFO='(EBezeichnung="E81")'><t:CONNECTION>Widget to frame</t:CONNECTION><t:SCREW><t:DIMENSION>M8</t:DIMENSION>
            <t:TIGHTENING_DATA><t:PROPERTY><t:NUMERICVALUE><t:VALUE>11</t:VALUE><t:UNIT>Nm</t:UNIT></t:NUMERICVALUE></t:PROPERTY></t:TIGHTENING_DATA></t:SCREW></t:TIGHTENING></t:INCLUDE_TIGHTENING>
          <t:INCLUDE_TIGHTENING><t:TIGHTENING VALIDITYID="2" VALIDITYINFO='(EBezeichnung="E82")'><t:CONNECTION>Widget to frame</t:CONNECTION><t:SCREW><t:DIMENSION>M8</t:DIMENSION>
            <t:TIGHTENING_DATA><t:PROPERTY><t:NUMERICVALUE><t:VALUE>15</t:VALUE><t:UNIT>Nm</t:UNIT></t:NUMERICVALUE></t:PROPERTY></t:TIGHTENING_DATA></t:SCREW></t:TIGHTENING></t:INCLUDE_TIGHTENING>
        </t:TIGHTENING_OVERVIEW>
        """;

    static readonly DateOnly Spring2008 = new(2008, 4, 1);

    static FitEntry Entry(string chassis, string engine, Steering steering = Steering.Unknown, int from = 200601, int to = 201012, Need? need = null) =>
        new(chassis, engine, steering, FitEntry.Months(from), FitEntry.Months(to), need);

    static readonly KnownCars Known = KnownCars.Of([new CarFit([Entry("E81", "N1"), Entry("E81", "N2", from: 200801), Entry("E82", "N1", to: 200806), Entry("E82", "N1", from: 200901)])],
        new Dictionary<string, (int, int)> { ["E81"] = (200601, 201012), ["E82"] = (200601, 201012) });

    static Verdict Judge(VehicleFilter car, params FitEntry[] fit) =>
        new PageFilter(new Dictionary<long, CarFit?> { [1] = new CarFit(fit) }, car, Known).Judge(new PartMark(1, ""));

    static readonly VehicleFilter E81 = new() { Chassis = ["E81"] };

    [Fact]
    public void Shows_the_values_of_the_car_and_counts_the_others()
    {
        var parts = new Dictionary<long, CarFit?> { [1] = new CarFit([Entry("E81", "N1"), Entry("E81", "N2")]), [2] = new CarFit([Entry("E82", "N1")]) };
        var page = PageReader.Read(Torques);
        var shown = new PageFilter(parts, E81, Known).Apply(page).Blocks;
        var row = Assert.Single(shown.OfType<Table>().Single().Rows, r => !r.IsHeader);
        Assert.Equal(("Widget to frame", "11 Nm", PartState.Applies), (TextOf(row.Cells[0].Blocks), TextOf(row.Cells[^1].Blocks), row.Part!.Verdict!.State));
        Assert.Equal(new Hidden(1, false), shown.OfType<Hidden>().Single());

        Assert.Equal(3, new PageFilter(parts, E81, Known, showOthers: true).Apply(page).Blocks.OfType<Table>().Single().Rows.Count);
        // None of the values is for this car: that is said, and no empty table is shown
        var none = new PageFilter(parts, new VehicleFilter { Chassis = ["E99"] }, Known).Apply(page).Blocks;
        Assert.Empty(none.OfType<Table>());
        Assert.Equal(new Hidden(2, true), none.OfType<Hidden>().Single());
    }

    [Fact]
    public void A_condition_that_is_not_known_is_never_left_out()
    {
        var blocks = new PageFilter(new Dictionary<long, CarFit?>(), E81, Known).Apply(PageReader.Read(Torques)).Blocks;
        Assert.Equal([PartState.Unknown, PartState.Unknown], blocks.OfType<Table>().Single().Rows.Where(r => !r.IsHeader).Select(r => r.Part!.Verdict!.State));
        Assert.Equal("(E81)", PageFilter.Readable("(EBezeichnung=\"E81\")"));
    }

    [Fact]
    public void The_time_an_engine_was_built_in_is_no_limit()
    {
        Assert.Equal(PartState.Applies, Judge(E81, Entry("E81", "N1"), Entry("E81", "N2", from: 200801)).State);
        // Neither is a time without such cars
        Assert.Equal(PartState.Applies, Judge(new VehicleFilter { Chassis = ["E82"] }, Entry("E82", "N1", to: 200806), Entry("E82", "N1", from: 200901)).State);
    }

    [Fact]
    public void Every_real_limit_is_told()
    {
        var engine = Judge(E81, Entry("E81", "N1"));
        Assert.Equal((PartState.Some, "N1"), (engine.State, engine.Cars!.Single().Details.Single().Engines.Single()));

        var n1 = E81 with { Engine = "N1" };
        var month = Judge(n1, Entry("E81", "N1", from: 200703)).Cars!.Single().Details.Single();
        Assert.Equal((FitEntry.Months(200703), CarFit.Always, Steering.Unknown), (month.From, month.To, month.Steering));
        Assert.Equal(PartState.Applies, Judge(n1 with { BuildMonth = Spring2008 }, Entry("E81", "N1", from: 200703)).State);
        Assert.Equal(PartState.Other, Judge(n1 with { BuildMonth = Spring2008 }, Entry("E81", "N1", from: 200901)).State);

        Assert.Equal(Steering.Left, Judge(n1, Entry("E81", "N1", Steering.Left)).Cars!.Single().Details.Single().Steering);
        Assert.Equal(PartState.Applies, Judge(n1 with { Steering = Steering.Left }, Entry("E81", "N1", Steering.Left)).State);
        // Left from another month than right
        Assert.Equal(2, Judge(n1, Entry("E81", "N1", Steering.Left), Entry("E81", "N1", Steering.Right, from: 200801)).Cars!.Single().Details.Count);
    }

    [Fact]
    public void What_the_car_must_have_is_told()
    {
        var need = Need.Parse("S522");
        var n1 = E81 with { Engine = "N1" };
        var verdict = Judge(n1, Entry("E81", "N1", need: need));
        Assert.Equal((PartState.Depends, need.ToString()), (verdict.State, verdict.Need!.ToString()));
        // Only some of the cars need it
        var some = Judge(n1, Entry("E81", "N1", to: 200712), Entry("E81", "N1", from: 200801, need: need));
        Assert.Equal((PartState.Some, 2), (some.State, some.Cars!.Single().Details.Count));
        Assert.Contains(some.Cars!.Single().Details, d => d.Need?.ToString() == need.ToString());
    }

    [Fact]
    public void A_part_for_all_cars_of_the_page_needs_no_mark()
    {
        var parts = new Dictionary<long, CarFit?> { [1] = new CarFit([Entry("E82", "N1")]) };
        Assert.Equal(PartState.Some, new PageFilter(parts, new VehicleFilter(), Known).Judge(new PartMark(1, "")).State);
        Assert.Equal(PartState.Applies, new PageFilter(parts, new VehicleFilter(), Known, page: new CarFit([Entry("E82", "N1")])).Judge(new PartMark(1, "")).State);
    }
}
