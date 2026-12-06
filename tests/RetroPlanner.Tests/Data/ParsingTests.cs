using RetroPlanner.Data;
using RetroPlanner.Data.Import;

namespace RetroPlanner.Tests.Data;

public class ParsingTests
{
    [Theory]
    [InlineData("1,200", 1200)]
    [InlineData("1,20,000", 120000)]
    [InlineData(" 12 ", 12)]
    [InlineData("(5)", -5)]
    [InlineData("-3.5", -3.5)]
    [InlineData("1 200", 1200)]
    public void Numbers_written_by_people_are_read(string text, double expected)
    {
        Assert.True(NumberParser.TryParse(text, out double value));
        Assert.Equal(expected, value, 9);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("")]
    [InlineData("12kg")]
    public void Text_that_is_not_a_number_is_refused(string text) => Assert.False(NumberParser.TryParse(text, out _));

    [Fact]
    public void Excel_numbers_are_read_and_codes_lose_the_trailing_point_zero()
    {
        Assert.True(NumberParser.TryParse(42.0, out double v));
        Assert.Equal(42, v);
        Assert.Equal("1001", NumberParser.Text(1001.0));
    }

    [Theory]
    [InlineData("95%", 0.95)]
    [InlineData("95", 0.95)]
    [InlineData("0.95", 0.95)]
    [InlineData("99.5", 0.995)]
    public void Service_levels_in_any_common_form(string text, double expected)
    {
        Assert.True(ServiceLevelParser.TryParse(text, out double value, out _));
        Assert.Equal(expected, value, 9);
    }

    [Theory]
    [InlineData("100%")]
    [InlineData("1")]
    [InlineData("30%")]
    [InlineData("high")]
    public void Service_levels_outside_50_to_99_99_are_refused(string text)
    {
        Assert.False(ServiceLevelParser.TryParse(text, out _, out string? problem));
        Assert.False(string.IsNullOrEmpty(problem));
    }

    [Theory]
    [InlineData("2025-03-07", 2025, 3, 7)]
    [InlineData("2025-03-07 00:00:00", 2025, 3, 7)]
    [InlineData("2025-03-07T10:15", 2025, 3, 7)]
    [InlineData("20250307", 2025, 3, 7)]
    [InlineData("07-Mar-2025", 2025, 3, 7)]
    [InlineData("7 Mar 25", 2025, 3, 7)]
    [InlineData("March 7, 2025", 2025, 3, 7)]
    [InlineData("2025-03", 2025, 3, 1)]
    [InlineData("Mar-2025", 2025, 3, 1)]
    [InlineData("45723", 2025, 3, 7)]
    public void Dates_in_unambiguous_forms(string text, int y, int m, int d)
    {
        Assert.True(DateParser.TryParse(text, DateOrder.DayFirst, out DateOnly date));
        Assert.Equal(new DateOnly(y, m, d), date);
    }

    [Fact]
    public void Numeric_dates_follow_the_order_chosen()
    {
        Assert.True(DateParser.TryParse("03/04/2025", DateOrder.DayFirst, out var dmy));
        Assert.True(DateParser.TryParse("03/04/2025", DateOrder.MonthFirst, out var mdy));
        Assert.Equal(new DateOnly(2025, 4, 3), dmy);
        Assert.Equal(new DateOnly(2025, 3, 4), mdy);
        Assert.False(DateParser.TryParse("25/03/2025", DateOrder.MonthFirst, out _));
    }

    [Fact]
    public void Excel_dates_and_serials_are_read()
    {
        Assert.True(DateParser.TryParse(new DateTime(2025, 3, 7, 13, 0, 0), DateOrder.DayFirst, out var a));
        Assert.True(DateParser.TryParse(45723.0, DateOrder.DayFirst, out var b));
        Assert.Equal(new DateOnly(2025, 3, 7), a);
        Assert.Equal(a, b);
    }

