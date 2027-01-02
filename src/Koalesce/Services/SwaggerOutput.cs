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

		var paths = document.GetPathItems().ToList();
		var operations = paths.SelectMany(path => path.GetOperations()).ToList();

		var parameters = (document.Components?.Parameters?.Values ?? [])
			.Concat(paths.SelectMany(path => path.Parameters ?? []))
			.Concat(operations.SelectMany(operation => operation.Parameters ?? []));

		foreach (var parameter in parameters)
			KeepUniqueItems(parameter);

		foreach (var operation in operations)
			PrepareOperation(operation);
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

	private static void PrepareOperation(OpenApiOperation operation)
	{
		RemoveRelativeServers(operation.Servers);
		RemoveFormFormats(operation.RequestBody?.Content);

		var fields = operation.RequestBody?.Content?.Values.SelectMany(content => content.Schema?.Properties?.Values ?? []) ?? [];
		foreach (var field in fields.OfType<OpenApiSchema>())
			KeepUpload(field);
	}

	/// <summary>
	/// Keeps the body when it also accepts a form, because Swagger 2.0 cannot have both. A form with a file is kept.
	/// </summary>
	private static void RemoveFormFormats(IDictionary<string, IOpenApiMediaType>? content)
	{
		var formFormats = content?.Keys.Where(IsForm).ToList() ?? [];
		bool hasOtherFormat = content?.Count > formFormats.Count;
		bool hasFile = formFormats.Any(format => content![format].Schema?.Properties?.Values.Any(IsFile) == true);

		if (!hasOtherFormat || hasFile)
			return;

		foreach (string format in formFormats)
			content!.Remove(format);
	}

	private static bool IsForm(string format) =>
		format is MediaTypeNames.Application.FormUrlEncoded or MediaTypeNames.Multipart.FormData;

	private static bool IsFile(IOpenApiSchema field) =>
		field is { Type: JsonSchemaType.String, Format: "binary" };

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
		if (!IsFile(field))
			return;

		field.Type = null;
		field.Format = null;
		field.Extensions ??= new Dictionary<string, IOpenApiExtension>();
		field.Extensions[OpenApiConstants.Type] = new JsonNodeExtension("file");
	}
}
