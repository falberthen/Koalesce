namespace Koalesce.Services.MergeResults;

/// <summary>
/// Renders a <see cref="MergeReport"/> as an HTML page.
/// </summary>
public static class MergeReportHtmlRenderer
{
	private static readonly Lazy<string> _template = new(LoadTemplate);

	/// <summary>
	/// Renders the report as a complete HTML page.
	/// </summary>
	public static string Render(MergeReport report)
	{
		return _template.Value
			.Replace("{{Timestamp}}", Escape(report.Timestamp.ToString("yyyy-MM-dd HH:mm:ss") + " UTC"))
			.Replace("{{SummaryStats}}", BuildSummaryStats(report.Summary))
			.Replace("{{SourceRows}}", BuildSourceRows(report.Sources))
			.Replace("{{ConflictsSection}}", BuildConflictsSection(report.Conflicts))
			.Replace("{{DeduplicationSection}}", BuildDeduplicationSection(report.Deduplication))
			.Replace("{{RemovalsSection}}", BuildRemovalsSection(report.Removals));
	}

	/// <summary>
	/// Loads the embedded HTML template.
	/// </summary>
	private static string LoadTemplate()
	{
		var assembly = typeof(MergeReportHtmlRenderer).Assembly;
		var resourceName = assembly.GetManifestResourceNames()
			.First(n => n.EndsWith("MergeReportTemplate.html", StringComparison.OrdinalIgnoreCase));

		using var stream = assembly.GetManifestResourceStream(resourceName)!;
		using var reader = new StreamReader(stream);
		return reader.ReadToEnd();
	}

	/// <summary>
	/// Builds the summary counters that have a value.
	/// </summary>
	private static string BuildSummaryStats(MergeReportSummary summary)
	{
		(string Label, string? Value, string CssClass)[] stats =
		[
			("Sources", $"{summary.LoadedSources}/{summary.TotalSources} loaded", ""),
			("Failed", summary.FailedSources?.ToString(), " stat-warn"),
			("Paths Merged", summary.TotalPathsMerged?.ToString(), ""),
			("Schema Conflicts", summary.SchemaConflictsResolved?.ToString(), " stat-info"),
			("Duplicate Schemas Removed", summary.SchemasDeduplicated?.ToString(), ""),
			("Security Scheme Conflicts", summary.SecuritySchemeConflictsResolved?.ToString(), " stat-info"),
			("Duplicate Security Schemes Removed", summary.SecuritySchemesDeduplicated?.ToString(), ""),
			("Paths Excluded", summary.PathsExcluded?.ToString(), ""),
			("Paths Skipped", summary.PathsSkipped?.ToString(), "")
		];

		return string.Join('\n', stats
			.Where(stat => stat.Value is not null)
			.Select(stat => $"<div class=\"stat{stat.CssClass}\"><span class=\"stat-value\">{Escape(stat.Value)}</span><span class=\"stat-label\">{stat.Label}</span></div>"));
	}

	/// <summary>
	/// Builds one table row per source.
	/// </summary>
	private static string BuildSourceRows(List<MergeReportSource> sources) =>
		string.Join('\n', sources.Select(source => Row(
			Code(source.Path),
			source.PrefixTagsWith is null ? "&mdash;" : Escape(source.PrefixTagsWith),
			source.VirtualPrefix is null ? "&mdash;" : Escape(source.VirtualPrefix),
			BuildSourceStatus(source))));

	/// <summary>
	/// Shows whether a source was loaded, with its error or its losses.
	/// </summary>
	private static string BuildSourceStatus(MergeReportSource source)
	{
		if (!source.IsLoaded)
			return $"<span class=\"badge fail\">Failed</span> <small>{Escape(source.ErrorMessage)}</small>";

		const string loaded = "<span class=\"badge ok\">Loaded</span>";
		return source.ConversionLosses is null
			? loaded
			: $"{loaded} <small>Changed or lost in the output version: {Escape(string.Join(", ", source.ConversionLosses))}</small>";
	}

