using RetroPlanner.Data;
using RetroPlanner.Data.Demo;
using RetroPlanner.Engine.Forecasting;

namespace RetroPlanner.Compare;

/// <summary>The made-up data both methods are scored on. No real company's data is used.</summary>
public static class Datasets
{
    /// <summary>A fixed date, so the demo company's 36 months are the same on every run.</summary>
    public static readonly DateOnly Today = new(2026, 12, 6);

    public const int SyntheticSkus = 500;
    public const int SyntheticMonths = 36;
    public const int SyntheticSeed = 1007;

    /// <summary>
    /// The built-in demo company, imported into a temporary database exactly as the app does,
    /// grouped by the demand class RetroPlanner gives the full history.
    /// </summary>
    public static IReadOnlyList<SkuSeries> DemoCompanySkus()
    {
        string path = Path.Combine(Path.GetTempPath(), $"retroplanner-compare-{Guid.NewGuid():N}.db");
        try
        {
            var db = Database.Open(path);
            var org = DemoCompany.Load(db, Today);
            string last = Period.LastClosed(Today);
            string first = Period.Add(last, -(DemoCompany.Months - 1));
            var sales = new Dictionary<string, double[]>();
            using (var c = db.Connect())
            using (var cmd = c.CreateCommand())
            {
                cmd.CommandText = "SELECT k.sku_code, s.period, s.qty FROM sales s JOIN sku k ON k.id = s.sku_id WHERE s.org_id = $org;";
                cmd.Parameters.AddWithValue("$org", org.Id);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    string code = r.GetString(0);
                    if (!sales.TryGetValue(code, out var months))
                    {
                        sales[code] = months = new double[DemoCompany.Months];
                    }

                    int index = MonthsBetween(first, r.GetString(1));
                    if (index >= 0 && index < DemoCompany.Months)
                    {
                        months[index] = Math.Max(0, r.GetDouble(2));
                    }
                }
            }

            return sales.OrderBy(kv => kv.Key, StringComparer.Ordinal)
                .Select(kv => new SkuSeries(kv.Key, GroupName(kv.Value), kv.Value))
                .ToList();
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            foreach (string f in new[] { path, path + "-wal", path + "-shm" })
            {
                File.Delete(f);
            }
        }
    }

    /// <summary>
    /// 500 SKUs of 36 months in nine demand patterns, from a fixed seed. Levels, noise, trend,
    /// season, intermittency and launch or stop months vary per SKU.
    /// </summary>
    public static IReadOnlyList<SkuSeries> SyntheticSkusList()
    {
        var rng = new Random(SyntheticSeed);
        string[] patterns =
        [
            "Stable", "Trend", "Seasonal", "Seasonal with trend", "Random walk",
            "Intermittent", "Lumpy", "New product", "Discontinued",
        ];
        var skus = new List<SkuSeries>();
        for (int i = 0; i < SyntheticSkus; i++)
        {
            string pattern = patterns[i % patterns.Length];
            skus.Add(new SkuSeries($"SYN-{i + 1:000}", pattern, Generate(pattern, rng)));
        }

        return skus;
    }

    private static double[] Generate(string pattern, Random rng)
    {
        int n = SyntheticMonths;
        double level = Math.Round(Math.Exp(Uniform(rng, Math.Log(8), Math.Log(400))));
        double noise = Uniform(rng, 0.08, 0.35);
        double slope = Uniform(rng, 0.01, 0.04) * (rng.NextDouble() < 0.5 ? -1 : 1);
        double amplitude = Uniform(rng, 0.3, 0.9);
        int peak = rng.Next(1, 13);
        double chance = Uniform(rng, 0.15, 0.5);
        int launch = rng.Next(12, 29);
        int stop = rng.Next(24, 34);
        double walk = level;
        var y = new double[n];
        for (int t = 0; t < n; t++)
        {
            double season = 1 + (amplitude * Math.Cos(2 * Math.PI * (t - peak) / 12));
            double trend = Math.Max(0.1, 1 + (slope * t));
            double shock = 1 + (noise * Gaussian(rng));
            double value = pattern switch
            {
                "Stable" => level * shock,
                "Trend" => level * trend * shock,
                "Seasonal" => level * season * shock,
                "Seasonal with trend" => level * season * trend * shock,
                "Random walk" => walk *= Math.Exp(0.12 * Gaussian(rng)),
                "Intermittent" => rng.NextDouble() < chance ? 1 + rng.Next(Math.Max(2, (int)(level / 20))) : 0,
                "Lumpy" => rng.NextDouble() < chance * 0.6 ? level * Uniform(rng, 0.5, 1.5) : 0,
                "New product" => t >= launch ? level * Math.Min(1, (t - launch + 1) / 4.0) * shock : 0,
                "Discontinued" => t < stop ? level * shock : 0,
                _ => 0,
            };
            y[t] = Math.Max(0, Math.Round(value));
        }

        return y;
    }

    private static string GroupName(double[] demand)
    {
        int first = Array.FindIndex(demand, v => v > 0);
        return first < 0 ? "No sales" : Tournament.Classify(demand[first..]).ToString();
    }

    private static int MonthsBetween(string from, string to)
    {
        var a = Period.FirstDay(from);
        var b = Period.FirstDay(to);
        return ((b.Year - a.Year) * 12) + b.Month - a.Month;
    }

    private static double Uniform(Random rng, double low, double high) => low + ((high - low) * rng.NextDouble());

    private static double Gaussian(Random rng)
    {
        double u1 = 1 - rng.NextDouble();
        double u2 = rng.NextDouble();
        return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
    }
}
