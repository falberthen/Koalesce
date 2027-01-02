namespace Koalesce.Services;

/// <summary>
/// Loads OpenAPI specifications from URLs or local files.
/// </summary>
internal partial class OpenApiDefinitionLoader
{
	/// <summary>
	/// Name of the HTTP client that reads the other files of a source, without following redirects.
	/// </summary>
	public const string FilesClient = $"{CoreConstants.KoalesceClient}.Files";

	// The library shares the OAuth flow of OpenAPI 2.0 documents between all the threads that read them.
	private static readonly SemaphoreSlim _openApi2Lock = new(1, 1);

	// A text can be as long as the whole document, which has its own limit.
	private static readonly OpenApiYamlReaderSettings _yamlSettings = new()
	{
		MaxScalarLength = OpenApiYamlReaderSettings.DefaultMaxInputByteCount
	};

	private readonly IHttpClientFactory _httpClientFactory;
	private readonly ILogger<OpenApiDefinitionLoader> _logger;
	private readonly SourceCorrections _corrections;
	private readonly bool _failOnLoadError;
	private readonly OpenApiSpecVersion _outputVersion;
	private readonly OpenApiReaderSettings _readerSettings = new();
	private readonly OpenApiYamlReader _yamlReader = new(_yamlSettings);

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
		_corrections = new SourceCorrections(logger);
		_failOnLoadError = options.Value.FailOnSourceLoadError;
		_outputVersion = options.Value.SpecVersion;

