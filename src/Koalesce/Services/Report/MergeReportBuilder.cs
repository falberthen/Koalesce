namespace Koalesce.Services.Report;

/// <summary>
/// Accumulates the events of a single merge and builds its <see cref="MergeReport"/>.
/// </summary>
internal class MergeReportBuilder
{
	private readonly DateTimeOffset _timestamp = DateTimeOffset.UtcNow;
	private readonly List<MergeReportSource> _sources = [];
	private readonly List<MergeReportConflict> _conflicts = [];
	private readonly List<MergeReportDeduplicatedComponent> _deduplications = [];
	private readonly List<MergeReportExcludedPath> _excludedPaths = [];
	private readonly List<MergeReportSkippedPath> _skippedPaths = [];
	private int _totalPathsMerged;

	/// <summary>
	/// Records the load status of a source and what the output version cannot describe.
	/// </summary>
	public void AddSource(SourceLoadResult result, List<string> conversionLosses) =>
		_sources.Add(new MergeReportSource
		{
			Path = result.DisplayPath,
			VirtualPrefix = result.DisplayVirtualPrefix,
			PrefixTagsWith = result.DisplayPrefixTagsWith,
			IsLoaded = result.IsLoaded,
			ErrorMessage = result.ErrorMessage,
			ConversionLosses = NullIfEmpty(conversionLosses)
		});

	/// <summary>
	/// Records a renamed component.
	/// </summary>
	public void AddConflict(ComponentKey component, string newKey, string sourceApi) =>
		_conflicts.Add(new MergeReportConflict
		{
			Component = component.Kind,
			OriginalKey = component.Name,
			NewKey = newKey,
			SourceApi = sourceApi
		});

	/// <summary>
	/// Records a component that was merged into an equal one.
	/// </summary>
	public void AddDeduplication(ComponentKey component, string sourceApi) =>
		_deduplications.Add(new MergeReportDeduplicatedComponent
		{
			Component = component.Kind,
			Key = component.Name,
			SourceApi = sourceApi
		});

	/// <summary>
	/// Records a path removed by an exclusion pattern.
	/// </summary>
	public void AddExcludedPath(string path, string api, string pattern) =>
		_excludedPaths.Add(new MergeReportExcludedPath { Path = path, Api = api, Pattern = pattern });

	/// <summary>
	/// Records an operation that another source already defines.
	/// </summary>
	public void AddSkippedPath(string path, string method, string api) =>
		_skippedPaths.Add(new MergeReportSkippedPath { Path = path, Method = method, Api = api });

	/// <summary>
	/// Counts a merged path.
	/// </summary>
	public void IncrementPathsMerged() => _totalPathsMerged++;

	/// <summary>
	/// Builds the report. Empty sections and zero counts are null, so the JSON omits them.
	/// </summary>
	public MergeReport Build()
	{
		var schemaConflicts = NullIfEmpty(_conflicts.Where(c => c.Component == OpenApiConstants.Schemas));
		var securityConflicts = NullIfEmpty(_conflicts.Where(c => c.Component == OpenApiConstants.SecuritySchemes));
		var schemaDeduplications = NullIfEmpty(_deduplications.Where(d => d.Component == OpenApiConstants.Schemas));
		var securityDeduplications = NullIfEmpty(_deduplications.Where(d => d.Component == OpenApiConstants.SecuritySchemes));
		var excludedPaths = NullIfEmpty(_excludedPaths);
		var skippedPaths = NullIfEmpty(_skippedPaths);
		int loadedCount = _sources.Count(s => s.IsLoaded);

		return new MergeReport
		{
			Timestamp = _timestamp,
			Summary = new MergeReportSummary
			{
				TotalSources = _sources.Count,
				LoadedSources = loadedCount,
				FailedSources = NullIfZero(_sources.Count - loadedCount),
				TotalPathsMerged = NullIfZero(_totalPathsMerged),
				PathsExcluded = excludedPaths?.Count,
				PathsSkipped = skippedPaths?.DistinctBy(skipped => (skipped.Path, skipped.Api)).Count(),
				SchemaConflictsResolved = schemaConflicts?.Count,
				SchemasDeduplicated = schemaDeduplications?.Count,
				SecuritySchemeConflictsResolved = securityConflicts?.Count,
				SecuritySchemesDeduplicated = securityDeduplications?.Count
			},
			Sources = _sources,
			Conflicts = _conflicts.Count == 0 ? null : new MergeReportConflicts
			{
				Schemas = schemaConflicts,
				SecuritySchemes = securityConflicts,
				Others = NullIfEmpty(_conflicts.Where(c => IsOther(c.Component)))
			},
			Deduplication = _deduplications.Count == 0 ? null : new MergeReportDeduplication
			{
				Schemas = schemaDeduplications,
				SecuritySchemes = securityDeduplications,
				Others = NullIfEmpty(_deduplications.Where(d => IsOther(d.Component)))
			},
			Removals = excludedPaths is null && skippedPaths is null ? null : new MergeReportRemovals
			{
				ExcludedPaths = excludedPaths,
				SkippedPaths = skippedPaths
			}
		};
	}

	/// <summary>
	/// Indicates whether a component is neither a schema nor a security scheme.
	/// </summary>
	private static bool IsOther(string kind) => kind is not (OpenApiConstants.Schemas or OpenApiConstants.SecuritySchemes);

	/// <summary>
	/// Returns null for zero.
	/// </summary>
	private static int? NullIfZero(int value) => value == 0 ? null : value;

	/// <summary>
	/// Returns the items as a list, or null when there are none.
	/// </summary>
	private static List<T>? NullIfEmpty<T>(IEnumerable<T> items) => items.ToList() is { Count: > 0 } list ? list : null;
}
