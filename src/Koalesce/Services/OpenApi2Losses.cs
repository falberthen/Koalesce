namespace Koalesce.Services;

/// <summary>
/// Finds the features of a source that OpenAPI 2.0 cannot describe.
/// </summary>
internal static class OpenApi2Losses
{
	private static readonly string HttpSecurity = SecuritySchemeType.Http.GetDisplayName();
	private static readonly string OAuthSecurity = SecuritySchemeType.OAuth2.GetDisplayName();
	private static readonly string ApiKeySecurity = SecuritySchemeType.ApiKey.GetDisplayName();
	private static readonly string CookieLocation = ParameterLocation.Cookie.GetDisplayName();
	private static readonly string DeepObjectStyle = ParameterStyle.DeepObject.GetDisplayName();

	// Each feature has the name shown in the report and the condition that finds it in an object of a section.
	private static readonly (string Name, Func<JsonObject, string?, bool> IsUsed)[] Features =
	[
		("oneOf or anyOf", (obj, _) => HasAlternatives(obj, OpenApiConstants.OneOf) || HasAlternatives(obj, OpenApiConstants.AnyOf)),
		("not", (obj, _) => obj.ContainsKey(OpenApiConstants.Not)),
		("schemas with several types", (obj, _) => HasSeveralTypes(obj)),
		("callbacks", (obj, _) => HasItems(obj, OpenApiConstants.Callbacks)),
		("links", (obj, _) => HasItems(obj, OpenApiConstants.Links)),
		("webhooks", (obj, _) => HasItems(obj, OpenApiConstants.Webhooks)),
		("parameters in cookies", (obj, section) => section != OpenApiConstants.SecuritySchemes && obj.GetText(OpenApiConstants.In) == CookieLocation),
		("parameters with objects", (obj, _) => IsObjectParameter(obj)),
		("different content for each format", (obj, _) => HasDifferentContent(obj)),
		("OpenID Connect, mutual TLS or several OAuth flows", (obj, section) => section == OpenApiConstants.SecuritySchemes && !IsSupportedSecurity(obj)),
		("server variables", (obj, section) => section == OpenApiConstants.Servers && HasItems(obj, OpenApiConstants.Variables))
	];

	/// <summary>
	/// Returns the names of the features, without the ones of excluded paths.
	/// </summary>
	public static List<string> Find(LoadedSource source)
	{
		var found = new HashSet<string>();
		SpecificationWalker.Visit(GetMergedParts(source), (obj, section) =>
		{
			foreach (var (name, isUsed) in Features)
			{
				if (isUsed(obj, section))
					found.Add(name);
			}
		});

		return [.. Features.Select(feature => feature.Name).Where(found.Contains)];
	}

	/// <summary>
	/// Returns the specification without its excluded paths.
	/// </summary>
	public static JsonObject GetMergedParts(LoadedSource source)
	{
		var specification = source.Specification.DeepClone().AsObject();
		if (specification[OpenApiConstants.Paths] is not JsonObject paths)
			return specification;

		foreach (string path in paths.Select(path => path.Key).ToList())
		{
			bool isExcluded = OpenApiPathMerger.GetMatchedExclusionPattern(path, source.Options.ExcludePaths) is not null;
			if (isExcluded)
				paths.Remove(path);
		}

		return specification;
	}

	private static bool HasItems(JsonObject obj, string key) => obj[key] is JsonObject { Count: > 0 };

	private static bool HasAlternatives(JsonObject schema, string key) => schema[key] is JsonArray { Count: > 1 };

	private static bool HasSeveralTypes(JsonObject schema) =>
		schema[OpenApiConstants.Type] is JsonArray types && types.Count(type => type?.ToString() != OpenApiConstants.Null) > 1;

	/// <summary>
	/// Indicates whether the value of a parameter is an object, which OpenAPI 2.0 only accepts in the body.
	/// </summary>
	private static bool IsObjectParameter(JsonObject obj)
	{
		bool isParameter = obj.ContainsKey(OpenApiConstants.In);
		bool hasObject = obj.GetText(OpenApiConstants.Style) == DeepObjectStyle || HasItems(obj, OpenApiConstants.Content);
		return isParameter && hasObject;
	}

	/// <summary>
	/// Indicates whether a body or response has a schema for each format, or accepts a form and another format.
	/// </summary>
	private static bool HasDifferentContent(JsonObject obj)
	{
		if (obj[OpenApiConstants.Content] is not JsonObject { Count: > 1 } content)
			return false;

		var schemas = content.Select(format => format.Value?[OpenApiConstants.Schema]).ToList();
		bool hasDifferentSchemas = schemas.Exists(schema => !JsonNode.DeepEquals(schema, schemas[0]));

		int formCount = content.Count(format => OpenApi2Output.IsForm(format.Key));
		bool mixesFormWithOtherFormat = formCount > 0 && formCount < content.Count;

		return hasDifferentSchemas || mixesFormWithOtherFormat;
	}

	/// <summary>
	/// Indicates whether a security scheme can be written as an API key, basic authentication or a single OAuth flow.
	/// </summary>
	private static bool IsSupportedSecurity(JsonObject scheme)
	{
		string? type = scheme.GetText(OpenApiConstants.Type);
		bool hasSingleFlow = scheme[OpenApiConstants.Flows] is JsonObject { Count: 1 };

		return type == ApiKeySecurity || type == HttpSecurity || (type == OAuthSecurity && hasSingleFlow);
	}
}
