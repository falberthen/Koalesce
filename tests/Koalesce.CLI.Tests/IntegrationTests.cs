namespace Koalesce.CLI.Tests;

/// <summary>
/// Tests that require running APIs (integration tests with servers).
/// </summary>
[Collection("Koalesce.CLI Integration Tests")]
public class IntegrationTests : KoalesceIntegrationTestBase
{
	private static readonly string _outputFileName = $"apigateway-cli-output-{Guid.NewGuid()}.json";
	private static readonly string _outputPath = Path.Combine(Path.GetTempPath(), _outputFileName);
	private readonly string _configPath = Path.Combine(Path.GetTempPath(), $"koalesce-cli-config-{Guid.NewGuid()}.json");

	[Fact]
	public async Task KoalesceForOpenAPICLI_WhenRunWithValidConfig_ShouldMergeOpenAPIRoutes()
	{
		await File.WriteAllTextAsync(_configPath, ReadSettings(_appSettings));

		var koalescingApi = await StartWebApplicationAsync(_appSettings,
			builder => builder.Services
				.AddKoalesce(builder.Configuration));

		if (File.Exists(_outputPath))
			File.Delete(_outputPath);

		var result = await CliTestHelpers.RunKoalesceCliAsync(_configPath, _outputPath);

		await koalescingApi.StopAsync();
		File.Delete(_configPath);

		Assert.True(result.ExitCode == 0, $"CLI failed with exit code {result.ExitCode}.\nOutput:\n{result.Output}");
		Assert.True(File.Exists(_outputPath), "Output file was not created!");

		var content = await File.ReadAllTextAsync(_outputPath);
		Assert.Contains("openapi", content);
		Assert.Contains("/api/customers", content);
		Assert.Contains("/api/products", content);
	}

	[Fact]
	public async Task KoalesceForOpenAPICLI_WhenRunWithRelativePaths_ShouldMergeOpenAPIRoutes()
	{
		// Create a temp directory to serve as the working directory
		var tempDir = Path.Combine(Path.GetTempPath(), $"koalesce-cli-test-{Guid.NewGuid()}");
		Directory.CreateDirectory(tempDir);

		try
		{
			// Write the config file into the temp working directory
			var relativeConfigName = "config.json";
			await File.WriteAllTextAsync(Path.Combine(tempDir, relativeConfigName), ReadSettings(_appSettings));

			var relativeOutputName = "output.json";

			var koalescingApi = await StartWebApplicationAsync(_appSettings,
				builder => builder.Services
					.AddKoalesce(builder.Configuration));

			// Run CLI with relative paths and a specific working directory
			var result = await CliTestHelpers.RunKoalesceCliAsync(
				relativeConfigName, relativeOutputName, workingDirectory: tempDir);

			await koalescingApi.StopAsync();

			Assert.True(result.ExitCode == 0, $"CLI failed with exit code {result.ExitCode}.\nOutput:\n{result.Output}");

			var absoluteOutputPath = Path.Combine(tempDir, relativeOutputName);
			Assert.True(File.Exists(absoluteOutputPath), "Output file was not created at the expected location!");

			var content = await File.ReadAllTextAsync(absoluteOutputPath);
			Assert.Contains("openapi", content);
			Assert.Contains("/api/customers", content);
			Assert.Contains("/api/products", content);
		}
		finally
		{
			if (Directory.Exists(tempDir))
				Directory.Delete(tempDir, recursive: true);
		}
	}
}

/// <summary>
/// Standalone CLI tests that don't require running servers.
/// </summary>
public class CliStandaloneTests
{
	private static readonly string _outputPath = Path.Combine(Path.GetTempPath(), $"cli-test-{Guid.NewGuid()}.json");

	[Fact]
	public async Task KoalesceForOpenAPICLI_WhenMissingConfig_ShouldFailGracefully()
	{
		var missingConfigPath = Path.Combine(Path.GetTempPath(), $"nonexistent-{Guid.NewGuid()}.json");

		var result = await CliTestHelpers.RunKoalesceCliAsync(missingConfigPath, _outputPath);

		Assert.NotEqual(0, result.ExitCode);
		Assert.Contains("Configuration file not found", result.Output);
	}

