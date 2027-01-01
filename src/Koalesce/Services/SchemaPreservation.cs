namespace Koalesce.Services;

/// <summary>
/// Preserves values that Microsoft.OpenApi discards when it reads or writes a document.
/// </summary>
internal static class SchemaPreservation
{
	// These keys hold the original values during the merge, until they are restored.
	private const string PreservedNullableKey = "x-koalesce-nullable";
	private const string PreservedConstKey = "x-koalesce-const";
	private const string PreservedDefaultKey = "x-koalesce-default";
	private const string PreservedExampleKey = "x-koalesce-example";

	// Parameters, headers, request bodies and responses have these fields, and schemas do not.
	private static readonly string[] NonSchemaFields = [OpenApiConstants.In, OpenApiConstants.Schema, OpenApiConstants.Content];

	/// <summary>
	/// Preserves the constants, defaults, examples and nullable schemas that the library would discard.
	/// </summary>
	/// <returns>True when at least one value was preserved.</returns>
	public static bool Preserve(JsonNode? specification, OpenApiSpecVersion version)
	{
		bool isVersion31OrLater = version >= OpenApiSpecVersion.OpenApi3_1;
		bool hasPreserved = false;

		SpecificationWalker.Visit(specification, (obj, _) =>
		{
			hasPreserved |= PreserveConstant(obj);
			hasPreserved |= PreserveEmptyObject(obj, OpenApiConstants.Default, PreservedDefaultKey);
			hasPreserved |= PreserveEmptyObject(obj, OpenApiConstants.Example, PreservedExampleKey);
			hasPreserved |= PreserveOptionExamples(obj);
			hasPreserved |= RemoveDefaultXmlFlags(obj);

			// OpenAPI 3.1 removed "nullable", but many documents still use it.
			if (isVersion31OrLater)
				hasPreserved |= PreserveRemovedNullable(obj);

			hasPreserved |= PreserveUntypedNullable(obj);
			hasPreserved |= FillMissingScopes(obj);
		});

		return hasPreserved;
	}

	/// <summary>
	/// Preserves a constant that is not text.
	/// </summary>
	private static bool PreserveConstant(JsonObject schema)
	{
		var constant = schema[OpenApiConstants.Const];
		bool isDiscarded = constant is not null && constant.GetValueKind() != JsonValueKind.String;

		return isDiscarded && Rename(schema, OpenApiConstants.Const, PreservedConstKey);
	}

	/// <summary>
	/// Preserves a value that is an empty object.
	/// </summary>
	private static bool PreserveEmptyObject(JsonObject obj, string key, string preservedKey)
	{
		bool isEmptyObject = obj[key] is JsonObject { Count: 0 };
		return isEmptyObject && Rename(obj, key, preservedKey);
	}

	/// <summary>
	/// Preserves the examples in a choice between simple types, which the library reads as a list of types.
	/// </summary>
	private static bool PreserveOptionExamples(JsonObject schema)
	{
		var choices = new[] { schema[OpenApiConstants.AnyOf], schema[OpenApiConstants.OneOf] }.OfType<JsonArray>();
		var options = choices.SelectMany(choice => choice.OfType<JsonObject>());
		bool hasPreserved = false;

		foreach (var option in options)
			hasPreserved |= Rename(option, OpenApiConstants.Example, PreservedExampleKey);

		return hasPreserved;
	}

	/// <summary>
	/// Removes the XML flags that are false, which the library writes in OpenAPI 3.2 as an element without a name.
	/// </summary>
	private static bool RemoveDefaultXmlFlags(JsonObject schema)
	{
		if (schema[OpenApiConstants.Xml] is not JsonObject xml)
			return false;

		bool hasAttributeFlag = IsFalse(xml[OpenApiConstants.Attribute]) && xml.Remove(OpenApiConstants.Attribute);
		bool hasWrappedFlag = IsFalse(xml[OpenApiConstants.Wrapped]) && xml.Remove(OpenApiConstants.Wrapped);

		return hasAttributeFlag || hasWrappedFlag;
	}

	/// <summary>
	/// Preserves the "nullable" keyword in the versions that no longer have it.
	/// </summary>
	private static bool PreserveRemovedNullable(JsonObject schema)
	{
		bool isNullable = IsTrue(schema[OpenApiConstants.Nullable]);
		bool hasKeyword = isNullable || IsFalse(schema[OpenApiConstants.Nullable]);
		bool isSchema = !NonSchemaFields.Any(schema.ContainsKey);
		if (!hasKeyword || !isSchema)
			return false;

		schema.Remove(OpenApiConstants.Nullable);

		if (isNullable)
		{
			schema[PreservedNullableKey] = true;
			WrapReference(schema);
		}

		return true;
	}

	/// <summary>
	/// Preserves the nullable schemas without a type, which the library reads as not nullable.
	/// </summary>
	private static bool PreserveUntypedNullable(JsonObject schema)
	{
		bool isNullable = IsTrue(schema[OpenApiConstants.Nullable]) || IsTrue(schema[OpenApiConstants.NullableExtension]);
		bool hasType = schema.ContainsKey(OpenApiConstants.Type);
		bool isReference = schema.ContainsKey(OpenApiConstants.DollarRef);
		bool isSchema = !NonSchemaFields.Any(schema.ContainsKey);

		if (!isNullable || !isSchema || hasType || isReference)
			return false;

		schema[PreservedNullableKey] = true;
		return true;
	}

