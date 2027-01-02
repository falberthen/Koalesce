namespace Koalesce.Services;

/// <summary>
/// Preserves values that Microsoft.OpenApi discards when it reads or writes a document.
/// </summary>
internal static class SchemaPreservation
{
	// The library uses this prefix for the keywords of newer versions.
	private const string JsonSchemaPrefix = "x-jsonschema-";
	public const string NullableKey = KoalesceConstants.PreservedKeyPrefix + OpenApiConstants.Nullable;

	public const string PrefixItems = "prefixItems";

	// Holds a list of items in the versions without "prefixItems".
	private const string ItemListKey = JsonSchemaPrefix + PrefixItems;

	// Parameters, headers, request bodies and responses have these fields, and schemas do not.
	private static readonly string[] NonSchemaFields = [OpenApiConstants.In, OpenApiConstants.Schema, OpenApiConstants.Content];

	private static readonly (string Exclusive, string Limit)[] Limits =
	[
		(OpenApiConstants.ExclusiveMinimum, OpenApiConstants.Minimum),
		(OpenApiConstants.ExclusiveMaximum, OpenApiConstants.Maximum)
	];

	// The library discards these keywords before OpenAPI 3.1.
	private static readonly string[] DiscardedKeywords =
	[
		OpenApiConstants.DependentRequired, OpenApiConstants.Id, OpenApiConstants.DollarSchema, OpenApiConstants.Comment, OpenApiConstants.Vocabulary,
		OpenApiConstants.Anchor, OpenApiConstants.DynamicAnchor
	];

	/// <summary>
	/// Preserves the constants, defaults, examples and nullable schemas that the library would discard.
	/// </summary>
	/// <param name="specification">The specification to change.</param>
	/// <param name="version">The version of the specification.</param>
	public static void Preserve(JsonObject specification, OpenApiSpecVersion version) => SpecificationWalker.Visit(specification, (obj, _) =>
	{
		// The "nullable" keyword and the limits that are flags do not exist since OpenAPI 3.1.
		bool isVersion31OrLater = version >= OpenApiSpecVersion.OpenApi3_1;

		if (obj[OpenApiConstants.Const] is { } constant && !(isVersion31OrLater && constant.GetValueKind() == JsonValueKind.String))
			Preserve(obj, OpenApiConstants.Const);

		if (obj[OpenApiConstants.Default] is JsonObject { Count: 0 })
			Preserve(obj, OpenApiConstants.Default);

		if (obj[OpenApiConstants.Example] is JsonObject { Count: 0 })
			Preserve(obj, OpenApiConstants.Example);

		// The library reads a choice between simple types as a list of types, without their examples.
		var options = (obj[OpenApiConstants.AnyOf] ?? obj[OpenApiConstants.OneOf]) as JsonArray ?? [];
		foreach (var option in options.OfType<JsonObject>())
			Preserve(option, OpenApiConstants.Example);

		if (obj[OpenApiConstants.Xml] is JsonObject xml)
			ConvertXmlFlags(xml, version);

		if (obj[OpenApiConstants.Items] is JsonArray)
			ConvertItemList(obj, isVersion31OrLater);

		if (isVersion31OrLater)
			PreserveRemovedNullable(obj);
		else if (obj[OpenApiConstants.Type] is JsonArray types)
			ConvertTypeList(obj, types);

		ConvertNumericLimits(obj, isVersion31OrLater);

		if (IsUntypedNullable(obj))
			obj[NullableKey] = true;

		if (obj[OpenApiConstants.Security] is JsonArray requirements)
			FillMissingScopes(requirements);

		if (obj[OpenApiConstants.Content] is JsonObject content)
			FillEmptyFormats(content);
	});

	/// <summary>
	/// Indicates whether a schema is nullable and has no type, which the library reads as not nullable.
	/// </summary>
	private static bool IsUntypedNullable(JsonObject schema)
	{
		bool isNullable = schema.IsTrue(OpenApiConstants.Nullable) || schema.IsTrue(OpenApiConstants.NullableExtension);
		bool hasType = schema.ContainsKey(OpenApiConstants.Type) || schema.ContainsKey(OpenApiConstants.DollarRef);
		return isNullable && !hasType && !NonSchemaFields.Any(schema.ContainsKey);
	}

