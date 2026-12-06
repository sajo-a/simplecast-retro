using System.Diagnostics;
using System.Globalization;
using System.Text;
using RetroPlanner.Data;
using RetroPlanner.Data.Demo;
using RetroPlanner.Data.Import;

namespace RetroPlanner.Tests.Data;

public sealed class ImportTests : IDisposable
{
    private readonly TestDatabase _t = new();
    private readonly Org _org;

    public ImportTests()
    {
        _org = _t.Orgs.Create("Test Traders");
        _t.Import(_org, ImportKind.Sku, TestDatabase.Table(
            ["SKU", "Description", "Lead time", "Service level", "Pack size"],
            ["A", "Alpha", 14, "95%", 6],
            ["B", "Bravo", null, null, null]));
    }

    private static RawTable Sales(params object?[][] lines) =>
        TestDatabase.Table([["Date", "SKU", "Qty"], .. lines]);

    // ------------------------------------------------------------------ organisations

    [Fact]
    public void Organisation_names_are_unique_ignoring_case()
    {
        var ex = Assert.Throws<RetroPlannerException>(() => _t.Orgs.Create("test traders"));
        Assert.Contains("already exists", ex.Message);
        Assert.Throws<RetroPlannerException>(() => _t.Orgs.Create("   "));
    }

    [Fact]
    public void Deleting_an_organisation_removes_its_data_only()
    {
        var other = _t.Orgs.Create("Other");
        _t.Import(other, ImportKind.Sku, TestDatabase.Table(["SKU"], ["A"]));
        _t.Orgs.Delete(other.Id);
        Assert.Equal(2, _t.Skus.List(_org.Id).Count);
        Assert.Empty(_t.Skus.List(other.Id));
    }

    // ------------------------------------------------------------------ SKU master

    [Fact]
    public void Sku_import_stores_values_and_leaves_blanks_to_the_defaults()
    {
        var skus = _t.Skus.List(_org.Id);
        var a = skus.Single(s => s.Code == "A");
        var b = skus.Single(s => s.Code == "B");
        Assert.Equal(14, a.LeadTimeDays);
        Assert.Equal(0.95, a.ServiceLevel!.Value, 9);
        Assert.Null(b.LeadTimeDays);
        Assert.Equal(7, b.EffectiveLeadTimeDays(_org));
        Assert.Equal(0.95, b.EffectiveServiceLevel(_org));
    }

    [Fact]
    public void Re_importing_the_same_sku_file_changes_nothing()
    {
        var preview = _t.Preview(_org, ImportKind.Sku, TestDatabase.Table(
            ["SKU", "Description", "Lead time", "Service level", "Pack size"],
            ["A", "Alpha", 14, "95%", 6],
            ["B", "Bravo", null, null, null]));
        Assert.Equal((0, 0, 2), (preview.Inserted, preview.Updated, preview.Unchanged));
        Assert.False(preview.HasChanges);
    }

    [Fact]
    public void A_blank_cell_keeps_the_stored_value()
    {
        _t.Import(_org, ImportKind.Sku, TestDatabase.Table(["SKU", "Lead time", "On hand"], ["A", null, 40]));
        var a = _t.Skus.List(_org.Id).Single(s => s.Code == "A");
        Assert.Equal(14, a.LeadTimeDays);
        Assert.Equal(40, a.OnHand);
        Assert.Equal("Alpha", a.Description);
    }

    [Fact]
    public void Duplicate_and_invalid_sku_rows_are_rejected_with_reasons()
    {
        var preview = _t.Preview(_org, ImportKind.Sku, TestDatabase.Table(
            ["SKU", "Service level", "MOQ"],
            ["C", "95%", 10],
            ["C", "90%", 10],
            ["D", "100%", null],
            ["E", null, -4],
            [null, "95%", null]));
        Assert.Equal(0, preview.Inserted);
        Assert.Equal(5, preview.Rejected.Count);
        Assert.Contains(preview.Rejected, r => r.RowNumber == 2 && r.Reason.Contains("more than once"));
        Assert.Contains(preview.Rejected, r => r.RowNumber == 4 && r.Reason.Contains("100%"));
        Assert.Contains(preview.Rejected, r => r.RowNumber == 5 && r.Reason.Contains("MOQ cannot be negative"));
        Assert.Contains(preview.Rejected, r => r.RowNumber == 6 && r.Reason.Contains("blank"));
    }