	/// <summary>
	/// Writes an empty list in the security requirements without scopes, which the library discards.
	/// </summary>
	private static bool FillMissingScopes(JsonObject obj)
	{
		if (obj[OpenApiConstants.Security] is not JsonArray requirements)
			return false;

		bool hasFilled = false;

		foreach (var requirement in requirements.OfType<JsonObject>())
		{
			var schemesWithoutScopes = requirement.Where(scheme => scheme.Value is not JsonArray).Select(scheme => scheme.Key).ToList();

			foreach (string scheme in schemesWithoutScopes)
				requirement[scheme] = new JsonArray();

			hasFilled |= schemesWithoutScopes.Count > 0;
		}

		return hasFilled;
	}

	/// <summary>
	/// Moves a value to another key.
	/// </summary>
	/// <returns>True when the object has the value.</returns>
	private static bool Rename(JsonObject obj, string key, string newKey)
	{
		if (!obj.Remove(key, out var value))
			return false;

		obj[newKey] = value;
		return true;
	}

	/// <summary>
	/// Restores the preserved values with the syntax of the given version.
	/// </summary>
	public static void Restore(OpenApiDocument document, OpenApiSpecVersion version)
	{
		var collector = new SchemaCollector();
		new OpenApiWalker(collector).Walk(document);

		foreach (var extensions in collector.Extensions)
		{
			RestoreKeyword(extensions, PreservedDefaultKey, OpenApiConstants.Default);
			RestoreKeyword(extensions, PreservedExampleKey, OpenApiConstants.Example);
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

	/// <summary>
	/// Restores a constant, or writes it as a list with one value in the versions without constants.
	/// </summary>
	private static void RestoreConstant(OpenApiSchema schema, bool supportsConstants)
	{
		var constant = RemovePreserved(schema, PreservedConstKey);
		if (constant is null)
			return;

		if (supportsConstants)
			AddKeyword(schema, OpenApiConstants.Const, constant);
		else
			schema.Enum = [constant];
	}

	/// <summary>
	/// Restores a nullable schema.
	/// </summary>
	private static void RestoreNullable(OpenApiSchema schema, OpenApiSpecVersion version)
	{
		bool isNullable = RemovePreserved(schema, PreservedNullableKey) is not null;
		if (!isNullable)
			return;

		if (version == OpenApiSpecVersion.OpenApi2_0)
			AddKeyword(schema, OpenApiConstants.NullableExtension, true);
		else if (version == OpenApiSpecVersion.OpenApi3_0)
			AddKeyword(schema, OpenApiConstants.Nullable, true);
		else
			AllowNull(schema);
	}

	/// <summary>
	/// Writes a preserved value under its own keyword.
	/// </summary>
	private static void RestoreKeyword(IDictionary<string, IOpenApiExtension> extensions, string preservedKey, string keyword)
	{
		if (extensions.Remove(preservedKey, out var value))
			extensions[keyword] = value;
	}

	/// <summary>
	/// Keeps the unrecognized keywords of all schemas under their own names.
	/// </summary>
	public static void KeepUnrecognizedKeywords(OpenApiDocument document)
	{
		var collector = new SchemaCollector();
		new OpenApiWalker(collector).Walk(document);

		foreach (var schema in collector.Schemas)
			KeepUnrecognizedKeywords(schema);
	}

	/// <summary>
	/// Moves the unrecognized keywords of a schema to its extensions.
	/// </summary>
	private static void KeepUnrecognizedKeywords(OpenApiSchema schema)
	{
		foreach (var (keyword, value) in schema.UnrecognizedKeywords ?? new Dictionary<string, JsonNode>())
			AddKeyword(schema, keyword, value);

		schema.UnrecognizedKeywords = null;
	}

	/// <summary>
	/// Moves a reference into "allOf", because the library discards unknown keywords next to it.
	/// </summary>
	private static void WrapReference(JsonObject schema)
	{
		if (!schema.Remove(OpenApiConstants.DollarRef, out var reference))
			return;

		if (schema[OpenApiConstants.AllOf] is not JsonArray allOf)
			schema[OpenApiConstants.AllOf] = allOf = [];

		allOf.Add(new JsonObject { [OpenApiConstants.DollarRef] = reference });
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

		bool hasValues = schema.Enum is { Count: > 0 };
		bool hasNullValue = hasValues && schema.Enum!.Any(value => value.IsJsonNullSentinel());
		if (hasValues && !hasNullValue)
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

	/// <summary>
	/// Removes a preserved value from a schema.
	/// </summary>
	/// <returns>The preserved value, or null when the schema does not have it.</returns>
	private static JsonNode? RemovePreserved(OpenApiSchema schema, string key) =>
		schema.Extensions is not null && schema.Extensions.Remove(key, out var extension)
			? (extension as JsonNodeExtension)?.Node
			: null;

	/// <summary>
	/// Indicates whether a node is the boolean true.
	/// </summary>
	private static bool IsTrue(JsonNode? node) => node?.GetValueKind() == JsonValueKind.True;

	/// <summary>
	/// Indicates whether a node is the boolean false.
	/// </summary>
	private static bool IsFalse(JsonNode? node) => node?.GetValueKind() == JsonValueKind.False;

	/// <summary>
	/// Collects the schemas and the extensions of a document.
	/// </summary>
	private sealed class SchemaCollector : OpenApiVisitorBase
	{
		public HashSet<OpenApiSchema> Schemas { get; } = [];
		public List<IDictionary<string, IOpenApiExtension>> Extensions { get; } = [];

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
