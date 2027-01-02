namespace Koalesce.Services;

/// <summary>
/// Replaces the schemas that are only true or false, which Microsoft.OpenApi does not read.
/// </summary>
internal static class BooleanSchemas
{
	/// <summary>
	/// The fields that have a schema for each name.
	/// </summary>
	public static readonly string[] Maps =
		[OpenApiConstants.Schemas, OpenApiConstants.Properties, OpenApiConstants.PatternProperties, OpenApiConstants.DependentSchemas, OpenApiConstants.Defs];

	private static readonly string[] Lists = [OpenApiConstants.AllOf, OpenApiConstants.AnyOf, OpenApiConstants.OneOf];

	private static readonly string[] Fields =
	[
		OpenApiConstants.Schema, OpenApiConstants.Items, OpenApiConstants.Not, OpenApiConstants.If, OpenApiConstants.Then, OpenApiConstants.Else,
		OpenApiConstants.Contains, OpenApiConstants.PropertyNames, OpenApiConstants.ContentSchema
	];

	/// <summary>
	/// Replaces every true or false schema with an object that has the same meaning.
	/// </summary>
	public static void Replace(JsonObject specification) => SpecificationWalker.Visit(specification, (obj, _) =>
	{
		var schemas = Fields.Select(field => obj[field])
			.Concat(Maps.SelectMany(map => (obj[map] as JsonObject ?? []).Select(schema => schema.Value)))
			.Concat(Lists.SelectMany(list => obj[list] as JsonArray ?? []));

		foreach (var schema in schemas.ToList())
		{
			if (schema?.GetValueKind() == JsonValueKind.True)
				schema.ReplaceWith(new JsonObject());
			else if (schema?.GetValueKind() == JsonValueKind.False)
				schema.ReplaceWith(new JsonObject { [OpenApiConstants.Not] = new JsonObject() });
		}
	});
}