    [Theory]
    [InlineData("1900-01-01")]
    [InlineData("31/02/2025")]
    [InlineData("yesterday")]
    [InlineData("12")]
    public void Impossible_or_implausible_dates_are_refused(string text) =>
        Assert.False(DateParser.TryParse(text, DateOrder.DayFirst, out _));

    [Fact]
    public void A_day_above_12_decides_the_order_for_the_whole_file()
    {
        var dmy = DateParser.DecideOrder(["03/04/2025", "25/04/2025"], DateOrder.MonthFirst);
        Assert.Equal(DateOrder.DayFirst, dmy.Order);
        Assert.False(dmy.Conflict);
        Assert.Contains("25/04/2025", dmy.Explanation);

        var mdy = DateParser.DecideOrder(["04/03/2025", "04/25/2025"], DateOrder.DayFirst);
        Assert.Equal(DateOrder.MonthFirst, mdy.Order);
    }

    [Fact]
    public void Without_proof_the_organisation_setting_is_used_and_mixed_files_are_flagged()
    {
        var none = DateParser.DecideOrder(["03/04/2025", "2025-05-01"], DateOrder.MonthFirst);
        Assert.Equal(DateOrder.MonthFirst, none.Order);
        Assert.Contains("organisation setting", none.Explanation);

        var mixed = DateParser.DecideOrder(["25/04/2025", "04/25/2025"], DateOrder.DayFirst);
        Assert.True(mixed.Conflict);
        Assert.Equal(DateOrder.DayFirst, mixed.Order);
    }

    [Fact]
    public void Headers_match_by_name_ignoring_case_spacing_and_punctuation()
    {
        var table = TestDatabase.Table(["Invoice Date", "ITEM_CODE", "Qty Ord."], ["2025-01-02", "A", 1]);
        var result = ColumnMapper.AutoDetect(table, ImportFields.Sales);
        Assert.True(result.Succeeded);
        Assert.Equal(0, result.Mapping!.ColumnOf(ImportFields.Date));
        Assert.Equal(1, result.Mapping.ColumnOf(ImportFields.SkuCode));
        Assert.Equal(2, result.Mapping.ColumnOf(ImportFields.Quantity));
    }

    [Fact]
    public void Units_means_quantity_in_sales_and_unit_of_measure_in_the_sku_master()
    {
        var sales = ColumnMapper.AutoDetect(TestDatabase.Table(["SKU", "Date", "Units"]), ImportFields.Sales);
        var sku = ColumnMapper.AutoDetect(TestDatabase.Table(["SKU", "Units"]), ImportFields.Sku);
        Assert.Equal(2, sales.Mapping!.ColumnOf(ImportFields.Quantity));
        Assert.Equal(1, sku.Mapping!.ColumnOf(ImportFields.Uom));
    }

    [Fact]
    public void A_file_without_a_header_needs_a_mapping_and_is_never_guessed_from_values()
    {
        var table = TestDatabase.Table(["SKU001", "2025-01-02", 5], ["SKU002", "2025-01-03", 7]);
        var result = ColumnMapper.AutoDetect(table, ImportFields.Sales);
        Assert.False(result.Succeeded);
        Assert.Equal(["SKU", "Date", "Quantity"], result.MissingFields);
    }

    [Fact]
    public void A_user_mapping_is_checked()
    {
        var mapping = new ColumnMapping(new Dictionary<string, int> { ["sku"] = 0, ["date"] = 0 }, false);
        var problems = ColumnMapper.Validate(mapping, ImportFields.Sales, 3);
        Assert.Contains(problems, p => p.Contains("Quantity"));
        Assert.Contains(problems, p => p.Contains("more than one field"));
    }

    [Theory]
    [InlineData(0, "A")]
    [InlineData(25, "Z")]
    [InlineData(26, "AA")]
    [InlineData(701, "ZZ")]
    public void Column_letters(int index, string name) => Assert.Equal(name, ColumnMapper.ColumnName(index));
}