	/// <summary>
	/// Preserves the "nullable" keyword, which many documents still use in the versions without it.
	/// </summary>
	private static void PreserveRemovedNullable(JsonObject schema)
	{
		bool hasKeyword = schema[OpenApiConstants.Nullable]?.GetValueKind() is JsonValueKind.True or JsonValueKind.False;
		bool isSchema = !NonSchemaFields.Any(schema.ContainsKey);
		if (!hasKeyword || !isSchema)
			return;

		bool isNullable = schema.IsTrue(OpenApiConstants.Nullable);
		schema.Remove(OpenApiConstants.Nullable);
		if (!isNullable)
			return;

		schema[NullableKey] = true;

		// The library discards unknown keywords next to a reference.
		MoveReferenceToAllOf(schema);
	}

	/// <summary>
	/// Moves the reference of a schema to "allOf", which has the same meaning and accepts other fields next to it.
	/// </summary>
	public static void MoveReferenceToAllOf(JsonObject schema)
	{
		if (schema.Remove(OpenApiConstants.DollarRef, out var reference))
			schema.GetOrAddArray(OpenApiConstants.AllOf).Add(new JsonObject { [OpenApiConstants.DollarRef] = reference });
	}

	/// <summary>
	/// Writes a list of types, which many documents use before OpenAPI 3.1, with the keywords of their version.
	/// </summary>
	private static void ConvertTypeList(JsonObject schema, JsonArray types)
	{
		var names = types.Select(type => (string?)type).ToList();
		bool isNullable = names.Remove(OpenApiConstants.Null);

		schema.Remove(OpenApiConstants.Type);
		if (isNullable)
			schema[NullableKey] = true;

		if (names.Count == 1)
			schema[OpenApiConstants.Type] = names[0];
		else if (names.Count > 1)
			schema.TryAdd(OpenApiConstants.AnyOf, new JsonArray([.. names.Select(name => new JsonObject { [OpenApiConstants.Type] = name })]));
	}

	/// <summary>
	/// Keeps the most restrictive of two numeric limits, and writes an exclusive one as a flag before OpenAPI 3.1.
	/// </summary>
	private static void ConvertNumericLimits(JsonObject schema, bool isVersion31OrLater)
	{
		foreach (var (exclusive, limit) in Limits)
		{
			bool isNumber = schema[exclusive]?.GetValueKind() == JsonValueKind.Number;
			if (!isNumber)
				continue;

			schema.Remove(exclusive, out var exclusiveValue);

			// The library keeps only one of the limits.
			bool isMinimum = limit == OpenApiConstants.Minimum;
			bool isOtherStricter = schema[limit]?.GetValueKind() == JsonValueKind.Number
				&& IsStricter(schema[limit]!, exclusiveValue!, isMinimum);
			if (isOtherStricter)
				continue;

			schema.Remove(limit);
			schema[isVersion31OrLater ? exclusive : limit] = exclusiveValue;
			if (!isVersion31OrLater)
				schema[exclusive] = true;
		}
	}

	/// <summary>
	/// Indicates whether a limit accepts fewer values than another one.
	/// </summary>
	private static bool IsStricter(JsonNode limit, JsonNode other, bool isMinimum) =>
		isMinimum ? ToNumber(limit) > ToNumber(other) : ToNumber(limit) < ToNumber(other);

	private static double ToNumber(JsonNode node) => double.Parse(node.ToJsonString(), CultureInfo.InvariantCulture);

	/// <summary>
	/// Removes the XML flags that are false, and writes the other ones as the "nodeType" of OpenAPI 3.2.
	/// </summary>
	private static void ConvertXmlFlags(JsonObject xml, OpenApiSpecVersion version)
	{
		(string Flag, OpenApiXmlNodeType NodeType)[] flags =
			[(OpenApiConstants.Attribute, OpenApiXmlNodeType.Attribute), (OpenApiConstants.Wrapped, OpenApiXmlNodeType.Element)];

		foreach (var (flag, nodeType) in flags)
		{
			bool isSet = xml.IsTrue(flag);
			bool isRead = version < OpenApiSpecVersion.OpenApi3_2;
			if (isSet && isRead)
				continue;

			xml.Remove(flag);
			if (isSet)
				xml.TryAdd(OpenApiConstants.NodeType, nodeType.GetDisplayName());
		}
	}

