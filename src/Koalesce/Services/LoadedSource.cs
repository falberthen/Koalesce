namespace Koalesce.Services;

/// <summary>
/// An API source together with its loaded specification.
/// </summary>
internal sealed class LoadedSource(ApiSource options, JsonObject specification)
{
	public ApiSource Options { get; } = options;
	public JsonObject Specification { get; } = specification;

	public string ApiName { get; } = (string?)specification[OpenApiConstants.Info]?[OpenApiConstants.Title] ?? KoalesceConstants.UnknownApi;
	public string ApiVersion { get; } = (string?)specification[OpenApiConstants.Info]?[OpenApiConstants.Version] ?? KoalesceConstants.DefaultVersion;

	/// <summary>
	/// Indicates whether the source has a virtual prefix.
	/// </summary>
	public bool HasVirtualPrefix => !string.IsNullOrWhiteSpace(Options.VirtualPrefix);

	/// <summary>
	/// Returns a path as written in the merged document.
	/// </summary>
	public string GetMergedPath(string path) =>
		HasVirtualPrefix ? $"/{Options.VirtualPrefix!.Trim('/')}{path}" : path;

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
		OpenApiDocument.Parse(Specification.ToJsonString(), OpenApiConstants.Json).Document!;
}
