namespace Koalesce.Services;

/// <summary>
/// Serializes OpenAPI documents to JSON or YAML in the configured version.
/// </summary>
internal partial class OpenApiDocumentSerializer
{
	private readonly KoalesceOptions _options;
	private readonly OpenApiSpecVersion _version;

	/// <summary>
	/// Initializes the serializer and validates the configured version.
	/// </summary>
	public OpenApiDocumentSerializer(IOptions<KoalesceOptions> options)
	{
		_options = options.Value;

		if (_options.OpenApiVersion is null || !KoalesceConstants.SupportedOpenApiVersions.Contains(_options.OpenApiVersion))
		{
			throw new NotSupportedException(string.Format(
				KoalesceConstants.UnsupportedOpenApiVersionError,
				_options.OpenApiVersion,
				string.Join(", ", KoalesceConstants.SupportedOpenApiVersions)));
		}

		_version = _options.OpenApiVersion[..3] switch
		{
			"2.0" => OpenApiSpecVersion.OpenApi2_0,
			"3.0" => OpenApiSpecVersion.OpenApi3_0,
			"3.1" => OpenApiSpecVersion.OpenApi3_1,
			_ => OpenApiSpecVersion.OpenApi3_2
		};
	}

	/// <summary>
	/// Serializes the document in the format given by the extension of the path.
	/// </summary>
	/// <param name="document">The document to serialize.</param>
	/// <param name="outputPath">Path that defines the format. Defaults to MergedEndpoint.</param>
	public async Task<string> SerializeAsync(OpenApiDocument document, string? outputPath = null)
	{
		bool isYaml = (outputPath ?? _options.MergedEndpoint)?.GetFormatFromLocation() == OpenApiConstants.Yaml;

		SchemaPreservation.Restore(document, _version);

		bool isBeforeVersion31 = _version < OpenApiSpecVersion.OpenApi3_1;
		if (isBeforeVersion31)
			PathItemOutput.Prepare(document);

		if (_version == OpenApiSpecVersion.OpenApi2_0)
			SwaggerOutput.Prepare(document);

		string serialized = isYaml
			? SerializeAsYaml(document)
			: await SerializeAsJsonAsync(document, _version);

		// The library adds a slash to the expressions that mean the whole body.
		serialized = WholeBodyRegex().Replace(serialized, "");

		// The library always writes its own patch version.
		return PatchVersionRegex().Replace(serialized, $"${{key}}{_options.OpenApiVersion}", count: 1);
	}

	/// <summary>
	/// Serializes a document as JSON, with the control characters that the library does not escape.
	/// </summary>
	public static async Task<string> SerializeAsJsonAsync(OpenApiDocument document, OpenApiSpecVersion version)
	{
		string json = await document.SerializeAsJsonAsync(version);
		return ControlCharacterRegex().Replace(json, match => $"\\u{(int)match.Value[0]:x4}");
	}

	/// <summary>
	/// Serializes the document as YAML.
	/// </summary>
	private string SerializeAsYaml(OpenApiDocument document)
	{
		using var text = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
		document.SerializeAs(_version, new UnambiguousYamlWriter(text));
		return text.ToString();
	}

	/// <summary>
	/// Matches the control characters that are not line breaks or tabs.
	/// </summary>
	[GeneratedRegex(@"[\x00-\x08\x0B\x0C\x0E-\x1F]")]
	private static partial Regex ControlCharacterRegex();

	/// <summary>
	/// Matches the slash at the end of an expression such as "$response.body#/".
	/// </summary>
	[GeneratedRegex("""(?<=\$(request|response)\.body#)/(?=["'}\r\n])""")]
	private static partial Regex WholeBodyRegex();

	/// <summary>
	/// Matches the version number of a JSON or YAML document.
	/// </summary>
	[GeneratedRegex("""(?<key>^\s*"?openapi"?:\s*['"]?)[\d.]+""", RegexOptions.Multiline)]
	private static partial Regex PatchVersionRegex();
}