	/// <summary>
	/// Writes a list of "items" as "prefixItems", which replaced it in the current JSON Schema.
	/// </summary>
	private static void ConvertItemList(JsonObject schema, bool isVersion31OrLater)
	{
		schema.Remove(OpenApiConstants.Items, out var items);
		if (items is JsonArray { Count: > 0 })
			schema.TryAdd(isVersion31OrLater ? PrefixItems : ItemListKey, items);
	}

	/// <summary>
	/// Writes the lists of items with the keyword of OpenAPI 3.1.
	/// </summary>
	public static void RestoreItemLists(JsonObject specification) => SpecificationWalker.Visit(specification, (obj, _) =>
	{
		if (obj.Remove(ItemListKey, out var items))
			obj[PrefixItems] = items;
	});

	/// <summary>
	/// Writes an empty list in the security schemes without scopes, which the library discards.
	/// </summary>
	private static void FillMissingScopes(JsonArray requirements)
	{
		foreach (var requirement in requirements.OfType<JsonObject>())
		{
			foreach (var (scheme, scopes) in requirement.ToList())
			{
				if (scopes is not JsonArray)
					requirement[scheme] = new JsonArray();
			}
		}
	}

	/// <summary>
	/// Writes an object in the formats without details, which the library would write as null.
	/// </summary>
	private static void FillEmptyFormats(JsonObject content)
	{
		foreach (var (format, details) in content.ToList())
		{
			if (details is not JsonObject)
				content[format] = new JsonObject();
		}
	}

	/// <summary>
	/// Renames a field to one that the library keeps as an extension.
	/// </summary>
	public static void Preserve(JsonObject obj, string keyword)
	{
		if (obj.Remove(keyword, out var value))
			obj[KoalesceConstants.PreservedKeyPrefix + keyword] = value;
	}

	/// <summary>
	/// Restores the preserved values with the syntax of the given version.
	/// </summary>
	public static void Restore(OpenApiDocument document, OpenApiSpecVersion version)
	{
		var collector = SchemaCollector.Collect(document);

		foreach (var extensions in collector.Extensions)
		{
			RestoreKeyword(extensions, OpenApiConstants.Default);
			RestoreKeyword(extensions, OpenApiConstants.Example);
		}

		foreach (var reference in collector.References)
			RestoreReference(reference);

		bool isVersion31OrLater = version >= OpenApiSpecVersion.OpenApi3_1;

		foreach (var schema in collector.Schemas)
		{
			if (isVersion31OrLater)
				KeepUnrecognizedKeywords(schema);
			else
				KeepNewKeywords(schema);

			RestoreConstant(schema, isVersion31OrLater);
			RestoreNullable(schema, version);
		}

		if (version == OpenApiSpecVersion.OpenApi2_0)
			ReplaceReferencesInExtensions(SchemaCollector.Collect(document).Extensions);
	}

	private static readonly (string Section, string NewSection)[] OpenApi2Sections =
	[
		(OpenApiConstants.Schemas, OpenApiConstants.Definitions),
		(OpenApiConstants.Parameters, OpenApiConstants.Parameters),
		(OpenApiConstants.Responses, OpenApiConstants.Responses)
	];

	/// <summary>
	/// Writes the references inside extensions with the addresses of OpenAPI 2.0, because the library copies them.
	/// </summary>
	private static void ReplaceReferencesInExtensions(IEnumerable<IDictionary<string, IOpenApiExtension>> extensions)
	{
		var nodes = extensions
			.SelectMany(extension => extension)
			.Where(extension => !SpecificationWalker.IsUserData(extension.Key))
			.Select(extension => (extension.Value as JsonNodeExtension)?.Node);

		foreach (var node in nodes)
		{
			SpecificationWalker.Visit(node, (obj, _) =>
			{
				ReplaceReference(obj);
				SpecificationWalker.VisitExtensions(obj, ReplaceReference);
			});
		}
	}

