/// <summary>
/// Defines the command line options and runs the merge.
/// </summary>
public static class KoalesceCliApp
{
	/// <summary>
	/// Parses the arguments and runs the command.
	/// </summary>
	/// <returns>The process exit code.</returns>
	public static async Task<int> RunAsync(string[] args)
	{
		Console.OutputEncoding = Encoding.UTF8;

		if (args.Length == 0)
			KoalesceConsoleUI.PrintBanner();

		var outputOption = new Option<string>("--output", "-o")
		{
			Description = "Path to write the merged OpenAPI spec (e.g. apigateway.yaml)",
			Required = true
		};

		var configOption = new Option<string>("--config", "-c")
		{
			Description = "Path to the Koalesce configuration file",
			Required = true
		};

		var verboseOption = new Option<bool>("--verbose")
		{
			Description = "Enable verbose logging (show Information level logs)"
		};

		var insecureOption = new Option<bool>("--insecure", "-k", "-i")
		{
			Description = "Skip SSL certificate validation (use for self-signed certificates)"
		};

		var reportOption = new Option<string>("--report", "-r")
		{
			Description = "Path to write the merge report (e.g. report.html, report.json)"
		};

		var rootCommand = new RootCommand("🐨 Koalesce CLI")
		{
			outputOption, configOption, reportOption, insecureOption, verboseOption
		};

		rootCommand.SetAction((parseResult, _) =>
			new MergeCommandRunner(parseResult.GetValue(verboseOption), parseResult.GetValue(insecureOption)).RunAsync(
				parseResult.GetRequiredValue(outputOption),
				parseResult.GetRequiredValue(configOption),
				parseResult.GetValue(reportOption)));

		return await rootCommand.Parse(args).InvokeAsync();
	}
}
