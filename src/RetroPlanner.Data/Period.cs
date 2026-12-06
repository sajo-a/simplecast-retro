using System.Globalization;

namespace RetroPlanner.Data;

/// <summary>Calendar months stored as "YYYY-MM" text.</summary>
public static class Period
{
    public static string Of(DateOnly date) => date.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    public static string Of(int year, int month) => new DateOnly(year, month, 1).ToString("yyyy-MM", CultureInfo.InvariantCulture);

    public static DateOnly FirstDay(string period) =>
        DateOnly.ParseExact(period + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string Add(string period, int months) => Of(FirstDay(period).AddMonths(months));

    /// <summary>Human label, e.g. "Mar 2025".</summary>
    public static string Label(string period) => FirstDay(period).ToString("MMM yyyy", CultureInfo.InvariantCulture);

    /// <summary>The month before <paramref name="today"/>: the latest month that is finished.</summary>
    public static string LastClosed(DateOnly today) => Of(today.AddMonths(-1));
}
