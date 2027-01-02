namespace Koalesce.CLI.UI;

/// <summary>
/// Prints the messages of the CLI. Errors go to the standard error stream.
/// </summary>
public static class KoalesceConsoleUI
{
	private static readonly IAnsiConsole _output = CreateConsole(Console.Out, Console.IsOutputRedirected);
	private static readonly IAnsiConsole _error = CreateConsole(Console.Error, Console.IsErrorRedirected);

	// Redirected output keeps its natural size, so long paths stay on one line.
	private static readonly int? _blockWidth = Console.IsOutputRedirected ? null : Math.Min(_output.Profile.Width, 90);

	/// <summary>
	/// Prints the Koalesce banner.
	/// </summary>
	public static void PrintBanner()
	{
		var text = new Markup("[bold]🐨 Koalesce CLI[/]\nMerging APIs with eucalyptus-fueled power!").Centered();

		// Align.Center fills the whole width of the console.
		bool hasFixedWidth = _blockWidth is not null;

		_output.Write(new Panel(hasFixedWidth ? Align.Center(text) : text)
		{
			Border = BoxBorder.Rounded,
			BorderStyle = new Style(Color.Teal),
			Padding = new Padding(2, 0),
			Width = _blockWidth
		});
	}

	/// <summary>
	/// Shows a spinner while the work runs.
	/// </summary>
	public static Task<T> ShowProgressAsync<T>(string message, Func<Task<T>> work) =>
		_output.Status().StartAsync(message, _ => work());

	/// <summary>
	/// Prints the load status of each source.
	/// </summary>
	public static void PrintSources(IReadOnlyList<MergeReportSource> sources)
	{
		var table = CreateTable("Status", "Source", "Prefix");
		table.Columns[0].Width(10);

		foreach (var source in sources)
		{
			string status = source.IsLoaded ? "[green]Loaded[/]" : "[red]Not loaded[/]";
			string error = source.IsLoaded ? "" : $" [red]({Markup.Escape(source.ErrorMessage ?? "")})[/]";

			table.AddRow(
				status,
				Markup.Escape(source.Path) + error,
				$"[fuchsia]{Markup.Escape(source.VirtualPrefix ?? "-")}[/]");
		}

		_output.Write(table);
	}

	/// <summary>
	/// Prints the totals of the merge. Zero counts are omitted.
	/// </summary>
	public static void PrintSummary(MergeReport report)
	{
		var (summary, conflicts, duplicates) = (report.Summary, report.Conflicts, report.Deduplication);

		var totals = new (string Icon, string Label, int? Count)[]
		{
			("🔗", "Paths merged", summary.TotalPathsMerged),
			("🚫", "Paths excluded", summary.PathsExcluded),
			("⏩", "Paths skipped", summary.PathsSkipped),
			("📝", "Conflicts renamed", Count(conflicts?.Schemas, conflicts?.SecuritySchemes, conflicts?.Others)),
			("🧹", "Duplicates removed", Count(duplicates?.Schemas, duplicates?.SecuritySchemes, duplicates?.Others))
		};

		var table = CreateTable("Summary", "Total");

		foreach (var (icon, label, count) in totals.Where(total => total.Count > 0))
			table.AddRow($"{icon} {label}", $"[bold]{count}[/]");

		_output.Write(table);
		_output.WriteLine();
	}

	/// <summary>
	/// Prints a warning for each source that lost features in the conversion to OpenAPI 2.0.
	/// </summary>
	public static void PrintConversionLosses(IReadOnlyList<MergeReportSource> sources)
	{
		var sourcesWithLosses = sources.Where(source => source.ConversionLosses is not null).ToList();
		if (sourcesWithLosses.Count == 0)
			return;

		foreach (var source in sourcesWithLosses)
		{
			string losses = string.Join(", ", source.ConversionLosses!);
			_error.MarkupLineInterpolated($"[yellow]Warning: {source.Path} changed or lost in OpenAPI 2.0:[/] {losses}");
		}

		_error.WriteLine();
	}

	/// <summary>
	/// Prints a written file.
	/// </summary>
	public static void PrintSuccess(string label, string path) =>
		_output.MarkupLineInterpolated($" [green]✓[/] {label}: {path}");

	/// <summary>
	/// Prints a blank line.
	/// </summary>
	public static void PrintBlankLine() => _output.WriteLine();

	/// <summary>
	/// Prints a warning.
	/// </summary>
	public static void PrintWarning(string message) =>
		_error.MarkupLineInterpolated($"[yellow]Warning: {message}[/]");

	/// <summary>
	/// Prints an error with its category.
	/// </summary>
	public static void PrintError(string category, string message) =>
		_error.MarkupLineInterpolated($"[bold red]{category}[/]\n[red]{message}[/]\n");

	private static Table CreateTable(params string[] columns)
	{
		var table = new Table { Width = _blockWidth }.RoundedBorder().BorderColor(Color.Grey).AddColumns(columns);

		// The last column has the same width in every table, so they line up.
		table.Columns[^1].Width = _blockWidth is null ? null : 20;
		return table;
	}

	private static int Count<T>(params List<T>?[] groups) => groups.Sum(group => group?.Count ?? 0);

	private static IAnsiConsole CreateConsole(TextWriter writer, bool isRedirected)
	{
		var console = AnsiConsole.Create(new AnsiConsoleSettings { Out = new AnsiConsoleOutput(writer) });

		// Redirected output has no real width, and the default would break long paths.
		if (isRedirected)
			console.Profile.Width = 500;

		return console;
	}
}
