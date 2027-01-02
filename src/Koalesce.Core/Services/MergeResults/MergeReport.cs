namespace Koalesce.Services.MergeResults;

/// <summary>
/// Structured report summarizing everything that happened during a merge operation.
/// Sections are nullable — only populated when something noteworthy occurred.
/// </summary>
public record MergeReport
{
	public DateTimeOffset Timestamp { get; init; }
	public MergeReportSummary Summary { get; init; } = new();
	public List<MergeReportSource> Sources { get; init; } = [];
	public MergeReportConflicts? Conflicts { get; init; }
	public MergeReportDeduplication? Deduplication { get; init; }
	public MergeReportRemovals? Removals { get; init; }
}

/// <summary>
/// Counts of the merge events. Zero counts are null.
/// </summary>
public record MergeReportSummary
{
	public int TotalSources { get; init; }
	public int LoadedSources { get; init; }
	public int? FailedSources { get; init; }
	public int? TotalPathsMerged { get; init; }
	public int? PathsExcluded { get; init; }
	public int? PathsSkipped { get; init; }
	public int? SchemaConflictsResolved { get; init; }
	public int? SchemasDeduplicated { get; init; }
	public int? SecuritySchemeConflictsResolved { get; init; }
	public int? SecuritySchemesDeduplicated { get; init; }
}

/// <summary>
/// Load status and settings of a source.
/// </summary>
public record MergeReportSource
{
	public string Path { get; init; } = string.Empty;
	public string? VirtualPrefix { get; init; }
	public string? PrefixTagsWith { get; init; }
	public bool IsLoaded { get; init; }
	public string? ErrorMessage { get; init; }

	/// <summary>
	/// Features of the source that were changed or lost, because the output version cannot describe them.
	/// </summary>
	public List<string>? ConversionLosses { get; init; }
}

/// <summary>
/// Renamed components, grouped by type.
/// </summary>
public record MergeReportConflicts
{
	public List<MergeReportConflict>? Schemas { get; init; }
	public List<MergeReportConflict>? SecuritySchemes { get; init; }
	public List<MergeReportConflict>? Others { get; init; }
}

/// <summary>
/// A component that was renamed because another source defines a different one with the same name.
/// </summary>
public record MergeReportConflict
{
	public string Component { get; init; } = string.Empty;
	public string OriginalKey { get; init; } = string.Empty;
	public string NewKey { get; init; } = string.Empty;
	public string SourceApi { get; init; } = string.Empty;
}

/// <summary>
/// Deduplicated components, grouped by type.
/// </summary>
public record MergeReportDeduplication
{
	public List<MergeReportDeduplicatedComponent>? Schemas { get; init; }
	public List<MergeReportDeduplicatedComponent>? SecuritySchemes { get; init; }
	public List<MergeReportDeduplicatedComponent>? Others { get; init; }
}

/// <summary>
/// A component that was merged into an equal one from another source.
/// </summary>
public record MergeReportDeduplicatedComponent
{
	public string Component { get; init; } = string.Empty;
	public string Key { get; init; } = string.Empty;
	public string SourceApi { get; init; } = string.Empty;
}

/// <summary>
/// Source paths that are not in the merged document.
/// </summary>
public record MergeReportRemovals
{
	public List<MergeReportExcludedPath>? ExcludedPaths { get; init; }
	public List<MergeReportSkippedPath>? SkippedPaths { get; init; }
}

/// <summary>
/// A path removed by an ExcludePaths pattern.
/// </summary>
public record MergeReportExcludedPath
{
	public string Path { get; init; } = string.Empty;
	public string Api { get; init; } = string.Empty;
	public string Pattern { get; init; } = string.Empty;
}

/// <summary>
/// An operation skipped because another source already defines it.
/// </summary>
public record MergeReportSkippedPath
{
	public string Path { get; init; } = string.Empty;
	public string Method { get; init; } = string.Empty;
	public string Api { get; init; } = string.Empty;
}
