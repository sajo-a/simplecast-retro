namespace RetroPlanner.Engine;

/// <summary>
/// Identifies the forecasting engine. Each forecast run stores this version so
/// a past run can be traced to the maths that produced it.
/// </summary>
public static class EngineInfo
{
    /// <summary>Engine version. Bumped whenever a method or formula changes results.</summary>
    public const string Version = "0.1.0";
}
