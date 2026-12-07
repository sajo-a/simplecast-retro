using System.Reflection;

namespace RetroPlanner;

/// <summary>Product facts shown on the About screen and in --version output.</summary>
internal static class AppInfo
{
    public const string Name = "SimpleCast RetroPlanner";
    public const string ShortName = "RetroPlanner";
    public const string Copyright = "© Ojas Amalnerkar";
    public const string Tagline = "Very Free and Not-A-SaaS";
    public const string Licence = "MIT Licence";
    public const string Privacy =
        "RetroPlanner makes no network connections unless you send a request to your own AI service. Your data stays in the .db file you choose.";

    public static string Version { get; } =
        typeof(AppInfo).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion.Split('+')[0]
        ?? "0.0.0";
}
