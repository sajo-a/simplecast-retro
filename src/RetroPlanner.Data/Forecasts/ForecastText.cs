using System.Globalization;
using RetroPlanner.Engine.Forecasting;

namespace RetroPlanner.Data.Forecasts;

/// <summary>Wording shared by the forecast screens and the Excel export.</summary>
public static class ForecastText
{
    /// <summary>A method's tuned parameters, for example "alpha 0.3, beta 0.1, phi 0.9".</summary>
    public static string Parameters(ForecastMethod m, IReadOnlyList<double> p, string none = "no parameters")
    {
        string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
        return m switch
        {
            ForecastMethod.Ses or ForecastMethod.Croston or ForecastMethod.Sba => $"alpha {F(p[0])}",
            ForecastMethod.DampedHolt => $"alpha {F(p[0])}, beta {F(p[1])}, phi {F(p[2])}",
            ForecastMethod.HoltWinters => $"alpha {F(p[0])}, beta {F(p[1])}, gamma {F(p[2])}",
            _ => none,
        };
    }
}
