namespace Koalesce.Services;

/// <summary>
/// Finds the features of a source that the version of the merged document cannot describe.
/// </summary>
internal static class ConversionLosses
{
	private static readonly string HttpSecurity = SecuritySchemeType.Http.GetDisplayName();
	private static readonly string OAuthSecurity = SecuritySchemeType.OAuth2.GetDisplayName();
	private static readonly string ApiKeySecurity = SecuritySchemeType.ApiKey.GetDisplayName();
	private static readonly string CookieLocation = ParameterLocation.Cookie.GetDisplayName();

	private static readonly string[] NewXmlNodes =
		[OpenApiXmlNodeType.Text.GetDisplayName(), OpenApiXmlNodeType.Cdata.GetDisplayName(), OpenApiXmlNodeType.None.GetDisplayName()];

	// Keywords of JSON Schema that change what a schema accepts.
	private static readonly string[] SchemaKeywords =
	[
		OpenApiConstants.If, OpenApiConstants.Contains, OpenApiConstants.PropertyNames, OpenApiConstants.PatternProperties,
		OpenApiConstants.DependentSchemas, OpenApiConstants.DependentRequired, OpenApiConstants.UnevaluatedProperties, "unevaluatedItems", SchemaPreservation.PrefixItems,
		OpenApiConstants.ContentEncoding, OpenApiConstants.ContentMediaType, OpenApiConstants.ContentSchema, OpenApiConstants.DynamicRef
	];

	// Each feature has the first version that describes it, the name shown in the report and the condition that finds it in an object of a section.
	private static readonly (OpenApiSpecVersion Since, string Name, Func<JsonObject, string?, JsonObject, bool> IsUsed)[] Features =
	[
		(OpenApiSpecVersion.OpenApi3_0, "oneOf or anyOf", (obj, _, _) => HasAlternatives(obj, OpenApiConstants.OneOf) || HasAlternatives(obj, OpenApiConstants.AnyOf)),
		(OpenApiSpecVersion.OpenApi3_0, "not", (obj, _, _) => obj.ContainsKey(OpenApiConstants.Not)),
		(OpenApiSpecVersion.OpenApi3_0, "schemas with several types", (obj, _, _) => HasSeveralTypes(obj)),
		(OpenApiSpecVersion.OpenApi3_0, "writeOnly", (obj, _, _) => obj.IsTrue(OpenApiConstants.WriteOnly)),
		(OpenApiSpecVersion.OpenApi3_0, "deprecated outside operations", (obj, section, _) => !OlderVersionOutput.IsOperation(section) && obj.IsTrue(OpenApiConstants.Deprecated)),
		(OpenApiSpecVersion.OpenApi3_0, "discriminator mapping", (obj, _, _) => obj[OpenApiConstants.Discriminator] is JsonObject discriminator && HasItems(discriminator, OpenApiConstants.Mapping)),
		(OpenApiSpecVersion.OpenApi3_0, "callbacks", (obj, _, _) => HasItems(obj, OpenApiConstants.Callbacks)),
		(OpenApiSpecVersion.OpenApi3_0, "links", (obj, _, _) => HasItems(obj, OpenApiConstants.Links)),
		(OpenApiSpecVersion.OpenApi3_1, "webhooks", (obj, _, _) => HasItems(obj, OpenApiConstants.Webhooks)),
		(OpenApiSpecVersion.OpenApi3_0, "TRACE", (obj, _, _) => obj[OpenApiConstants.Trace] is JsonObject trace && trace.ContainsKey(OpenApiConstants.Responses)),
		(OpenApiSpecVersion.OpenApi3_0, "parameters in cookies", (obj, section, _) => section != OpenApiConstants.SecuritySchemes && obj.GetText(OpenApiConstants.In) == CookieLocation),
		(OpenApiSpecVersion.OpenApi3_0, "parameters with objects", HasObjectValue),
		(OpenApiSpecVersion.OpenApi3_0, "forms with objects or without fields", HasComplexForm),
		(OpenApiSpecVersion.OpenApi3_0, "encoding of form fields", (obj, _, _) => HasItems(obj, OpenApiConstants.Encoding)),
		(OpenApiSpecVersion.OpenApi3_0, "different content for each format", (obj, _, _) => HasDifferentContent(obj)),
		(OpenApiSpecVersion.OpenApi3_0, "response ranges such as 4XX", (obj, section, _) => OlderVersionOutput.IsOperation(section) && HasResponseRange(obj)),
		(OpenApiSpecVersion.OpenApi3_0, "OpenID Connect or several OAuth flows", (obj, section, _) => section == OpenApiConstants.SecuritySchemes && !IsSupportedSecurity(obj)),
		(OpenApiSpecVersion.OpenApi3_1, "mutual TLS", (obj, section, _) => section == OpenApiConstants.SecuritySchemes && obj.GetText(OpenApiConstants.Type) == OlderVersionOutput.MutualTls),
		(OpenApiSpecVersion.OpenApi3_2, "OAuth device flow", (obj, _, _) => HasItems(obj, OpenApiConstants.DeviceAuthorization)),
		(OpenApiSpecVersion.OpenApi3_0, "server variables", (obj, section, _) => section == OpenApiConstants.Servers && HasItems(obj, OpenApiConstants.Variables)),
		(OpenApiSpecVersion.OpenApi3_2, "querystring parameters", (obj, _, _) => obj.GetText(OpenApiConstants.In) == OlderVersionOutput.QueryString),
		(OpenApiSpecVersion.OpenApi3_2, "cookie style", (obj, _, _) => obj.ContainsKey(OpenApiConstants.In) && obj.GetText(OpenApiConstants.Style) == OlderVersionOutput.CookieStyle),
		(OpenApiSpecVersion.OpenApi3_2, "QUERY and custom methods", (obj, section, _) => HasItems(obj, OpenApiConstants.AdditionalOperations) || section == "query"),
		(OpenApiSpecVersion.OpenApi3_2, "itemSchema", (obj, _, _) => obj[OpenApiConstants.ItemSchema] is JsonObject),
		(OpenApiSpecVersion.OpenApi3_2, ComponentReferences.DefaultMapping, (obj, _, _) => obj[OpenApiConstants.Discriminator] is JsonObject discriminator && discriminator.ContainsKey(ComponentReferences.DefaultMapping)),
		(OpenApiSpecVersion.OpenApi3_2, "xml nodeType", (obj, section, _) => section == OpenApiConstants.Xml && NewXmlNodes.Contains(obj.GetText(OpenApiConstants.NodeType))),
		(OpenApiSpecVersion.OpenApi3_2, "parent and kind of tags", (obj, section, _) => section == OpenApiConstants.Tags && (obj.ContainsKey("parent") || obj.ContainsKey("kind"))),
		.. SchemaKeywords.Select(CreateKeywordFeature)
	];

