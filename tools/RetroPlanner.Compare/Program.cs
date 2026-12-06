using System.Diagnostics;
using System.Text;
using RetroPlanner.Compare;

// Usage: dotnet run --project tools/RetroPlanner.Compare [-- docs/accuracy-results.md]
// Scores RetroPlanner and the earlier web tool's method on the same made-up data and
// prints a Markdown report. The numbers are the same on every run.
var clock = Stopwatch.StartNew();
string text = Report.Build();
Console.Write(text);
Console.Error.WriteLine($"Took {clock.Elapsed.TotalSeconds:0.0} s.");
if (args.Length > 0)
{
    File.WriteAllText(args[0], text, new UTF8Encoding(false));
    Console.Error.WriteLine($"Written to {args[0]}");
}

return 0;
