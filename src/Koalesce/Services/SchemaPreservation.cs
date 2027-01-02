namespace Koalesce.Services;

/// <summary>
/// Preserves values that Microsoft.OpenApi discards when it reads or writes a document.
/// </summary>
internal static class SchemaPreservation
{
	private const string NullableKey = KoalesceConstants.PreservedKeyPrefix + OpenApiConstants.Nullable;

	// Parameters, headers, request bodies and responses have these fields, and schemas do not.
	private static readonly string[] NonSchemaFields = [OpenApiConstants.In, OpenApiConstants.Schema, OpenApiConstants.Content];

	private static readonly (string Exclusive, string Limit)[] Limits =
	[
		(OpenApiConstants.ExclusiveMinimum, OpenApiConstants.Minimum),
		(OpenApiConstants.ExclusiveMaximum, OpenApiConstants.Maximum)
	];

	/// <summary>
	/// Preserves the constants, defaults, examples and nullable schemas that the library would discard.
	/// </summary>
	/// <param name="specification">The specification to change.</param>
	/// <param name="isVersion31OrLater">True when the version of the specification no longer has the "nullable" keyword.</param>
	public static void Preserve(JsonObject specification, bool isVersion31OrLater) => SpecificationWalker.Visit(specification, (obj, _) =>
	{
		if (obj[OpenApiConstants.Const] is { } constant && constant.GetValueKind() != JsonValueKind.String)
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
			RemoveDefaultFlags(xml);

		if (isVersion31OrLater)
			PreserveRemovedNullable(obj);
		else
			ConvertNumericLimits(obj);

		if (IsUntypedNullable(obj))
			obj[NullableKey] = true;

		if (obj[OpenApiConstants.Security] is JsonArray requirements)
			FillMissingScopes(requirements);
	});

	/// <summary>
	/// Indicates whether a schema is nullable and has no type, which the library reads as not nullable.
	/// </summary>
	private static bool IsUntypedNullable(JsonObject schema)
	{
		bool isNullable = IsTrue(schema[OpenApiConstants.Nullable]) || IsTrue(schema[OpenApiConstants.NullableExtension]);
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

		schema.Remove(OpenApiConstants.Nullable, out var nullable);
		if (!IsTrue(nullable))
			return;

		schema[NullableKey] = true;

		// The library discards unknown keywords next to a reference.
		if (!schema.Remove(OpenApiConstants.DollarRef, out var reference))
			return;

		if (schema[OpenApiConstants.AllOf] is not JsonArray parts)
			schema[OpenApiConstants.AllOf] = parts = [];
		parts.Add(new JsonObject { [OpenApiConstants.DollarRef] = reference });
	}

