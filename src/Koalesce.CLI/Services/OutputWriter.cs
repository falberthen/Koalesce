namespace Koalesce.CLI.Services;

/// <summary>
/// Writes the merged specification and the merge report to disk.
/// </summary>
public static class OutputWriter
{
	private static readonly JsonSerializerOptions _reportJsonOptions = new()
	{
		PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
		DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
		WriteIndented = true
	};

	/// <summary>
	/// Writes a file and creates its folder when needed.
	/// </summary>
	public static async Task WriteAsync(string path, string content)
	{
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		await File.WriteAllTextAsync(path, content);
	}

	/// <summary>
	/// Writes the report as HTML or JSON, based on the extension of the path.
	/// </summary>
	public static Task WriteReportAsync(string path, MergeReport report)
	{
		bool isHtml = Path.GetExtension(path).ToLowerInvariant() is ".html" or ".htm";

		return WriteAsync(path, isHtml
			? MergeReportHtmlRenderer.Render(report)
			: JsonSerializer.Serialize(report, _reportJsonOptions));
	}
}