	/// <summary>
	/// Returns the names of the features that a version cannot describe, without the ones of excluded paths and unused components.
	/// </summary>
	public static List<string> Find(JsonObject specification, List<string>? excludePaths, OpenApiSpecVersion version)
	{
		var features = Features.Where(feature => version < feature.Since).ToList();
		if (features.Count == 0)
			return [];

		var found = new HashSet<string>();
		SpecificationWalker.Visit(GetMergedParts(specification, excludePaths), (obj, section) =>
		{
			foreach (var (_, name, isUsed) in features)
			{
				if (!found.Contains(name) && isUsed(obj, section, specification))
					found.Add(name);
			}
		});

		return [.. features.Select(feature => feature.Name).Where(found.Contains)];
	}

	/// <summary>
	/// Returns the specification without its excluded paths and without the components that no path uses.
	/// </summary>
	public static JsonObject GetMergedParts(JsonObject specification, List<string>? excludePaths)
	{
		var merged = specification.DeepClone().AsObject();

		foreach (string path in (merged[OpenApiConstants.Paths] as JsonObject ?? []).Select(path => path.Key).ToList())
		{
			bool isExcluded = OpenApiPathMerger.GetMatchedExclusionPattern(path, excludePaths) is not null;
			if (isExcluded)
				merged[OpenApiConstants.Paths]!.AsObject().Remove(path);
		}

		var reachable = ComponentReferences.FindReachable(merged);
		foreach (var (kind, section) in merged[OpenApiConstants.Components] as JsonObject ?? [])
		{
			foreach (string name in (section as JsonObject ?? []).Select(component => component.Key).ToList())
			{
				if (!reachable.Contains(new ComponentKey(kind, name)))
					section!.AsObject().Remove(name);
			}
		}

		return merged;
	}

	private static (OpenApiSpecVersion, string, Func<JsonObject, string?, JsonObject, bool>) CreateKeywordFeature(string keyword) =>
		(OpenApiSpecVersion.OpenApi3_1, keyword, (obj, _, _) => obj.ContainsKey(keyword));

	private static bool HasItems(JsonObject obj, string key) => obj[key] is JsonObject { Count: > 0 };

	private static bool HasAlternatives(JsonObject schema, string key) =>
		schema[key] is JsonArray options && options.Count(option => !OpenApi2Schemas.IsNullOption(option)) > 1;

	private static bool HasSeveralTypes(JsonObject schema) =>
		schema[OpenApiConstants.Type] is JsonArray types && types.Count(type => type?.ToString() != OpenApiConstants.Null) > 1;

	private static bool HasResponseRange(JsonObject operation) =>
		operation[OpenApiConstants.Responses] is JsonObject responses && responses.Any(response => OpenApi2Schemas.IsResponseRange(response.Key));

	/// <summary>
	/// Indicates whether a parameter or header has an object, which OpenAPI 2.0 only accepts in the body.
	/// </summary>
	private static bool HasObjectValue(JsonObject obj, string? section, JsonObject specification)
	{
		bool isValue = section is OpenApiConstants.Parameters or OpenApiConstants.Headers;
		return isValue && (HasItems(obj, OpenApiConstants.Content) || OpenApi2Schemas.HasObject(obj[OpenApiConstants.Schema], specification));
	}

	/// <summary>
	/// Indicates whether a form has fields with objects, or accepts any field.
	/// </summary>
	private static bool HasComplexForm(JsonObject obj, string? section, JsonObject specification)
	{
		if (obj[OpenApiConstants.Content] is not JsonObject content)
			return false;

		return content
			.Where(format => OpenApi2Output.IsForm(format.Key))
			.Select(format => OpenApi2Schemas.GetFields(format.Value?[OpenApiConstants.Schema], specification))
			.Any(fields => fields.Count == 0 || fields.Any(field => OpenApi2Schemas.HasObject(field.Value, specification)));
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
	/// Indicates whether a security scheme has a single OAuth flow or a type without login. Mutual TLS is another feature.
	/// </summary>
	private static bool IsSupportedSecurity(JsonObject scheme)
	{
		string? type = scheme.GetText(OpenApiConstants.Type);
		bool hasSingleFlow = scheme[OpenApiConstants.Flows] is JsonObject { Count: 1 };

		return type == ApiKeySecurity || type == HttpSecurity || type == OlderVersionOutput.MutualTls || (type == OAuthSecurity && hasSingleFlow);
	}
}
