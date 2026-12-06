namespace RetroPlanner.Data;

/// <summary>Which number comes first in an ambiguous date such as 03/04/2025.</summary>
public enum DateOrder
{
    /// <summary>DD/MM/YYYY (the default).</summary>
    DayFirst,

    /// <summary>MM/DD/YYYY.</summary>
    MonthFirst,
}

public enum ImportKind
{
    Sku,
    Sales,
}

/// <summary>An organisation: a store, entity or business whose data is kept separate.</summary>
public sealed record Org(
    long Id,
    string Name,
    DateTime CreatedAtUtc,
    DateOrder DateOrder,
    double DefaultLeadTimeDays,
    double DefaultServiceLevel,
    double ReviewPeriodMonths);

public sealed record OrgStats(
    int Skus,
    int SalesMonths,
    string? FirstPeriod,
    string? LastPeriod,
    int ActiveBatches,
    DateTime? LastImportUtc);

/// <summary>
/// A SKU. Null planning fields mean "use the organisation default"; see
/// <see cref="EffectiveLeadTimeDays"/> and <see cref="EffectiveServiceLevel"/>.
/// </summary>
public sealed record Sku(
    long Id,
    long OrgId,
    string Code,
    string? Description,
    string? Uom,
    double? LeadTimeDays,
    double? ServiceLevel,
    double? Moq,
    double? PackSize,
    double? OnHand,
    double? OnOrder,
    string? MethodOverride = null)
{
    public double EffectiveLeadTimeDays(Org org) => LeadTimeDays ?? org.DefaultLeadTimeDays;

    public double EffectiveServiceLevel(Org org) => ServiceLevel ?? org.DefaultServiceLevel;
}

public sealed record ImportBatch(
    long Id,
    long OrgId,
    ImportKind Kind,
    string FileName,
    int RowsIn,
    int Inserted,
    int Updated,
    int Unchanged,
    int Rejected,
    DateTime CreatedAtUtc,
    DateTime? UndoneAtUtc)
{
    public bool IsUndone => UndoneAtUtc is not null;
}

/// <summary>A file row that was not imported, with the reason. Row numbers are as the user sees them in the file.</summary>
public sealed record RejectedRow(int RowNumber, string Reason);

/// <summary>A problem the user can fix: bad input, a name clash, a stale preview.</summary>
public sealed class RetroPlannerException(string message) : Exception(message);