	/// <summary>
	/// Replaces the exclusive limits that are numbers, which the library rejects before OpenAPI 3.1.
	/// </summary>
	private static void ConvertNumericLimits(JsonObject schema)
	{
		foreach (var (exclusive, limit) in Limits)
		{
			bool isNumber = schema[exclusive]?.GetValueKind() == JsonValueKind.Number;
			if (!isNumber)
				continue;

			schema.Remove(exclusive, out var exclusiveValue);

			// With both limits, only the most restrictive one has an effect.
			bool isMinimum = limit == OpenApiConstants.Minimum;
			bool isOtherStricter = schema[limit] is { } otherValue && IsStricter(otherValue, exclusiveValue!, isMinimum);
			if (isOtherStricter)
				continue;

			schema[limit] = exclusiveValue;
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
	/// Removes the XML flags that are false, which the library writes in OpenAPI 3.2 as an element without a name.
	/// </summary>
	private static void RemoveDefaultFlags(JsonObject xml)
	{
		foreach (string flag in new[] { OpenApiConstants.Attribute, OpenApiConstants.Wrapped })
		{
			if (!IsTrue(xml[flag]))
				xml.Remove(flag);
		}
	}

	/// <summary>
	/// Restores the keywords inside "definitions", which the library copies without reading.
	/// </summary>
	public static void RestoreDefinitions(JsonObject specification) => SpecificationWalker.Visit(specification, (obj, _) =>
	{
		if (obj[OpenApiConstants.Definitions] is JsonObject definitions)
			SpecificationWalker.Visit(definitions, (schema, _) => schema.RenameKeys(key => key.Replace(KoalesceConstants.PreservedKeyPrefix, "")));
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

	private static void Preserve(JsonObject obj, string keyword)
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

		bool isVersion31OrLater = version >= OpenApiSpecVersion.OpenApi3_1;

		foreach (var schema in collector.Schemas)
		{
			if (isVersion31OrLater)
				KeepUnrecognizedKeywords(schema);
			else
				schema.UnrecognizedKeywords = null;

			RestoreConstant(schema, isVersion31OrLater);
			RestoreNullable(schema, version);
		}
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
			AddKeyword(schema, OpenApiConstants.Const, constant);
		else
			schema.Enum = [constant];
	}

	private static void RestoreNullable(OpenApiSchema schema, OpenApiSpecVersion version)
	{
		if (RemoveExtension(schema, NullableKey) is null)
			return;

		if (version == OpenApiSpecVersion.OpenApi2_0)
			AddKeyword(schema, OpenApiConstants.NullableExtension, true);
		else if (version == OpenApiSpecVersion.OpenApi3_0)
			AddKeyword(schema, OpenApiConstants.Nullable, true);
		else
			AllowNull(schema);
	}

	/// <summary>
	/// Keeps the unrecognized keywords of all schemas under their own names.
	/// </summary>
	public static void KeepUnrecognizedKeywords(OpenApiDocument document)
	{
		foreach (var schema in SchemaCollector.Collect(document).Schemas)
			KeepUnrecognizedKeywords(schema);
	}

	private static void KeepUnrecognizedKeywords(OpenApiSchema schema)
	{
		foreach (var (keyword, value) in schema.UnrecognizedKeywords ?? new Dictionary<string, JsonNode>())
			AddKeyword(schema, keyword, value);

		schema.UnrecognizedKeywords = null;
	}

	/// <summary>
	/// Adds null to the values that a schema accepts, without the "nullable" keyword.
	/// </summary>
	private static void AllowNull(OpenApiSchema schema)
	{
		var nullSchema = new OpenApiSchema { Type = JsonSchemaType.Null };

		// The library reads a list of simple types as a single "type".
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

	/// <summary>
	/// Adds a keyword that the library cannot write by itself.
	/// </summary>
	private static void AddKeyword(OpenApiSchema schema, string keyword, JsonNode value)
	{
		schema.Extensions ??= new Dictionary<string, IOpenApiExtension>();
		schema.Extensions[keyword] = new JsonNodeExtension(value);
	}

	private static JsonNode? RemoveExtension(OpenApiSchema schema, string key) =>
		schema.Extensions is not null && schema.Extensions.Remove(key, out var extension)
			? (extension as JsonNodeExtension)?.Node
			: null;

	private static bool IsTrue(JsonNode? node) => node?.GetValueKind() == JsonValueKind.True;

	/// <summary>
	/// Collects the schemas and the extensions of a document.
	/// </summary>
	private sealed class SchemaCollector : OpenApiVisitorBase
	{
		public HashSet<OpenApiSchema> Schemas { get; } = [];
		public List<IDictionary<string, IOpenApiExtension>> Extensions { get; } = [];

		public static SchemaCollector Collect(OpenApiDocument document)
		{
			var collector = new SchemaCollector();
			new OpenApiWalker(collector).Walk(document);
			return collector;
		}

		public override void Visit(IOpenApiSchema schema)
		{
			if (schema is OpenApiSchema definition)
				Schemas.Add(definition);
		}

		public override void Visit(IOpenApiReferenceHolder reference)
		{
			if (reference is OpenApiSchemaReference schema)
				AddExtensions(schema.Reference.Extensions);
		}

		public override void Visit(IOpenApiExtensible element) => AddExtensions(element.Extensions);

		private void AddExtensions(IDictionary<string, IOpenApiExtension>? extensions)
		{
			if (extensions is { Count: > 0 })
				Extensions.Add(extensions);
		}
	}
}