	/// <summary>
	/// Builds the section that lists the renamed components.
	/// </summary>
	private static string BuildConflictsSection(MergeReportConflicts? conflicts)
	{
		return conflicts is null ? "" : Section("Conflicts Resolved",
			"These components had the same name but different content, so they were renamed.",
			ConflictTable("Schema Conflicts", conflicts.Schemas),
			ConflictTable("Security Scheme Conflicts", conflicts.SecuritySchemes),
			Table("Other Component Conflicts", ["Component", "Original Name", "New Name", "Source"], conflicts.Others,
				item => Row(Escape(item.Component), Code(item.OriginalKey), Code(item.NewKey), Escape(item.SourceApi))));

		static string ConflictTable(string title, List<MergeReportConflict>? items) =>
			Table(title, ["Original Name", "New Name", "Source"], items,
				item => Row(Code(item.OriginalKey), Code(item.NewKey), Escape(item.SourceApi)));
	}

	/// <summary>
	/// Builds the section that lists the deduplicated components.
	/// </summary>
	private static string BuildDeduplicationSection(MergeReportDeduplication? deduplication)
	{
		return deduplication is null ? "" : Section("Deduplications",
			"These APIs define the same component as another source. Only one copy was kept.",
			DeduplicationTable("Schemas", deduplication.Schemas),
			DeduplicationTable("Security Schemes", deduplication.SecuritySchemes),
			Table("Other Components", ["Component", "Name", "Source API"], deduplication.Others,
				item => Row(Escape(item.Component), Code(item.Key), Escape(item.SourceApi))));

		static string DeduplicationTable(string title, List<MergeReportDeduplicatedComponent>? items) =>
			Table(title, ["Name", "Source API"], items,
				item => Row(Code(item.Key), Escape(item.SourceApi)));
	}

	/// <summary>
	/// Builds the section that lists the excluded and skipped paths.
	/// </summary>
	private static string BuildRemovalsSection(MergeReportRemovals? removals) =>
		removals is null ? "" : Section("Removals",
			"These paths are not in the merged document.",
			Table("Excluded Paths", ["Path", "API", "Pattern"], removals.ExcludedPaths,
				item => Row(Code(item.Path), Escape(item.Api), Code(item.Pattern))),
			Table("Skipped Paths (Duplicates)", ["Path", "Method", "API"], removals.SkippedPaths,
				item => Row(Code(item.Path), Escape(item.Method), Escape(item.Api))));

	/// <summary>
	/// Wraps tables in a section with a title and a description.
	/// </summary>
	private static string Section(string title, string description, params string[] tables) =>
		$"<section>\n<h2>{title}</h2>\n<p>{description}</p>\n{string.Concat(tables)}</section>\n";

	/// <summary>
	/// Builds a titled table, or nothing when there are no items.
	/// </summary>
	private static string Table<T>(string title, string[] headers, List<T>? items, Func<T, string> buildRow) =>
		items is not { Count: > 0 } ? "" :
			$"<h3>{title}</h3>\n<table><thead><tr>{string.Concat(headers.Select(header => $"<th>{header}</th>"))}</tr></thead><tbody>\n" +
			$"{string.Join('\n', items.Select(buildRow))}\n</tbody></table>\n";

	/// <summary>
	/// Builds a table row from HTML cells.
	/// </summary>
	private static string Row(params string[] cells) =>
		$"<tr>{string.Concat(cells.Select(cell => $"<td>{cell}</td>"))}</tr>";

	/// <summary>
	/// Formats a text as code.
	/// </summary>
	private static string Code(string text) => $"<code>{Escape(text)}</code>";

	/// <summary>
	/// Encodes a text for HTML.
	/// </summary>
	private static string Escape(string? text) => System.Net.WebUtility.HtmlEncode(text ?? "");
}
