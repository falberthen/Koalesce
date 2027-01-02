namespace Koalesce.Services;

/// <summary>
/// Rewrites what the version of the merged document cannot describe in a specification normalized to OpenAPI 3.2.
/// </summary>
internal static class OlderVersionOutput
{
	private const string Base64 = "base64";
	private const string ByteFormat = "byte";
	private const string BinaryFormat = "binary";
	private const string UndocumentedResponse = "Undocumented response.";

	private const string AllowReservedExtension = "x-oai-allowReserved";

	private static readonly string QueryLocation = ParameterLocation.Query.GetDisplayName();
	public static readonly string QueryString = ParameterLocation.QueryString.GetDisplayName();
	public static readonly string MutualTls = SecuritySchemeType.MutualTLS.GetDisplayName();
	public static readonly string CookieStyle = ParameterStyle.Cookie.GetDisplayName();
	private static readonly string PathItemPrefix = GetPrefix(OpenApiConstants.PathItems);

	// Only these components accept a summary next to their reference.
	private static readonly string[] KindsWithSummary = [OpenApiConstants.PathItems, OpenApiConstants.Examples];

	private static readonly string[] Methods =
	[
		OpenApiConstants.Get, OpenApiConstants.Put, OpenApiConstants.Post, OpenApiConstants.Delete, OpenApiConstants.Options,
		OpenApiConstants.Head, OpenApiConstants.Patch, OpenApiConstants.Trace
	];

	// A reference cannot cross these keywords before OpenAPI 3.1, where they are extensions or do not exist.
	private static readonly string[] NewSchemaContainers =
	[
		OpenApiConstants.Defs, OpenApiConstants.Definitions, OpenApiConstants.PatternProperties, OpenApiConstants.DependentSchemas,
		OpenApiConstants.PropertyNames, OpenApiConstants.Contains, OpenApiConstants.If, OpenApiConstants.Then, OpenApiConstants.Else,
		OpenApiConstants.ContentSchema, SchemaPreservation.PrefixItems, "unevaluatedItems", "unevaluatedProperties"
	];

	/// <summary>
	/// Rewrites a specification for the given version.
	/// </summary>
	public static void Adapt(JsonObject specification, OpenApiSpecVersion version)
	{
		SpecificationWalker.Visit(specification, AddMissingResponses);

		if (version < OpenApiSpecVersion.OpenApi3_2)
			SpecificationWalker.Visit(specification, ReplaceNewParametersAndResponses);

		if (version < OpenApiSpecVersion.OpenApi3_1)
			AdaptToOpenApi30(specification, version);

		if (version == OpenApiSpecVersion.OpenApi2_0)
			OpenApi2Schemas.Simplify(specification);
	}

	/// <summary>
	/// Returns the start of the references to the components of a kind.
	/// </summary>
	public static string GetPrefix(string kind) => $"#/{OpenApiConstants.Components}/{kind}/";

	/// <summary>
	/// Indicates whether the object of a section is an operation.
	/// </summary>
	public static bool IsOperation(string? section) => Methods.Contains(section);

	/// <summary>
	/// Describes an unknown response in the operations without responses, which would be invalid.
	/// </summary>
	private static void AddMissingResponses(JsonObject obj, string? section)
	{
		bool hasResponses = obj[OpenApiConstants.Responses] is JsonObject { Count: > 0 };
		if (!IsOperation(section) || hasResponses)
			return;

		obj[OpenApiConstants.Responses] = new JsonObject
		{
			[OpenApiConstants.Default] = new JsonObject { [OpenApiConstants.Description] = UndocumentedResponse }
		};
	}

	/// <summary>
	/// Replaces the parameter locations and styles of OpenAPI 3.2, and fills the description that was required before it.
	/// </summary>
	private static void ReplaceNewParametersAndResponses(JsonObject obj, string? section)
	{
		bool isResponse = section == OpenApiConstants.Responses && !obj.ContainsKey(OpenApiConstants.DollarRef);
		if (isResponse && obj[OpenApiConstants.Description] is null)
			obj[OpenApiConstants.Description] = obj.GetText(OpenApiConstants.Summary) ?? "";

		bool hasCookieStyle = obj.ContainsKey(OpenApiConstants.In) && obj.GetText(OpenApiConstants.Style) == CookieStyle;
		if (hasCookieStyle)
			obj.Remove(OpenApiConstants.Style);

		if (obj.GetText(OpenApiConstants.In) == QueryString)
			ReplaceQueryString(obj);

		// Before OpenAPI 3.2, only query parameters can have this field.
		bool isOtherParameter = obj.ContainsKey(OpenApiConstants.In) && obj.GetText(OpenApiConstants.In) != QueryLocation;
		if (isOtherParameter && obj.Remove(OpenApiConstants.AllowReserved, out var allowReserved))
			obj[AllowReservedExtension] = allowReserved;
	}

	/// <summary>
	/// Writes the whole query string as a parameter with an object, whose fields have the same format in the URL.
	/// </summary>
	private static void ReplaceQueryString(JsonObject parameter)
	{
		parameter[OpenApiConstants.In] = QueryLocation;

		var form = parameter[OpenApiConstants.Content]?[MediaTypeNames.Application.FormUrlEncoded];
		if (form is null)
			return;

		parameter.Remove(OpenApiConstants.Content);
		parameter[OpenApiConstants.Schema] = form[OpenApiConstants.Schema]?.DeepClone() ?? new JsonObject();
		parameter[OpenApiConstants.Style] = ParameterStyle.Form.GetDisplayName();
		parameter[OpenApiConstants.Explode] = true;
	}

