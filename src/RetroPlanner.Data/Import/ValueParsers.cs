using System.Globalization;
using System.Text.RegularExpressions;

namespace RetroPlanner.Data.Import;

/// <summary>Reads numbers from cells: Excel numbers, "1,200", "1,20,000", " 12 ", "(5)" for -5.</summary>
public static class NumberParser
{
    public static bool TryParse(object? cell, out double value)
    {
        value = 0;
        switch (cell)
        {
            case null:
                return false;
            case double d:
                value = d;
                return double.IsFinite(d);
            case float f:
                value = f;
                return float.IsFinite(f);
            case int or long or short or decimal or byte:
                value = Convert.ToDouble(cell, CultureInfo.InvariantCulture);
                return true;
            case string s:
                return TryParse(s, out value);
            default:
                return false;
        }
    }

    private static bool TryParse(string text, out double value)
    {
        value = 0;
        string s = text.Trim().Replace(" ", string.Empty).Replace(" ", string.Empty);
        if (s.Length == 0)
        {
            return false;
        }

        bool negative = false;
        if (s.StartsWith('(') && s.EndsWith(')'))
        {
            negative = true;
            s = s[1..^1];
        }

        if (!double.TryParse(s, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out value)
            || !double.IsFinite(value))
        {
            return false;
        }

        if (negative)
        {
            value = -value;
        }

        return true;
    }

    public static bool IsBlank(object? cell) => cell is null || (cell is string s && s.Trim().Length == 0);

    /// <summary>Text of a cell for messages and codes: 1001.0 becomes "1001".</summary>
    public static string Text(object? cell) => cell switch
    {
        null => string.Empty,
        double d when d == Math.Floor(d) && Math.Abs(d) < 1e15 => d.ToString("0", CultureInfo.InvariantCulture),
        double d => d.ToString("G", CultureInfo.InvariantCulture),
        DateTime dt => dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        _ => Convert.ToString(cell, CultureInfo.InvariantCulture)?.Trim() ?? string.Empty,
    };
}

/// <summary>Reads service levels written as 0.95, 95 or 95%.</summary>
public static class ServiceLevelParser
{
    public static bool TryParse(object? cell, out double value, out string? problem)
    {
        problem = null;
        value = 0;
        object? source = cell is string s ? s.Replace("%", string.Empty) : cell;
        if (!NumberParser.TryParse(source, out double raw))
        {
            problem = $"service level '{NumberParser.Text(cell)}' is not a number";
            return false;
        }

        value = raw > 1 ? raw / 100 : raw;
        if (value >= 1)
        {
            problem = "a 100% service level would need unlimited stock; use up to 99.99%";
            return false;
        }

        if (value < 0.5)
        {
            problem = $"service level {value:P1} is below 50%";
            return false;
        }

        if (value > 0.9999)
        {
            problem = "service level must be at most 99.99%";
            return false;
        }

        return true;
    }
}

/// <summary>How dates in one file were read, for the import preview.</summary>
public sealed record DateOrderDecision(DateOrder Order, string Explanation, bool Conflict);

/// <summary>
/// Reads dates from cells: Excel dates and serial numbers, ISO dates, numeric dates in
/// day-first or month-first order, dates with month names, and month-only periods.
/// </summary>
public static partial class DateParser
{
    public const int MinYear = 1950;
    public const int MaxYear = 2100;

    private static readonly string[] NamedFormats =
    [
        "d-MMM-yyyy", "d-MMM-yy", "d MMM yyyy", "d MMM yy", "d/MMM/yyyy", "d/MMM/yy", "d.MMM.yyyy",
        "d-MMMM-yyyy", "d MMMM yyyy", "MMM d, yyyy", "MMMM d, yyyy", "MMM d yyyy", "dddd, d MMMM yyyy",
    ];

    private static readonly string[] IsoFormats = ["yyyy-M-d", "yyyy/M/d", "yyyy.M.d", "yyyyMMdd"];

    private static readonly string[] PeriodFormats = ["yyyy-MM", "yyyy/MM", "MMM-yyyy", "MMM-yy", "MMM yyyy", "MMM yy", "MMMM yyyy", "MMMM-yyyy"];

    [GeneratedRegex(@"^(\d{1,2})[/\-.](\d{1,2})[/\-.](\d{2}|\d{4})$")]
    private static partial Regex NumericDate();

