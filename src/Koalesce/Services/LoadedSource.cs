namespace Koalesce.Services;

/// <summary>
/// An API source together with its loaded specification.
/// </summary>
internal sealed class LoadedSource(ApiSource options, JsonObject specification, string openApiVersion, List<string> conversionLosses)
{
	public ApiSource Options { get; } = options;
	public JsonObject Specification { get; } = specification;

	/// <summary>
	/// The OpenAPI version that the source was written in.
	/// </summary>
	public string OpenApiVersion { get; } = openApiVersion;

	/// <summary>
	/// The features of the source that the version of the merged document cannot describe.
	/// </summary>
	public List<string> ConversionLosses { get; } = conversionLosses;

	public string ApiName { get; } = (string?)specification[OpenApiConstants.Info]?[OpenApiConstants.Title] ?? KoalesceConstants.UnknownApi;
	public string ApiVersion { get; } = (string?)specification[OpenApiConstants.Info]?[OpenApiConstants.Version] ?? KoalesceConstants.DefaultVersion;

	/// <summary>
	/// Indicates whether the source has a virtual prefix.
	/// </summary>
	public bool HasVirtualPrefix => !string.IsNullOrWhiteSpace(Options.VirtualPrefix);

	/// <summary>
	/// Server of a source that declares none, which is its host or the one of the merged document.
	/// </summary>
	public string DefaultServerUrl =>
		string.IsNullOrWhiteSpace(Options.Url) ? "/" : new Uri(Options.Url).GetLeftPart(UriPartial.Authority);

	/// <summary>
	/// Base path that was moved from the servers to the paths of the source.
	/// </summary>
	public string MovedBasePath { get; set; } = "";

	/// <summary>
	/// Returns a path as written in the merged document.
	/// </summary>
	public string GetMergedPath(string path) =>
		MovedBasePath + (HasVirtualPrefix ? $"/{Options.VirtualPrefix!.Trim('/')}{path}" : path);

	/// <summary>
	/// Prefix used to rename conflicting components of this source.
	/// </summary>
	public string NamePrefix => (HasVirtualPrefix ? Options.VirtualPrefix! : ApiName).CleanName().ToPascalCase();

	/// <summary>
	/// Component sections, such as "schemas" and "parameters".
	/// </summary>
	public IEnumerable<KeyValuePair<string, JsonObject>> Components =>
		from section in Specification[OpenApiConstants.Components] as JsonObject ?? []
		where section.Value is JsonObject && !section.Key.StartsWith(OpenApiConstants.ExtensionFieldNamePrefix)
		select KeyValuePair.Create(section.Key, section.Value.AsObject());

	/// <summary>
	/// Parses the specification into an OpenAPI document.
	/// </summary>
	public OpenApiDocument ToDocument() =>
		Specification.ReadDocument().Document!;
}