	[Fact]
	public async Task KoalesceForOpenAPICLI_WhenFilePathIsRelative_ShouldLoadItFromTheConfigFolder()
	{
		var directory = Directory.CreateTempSubdirectory("koalesce-cli-");

		try
		{
			var configPath = Path.Combine(directory.FullName, "config.json");
			var outputPath = Path.Combine(directory.FullName, "output", "merged.json");
			var reportPath = Path.Combine(directory.FullName, "report", "report.htm");

			await File.WriteAllTextAsync(Path.Combine(directory.FullName, "orders.json"),
				"""{ "openapi": "3.0.1", "info": { "title": "Orders", "version": "v1" }, "paths": { "/api/orders": { "get": { "responses": { "200": { "description": "OK" } } } } } }""");
			await File.WriteAllTextAsync(configPath,
				"""{ "Koalesce": { "Sources": [ { "FilePath": "./orders.json" }, { "FilePath": "missing.json" } ] } }""");

			var result = await CliTestHelpers.RunKoalesceCliAsync(
				configPath, outputPath, Path.GetTempPath(), "--report", reportPath);

			Assert.True(result.ExitCode == 0, result.Output);
			Assert.Contains("File not found", result.Output);

			string document = await File.ReadAllTextAsync(outputPath);
			Assert.Contains("/api/orders", document);
			Assert.Contains("\"version\": \"v1\"", document);

			Assert.StartsWith("<!doctype html>", await File.ReadAllTextAsync(reportPath), StringComparison.OrdinalIgnoreCase);
		}
		finally
		{
			directory.Delete(recursive: true);
		}
	}

	[Theory]
	[InlineData("""{ "Koalesce": { "Sources": [""", 1, "Configuration Error")]
	[InlineData("""{ "Koalesce": { "Sources": [] } }""", 1, "At least one source")]
	[InlineData("""{ "Koalesce": { "Sources": [ { "FilePath": "missing.json" } ] } }""", 2, "missing.json: File not found")]
	public async Task KoalesceForOpenAPICLI_WhenMergeFails_ShouldReturnTheExitCodeOfTheError(
		string config, int expectedExitCode, string expectedMessage)
	{
		var configPath = Path.Combine(Path.GetTempPath(), $"koalesce-cli-config-{Guid.NewGuid()}.json");
		await File.WriteAllTextAsync(configPath, config);

		var result = await CliTestHelpers.RunKoalesceCliAsync(configPath, _outputPath);
		File.Delete(configPath);

		Assert.Equal(expectedExitCode, result.ExitCode);
		Assert.Contains(expectedMessage, result.Output);
	}

	[Theory]
	[InlineData(false, 1)]
	[InlineData(true, 0)]
	public async Task KoalesceForOpenAPICLI_WhenSourceHasNewerMajorVersion_ShouldConvertItOnlyWhenAllowed(
		bool allowDowngrade, int expectedExitCode)
	{
		var directory = Directory.CreateTempSubdirectory("koalesce-cli-");

		try
		{
			var configPath = Path.Combine(directory.FullName, "config.json");
			var outputPath = Path.Combine(directory.FullName, "merged.json");

			await File.WriteAllTextAsync(Path.Combine(directory.FullName, "orders.json"),
				"""{ "openapi": "3.0.1", "info": { "title": "Orders", "version": "v1" }, "paths": { "/api/orders": { "get": { "parameters": [ { "name": "session", "in": "cookie", "schema": { "type": "string" } } ], "responses": { "200": { "description": "OK" } } } } } }""");
			await File.WriteAllTextAsync(configPath,
				$$"""{ "Koalesce": { "OpenApiVersion": "2.0", "AllowMajorVersionDowngrade": {{(allowDowngrade ? "true" : "false")}}, "Sources": [ { "FilePath": "orders.json" } ] } }""");

			var result = await CliTestHelpers.RunKoalesceCliAsync(configPath, outputPath);

			Assert.Equal(expectedExitCode, result.ExitCode);
			Assert.Equal(allowDowngrade, File.Exists(outputPath));

			string expectedMessage = allowDowngrade
				? "Warning: orders.json changed or lost in OpenAPI 2.0: parameters in cookies"
				: "Orders (3.0.1)";
			Assert.Contains(expectedMessage, result.Output);

			if (allowDowngrade)
				Assert.Contains("\"swagger\": \"2.0\"", await File.ReadAllTextAsync(outputPath));
		}
		finally
		{
			directory.Delete(recursive: true);
		}
	}

