namespace Koalesce.Services;

/// <summary>
/// Prepares a document to be written as OpenAPI 2.0.
/// </summary>
internal static class OpenApi2Output
{
	private const string SchemeDelimiter = "://";

	/// <summary>
	/// Changes the servers, security schemes, file uploads and lists that the library does not write in OpenAPI 2.0.
	/// </summary>
	public static void Prepare(OpenApiDocument document)
	{
		PrepareServers(document);

		foreach (var scheme in document.Components?.SecuritySchemes?.Values.OfType<OpenApiSecurityScheme>() ?? [])
			PrepareSecurityScheme(scheme);

		var paths = document.GetPathItems().ToList();
		var operations = paths.SelectMany(path => path.GetOperations()).ToList();
		RemoveCookies(document, paths, operations);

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

	/// <summary>
	/// Removes the parameters in cookies, which are not valid in OpenAPI 2.0.
	/// </summary>
	private static void RemoveCookies(OpenApiDocument document, List<IOpenApiPathItem> paths, List<OpenApiOperation> operations)
	{
		var lists = paths.Select(path => path.Parameters).Concat(operations.Select(operation => operation.Parameters));
		foreach (var parameters in lists)
		{
			foreach (var cookie in parameters?.Where(IsCookie).ToList() ?? [])
				parameters!.Remove(cookie);
		}

		var shared = document.Components?.Parameters;
		foreach (string name in shared?.Where(parameter => IsCookie(parameter.Value)).Select(parameter => parameter.Key).ToList() ?? [])
			shared!.Remove(name);

		static bool IsCookie(IOpenApiParameter parameter) => parameter.In == ParameterLocation.Cookie;
	}

	/// <summary>
	/// Describes a token or a key in a cookie by the header that carries it.
	/// </summary>
	private static void PrepareSecurityScheme(OpenApiSecurityScheme scheme)
	{
		bool isBasic = string.Equals(scheme.Scheme, OpenApiConstants.Basic, StringComparison.OrdinalIgnoreCase);
		bool isToken = scheme.Type == SecuritySchemeType.Http && !isBasic;
		bool isCookie = scheme.Type == SecuritySchemeType.ApiKey && scheme.In == ParameterLocation.Cookie;

		if (isToken)
		{
			scheme.Description ??= $"Send \"{scheme.Scheme} \" before the value.";
			scheme.Type = SecuritySchemeType.ApiKey;
			scheme.Name = HeaderNames.Authorization;
		}
		else if (isCookie)
		{
			scheme.Description ??= $"Send \"{scheme.Name}=\" before the value.";
			scheme.Name = HeaderNames.Cookie;
		}

		if (isToken || isCookie)
			scheme.In = ParameterLocation.Header;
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
	/// Keeps the body when it also accepts a form, because OpenAPI 2.0 cannot have both. A form with a file is kept.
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

	public static bool IsForm(string format) =>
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
	/// Writes a file field with the type "file", which only exists in OpenAPI 2.0.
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