    [Fact]
    public void Undoing_a_sku_import_restores_old_values_and_removes_added_skus()
    {
        var batch = _t.Import(_org, ImportKind.Sku, TestDatabase.Table(["SKU", "Lead time"], ["A", 30], ["Z", 5]));
        Assert.Equal((1, 1), (batch.Inserted, batch.Updated));

        _t.Log.Undo(_org.Id, batch.Id);

        var skus = _t.Skus.List(_org.Id);
        Assert.Equal(14, skus.Single(s => s.Code == "A").LeadTimeDays);
        Assert.DoesNotContain(skus, s => s.Code == "Z");
        Assert.True(_t.Log.Get(batch.Id).IsUndone);
    }

    // ------------------------------------------------------------------ sales

    [Fact]
    public void Sales_lines_are_totalled_by_sku_and_month()
    {
        var batch = _t.Import(_org, ImportKind.Sales, Sales(
            ["2025-01-03", "A", 5], ["2025-01-20", "A", "1,200"], ["2025-02-01", "A", 7], ["2025-01-09", "B", 2]));
        Assert.Equal(3, batch.Inserted);
        var a = _t.Sales(_org, "A");
        Assert.Equal(1205, a["2025-01"]);
        Assert.Equal(7, a["2025-02"]);
    }

    [Fact]
    public void Re_importing_the_same_sales_file_gives_zero_inserts_and_updates()
    {
        var file = Sales(["2025-01-03", "A", 5], ["2025-02-03", "A", 6], ["2025-02-04", "B", 1]);
        _t.Import(_org, ImportKind.Sales, file);
        var again = _t.Preview(_org, ImportKind.Sales, file);
        Assert.Equal((0, 0, 3), (again.Inserted, again.Updated, again.Unchanged));
        Assert.Throws<RetroPlannerException>(() => _t.Imports.Commit(again, TestDatabase.Today));
    }

    [Fact]
    public void A_corrected_month_is_one_update_and_other_months_are_kept()
    {
        _t.Import(_org, ImportKind.Sales, Sales(["2025-01-03", "A", 5], ["2025-02-03", "A", 6], ["2025-03-03", "A", 8]));
        var preview = _t.Preview(_org, ImportKind.Sales, Sales(["2025-02-10", "A", 9], ["2025-03-03", "A", 8]));
        Assert.Equal((0, 1, 1), (preview.Inserted, preview.Updated, preview.Unchanged));
        Assert.Contains(preview.Warnings, w => w.Contains("will be replaced"));

        _t.Imports.Commit(preview, TestDatabase.Today);
        var a = _t.Sales(_org, "A");
        Assert.Equal([5.0, 9.0, 8.0], [a["2025-01"], a["2025-02"], a["2025-03"]]);
    }

    [Fact]
    public void Unknown_skus_are_rejected_unless_creation_is_ticked()
    {
        var file = Sales(["2025-01-03", "A", 5], ["2025-01-04", "NEW-1", 3]);
        var refused = _t.Preview(_org, ImportKind.Sales, file);
        Assert.Single(refused.Rejected);
        Assert.Contains("not in the SKU master", refused.Rejected[0].Reason);
        Assert.Equal(1, refused.Inserted);

        var created = _t.Preview(_org, ImportKind.Sales, file, createUnknown: true);
        Assert.Empty(created.Rejected);
        Assert.Equal(1, created.NewSkus);
        _t.Imports.Commit(created, TestDatabase.Today);
        Assert.Equal(3, _t.Sales(_org, "NEW-1")["2025-01"]);
    }

    [Fact]
    public void A_month_with_a_rejected_row_is_held_back_rather_than_understated()
    {
        var preview = _t.Preview(_org, ImportKind.Sales, Sales(
            ["2025-01-03", "A", 5], ["2025-01-04", "A", "lots"], ["2025-02-03", "A", 6]));
        Assert.Equal(1, preview.Inserted);
        Assert.Equal(1, preview.HeldBackMonths);
        Assert.Contains(preview.Warnings, w => w.Contains("held back"));
    }

