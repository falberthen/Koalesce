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

		string serialized = isYaml
			? await document.SerializeAsYamlAsync(_version)
			: await document.SerializeAsJsonAsync(_version);

		// The library always writes its own patch version.
		return PatchVersionRegex().Replace(serialized, $"${{key}}{_options.OpenApiVersion}", count: 1);
	}

	/// <summary>
	/// Matches the version number of a JSON or YAML document.
	/// </summary>
	[GeneratedRegex("""(?<key>^\s*"?openapi"?:\s*['"]?)[\d.]+""", RegexOptions.Multiline)]
	private static partial Regex PatchVersionRegex();
}
