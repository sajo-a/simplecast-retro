using RetroPlanner.Data;
using RetroPlanner.Data.Import;

namespace RetroPlanner.Tests.Data;

public sealed class NoteTests : IDisposable
{
    private readonly TestDatabase _t = new();
    private readonly Org _org;
    private readonly NoteRepository _notes;

    public NoteTests()
    {
        _org = _t.Orgs.Create("Notes Co");
        _notes = new NoteRepository(_t.Db);
        _t.Import(_org, ImportKind.Sku, TestDatabase.Table(["SKU", "Description"], ["A", "Widget"], ["B", "Gadget"]));
    }

    [Fact]
    public void A_sku_note_and_a_month_note_are_saved_read_and_cleared()
    {
        _notes.Set(_org.Id, "A", NoteRepository.SkuLevel, "  Supplier in Ohio.\r\nLead time 15 days.  ");
        _notes.Set(_org.Id, "A", "2026-12", "Delivery expected 10-Dec-2026");

        Assert.Equal("Supplier in Ohio.\nLead time 15 days.", _notes.SkuNotes(_org.Id)["A"]);
        Assert.Equal("Delivery expected 10-Dec-2026", _notes.SalesNotes(_org.Id)[("A", "2026-12")]);
        Assert.Equal(["", "2026-12"], _notes.ForSku(_org.Id, "A").Select(n => n.Period));

        _notes.Set(_org.Id, "A", NoteRepository.SkuLevel, "   ");
        Assert.Null(_notes.Get(_org.Id, "A", NoteRepository.SkuLevel));
    }

    [Fact]
    public void A_note_longer_than_the_limit_is_refused()
    {
        var ex = Assert.Throws<RetroPlannerException>(() =>
            _notes.Set(_org.Id, "A", NoteRepository.SkuLevel, new string('x', NoteRepository.MaxLength + 1)));
        Assert.Contains("at most", ex.Message);
    }

    [Fact]
    public void Undoing_the_import_that_created_a_sku_and_its_sales_keeps_their_notes()
    {
        var batch = _t.Import(_org, ImportKind.Sales,
            TestDatabase.Table(["Date", "SKU", "Qty", "Notes"], ["2026-10-05", "NEW", 5, "Promo week"]), createUnknown: true);
        _notes.Set(_org.Id, "NEW", NoteRepository.SkuLevel, "Launched in October");

        _t.Log.Undo(_org.Id, batch.Id);

        Assert.DoesNotContain(_t.Skus.List(_org.Id), s => s.Code == "NEW");
        Assert.Equal("Promo week", _notes.Get(_org.Id, "NEW", "2026-10"));
        Assert.Equal("Launched in October", _notes.Get(_org.Id, "NEW", NoteRepository.SkuLevel));

        // The orphaned month note still shows in the Sales view, with no quantity.
        var row = Assert.Single(new SalesRepository(_t.Db).List(_org.Id));
        Assert.Equal(("NEW", "2026-10", (double?)null, "Promo week"), (row.SkuCode, row.Period, row.Qty, row.Note));
    }

    [Fact]
    public void A_sku_import_notes_column_sets_notes_and_a_blank_cell_keeps_the_stored_one()
    {
        _notes.Set(_org.Id, "B", NoteRepository.SkuLevel, "Keep me");
        var preview = _t.Preview(_org, ImportKind.Sku,
            TestDatabase.Table(["SKU", "Description", "Remarks"], ["A", "Widget", "Ships from Chicago"], ["B", "Gadget", null]));

        Assert.Equal(1, preview.NotesSaved);
        Assert.Equal(2, preview.Unchanged);
        Assert.True(preview.HasChanges);
        _t.Imports.Commit(preview, TestDatabase.Today);

        Assert.Equal("Ships from Chicago", _notes.Get(_org.Id, "A", NoteRepository.SkuLevel));
        Assert.Equal("Keep me", _notes.Get(_org.Id, "B", NoteRepository.SkuLevel));

        // Importing the same file again changes nothing.
        var again = _t.Preview(_org, ImportKind.Sku,
            TestDatabase.Table(["SKU", "Description", "Remarks"], ["A", "Widget", "Ships from Chicago"]));
        Assert.Equal(0, again.NotesSaved);
        Assert.False(again.HasChanges);
    }

    [Fact]
    public void Sales_rows_in_one_month_combine_their_different_notes()
    {
        _t.Import(_org, ImportKind.Sales, TestDatabase.Table(
            ["Date", "SKU", "Qty", "Comment"],
            ["2026-11-02", "A", 3, "Trade show"],
            ["2026-11-09", "A", 4, "Trade show"],
            ["2026-11-20", "A", 2, "Stock-out 3 days"],
            ["2026-10-20", "A", 6, null]));

        Assert.Equal("Trade show\nStock-out 3 days", _notes.Get(_org.Id, "A", "2026-11"));
        Assert.Null(_notes.Get(_org.Id, "A", "2026-10"));
        var months = new SalesRepository(_t.Db).List(_org.Id);
        Assert.Equal(["2026-10", "2026-11"], months.Select(m => m.Period));
        Assert.Equal(9, months[1].Qty);
    }

    [Fact]
    public void A_rejected_sales_row_saves_no_note()
    {
        var preview = _t.Preview(_org, ImportKind.Sales, TestDatabase.Table(
            ["Date", "SKU", "Qty", "Notes"], ["2026-11-02", "ZZZ", 3, "Unknown SKU"], ["2026-11-02", "A", 3, null]));
        Assert.Equal(0, preview.NotesSaved);
    }

    [Theory]
    [InlineData("2026-12", "2026-12")]
    [InlineData("Dec 2026", "2026-12")]
    [InlineData("december 2026", "2026-12")]
    [InlineData("3/2027", "2027-03")]
    public void Months_typed_in_common_ways_are_understood(string text, string expected)
    {
        Assert.True(SalesRepository.TryParseMonth(text, out string period));
        Assert.Equal(expected, period);
    }

    [Theory]
    [InlineData("first line\nsecond", 30, "first line...")]
    [InlineData("short", 30, "short")]
    [InlineData("a very long single line of text", 12, "a very lo...")]
    [InlineData(null, 10, "")]
    public void The_table_shows_the_first_line_cut_to_fit(string? text, int width, string expected) =>
        Assert.Equal(expected, NoteRepository.Preview(text, width));

    [Fact]
    public void The_organisation_note_is_saved_cleaned_cleared_and_limited()
    {
        Assert.Equal(string.Empty, _t.Orgs.GetNote(_org.Id));

        _t.Orgs.SetNote(_org.Id, "  12 Lake St, Chicago IL.\r\nSuppliers ship from Ontario.  ");
        Assert.Equal("12 Lake St, Chicago IL.\nSuppliers ship from Ontario.", _t.Orgs.GetNote(_org.Id));

        var ex = Assert.Throws<RetroPlannerException>(() => _t.Orgs.SetNote(_org.Id, new string('x', NoteRepository.MaxLength + 1)));
        Assert.Contains("at most", ex.Message);
        Assert.StartsWith("12 Lake St", _t.Orgs.GetNote(_org.Id));

        _t.Orgs.SetNote(_org.Id, " ");
        Assert.Equal(string.Empty, _t.Orgs.GetNote(_org.Id));
        Assert.Throws<RetroPlannerException>(() => _t.Orgs.SetNote(9999, "x"));
    }

    public void Dispose() => _t.Dispose();
}
