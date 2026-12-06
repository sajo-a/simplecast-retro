namespace RetroPlanner.Engine.Forecasting;

/// <summary>A calendar month.</summary>
public readonly record struct YearMonth(int Year, int Month) : IComparable<YearMonth>
{
    public int Index => (Year * 12) + (Month - 1);

    public static YearMonth FromIndex(int index) => new(index / 12, (index % 12) + 1);

    public YearMonth AddMonths(int months) => FromIndex(Index + months);

    public int CompareTo(YearMonth other) => Index.CompareTo(other.Index);

    public override string ToString() => $"{Year:D4}-{Month:D2}";
}

/// <summary>Monthly demand ready for forecasting: one value per month, no gaps, no negatives.</summary>
public sealed record PreparedSeries(YearMonth Start, double[] Values, int NegativeMonthsFloored)
{
    public YearMonth End => Start.AddMonths(Values.Length - 1);
}

public static class SeriesPreparer
{
    /// <summary>
    /// Builds the series from the first month with a sale up to and including
    /// <paramref name="lastClosed"/>. Months with no record become 0, negative month
    /// totals (returns larger than sales) become 0, and months after the last closed
    /// month are ignored. Returns an empty series if there is no positive sale.
    /// </summary>
    public static PreparedSeries Prepare(IEnumerable<(YearMonth Month, double Qty)> months, YearMonth lastClosed)
    {
        var byMonth = new Dictionary<int, double>();
        foreach (var (month, qty) in months)
        {
            if (month.CompareTo(lastClosed) <= 0)
            {
                byMonth[month.Index] = byMonth.GetValueOrDefault(month.Index) + qty;
            }
        }

        var firstSale = byMonth.Where(kv => kv.Value > 0).Select(kv => (int?)kv.Key).Min();
        if (firstSale is null)
        {
            return new PreparedSeries(lastClosed, [], 0);
        }

        int n = lastClosed.Index - firstSale.Value + 1;
        var values = new double[n];
        int floored = 0;
        for (int i = 0; i < n; i++)
        {
            double q = byMonth.GetValueOrDefault(firstSale.Value + i);
            if (q < 0)
            {
                floored++;
                q = 0;
            }

            values[i] = q;
        }

        return new PreparedSeries(YearMonth.FromIndex(firstSale.Value), values, floored);
    }
}