    [Fact]
    public void Returns_are_netted_and_negative_months_are_flagged()
    {
        var preview = _t.Preview(_org, ImportKind.Sales, Sales(["2025-01-03", "A", 2], ["2025-01-09", "A", "(5)"]));
        Assert.Contains(preview.Warnings, w => w.Contains("negative"));
        _t.Imports.Commit(preview, TestDatabase.Today);
        Assert.Equal(-3, _t.Sales(_org, "A")["2025-01"]);
    }

    [Fact]
    public void Partial_and_unfinished_months_are_warned_about()
    {
        var preview = _t.Preview(_org, ImportKind.Sales, Sales(["2025-01-15", "A", 2], ["2026-12-02", "A", 1]));
        Assert.Contains(preview.Warnings, w => w.Contains("starts on 15 Jan 2025"));
        Assert.Contains(preview.Warnings, w => w.Contains("Dec 2026"));
    }

    [Fact]
    public void Dates_like_25_03_switch_the_file_to_day_first()
    {
        var mdyOrg = _t.Orgs.Create("US Store");
        _t.Orgs.UpdateSettings(mdyOrg.Id, DateOrder.MonthFirst, 7, 0.95, 1);
        mdyOrg = _t.Orgs.Get(mdyOrg.Id);
        _t.Import(mdyOrg, ImportKind.Sku, TestDatabase.Table(["SKU"], ["A"]));

        var preview = _t.Preview(mdyOrg, ImportKind.Sales, Sales(["03/04/2025", "A", 1], ["25/04/2025", "A", 1]));
        Assert.Contains(preview.Notes, n => n.Contains("DD/MM/YYYY"));
        _t.Imports.Commit(preview, TestDatabase.Today);
        Assert.Equal(2, _t.Sales(mdyOrg, "A")["2025-04"]);
    }

    [Fact]
    public void Undoing_a_sales_import_restores_replaced_months_and_removes_added_ones()
    {
        _t.Import(_org, ImportKind.Sales, Sales(["2025-01-03", "A", 5]));
        var second = _t.Import(_org, ImportKind.Sales, Sales(["2025-01-03", "A", 50], ["2025-02-03", "A", 6], ["2025-02-03", "Q", 1]), createUnknown: true);

        _t.Log.Undo(_org.Id, second.Id);

        var a = _t.Sales(_org, "A");
        Assert.Equal(5, a["2025-01"]);
        Assert.False(a.ContainsKey("2025-02"));
        Assert.DoesNotContain(_t.Skus.List(_org.Id), s => s.Code == "Q");

        // Importing the same corrected file again after the undo works normally.
        var redo = _t.Import(_org, ImportKind.Sales, Sales(["2025-01-03", "A", 50]));
        Assert.Equal(1, redo.Updated);
    }

    [Fact]
    public void Only_the_latest_import_can_be_undone()
    {
        var first = _t.Import(_org, ImportKind.Sales, Sales(["2025-01-03", "A", 5]));
        var second = _t.Import(_org, ImportKind.Sales, Sales(["2025-02-03", "A", 6]));

        var ex = Assert.Throws<RetroPlannerException>(() => _t.Log.Undo(_org.Id, first.Id));
        Assert.Contains("Only the latest import", ex.Message);

        _t.Log.Undo(_org.Id, second.Id);
        _t.Log.Undo(_org.Id, first.Id);
        Assert.Empty(_t.Skus.Sales(_org.Id, _t.Skus.List(_org.Id).Single(s => s.Code == "A").Id));
        Assert.Equal("sku", _t.Log.LatestUndoable(_org.Id)!.Kind.ToString().ToLowerInvariant());
    }

    [Fact]
    public void A_preview_made_before_another_import_cannot_be_committed()
    {
        var stale = _t.Preview(_org, ImportKind.Sales, Sales(["2025-01-03", "A", 5]));
        _t.Import(_org, ImportKind.Sales, Sales(["2025-02-03", "A", 6]));
        var ex = Assert.Throws<RetroPlannerException>(() => _t.Imports.Commit(stale, TestDatabase.Today));
        Assert.Contains("preview again", ex.Message);
    }