		_readerSettings.Readers[OpenApiConstants.Yaml] = _yamlReader;
		_readerSettings.Readers[OpenApiConstants.Yml] = _yamlReader;
	}

	/// <summary>
	/// Loads a source and normalizes it to OpenAPI 3.2 JSON, with only what the output version can describe.
	/// </summary>
	/// <returns>The loaded source, or an error message when it could not be loaded.</returns>
	public async Task<(LoadedSource? Source, string? ErrorMessage)> LoadAsync(ApiSource source)
	{
		bool isFile = !string.IsNullOrWhiteSpace(source.FilePath);
		string location = isFile ? source.FilePath! : source.Url!;

		try
		{
			_logger.LogInformation("Loading OpenAPI spec from: {Location}", location);

			var address = new Uri(isFile ? Path.GetFullPath(location, AppContext.BaseDirectory) : location);
			string content = await ReadTextAsync(address, CoreConstants.KoalesceClient);
			string version = GetVersion(content);
			bool isOpenApi2 = version == KoalesceConstants.OpenApi2Version;

			var adjusted = await ReadSpecificationAsync(content, location, address, version);
			var document = await ParseAsync(adjusted, location, isOpenApi2);
			SchemaPreservation.KeepUnrecognizedKeywords(document);
			string normalized = await OpenApiDocumentSerializer.SerializeAsJsonAsync(document, OpenApiSpecVersion.OpenApi3_2);
			var specification = normalized.ParseDeepJson().AsObject();
			_corrections.ApplyAfterReading(specification, location, isOpenApi2, _outputVersion);

			if (!isFile)
				ResolveServerUrls(specification, address);

			var losses = ConversionLosses.Find(specification, source.ExcludePaths, _outputVersion);
			OlderVersionOutput.Adapt(specification, _outputVersion);

			return (new LoadedSource(source, specification, version, losses), null);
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
	/// Reads a text that always ends with a line break.
	/// </summary>
	private async Task<string> ReadTextAsync(Uri address, string client)
	{
		string content = await ReadContentAsync(address, client);

		// The YAML reader adds a null character to a text block that ends without a line break.
		return content.EndsWith('\n') ? content : content + '\n';
	}

	/// <summary>
	/// Reads a local file or a URL, and fails when the response is not successful.
	/// </summary>
	private async Task<string> ReadContentAsync(Uri address, string client)
	{
		if (address.IsFile)
			return await File.ReadAllTextAsync(address.LocalPath);

		var httpClient = _httpClientFactory.CreateClient(client);
		using var response = await httpClient.GetAsync(address);

		if (!response.IsSuccessStatusCode)
			throw new InvalidDataException($"HTTP {(int)response.StatusCode} {response.StatusCode}");

		return await response.Content.ReadAsStringAsync();
	}

	/// <summary>
	/// Returns the OpenAPI version of a specification, or fails when it is not supported.
	/// </summary>
	private static string GetVersion(string content)
	{
		var version = VersionRegex().Match(content).Groups["version"];
		if (!version.Success)
			throw new InvalidDataException("Unknown OpenAPI version");

		if (!version.Value.IsSupportedOpenApiVersion())
			throw new InvalidDataException($"Unsupported version: {version.Value}");

		return version.Value;
	}

	/// <summary>
	/// Reads a specification and adjusts the parts that the library discards or rejects.
	/// </summary>
	private async Task<JsonObject> ReadSpecificationAsync(string content, string location, Uri address, string version)
	{
		var specification = ReadNode(content).AsObject();

		var unresolved = await new ExternalReferences(specification, address, ReadOtherFileAsync).ResolveAsync();
		if (unresolved.Count > 0)
		{
			_logger.LogWarning(
				"{Location} has {Count} references to files that could not be read or are in another address or folder, such as '{Reference}'.",
				location, unresolved.Count, unresolved[0]);
		}

		_corrections.ApplyBeforeReading(specification, location, address, version);
		return specification;
	}

	/// <summary>
	/// Converts a specification to a document of the library.
	/// </summary>
	private async Task<OpenApiDocument> ParseAsync(JsonObject specification, string location, bool isOpenApi2)
	{
		// The library cannot read two OpenAPI 2.0 sources at the same time.
		if (isOpenApi2)
			await _openApi2Lock.WaitAsync();

		try
		{
			var result = specification.ReadDocument();

			bool hasOperations = result.Document is { Paths.Count: > 0 } or { Webhooks.Count: > 0 };
			if (!hasOperations)
				throw new InvalidDataException($"No paths found. {result.Diagnostic?.Errors.FirstOrDefault()?.Message}".TrimEnd());

			foreach (var error in result.Diagnostic?.Errors ?? [])
				_logger.LogWarning("OpenAPI parsing warning at {Location}: {Message}", location, error.Message);

			return result.Document!;
		}
		finally
		{
			if (isOpenApi2)
				_openApi2Lock.Release();
		}
	}

	private async Task<JsonNode> ReadOtherFileAsync(Uri file) => ReadNode(await ReadTextAsync(file, FilesClient));

	/// <summary>
	/// Converts a JSON or YAML text to a node.
	/// </summary>
	private JsonNode ReadNode(string content)
	{
		bool isJson = content.TrimStart().StartsWith('{');
		if (isJson)
			return content.ParseDeepJson();

		// The library limits the size and the nesting of a YAML text.
		using var stream = new MemoryStream(Encoding.UTF8.GetBytes(content));
		_yamlReader.ReadFragment<JsonNodeExtension>(stream, OpenApiSpecVersion.OpenApi3_2, new OpenApiDocument(), out var diagnostic, _readerSettings);
		if (diagnostic.Errors.FirstOrDefault() is { } error)
		{
			// The YAML reader rejects a tab in a line without text.
			string contentWithoutTabs = BlankLineWithTabRegex().Replace(content, "");
			if (contentWithoutTabs != content)
				return ReadNode(contentWithoutTabs);

			throw new InvalidDataException($"No paths found. {error.Message}");
		}

		var yaml = new YamlStream();
		yaml.Load(new StringReader(content));
		FillEmptyValues(yaml.Documents[0].RootNode, isLiteral: false);
		return yaml.Documents[0].ToJsonNode();
	}

	/// <summary>
	/// Writes null in the empty values of examples, enums and other user data, which the library reads as text.
	/// </summary>
	private static void FillEmptyValues(YamlNode node, bool isLiteral)
	{
		if (isLiteral && node is YamlScalarNode { Style: ScalarStyle.Plain, Value: "" } empty)
			empty.Value = OpenApiConstants.Null;

		foreach (var item in (node as YamlSequenceNode)?.Children ?? [])
			FillEmptyValues(item, isLiteral);

		foreach (var (key, value) in (node as YamlMappingNode)?.Children.ToList() ?? [])
			FillEmptyValues(value, isLiteral || SpecificationWalker.IsLiteral($"{key}", value is YamlSequenceNode));
	}

	/// <summary>
	/// Completes the relative server URLs, which start at the address of the specification.
	/// </summary>
	private static void ResolveServerUrls(JsonObject specification, Uri address)
	{
		SpecificationWalker.Visit(specification, (obj, _) =>
		{
			if (obj[OpenApiConstants.Servers] is not JsonArray servers)
				return;

			foreach (var server in servers.OfType<JsonObject>())
				server[OpenApiConstants.Url] = ResolveUrl((string?)server[OpenApiConstants.Url] ?? "", address);
		});
	}

	/// <summary>
	/// Completes a relative URL and keeps its variables, such as "{version}".
	/// </summary>
	private static string ResolveUrl(string url, Uri address)
	{
		bool isAbsolute = url.Contains("://");
		bool startsWithVariable = url.StartsWith('{');
		if (isAbsolute || startsWithVariable)
			return url;

		string resolved = new Uri(address, url).AbsoluteUri;
		return resolved.Replace("%7B", "{").Replace("%7D", "}").TrimEnd('/');
	}

	// Other exceptions may expose internal details, and this message is shown in the report.
	/// <summary>
	/// Returns the error message that is safe to show in the report.
	/// </summary>
	private static string GetErrorMessage(Exception ex) => ex switch
	{
		JsonException or YamlException => $"No paths found. {ex.Message}",
		UriFormatException => $"Invalid URL. {ex.Message}",
		InvalidDataException or OpenApiException or FormatException => ex.Message,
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

	/// <summary>
	/// Matches a line that has only spaces and tabs.
	/// </summary>
	[GeneratedRegex(@"^ *\t[ \t]*(?=\r?$)", RegexOptions.Multiline)]
	private static partial Regex BlankLineWithTabRegex();
}
