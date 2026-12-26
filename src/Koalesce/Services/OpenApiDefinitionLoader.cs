namespace Koalesce.Services;

/// <summary>
/// Loads OpenAPI specifications from URLs or local files.
/// </summary>
internal partial class OpenApiDefinitionLoader
{
	private readonly IHttpClientFactory _httpClientFactory;
	private readonly ILogger<OpenApiDefinitionLoader> _logger;
	private readonly bool _failOnLoadError;
	private readonly OpenApiReaderSettings _readerSettings = new();

	/// <summary>
	/// Initializes the loader with support for JSON and YAML.
	/// </summary>
	public OpenApiDefinitionLoader(
		IHttpClientFactory httpClientFactory,
		ILogger<OpenApiDefinitionLoader> logger,
		IOptions<KoalesceOptions> options)
	{
		_httpClientFactory = httpClientFactory;
		_logger = logger;
		_failOnLoadError = options.Value.FailOnServiceLoadError;
		_readerSettings.AddYamlReader();
	}

	/// <summary>
	/// Loads a source and normalizes it to OpenAPI 3.2 JSON.
	/// </summary>
	/// <returns>The loaded source, or an error message when it could not be loaded.</returns>
	public async Task<(LoadedSource? Source, string? ErrorMessage)> LoadAsync(ApiSource source)
	{
		bool isFile = !string.IsNullOrWhiteSpace(source.FilePath);
		string location = isFile ? source.FilePath! : source.Url!;

		try
		{
			_logger.LogInformation("Loading OpenAPI spec from: {Location}", location);

			string content = isFile
				? await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, location))
				: await FetchAsync(location);

			var document = await ParseAsync(content, location);
			string normalized = await document.SerializeAsJsonAsync(OpenApiSpecVersion.OpenApi3_2);
			return (new LoadedSource(source, JsonNode.Parse(normalized)!.AsObject()), null);
		}
		catch (Exception ex) when (_failOnLoadError)
		{
			_logger.LogError(ex, "Failed to load required API source from {Location}.", location);
			throw new KoalescePathCouldNotBeLoadedException(location, GetErrorMessage(ex), ex);
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Failed to load OpenAPI from {Location}. Skipping source.", location);
			return (null, GetErrorMessage(ex));
		}
	}

	/// <summary>
	/// Downloads a specification and fails when the response is not successful.
	/// </summary>
	private async Task<string> FetchAsync(string url)
	{
		var httpClient = _httpClientFactory.CreateClient(CoreConstants.KoalesceClient);
		using var response = await httpClient.GetAsync(url);

		if (!response.IsSuccessStatusCode)
			throw new InvalidDataException($"HTTP {(int)response.StatusCode} {response.StatusCode}");

		return await response.Content.ReadAsStringAsync();
	}

	/// <summary>
	/// Validates the version of a specification and parses it.
	/// </summary>
	private async Task<OpenApiDocument> ParseAsync(string content, string location)
	{
		var version = VersionRegex().Match(content).Groups["version"];
		if (!version.Success)
			throw new InvalidDataException("Unknown OpenAPI version");

		if (!KoalesceConstants.SupportedOpenApiVersions.Contains(version.Value))
			throw new InvalidDataException($"Unsupported version: {version.Value}");

		using var stream = new MemoryStream(Encoding.UTF8.GetBytes(content));
		var result = await OpenApiDocument.LoadAsync(stream, location.GetFormatFromLocation(), _readerSettings);

		if (result.Document?.Paths is not { Count: > 0 })
			throw new InvalidDataException("No paths found");

		foreach (var error in result.Diagnostic?.Errors ?? [])
			_logger.LogWarning("OpenAPI parsing warning at {Location}: {Message}", location, error.Message);

		// The first read has already enforced the size and nesting limits of the library.
		var specification = result.Diagnostic?.Format == OpenApiConstants.Yaml ? ReadYaml(content) : JsonNode.Parse(content);

		return SchemaPreservation.Mark(specification)
			? OpenApiDocument.Parse(specification!.ToJsonString(), OpenApiConstants.Json).Document!
			: result.Document;
	}

	/// <summary>
	/// Converts a YAML document to JSON.
	/// </summary>
	private static JsonNode ReadYaml(string content)
	{
		var yaml = new YamlStream();
		yaml.Load(new StringReader(content));
		return yaml.Documents[0].ToJsonNode();
	}

	// Other exceptions may expose internal details, and this message is shown in the report.
	/// <summary>
	/// Returns the error message that is safe to show in the report.
	/// </summary>
	private static string GetErrorMessage(Exception ex) => ex switch
	{
		InvalidDataException => ex.Message,
		FileNotFoundException or DirectoryNotFoundException => "File not found",
		HttpRequestException { HttpRequestError: HttpRequestError.SecureConnectionError } => "SSL connection failed",
		HttpRequestException => "Connection failed",
		TaskCanceledException => "Connection timed out",
		_ => "Failed to load or parse the OpenAPI document"
	};

	/// <summary>
	/// Matches the OpenAPI or Swagger version in JSON and YAML.
	/// </summary>
	[GeneratedRegex("""("(openapi|swagger)"\s*:\s*"|^(openapi|swagger):\s*['"]?)(?<version>[^'"\s]+)""", RegexOptions.Multiline)]
	private static partial Regex VersionRegex();
}
