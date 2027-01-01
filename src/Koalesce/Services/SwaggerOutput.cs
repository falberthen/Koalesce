namespace Koalesce.Services;

/// <summary>
/// Prepares a document to be written as Swagger 2.0.
/// </summary>
internal static class SwaggerOutput
{
	private const string SchemeDelimiter = "://";

	/// <summary>
	/// Changes the servers, file uploads and lists that the library does not write in Swagger 2.0.
	/// </summary>
	public static void Prepare(OpenApiDocument document)
	{
		PrepareServers(document);

		foreach (var parameter in document.Components?.Parameters?.Values ?? [])
			KeepUniqueItems(parameter);

		foreach (var path in document.Paths.Values)
			PreparePath(path);
	}

	/// <summary>
	/// Keeps the absolute servers. A relative one becomes the base path of the document.
	/// </summary>
	private static void PrepareServers(OpenApiDocument document)
	{
		string? firstUrl = document.Servers?.FirstOrDefault()?.Url;
		RemoveRelativeServers(document.Servers);

		bool hasHost = document.Servers is { Count: > 0 };
		bool isBasePath = firstUrl?.StartsWith('/') == true && !firstUrl.StartsWith("//");

		if (!hasHost && isBasePath)
		{
			document.Extensions ??= new Dictionary<string, IOpenApiExtension>();
			document.Extensions[OpenApiConstants.BasePath] = new JsonNodeExtension(firstUrl!);
		}
	}

	private static void RemoveRelativeServers(IList<OpenApiServer>? servers)
	{
		foreach (var server in servers?.ToList() ?? [])
		{
			bool hasNoScheme = server.Url?.StartsWith("//") == true;
			if (hasNoScheme)
				server.Url = $"{Uri.UriSchemeHttps}:{server.Url}";

			bool isAbsolute = server.Url?.Contains(SchemeDelimiter) == true;
			bool startsWithVariable = server.Url?.StartsWith('{') == true;

			if (!isAbsolute || startsWithVariable)
				servers!.Remove(server);
		}
	}

	private static void PreparePath(IOpenApiPathItem path)
	{
		foreach (var parameter in path.Parameters ?? [])
			KeepUniqueItems(parameter);

		foreach (var operation in path.Operations?.Values ?? Enumerable.Empty<OpenApiOperation>())
		{
			RemoveRelativeServers(operation.Servers);

			foreach (var parameter in operation.Parameters ?? [])
				KeepUniqueItems(parameter);

			var fields = operation.RequestBody?.Content?.Values.SelectMany(content => content.Schema?.Properties?.Values ?? []) ?? [];
			foreach (var field in fields.OfType<OpenApiSchema>())
				KeepUpload(field);
		}
	}

	private static void KeepUniqueItems(IOpenApiParameter item)
	{
		if (item is not OpenApiParameter { Schema.UniqueItems: true } parameter)
			return;

		parameter.Extensions ??= new Dictionary<string, IOpenApiExtension>();
		parameter.Extensions[OpenApiConstants.UniqueItems] = new JsonNodeExtension(true);
	}

	/// <summary>
	/// Writes a file field with the type "file", which only exists in Swagger 2.0.
	/// </summary>
	private static void KeepUpload(OpenApiSchema field)
	{
		bool isFile = field is { Type: JsonSchemaType.String, Format: "binary" };
		if (!isFile)
			return;

		field.Type = null;
		field.Format = null;
		field.Extensions ??= new Dictionary<string, IOpenApiExtension>();
		field.Extensions[OpenApiConstants.Type] = new JsonNodeExtension("file");
	}
}
