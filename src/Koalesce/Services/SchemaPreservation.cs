namespace Koalesce.Services;

/// <summary>
/// Preserves schema details that Microsoft.OpenApi discards when it reads a document.
/// </summary>
internal static class SchemaPreservation
{
	private const string NullableMark = "x-koalesce-nullable";
	private const string ConstMark = "x-koalesce-const";

	/// <summary>
	/// Marks nullable schemas without a type and constants that are not text.
	/// </summary>
	/// <returns>True when at least one schema was marked.</returns>
	public static bool Mark(JsonNode? specification)
	{
		bool marked = false;

		SpecificationWalker.Visit(specification, (obj, _) =>
		{
			if (obj[OpenApiConstants.Const] is { } constant && constant.GetValueKind() != JsonValueKind.String)
			{
				obj.Remove(OpenApiConstants.Const);
				obj[ConstMark] = constant;
				marked = true;
			}

			if (!obj.ContainsKey(OpenApiConstants.Type) && !obj.ContainsKey(OpenApiConstants.DollarRef) && (IsTrue(obj[OpenApiConstants.Nullable]) || IsTrue(obj[OpenApiConstants.NullableExtension])))
			{
				obj[NullableMark] = true;
				marked = true;
			}
		});

		return marked;
	}

	/// <summary>
	/// Replaces the marks with the syntax of the given version.
	/// </summary>
	public static void Restore(OpenApiDocument document, OpenApiSpecVersion version)
	{
		var collector = new SchemaCollector();
		new OpenApiWalker(collector).Walk(document);

		foreach (var schema in collector.Schemas)
		{
			if (RemoveMark(schema, ConstMark) is { } constant)
			{
				if (version < OpenApiSpecVersion.OpenApi3_1)
					schema.Enum = [constant];
				else
					AddKeyword(schema, OpenApiConstants.Const, constant);
			}

			if (RemoveMark(schema, NullableMark) is null)
				continue;

			if (version == OpenApiSpecVersion.OpenApi2_0)
				AddKeyword(schema, OpenApiConstants.NullableExtension, true);
			else if (version == OpenApiSpecVersion.OpenApi3_0)
				AddKeyword(schema, OpenApiConstants.Nullable, true);
			else
				AllowNull(schema);
		}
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

		if (schema.Enum is { Count: > 0 } && !schema.Enum.Any(value => value.IsJsonNullSentinel()))
			schema.Enum.Add(JsonNullSentinel.JsonNull);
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
	/// Removes a mark from a schema.
	/// </summary>
	/// <returns>The value of the mark, or null when the schema does not have it.</returns>
	private static JsonNode? RemoveMark(OpenApiSchema schema, string mark) =>
		schema.Extensions is not null && schema.Extensions.Remove(mark, out var extension)
			? (extension as JsonNodeExtension)?.Node
			: null;

	/// <summary>
	/// Indicates whether a node is the boolean true.
	/// </summary>
	private static bool IsTrue(JsonNode? node) => node is JsonValue value && value.TryGetValue(out bool result) && result;

	/// <summary>
	/// Collects the schemas of a document.
	/// </summary>
	private sealed class SchemaCollector : OpenApiVisitorBase
	{
		public HashSet<OpenApiSchema> Schemas { get; } = [];

		public override void Visit(IOpenApiSchema schema)
		{
			if (schema is OpenApiSchema definition)
				Schemas.Add(definition);
		}
	}
}
