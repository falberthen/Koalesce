namespace Koalesce.Extensions;

/// <summary>
/// Extension methods for OpenAPI documents.
/// </summary>
internal static class OpenApiDocumentExtensions
{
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