	private static void AdaptToOpenApi30(JsonObject specification, OpenApiSpecVersion version)
	{
		NestedReferences.Replace(specification, specification, address => address.StartsWith(PathItemPrefix));
		ReplaceReferencesWithFields(specification);
		ResolveAnchors(specification);

		// The library only writes references to whole schemas in OpenAPI 2.0.
		bool movesAllParts = version == OpenApiSpecVersion.OpenApi2_0;
		ReferencedParts.Move(specification, GetSchemas(specification), ComponentReferences.SchemaPrefix,
			path => movesAllParts || path.Any(NewSchemaContainers.Contains), PrepareCopy);

		SpecificationWalker.Visit(specification, (obj, section) =>
		{
			if (section == OpenApiConstants.SecuritySchemes)
				ReplaceMutualTls(obj);
			else if (section != OpenApiConstants.Discriminator)
				AdaptSchema(obj);
		});
	}

	/// <summary>
	/// Replaces the references that have a description or summary, which are ignored next to a reference before OpenAPI 3.1.
	/// </summary>
	private static void ReplaceReferencesWithFields(JsonObject specification) => SpecificationWalker.Visit(specification, (obj, _) =>
	{
		string? address = obj.GetText(OpenApiConstants.DollarRef);
		bool hasOtherFields = obj.Count > 1 && address?.StartsWith(ComponentReferences.SchemaPrefix) == false;
		if (!hasOtherFields || NestedReferences.FindTarget(specification, obj) is not { } target)
			return;

		bool acceptsSummary = KindsWithSummary.Any(kind => address!.StartsWith(GetPrefix(kind)));
		if (!acceptsSummary)
			obj.Remove(OpenApiConstants.Summary);

		NestedReferences.ReplaceWithCopy(obj, target);
	});

	/// <summary>
	/// Replaces the references to an anchor, such as "#node", with references to the schema that has it.
	/// </summary>
	private static void ResolveAnchors(JsonObject specification)
	{
		var addresses = new Dictionary<string, string>();
		foreach (var (name, schema) in GetSchemas(specification).ToList())
		{
			string? anchor = (schema as JsonObject)?.GetText(OpenApiConstants.DynamicAnchor) ?? (schema as JsonObject)?.GetText(OpenApiConstants.Anchor);
			if (anchor is not null)
				addresses.TryAdd($"#{anchor}", ComponentReferences.SchemaPrefix + name.ToPointerSegment());
		}

		SpecificationWalker.Visit(specification, (obj, _) =>
		{
			if (obj.Remove(OpenApiConstants.DynamicRef, out var dynamicReference))
				obj[OpenApiConstants.DollarRef] = dynamicReference;

			string? reference = obj.GetText(OpenApiConstants.DollarRef);
			bool isAnchor = reference?.StartsWith('#') == true && !reference.StartsWith("#/");
			if (!isAnchor)
				return;

			if (addresses.TryGetValue(reference!, out string? address))
				obj[OpenApiConstants.DollarRef] = address;
			else
				obj.Remove(OpenApiConstants.DollarRef);
		});
	}

	private static JsonObject GetSchemas(JsonObject specification) =>
		specification[OpenApiConstants.Components]?[OpenApiConstants.Schemas] as JsonObject ?? [];

	/// <summary>
	/// Preserves the values of a definition, which the library did not read.
	/// </summary>
	private static void PrepareCopy(JsonObject copy)
	{
		SchemaPreservation.Preserve(copy, OpenApiSpecVersion.OpenApi3_2);
		BooleanSchemas.Replace(copy);
	}

	/// <summary>
	/// Keeps the operations protected, with the only type of OpenAPI 3.0 that accepts any scheme.
	/// </summary>
	private static void ReplaceMutualTls(JsonObject scheme)
	{
		if (scheme.GetText(OpenApiConstants.Type) != MutualTls)
			return;

		scheme[OpenApiConstants.Type] = SecuritySchemeType.Http.GetDisplayName();
		scheme[OpenApiConstants.Scheme] = MutualTls;
		scheme.TryAdd(OpenApiConstants.Description, "Mutual TLS. The client sends its certificate.");
	}

	private static void AdaptSchema(JsonObject schema)
	{
		SchemaPreservation.RenameDiscardedKeywords(schema);

		bool isReferenceWithFields = schema.Count > 1
			&& schema.GetText(OpenApiConstants.DollarRef)?.StartsWith(ComponentReferences.SchemaPrefix) == true;
		if (isReferenceWithFields)
			SchemaPreservation.MoveReferenceToAllOf(schema);

		bool isListWithoutItems = schema.GetText(OpenApiConstants.Type) == OpenApi2Schemas.ArrayType && !schema.ContainsKey(OpenApiConstants.Items);
		if (isListWithoutItems)
			schema[OpenApiConstants.Items] = new JsonObject();

		AddContentFormat(schema);
	}

	/// <summary>
	/// Adds the format that described a file or an encoded text before OpenAPI 3.1.
	/// </summary>
	private static void AddContentFormat(JsonObject schema)
	{
		bool isText = schema.GetText(OpenApiConstants.Type) == OpenApi2Schemas.StringType && !schema.ContainsKey(OpenApiConstants.Format);
		if (!isText)
			return;

		string? encoding = schema.GetText(OpenApiConstants.ContentEncoding);
		bool isFile = encoding is null && schema.GetText(OpenApiConstants.ContentMediaType) == MediaTypeNames.Application.Octet;

		if (encoding == Base64)
			schema[OpenApiConstants.Format] = ByteFormat;
		else if (isFile)
			schema[OpenApiConstants.Format] = BinaryFormat;
	}
}