	/// <summary>
	/// Writes the reference of an object with the address of OpenAPI 2.0.
	/// </summary>
	private static void ReplaceReference(JsonObject obj)
	{
		string? address = obj.GetText(OpenApiConstants.DollarRef);
		foreach (var (section, newSection) in OpenApi2Sections)
		{
			string prefix = OlderVersionOutput.GetPrefix(section);
			if (address?.StartsWith(prefix) == true)
				obj[OpenApiConstants.DollarRef] = $"#/{newSection}/{address[prefix.Length..]}";
		}
	}

	/// <summary>
	/// Keeps the keywords that did not exist before OpenAPI 3.1 as extensions.
	/// </summary>
	private static void KeepNewKeywords(OpenApiSchema schema)
	{
		foreach (var (keyword, value) in schema.UnrecognizedKeywords ?? new Dictionary<string, JsonNode>())
		{
			// The definitions in use are already components.
			if (keyword != OpenApiConstants.Definitions)
				schema.SetField(JsonSchemaPrefix + keyword, value);
		}

		schema.UnrecognizedKeywords = null;
	}

	/// <summary>
	/// Renames the keywords that the library discards before OpenAPI 3.1 to extensions.
	/// </summary>
	public static void RenameDiscardedKeywords(JsonObject schema)
	{
		foreach (string keyword in DiscardedKeywords)
		{
			if (schema.Remove(keyword, out var value))
				schema[JsonSchemaPrefix + keyword] = value;
		}
	}

	/// <summary>
	/// Restores the constant and the unrecognized keywords next to a reference.
	/// </summary>
	private static void RestoreReference(JsonSchemaReference reference)
	{
		KeepUnrecognizedKeywords(reference);
		RestoreKeyword(reference.Extensions!, OpenApiConstants.Const);
	}

	private static void RestoreKeyword(IDictionary<string, IOpenApiExtension> extensions, string keyword)
	{
		if (extensions.Remove(KoalesceConstants.PreservedKeyPrefix + keyword, out var value))
			extensions[keyword] = value;
	}

	/// <summary>
	/// Restores a constant, or writes it as a list with one value in the versions without constants.
	/// </summary>
	private static void RestoreConstant(OpenApiSchema schema, bool supportsConstants)
	{
		if (RemoveExtension(schema, KoalesceConstants.PreservedKeyPrefix + OpenApiConstants.Const) is not { } constant)
			return;

		if (supportsConstants)
			schema.SetField(OpenApiConstants.Const, constant);
		else
			schema.Enum = [constant];
	}

	private static void RestoreNullable(OpenApiSchema schema, OpenApiSpecVersion version)
	{
		if (RemoveExtension(schema, NullableKey) is null)
			return;

		if (version == OpenApiSpecVersion.OpenApi2_0)
			schema.SetField(OpenApiConstants.NullableExtension, true);
		else if (version == OpenApiSpecVersion.OpenApi3_0)
			schema.SetField(OpenApiConstants.Nullable, true);
		else
			AllowNull(schema);
	}

	/// <summary>
	/// Keeps the unrecognized keywords of all schemas under their own names.
	/// </summary>
	public static void KeepUnrecognizedKeywords(OpenApiDocument document)
	{
		var collector = SchemaCollector.Collect(document);

		foreach (var schema in collector.Schemas)
			KeepUnrecognizedKeywords(schema);

		foreach (var reference in collector.References)
			KeepUnrecognizedKeywords(reference);
	}

	private static void KeepUnrecognizedKeywords(JsonSchemaReference reference)
	{
		reference.Extensions ??= new Dictionary<string, IOpenApiExtension>();

		foreach (var (keyword, value) in reference.UnrecognizedKeywords ?? new Dictionary<string, JsonNode>())
			reference.Extensions[keyword] = new JsonNodeExtension(RestoreNames(value));

		reference.UnrecognizedKeywords = null;
	}

	private static void KeepUnrecognizedKeywords(OpenApiSchema schema)
	{
		foreach (var (keyword, value) in schema.UnrecognizedKeywords ?? new Dictionary<string, JsonNode>())
			schema.SetField(keyword, RestoreNames(value));

		schema.UnrecognizedKeywords = null;
	}

	/// <summary>
	/// Restores the names of the keywords inside a value that the library copies without reading.
	/// </summary>
	private static JsonNode RestoreNames(JsonNode value)
	{
		SpecificationWalker.Visit(value, (obj, _) => obj.RenameKeys(key => key.Replace(KoalesceConstants.PreservedKeyPrefix, "")));
		return value;
	}

