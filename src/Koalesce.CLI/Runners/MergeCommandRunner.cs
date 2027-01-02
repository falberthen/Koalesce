namespace Koalesce.CLI.Runners;

/// <summary>
/// Merges the sources of a configuration file and writes the result to disk.
/// </summary>
public class MergeCommandRunner(bool verbose, bool insecure)
{
	private const int ConfigurationError = 1;
	private const int SourceError = 2;
	private const int FileError = 3;
	private const int UnexpectedError = 99;

	/// <summary>
	/// Runs the merge and writes the merged specification and the optional report.
	/// </summary>
	/// <param name="outputPath">Path of the merged specification.</param>
	/// <param name="configPath">Path of the configuration file.</param>
	/// <param name="reportPath">Optional path of the merge report.</param>
	/// <returns>The process exit code.</returns>
	public async Task<int> RunAsync(string outputPath, string configPath, string? reportPath = null)
	{
		KoalesceConsoleUI.PrintBanner();

		if (insecure)
			KoalesceConsoleUI.PrintWarning("SSL certificate validation is disabled (--insecure)");

		try
		{
			configPath = Path.GetFullPath(configPath);
			outputPath = Path.GetFullPath(outputPath);

			if (!File.Exists(configPath))
				return Fail(ConfigurationError, "Configuration Error", $"Configuration file not found: {configPath}");

			string configDirectory = Path.GetDirectoryName(configPath)!;
			await using var provider = BuildServices(configPath, configDirectory);
			var mergeService = provider.GetRequiredService<IKoalesceMergeService>();

			var result = verbose
				? await mergeService.MergeSpecificationsAsync(outputPath)
				: await KoalesceConsoleUI.ShowProgressAsync(
					"Merging OpenAPI specifications...", () => mergeService.MergeSpecificationsAsync(outputPath));

			var report = WithRelativePaths(result.Report!, configDirectory);
			KoalesceConsoleUI.PrintSources(report.Sources);
			KoalesceConsoleUI.PrintSummary(report);
			KoalesceConsoleUI.PrintConversionLosses(report.Sources);

			await OutputWriter.WriteAsync(outputPath, result.SerializedDocument);
			KoalesceConsoleUI.PrintSuccess("Koalesced specification", outputPath);

			if (!string.IsNullOrWhiteSpace(reportPath))
			{
				reportPath = Path.GetFullPath(reportPath);
				await OutputWriter.WriteReportAsync(reportPath, report);
				KoalesceConsoleUI.PrintSuccess("Merge report", reportPath);
			}

			KoalesceConsoleUI.PrintBlankLine();
			return 0;
		}
		catch (OptionsValidationException ex)
		{
			return Fail(ConfigurationError, "Configuration Error", string.Join(Environment.NewLine, ex.Failures));
		}
		catch (Exception ex) when (ex is KoalesceConfigurationNotFoundException or KoalesceIdenticalPathFoundException or KoalesceMajorVersionDowngradeException)
		{
			return Fail(ConfigurationError, "Configuration Error", ex.Message);
		}
		catch (InvalidDataException ex)
		{
			// The parser error tells the line of the invalid JSON.
			return Fail(ConfigurationError, "Configuration Error", $"{ex.Message} {ex.GetBaseException().Message}");
		}
		catch (KoalescePathCouldNotBeLoadedException ex)
		{
			return Fail(SourceError, "Source Error", ex.Message);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return Fail(FileError, "File Error", ex.Message);
		}
		catch (Exception ex)
		{
			return Fail(UnexpectedError, "Unexpected Error", ex.Message);
		}
	}

	/// <summary>
	/// Registers Koalesce with the settings of the configuration file.
	/// </summary>
	private ServiceProvider BuildServices(string configPath, string configDirectory)
	{
		var configuration = new ConfigurationBuilder()
			.AddJsonFile(configPath, optional: false)
			.AddEnvironmentVariables()
			.Build();

		var services = new ServiceCollection();

		services.AddLogging(builder =>
		{
			builder.SetMinimumLevel(verbose ? LogLevel.Information : LogLevel.None);

			if (verbose)
				builder.AddConsole();
		});

		services.AddKoalesce(
			configuration,
			options => ResolveFilePaths(options, configDirectory),
			insecure ? ConfigureInsecureHttpClient : null);

		return services.BuildServiceProvider();
	}

	/// <summary>
	/// Makes the file paths of the sources relative to the folder of the configuration file.
	/// </summary>
	private static void ResolveFilePaths(KoalesceOptions options, string configDirectory)
	{
		foreach (var source in options.Sources ?? [])
		{
			if (source.FilePath is not null)
				source.FilePath = Path.GetFullPath(source.FilePath, configDirectory);
		}
	}

	/// <summary>
	/// Shows the file paths of the report relative to the configuration file.
	/// </summary>
	private static MergeReport WithRelativePaths(MergeReport report, string configDirectory) => report with
	{
		Sources = report.Sources
			.ConvertAll(source => Path.IsPathFullyQualified(source.Path)
				? source with { Path = Path.GetRelativePath(configDirectory, source.Path) }
				: source)
	};

	/// <summary>
	/// Skips the validation of SSL certificates.
	/// </summary>
	private static void ConfigureInsecureHttpClient(IHttpClientBuilder builder) =>
		builder.ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
		{
			ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator
		});

	private static int Fail(int exitCode, string category, string message)
	{
		KoalesceConsoleUI.PrintError(category, message);
		return exitCode;
	}
}
