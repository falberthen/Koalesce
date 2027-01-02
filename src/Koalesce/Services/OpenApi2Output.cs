namespace Koalesce.Services;

/// <summary>
/// Prepares a document to be written as OpenAPI 2.0.
/// </summary>
internal static partial class OpenApi2Output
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
		string? firstUrl = document.Servers?.FirstOrDefault() is { } server ? FillVariables(server) : null;
		RemoveRelativeServers(document.Servers);

		bool hasHost = document.Servers is { Count: > 0 };
		bool isBasePath = firstUrl?.StartsWith('/') == true && !firstUrl.StartsWith("//");

		if (!hasHost && isBasePath)
			document.SetField(OpenApiConstants.BasePath, firstUrl!);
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
		bool isUnsupportedLogin = scheme.Type == SecuritySchemeType.OpenIdConnect
			|| (scheme.Type == SecuritySchemeType.OAuth2 && !HasFlow(scheme.Flows));
		bool isCookie = scheme.Type == SecuritySchemeType.ApiKey && scheme.In == ParameterLocation.Cookie;

		if (isUnsupportedLogin)
		{
			scheme.Scheme = OpenApiConstants.Bearer;
			isToken = true;
		}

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

	/// <summary>
	/// Indicates whether there is a flow that exists in OpenAPI 2.0.
	/// </summary>
	private static bool HasFlow(OpenApiOAuthFlows? flows) =>
		flows is not null && (flows.Implicit ?? flows.Password ?? flows.ClientCredentials ?? flows.AuthorizationCode) is not null;

	/// <summary>
	/// Removes the repeated scopes, and the ones of schemes that are not OAuth, which cannot have them in OpenAPI 2.0.
	/// </summary>
	private static void RemoveScopes(OpenApiOperation operation)
	{
		foreach (var requirement in operation.Security ?? [])
		{
			foreach (var (scheme, scopes) in requirement.ToList())
				requirement[scheme] = scheme.Type == SecuritySchemeType.OAuth2 ? scopes.Distinct().ToList() : [];
		}

		// Requirements with different scopes can become equal.
		operation.Security = operation.Security?.DistinctBy(GetText).ToList();

		static string GetText(OpenApiSecurityRequirement requirement) =>
			string.Join('|', requirement.Select(scheme => $"{scheme.Key.Reference.Id}:{string.Join(',', scheme.Value)}"));
	}

	private static void RemoveRelativeServers(IList<OpenApiServer>? servers)
	{
		foreach (var server in servers?.ToList() ?? [])
		{
			bool startsWithVariable = server.Url?.StartsWith('{') == true;
			string url = FillVariables(server);

			bool hasNoScheme = url.StartsWith("//");
			server.Url = hasNoScheme ? $"{Uri.UriSchemeHttps}:{url}" : url;

			bool isAbsolute = server.Url.Contains(SchemeDelimiter) && Uri.TryCreate(server.Url, UriKind.Absolute, out _);
			if (!isAbsolute || startsWithVariable)
				servers!.Remove(server);
		}
	}

	/// <summary>
	/// Returns the URL of a server with the default values of its variables. A variable without a value is written as its name.
	/// </summary>
	private static string FillVariables(OpenApiServer server)
	{
		string url = VariableRegex().Replace(server.Url ?? "", match =>
		{
			string name = match.Groups["name"].Value;
			OpenApiServerVariable? variable = null;
			server.Variables?.TryGetValue(name, out variable);
			return variable?.Default ?? variable?.Enum?.FirstOrDefault() ?? name;
		});

		server.Url = url;
		server.Variables = null;
		return url;
	}

	/// <summary>
	/// Matches a variable in a URL, such as "{region}".
	/// </summary>
	[GeneratedRegex(@"\{(?<name>[^}]+)\}")]
	private static partial Regex VariableRegex();

	private static void PrepareOperation(OpenApiOperation operation)
	{
		RemoveRelativeServers(operation.Servers);
		RemoveScopes(operation);
		KeepBodyOrForm(operation.RequestBody?.Content);

		var forms = operation.RequestBody?.Content?.Where(format => IsForm(format.Key)).Select(format => format.Value) ?? [];
		var fields = forms.SelectMany(form => form.Schema?.Properties?.Values ?? []);
		foreach (var field in fields.OfType<OpenApiSchema>())
			KeepUpload(field);
	}

	/// <summary>
	/// Keeps the body or the form of an operation that accepts both, because OpenAPI 2.0 cannot have both. A form with a file is kept.
	/// </summary>
	private static void KeepBodyOrForm(IDictionary<string, IOpenApiMediaType>? content)
	{
		var formFormats = content?.Keys.Where(IsForm).ToList() ?? [];
		var bodyFormats = content?.Keys.Except(formFormats).ToList() ?? [];
		bool hasFile = formFormats.Any(format => content![format].Schema?.Properties?.Values.Any(IsFile) == true);

		bool hasBoth = formFormats.Count > 0 && bodyFormats.Count > 0;
		if (!hasBoth)
			return;

		foreach (string format in hasFile ? bodyFormats : formFormats)
			content!.Remove(format);
	}

	public static bool IsForm(string format) =>
		format is MediaTypeNames.Application.FormUrlEncoded or MediaTypeNames.Multipart.FormData;

	private static bool IsFile(IOpenApiSchema field) =>
		field is { Type: JsonSchemaType.String, Format: "binary" };

	private static void KeepUniqueItems(IOpenApiParameter item)
	{
		if (item is OpenApiParameter { Schema.UniqueItems: true } parameter)
			parameter.SetField(OpenApiConstants.UniqueItems, true);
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
		field.SetField(OpenApiConstants.Type, "file");
	}
}