    [Fact]
    public void Rejected_rows_are_kept_in_the_log()
    {
        var batch = _t.Import(_org, ImportKind.Sales, Sales(["2025-01-03", "A", 5], ["31/02/2025", "A", 1], ["2025-03-01", "B", null]));
        var rejects = _t.Log.Rejects(batch.Id);
        Assert.Equal([3, 4], rejects.Select(r => r.RowNumber));
        Assert.Contains("not a recognised date", rejects[0].Reason);
        Assert.Contains("quantity is blank", rejects[1].Reason);
    }

    [Fact]
    public void The_web_tool_sample_imports_with_sku_creation()
    {
        var table = TabularFileReader.Read(Path.Combine(AppContext.BaseDirectory, "fixtures", "import", "web-sample.csv"));
        var org = _t.Orgs.Create("Web sample");
        var preview = _t.Preview(org, ImportKind.Sales, table, createUnknown: true);
        Assert.Empty(preview.Rejected);
        Assert.Equal(1000, preview.RowsIn);
        Assert.True(preview.NewSkus > 0);
        var batch = _t.Imports.Commit(preview, TestDatabase.Today);
        Assert.Equal(_t.Orgs.Stats(org.Id).SalesMonths, batch.Inserted);
    }

    // ------------------------------------------------------------------ demo and scale

    [Fact]
    public void The_demo_company_loads_36_months_for_30_skus_and_is_repeatable()
    {
        var org = DemoCompany.Load(_t.Db, TestDatabase.Today);
        var stats = _t.Orgs.Stats(org.Id);
        Assert.Equal(DemoCompany.Name, org.Name);
        Assert.Equal(30, stats.Skus);
        Assert.Equal("2023-12", stats.FirstPeriod);
        Assert.Equal("2026-11", stats.LastPeriod);
        Assert.Equal(2, stats.ActiveBatches);
        Assert.Contains(_t.Skus.List(org.Id), s => s.LeadTimeDays is null);
        Assert.Contains(_t.Sales(org, "DHC-1013").Values, q => q < 30); // trend down

        var second = DemoCompany.Load(_t.Db, TestDatabase.Today);
        Assert.Equal(DemoCompany.Name + " 2", second.Name);
        Assert.Equal(stats.SalesMonths, _t.Orgs.Stats(second.Id).SalesMonths);
        Assert.Equal(_t.Sales(org, "DHC-1001"), _t.Sales(second, "DHC-1001"));
    }

    [Fact]
    public void Two_hundred_thousand_rows_import_in_under_ten_seconds()
    {
        const int skus = 2000;
        const int months = 25;
        const int linesPerMonth = 4; // 200,000 lines
        var sb = new StringBuilder("Date,SKU,Qty\n");
        var rng = new Random(7);
        for (int s = 0; s < skus; s++)
        {
            for (int m = 0; m < months; m++)
            {
                var start = new DateOnly(2024, 1, 1).AddMonths(m);
                for (int l = 0; l < linesPerMonth; l++)
                {
                    sb.Append(start.AddDays(rng.Next(28)).ToString("dd/MM/yyyy", CultureInfo.InvariantCulture))
                      .Append(",P").Append(s.ToString("00000", CultureInfo.InvariantCulture))
                      .Append(',').Append(rng.Next(1, 50)).Append('\n');
                }
            }
        }

        Directory.CreateDirectory(_t.Folder);
        string path = Path.Combine(_t.Folder, "big.csv");
        File.WriteAllText(path, sb.ToString());
        var org = _t.Orgs.Create("Big");

        var clock = Stopwatch.StartNew();
        var table = TabularFileReader.Read(path);
        var preview = _t.Preview(org, ImportKind.Sales, table, createUnknown: true);
        var batch = _t.Imports.Commit(preview, TestDatabase.Today);
        clock.Stop();

        Assert.Equal(200_000, batch.RowsIn);
        Assert.Equal(skus * months, batch.Inserted);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), $"Import took {clock.Elapsed.TotalSeconds:0.0} s");
    }

    public void Dispose() => _t.Dispose();
}