	[Fact]
	public async Task KoalesceForOpenAPICLI_WhenOutputIsRedirected_ShouldNotStretchTheBanner()
	{
		const int maxBannerWidth = 90;

		var result = await CliTestHelpers.RunKoalesceCliAsync("missing.json", _outputPath);

		string title = result.Output.Split('\n').First(line => line.Contains("Koalesce CLI"));
		Assert.InRange(title.Length, 1, maxBannerWidth);
	}

	[Fact]
	public async Task KoalesceForOpenAPICLI_WhenRunWithVersionCommand_ShouldDisplayVersionAndExit()
	{
		var cliDllPath = CliTestHelpers.GetCliDllPath();

		var psi = new ProcessStartInfo
		{
			FileName = "dotnet",
			Arguments = $"\"{cliDllPath}\" --version",
			RedirectStandardOutput = true,
			RedirectStandardError = true,
			UseShellExecute = false,
			CreateNoWindow = true,
		};

		using var process = Process.Start(psi)!;

		string output = await process.StandardOutput.ReadToEndAsync();
		string error = await process.StandardError.ReadToEndAsync();

		await process.WaitForExitAsync();
		var combinedOutput = output + error;

		var expectedVersion = typeof(KoalesceCliApp).Assembly
			.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
			.InformationalVersion?
			.Split('+')[0];

		Assert.Contains(expectedVersion!, combinedOutput);
	}
}

/// <summary>
/// Shared helper methods for CLI tests.
/// </summary>
internal static class CliTestHelpers
{
	public static async Task<(int ExitCode, string Output)> RunKoalesceCliAsync(
		string configPath, string outputPath, string? workingDirectory = null, params string[] extraArguments)
	{
		var cliDllPath = GetCliDllPath();
		var psi = new ProcessStartInfo
		{
			FileName = "dotnet",
			ArgumentList =
			{
				cliDllPath,
				"--config", configPath,
				"--output", outputPath
			},
			RedirectStandardOutput = true,
			RedirectStandardError = true,
			UseShellExecute = false,
			CreateNoWindow = true,
		};

		foreach (var argument in extraArguments)
			psi.ArgumentList.Add(argument);

		if (workingDirectory != null)
			psi.WorkingDirectory = workingDirectory;

		psi.EnvironmentVariables["NO_COLOR"] = "true";
		psi.EnvironmentVariables["DOTNET_NOLOGO"] = "true";

		using var process = Process.Start(psi)!;
		var outputTask = process.StandardOutput.ReadToEndAsync();
		var errorTask = process.StandardError.ReadToEndAsync();

		await Task.WhenAll(outputTask, errorTask);
		await process.WaitForExitAsync();

		return (process.ExitCode, outputTask.Result + errorTask.Result);
	}

	public static string GetCliDllPath()
	{
		// Tests run from bin/{configuration}/{framework}.
		var framework = new DirectoryInfo(AppContext.BaseDirectory);
		var configuration = framework.Parent!;

		var path = Path.Combine(
			GetSolutionRoot(), "src", "Koalesce.CLI", "bin", configuration.Name, framework.Name, "Koalesce.CLI.dll");

		return File.Exists(path) ? path : throw new FileNotFoundException("Could not locate Koalesce.CLI.dll.", path);
	}

	private static string GetSolutionRoot()
	{
		var dir = new DirectoryInfo(AppContext.BaseDirectory);

		while (dir != null && !Directory.GetFiles(dir.FullName, "*.sln").Any())
		{
			dir = dir.Parent;
		}

		if (dir == null)
			throw new DirectoryNotFoundException("Could not locate the solution root (.sln file).");

		return dir.FullName;
	}
}