    /// <summary>
    /// Decides day-first or month-first for a whole file. A value like 25/03/2025 proves
    /// day-first; 03/25/2025 proves month-first. With no proof, the organisation setting is used.
    /// </summary>
    public static DateOrderDecision DecideOrder(IEnumerable<object?> cells, DateOrder orgSetting)
    {
        string? dayFirstExample = null;
        string? monthFirstExample = null;
        foreach (var cell in cells)
        {
            if (cell is not string s)
            {
                continue;
            }

            var m = NumericDate().Match(DatePart(s));
            if (!m.Success)
            {
                continue;
            }

            int a = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            int b = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            if (a > 12 && b <= 12)
            {
                dayFirstExample ??= s;
            }
            else if (b > 12 && a <= 12)
            {
                monthFirstExample ??= s;
            }

            if (dayFirstExample is not null && monthFirstExample is not null)
            {
                break;
            }
        }

        string setting = orgSetting == DateOrder.DayFirst ? "DD/MM" : "MM/DD";
        return (dayFirstExample, monthFirstExample) switch
        {
            (not null, null) => new(DateOrder.DayFirst, $"Dates read as DD/MM/YYYY (the file has dates like {dayFirstExample}).", false),
            (null, not null) => new(DateOrder.MonthFirst, $"Dates read as MM/DD/YYYY (the file has dates like {monthFirstExample}).", false),
            (not null, not null) => new(orgSetting,
                $"The file mixes DD/MM ({dayFirstExample}) and MM/DD ({monthFirstExample}) dates; read as {setting} from the organisation setting. Check the rejected rows.", true),
            _ => new(orgSetting, $"Dates read as {setting} (organisation setting).", false),
        };
    }

    public static bool TryParse(object? cell, DateOrder order, out DateOnly date)
    {
        date = default;
        switch (cell)
        {
            case DateTime dt:
                date = DateOnly.FromDateTime(dt);
                return InRange(date);
            case DateOnly d:
                date = d;
                return InRange(date);
            case double serial:
                return TryFromExcelSerial(serial, out date);
            case int or long:
                return TryFromExcelSerial(Convert.ToDouble(cell, CultureInfo.InvariantCulture), out date);
            case string s:
                return TryParseText(s.Trim(), order, out date);
            default:
                return false;
        }
    }

    private static bool TryParseText(string text, DateOrder order, out DateOnly date)
    {
        date = default;
        if (text.Length == 0)
        {
            return false;
        }

        string s = DatePart(text);
        var inv = CultureInfo.InvariantCulture;

        var m = NumericDate().Match(s);
        if (m.Success)
        {
            int a = int.Parse(m.Groups[1].Value, inv);
            int b = int.Parse(m.Groups[2].Value, inv);
            int y = int.Parse(m.Groups[3].Value, inv);
            if (m.Groups[3].Value.Length == 2)
            {
                y += 2000;
            }

            (int day, int month) = order == DateOrder.DayFirst ? (a, b) : (b, a);
            return TryMake(y, month, day, out date);
        }

        if (s.Length == 5 && s.All(char.IsDigit))
        {
            return TryFromExcelSerial(double.Parse(s, inv), out date);
        }

        if (DateOnly.TryParseExact(s, IsoFormats, inv, DateTimeStyles.None, out date)
            || DateOnly.TryParseExact(s, NamedFormats, inv, DateTimeStyles.AllowWhiteSpaces, out date)
            || DateOnly.TryParseExact(s, PeriodFormats, inv, DateTimeStyles.AllowWhiteSpaces, out date))
        {
            return InRange(date);
        }

        return false;
    }

    /// <summary>True when the text names a month but no day, e.g. "2025-03" or "Mar-2025".</summary>
    public static bool IsPeriodOnly(object? cell) =>
        cell is string s && DateOnly.TryParseExact(DatePart(s.Trim()), PeriodFormats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out _);

    /// <summary>Drops a trailing time: "2025-03-01 00:00:00" and "2025-03-01T10:00" become "2025-03-01".</summary>
    private static string DatePart(string s)
    {
        int t = s.IndexOf('T');
        if (t == 10 && s.Length > 10 && char.IsDigit(s[0]))
        {
            return s[..10];
        }

        int space = s.IndexOf(' ');
        if (space > 0 && s.IndexOf(':', space) > space)
        {
            return s[..space];
        }

        return s;
    }

    private static bool TryFromExcelSerial(double serial, out DateOnly date)
    {
        date = default;
        // Excel serials: 1 = 1900-01-01. Only whole-day values in a plausible range count.
        if (serial < 18264 || serial > 73051) // 1950-01-01 .. 2100-01-01
        {
            return false;
        }

        date = DateOnly.FromDateTime(DateTime.FromOADate(Math.Floor(serial)));
        return InRange(date);
    }

    private static bool TryMake(int year, int month, int day, out DateOnly date)
    {
        date = default;
        if (month is < 1 or > 12 || day < 1 || year is < MinYear or > MaxYear || day > DateTime.DaysInMonth(year, month))
        {
            return false;
        }

        date = new DateOnly(year, month, day);
        return true;
    }

    private static bool InRange(DateOnly d) => d.Year is >= MinYear and <= MaxYear;
}
