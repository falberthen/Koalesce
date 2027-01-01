namespace Koalesce.Services.ConflictResolution;

/// <summary>
/// Makes the implicit values of discriminators explicit.
/// </summary>
internal static class DiscriminatorMappings
{
	/// <summary>
	/// Maps the schema names that each discriminator accepts implicitly.
	/// </summary>
	public static void Expand(JsonObject specification)
	{
		var schemas = specification[OpenApiConstants.Components]?[OpenApiConstants.Schemas] as JsonObject ?? [];
		var names = schemas.Where(schema => schema.Value is JsonObject)
			.ToDictionary(schema => schema.Value!.AsObject(), schema => schema.Key);
		var derived = schemas
			.SelectMany(schema => GetReferencedSchemas(schema.Value, OpenApiConstants.AllOf), (schema, parent) => (Parent: parent, schema.Key))
			.ToLookup(schema => schema.Parent, schema => schema.Key);

		SpecificationWalker.Visit(specification, (obj, _) =>
		{
			if (obj[OpenApiConstants.Discriminator] is not JsonObject discriminator)
				return;

			var targets = GetReferencedSchemas(obj, OpenApiConstants.OneOf).Concat(GetReferencedSchemas(obj, OpenApiConstants.AnyOf)).ToHashSet();
			if (names.TryGetValue(obj, out string? name))
				AddDerived(name, targets);

			foreach (string target in targets.Where(target => schemas.ContainsKey(target)))
				AddMapping(discriminator, target);
		});

		void AddDerived(string parent, HashSet<string> targets)
		{
			foreach (string child in derived[parent].Where(targets.Add))
				AddDerived(child, targets);
		}
	}

	/// <summary>
	/// Maps a schema name to its schema, unless the name or the schema is already mapped.
	/// </summary>
	private static void AddMapping(JsonObject discriminator, string name)
	{
		if (discriminator[OpenApiConstants.Mapping] is not JsonObject mapping)
			discriminator[OpenApiConstants.Mapping] = mapping = [];

		string reference = ComponentReferences.SchemaPrefix + name;
		if (!mapping.ContainsKey(name) && !mapping.Any(entry => ((string?)entry.Value)?.EndsWith(reference) == true))
			mapping[name] = reference;
	}

	/// <summary>
	/// Returns the names of the schemas referenced in a list, such as "oneOf".
	/// </summary>
	private static IEnumerable<string> GetReferencedSchemas(JsonNode? schema, string keyword) =>
		((schema as JsonObject)?[keyword] as JsonArray ?? []).Select(ComponentReferences.GetReferencedSchema).OfType<string>();
}
