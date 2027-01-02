namespace Koalesce.Extensions;

/// <summary>
/// Extension methods for OpenAPI documents.
/// </summary>
internal static partial class OpenApiDocumentExtensions
{
	/// <summary>
	/// Indicates whether a version can be read and written. The last number never changes the features.
	/// </summary>
	public static bool IsSupportedOpenApiVersion(this string version) => SupportedVersionRegex().IsMatch(version);

	[GeneratedRegex(@"^(2\.0|3\.[0-2](\.\d+)?)$")]
	private static partial Regex SupportedVersionRegex();

	/// <summary>
	/// Converts a version such as "3.1" or "3.1.0" to the format of the library.
	/// </summary>
	public static OpenApiSpecVersion ToSpecVersion(this string version)
	{
		var parsed = System.Version.Parse(version);
		return Enum.Parse<OpenApiSpecVersion>($"OpenApi{parsed.Major}_{parsed.Minor}");
	}

	/// <summary>
	/// Writes a field that the library does not know, or that the output version does not have.
	/// </summary>
	public static void SetField(this IOpenApiExtensible element, string name, JsonNode value)
	{
		element.Extensions ??= new Dictionary<string, IOpenApiExtension>();
		element.Extensions[name] = new JsonNodeExtension(value);
	}

	/// <summary>
	/// Returns the operations of all paths and webhooks. An operation that several of them share is returned once.
	/// </summary>
	public static IEnumerable<OpenApiOperation> GetOperations(this OpenApiDocument document) =>
		document.GetPathItems().SelectMany(GetOperations).Distinct();

	/// <summary>
	/// Returns the operations of a path or webhook, which can have none.
	/// </summary>
	public static IEnumerable<OpenApiOperation> GetOperations(this IOpenApiPathItem pathItem) =>
		pathItem.Operations?.Values ?? Enumerable.Empty<OpenApiOperation>();

	/// <summary>
	/// Returns all paths and webhooks.
	/// </summary>
	public static IEnumerable<IOpenApiPathItem> GetPathItems(this OpenApiDocument document) =>
		document.Paths.Values.Concat(document.Webhooks?.Values ?? []);
}
