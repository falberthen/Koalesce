namespace Koalesce.Services;

/// <summary>
/// Replaces the schemas that are only true or false, which Microsoft.OpenApi does not read.
/// </summary>
internal static class BooleanSchemas
{
	private static readonly string[] SchemaMaps =
	[
		OpenApiConstants.Schemas, OpenApiConstants.Properties, OpenApiConstants.PatternProperties,
		OpenApiConstants.DependentSchemas, OpenApiConstants.Defs
	];

	private static readonly string[] SchemaLists = [OpenApiConstants.AllOf, OpenApiConstants.AnyOf, OpenApiConstants.OneOf];

	private static readonly string[] SchemaFields = [OpenApiConstants.Schema, OpenApiConstants.Items, OpenApiConstants.Not];

	/// <summary>
	/// Replaces every true or false schema with an object that has the same meaning.
	/// </summary>
	/// <returns>True when at least one schema was replaced.</returns>
	public static bool Replace(JsonNode? specification)
	{
		bool hasReplaced = false;

		SpecificationWalker.Visit(specification, (obj, _) =>
		{
			foreach (string field in SchemaFields)
				hasReplaced |= ReplaceField(obj, field);

			foreach (string map in SchemaMaps)
			{
				if (obj[map] is not JsonObject schemas)
					continue;

				foreach (string name in schemas.Select(schema => schema.Key).ToList())
					hasReplaced |= ReplaceField(schemas, name);
			}

			foreach (string list in SchemaLists)
			{
				if (obj[list] is JsonArray schemas)
					hasReplaced |= ReplaceItems(schemas);
			}
		});

		return hasReplaced;
	}

	private static bool ReplaceField(JsonObject obj, string field)
	{
		if (CreateSchema(obj[field]) is not { } schema)
			return false;

		obj[field] = schema;
		return true;
	}

	private static bool ReplaceItems(JsonArray schemas)
	{
		bool hasReplaced = false;

		for (int i = 0; i < schemas.Count; i++)
		{
			if (CreateSchema(schemas[i]) is not { } schema)
				continue;

			schemas[i] = schema;
			hasReplaced = true;
		}

		return hasReplaced;
	}

	/// <summary>
	/// Creates a schema that accepts everything for true, and nothing for false.
	/// </summary>
	private static JsonObject? CreateSchema(JsonNode? node) => node?.GetValueKind() switch
	{
		JsonValueKind.True => [],
		JsonValueKind.False => new JsonObject { [OpenApiConstants.Not] = new JsonObject() },
		_ => null
	};
}
