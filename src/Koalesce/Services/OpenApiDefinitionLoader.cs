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

	private const string SwaggerVersion = "2.0";

	// The library shares the OAuth flow of Swagger 2.0 documents between all the threads that read them.
	private static readonly SemaphoreSlim _swaggerLock = new(1, 1);

	// A text can be as long as the whole document, which has its own limit.
	private static readonly OpenApiYamlReaderSettings _yamlSettings = new()
	{
		MaxScalarLength = OpenApiYamlReaderSettings.DefaultMaxInputByteCount
	};

	private readonly IHttpClientFactory _httpClientFactory;
	private readonly ILogger<OpenApiDefinitionLoader> _logger;
	private readonly bool _failOnLoadError;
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
		_failOnLoadError = options.Value.FailOnServiceLoadError;

		_readerSettings.Readers[OpenApiConstants.Yaml] = _yamlReader;
		_readerSettings.Readers[OpenApiConstants.Yml] = _yamlReader;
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

			var address = new Uri(isFile ? Path.GetFullPath(location, AppContext.BaseDirectory) : location);
			string content = await ReadTextAsync(address, CoreConstants.KoalesceClient);
			var document = await ParseAsync(content, location, address);
			SchemaPreservation.KeepUnrecognizedKeywords(document);
			string normalized = await OpenApiDocumentSerializer.SerializeAsJsonAsync(document, OpenApiSpecVersion.OpenApi3_2);
			var specification = JsonNode.Parse(normalized)!.AsObject();
			LegacySyntaxPreservation.Restore(specification);

			if (!isFile)
				ResolveServerUrls(specification, address);

			return (new LoadedSource(source, specification), null);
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
	/// Parses a specification. Only the Swagger 2.0 ones wait for each other.
	/// </summary>
	private async Task<OpenApiDocument> ParseAsync(string content, string location, Uri address)
	{
		string version = GetVersion(content);

		bool isSwagger = version == SwaggerVersion;
		if (!isSwagger)
			return await ParseContentAsync(content, location, address);

		await _swaggerLock.WaitAsync();
		try
		{
			return await ParseContentAsync(content, location, address);
		}
		finally
		{
			_swaggerLock.Release();
		}
	}

	/// <summary>
	/// Returns the OpenAPI version of a specification, or fails when it is not supported.
	/// </summary>
	private static string GetVersion(string content)
	{
		var version = VersionRegex().Match(content).Groups["version"];
		if (!version.Success)
			throw new InvalidDataException("Unknown OpenAPI version");

		if (!KoalesceConstants.SupportedOpenApiVersions.Contains(version.Value))
			throw new InvalidDataException($"Unsupported version: {version.Value}");

		return version.Value;
	}

	/// <summary>
	/// Reads a specification and preserves the values that the library would discard.
	/// </summary>
	private async Task<OpenApiDocument> ParseContentAsync(string content, string location, Uri address)
	{
		(var result, content) = await ReadWithAdjustmentsAsync(content, location, location.GetFormatFromLocation());

		// Without a document, the content is over the limits of the library.
		bool hasOtherFiles = result.Document is not null && ExternalReferences.MayExist(content);
		if (hasOtherFiles)
		{
			content = await CopyOtherFilesAsync(content, location, address);
			(result, content) = await ReadWithAdjustmentsAsync(content, location, OpenApiConstants.Json);
		}

		bool hasOperations = result.Document is { Paths.Count: > 0 } or { Webhooks.Count: > 0 };
		if (!hasOperations || result.Diagnostic is not { } diagnostic)
		{
			string? error = result.Diagnostic?.Errors.FirstOrDefault()?.Message;
			throw new InvalidDataException($"No paths found. {error}".TrimEnd());
		}

		foreach (var error in diagnostic.Errors)
			_logger.LogWarning("OpenAPI parsing warning at {Location}: {Message}", location, error.Message);

		// The first read has already enforced the size and nesting limits of the library.
		bool isYaml = diagnostic.Format == OpenApiConstants.Yaml;
		bool hasEmptyValues = false;
		var specification = isYaml ? ReadYaml(content, out hasEmptyValues) : JsonNode.Parse(content);
		bool hasPreservedValues = SchemaPreservation.Preserve(specification, diagnostic.SpecificationVersion);

		bool isSwagger = diagnostic.SpecificationVersion == OpenApiSpecVersion.OpenApi2_0;
		bool hasPreservedSwagger = isSwagger && LegacySyntaxPreservation.PreserveSwagger(specification!.AsObject(), address.IsFile ? null : address);
		bool hasBooleanSchemas = BooleanSchemas.Replace(specification);
		bool hasNestedReferences = NestedReferences.Replace(specification!);

		bool hasChanged = hasEmptyValues || hasPreservedValues || hasPreservedSwagger || hasBooleanSchemas || hasNestedReferences;
		return hasChanged
			? OpenApiDocument.Parse(specification!.ToJsonString(), OpenApiConstants.Json).Document!
			: result.Document!;
	}

	/// <summary>
	/// Reads a specification, and changes the syntax that makes the library reject the whole document.
	/// </summary>
	/// <returns>The result and the content that was read.</returns>
	private async Task<(ReadResult Result, string Content)> ReadWithAdjustmentsAsync(string content, string location, string? format)
	{
		try
		{
			return (await ReadAsync(content, format), content);
		}
		catch (FormatException)
		{
			// A limit has the syntax of another version.
			content = LegacySyntaxPreservation.PreserveNumericLimits(content);
		}
		catch (NotSupportedException)
		{
			_logger.LogWarning("{Location} has a 'collectionFormat' without an equivalent in OpenAPI 3. It is kept as 'x-collectionFormat'.", location);
			content = LegacySyntaxPreservation.PreserveListFormats(content);
		}
		catch (NullReferenceException)
		{
			// A schema is only true or false.
			content = ReplaceBooleanSchemas(content);
		}

		return (await ReadAsync(content, format), content);
	}

	/// <summary>
	/// Copies to a specification the parts of other files that it references, and writes it as JSON.
	/// </summary>
	private async Task<string> CopyOtherFilesAsync(string content, string location, Uri address)
	{
		var specification = ReadNode(content).AsObject();
		var unresolved = await ExternalReferences.ResolveAsync(specification, address, ReadOtherFileAsync);

		if (unresolved.Count > 0)
		{
			_logger.LogWarning(
				"{Location} has {Count} references to files that could not be read or are in another address or folder, such as '{Reference}'.",
				location, unresolved.Count, unresolved[0]);
		}

		return specification.ToJsonString();
	}

	/// <summary>
	/// Reads another file of a source.
	/// </summary>
	private async Task<JsonNode> ReadOtherFileAsync(Uri file)
	{
		string content = await ReadTextAsync(file, FilesClient);
		if (!IsJson(content))
			CheckYamlLimits(content);

		return ReadNode(content);
	}

	/// <summary>
	/// Fails when a YAML text is over the size and nesting limits of the library.
	/// </summary>
	private void CheckYamlLimits(string content)
	{
		using var stream = new MemoryStream(Encoding.UTF8.GetBytes(content));

		_yamlReader.ReadFragment<JsonNodeExtension>(stream, OpenApiSpecVersion.OpenApi3_2, new OpenApiDocument(), out var diagnostic, _readerSettings);
		if (diagnostic.Errors.FirstOrDefault() is { } error)
			throw new InvalidDataException(error.Message);
	}

	/// <summary>
	/// Replaces the schemas that are only true or false, and writes the specification as JSON.
	/// </summary>
	private static string ReplaceBooleanSchemas(string content)
	{
		var specification = ReadNode(content);

		BooleanSchemas.Replace(specification);
		return specification.ToJsonString();
	}

	/// <summary>
	/// Converts a JSON or YAML text to a node.
	/// </summary>
	private static JsonNode ReadNode(string content) =>
		IsJson(content) ? JsonNode.Parse(content)! : ReadYaml(content, out _);

	private static bool IsJson(string content) => content.TrimStart().StartsWith('{');

	/// <summary>
	/// Reads a specification with the library.
	/// </summary>
	private async Task<ReadResult> ReadAsync(string content, string? format)
	{
		using var stream = new MemoryStream(Encoding.UTF8.GetBytes(content));
		return await OpenApiDocument.LoadAsync(stream, format, _readerSettings);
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

	/// <summary>
	/// Converts a YAML document to JSON.
	/// </summary>
	/// <param name="content">The YAML document.</param>
	/// <param name="hasEmptyValues">True when the document has empty values, which mean null in YAML.</param>
	private static JsonNode ReadYaml(string content, out bool hasEmptyValues)
	{
		var yaml = new YamlStream();
		yaml.Load(new StringReader(content));
		hasEmptyValues = FillEmptyValues(yaml.Documents[0].RootNode, isLiteral: false);
		return yaml.Documents[0].ToJsonNode();
	}

	/// <summary>
	/// Writes null in the empty values of examples, enums and other user data, which the library reads as text.
	/// </summary>
	/// <returns>True when at least one value was empty.</returns>
	private static bool FillEmptyValues(YamlNode node, bool isLiteral)
	{
		if (node is YamlScalarNode scalar)
			return isLiteral && FillEmptyValue(scalar);

		bool hasEmptyValues = false;

		if (node is YamlSequenceNode list)
		{
			foreach (var item in list.Children)
				hasEmptyValues |= FillEmptyValues(item, isLiteral);
		}
		else if (node is YamlMappingNode map)
		{
			foreach (var (key, value) in map.Children)
				hasEmptyValues |= FillEmptyValues(value, isLiteral || IsLiteral(key, value));
		}

		return hasEmptyValues;
	}

	/// <summary>
	/// Writes null in a value that is empty and has no quotes.
	/// </summary>
	private static bool FillEmptyValue(YamlScalarNode scalar)
	{
		bool isEmpty = scalar is { Style: ScalarStyle.Plain, Value: "" };
		if (isEmpty)
			scalar.Value = OpenApiConstants.Null;

		return isEmpty;
	}

	/// <summary>
	/// Indicates whether a YAML field holds user data.
	/// </summary>
	private static bool IsLiteral(YamlNode key, YamlNode value) =>
		key is YamlScalarNode { Value: { } name } && SpecificationWalker.IsLiteral(name, value is YamlSequenceNode);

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