	/// <summary>
	/// Adds null to the values that a schema accepts, without the "nullable" keyword.
	/// </summary>
	private static void AllowNull(OpenApiSchema schema)
	{
		var nullSchema = new OpenApiSchema { Type = JsonSchemaType.Null };

		var options = (schema.OneOf ?? []).Concat(schema.AnyOf ?? []);
		bool hasNullOption = options.Any(option => option.Type?.HasFlag(JsonSchemaType.Null) == true);

		// The library reads a list of simple types as a single "type".
		if (schema.Type is null && hasNullOption)
			return;

		if (schema.Type is { } type)
			schema.Type = type | JsonSchemaType.Null;
		else if (schema.OneOf is { Count: > 0 })
			schema.OneOf.Add(nullSchema);
		else if (schema.AnyOf is { Count: > 0 })
			schema.AnyOf.Add(nullSchema);
		else if (schema.AllOf is { Count: > 0 } allOf)
		{
			schema.AnyOf = [allOf.Count == 1 ? allOf[0] : new OpenApiSchema { AllOf = allOf }, nullSchema];
			schema.AllOf = null;
		}

		bool rejectsNull = schema.Enum is { Count: > 0 } values && !values.Any(value => value.IsJsonNullSentinel());
		if (rejectsNull)
			schema.Enum!.Add(JsonNullSentinel.JsonNull);
	}

	private static JsonNode? RemoveExtension(OpenApiSchema schema, string key) =>
		schema.Extensions is not null && schema.Extensions.Remove(key, out var extension)
			? (extension as JsonNodeExtension)?.Node
			: null;

	/// <summary>
	/// Collects the schemas, the references to schemas and the extensions of a document.
	/// </summary>
	private sealed class SchemaCollector : OpenApiVisitorBase
	{
		public HashSet<OpenApiSchema> Schemas { get; } = [];
		public HashSet<JsonSchemaReference> References { get; } = [];
		public List<IDictionary<string, IOpenApiExtension>> Extensions { get; } = [];

		public static SchemaCollector Collect(OpenApiDocument document)
		{
			var collector = new SchemaCollector();
			new OpenApiWalker(collector).Walk(document);
			return collector;
		}

		public override void Visit(IOpenApiSchema schema)
		{
			if (schema is OpenApiSchemaReference reference && References.Add(reference.Reference))
				AddExtensions(reference.Reference.Extensions);

			bool isNewDefinition = schema is OpenApiSchema definition && Schemas.Add(definition);
			if (!isNewDefinition)
				return;

			AddExtensions(schema.Extensions);
			foreach (var child in GetChildren((OpenApiSchema)schema))
				Visit(child);
		}

		public override void Visit(IOpenApiReferenceHolder reference)
		{
			if (reference is OpenApiSchemaReference schema)
				Visit((IOpenApiSchema)schema);
		}

		/// <summary>
		/// Returns all the schemas inside a schema. The walker of the library skips some of them, such as "if".
		/// </summary>
		private static IEnumerable<IOpenApiSchema> GetChildren(OpenApiSchema schema)
		{
			IOpenApiSchema?[] single =
			[
				schema.Items, schema.Not, schema.AdditionalProperties, schema.UnevaluatedPropertiesSchema, schema.Contains,
				schema.PropertyNames, schema.ContentSchema, schema.If, schema.Then, schema.Else
			];
			IDictionary<string, IOpenApiSchema>?[] maps =
				[schema.Properties, schema.PatternProperties, schema.DependentSchemas, schema.Definitions];
			IList<IOpenApiSchema>?[] lists = [schema.AllOf, schema.AnyOf, schema.OneOf];

			return single
				.Concat(maps.SelectMany(map => map?.Values ?? Enumerable.Empty<IOpenApiSchema>()))
				.Concat(lists.SelectMany(list => list ?? []))
				.OfType<IOpenApiSchema>();
		}

		public override void Visit(IOpenApiExtensible element) => AddExtensions(element.Extensions);

		private void AddExtensions(IDictionary<string, IOpenApiExtension>? extensions)
		{
			if (extensions is { Count: > 0 })
				Extensions.Add(extensions);
		}
	}
}
