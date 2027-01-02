namespace Koalesce.Services;

/// <summary>
/// Corrects the values that prevent Microsoft.OpenApi from reading the rest of a specification.
/// </summary>
internal static class InvalidValues
{
	private static readonly string[] IntegerKeywords =
	[
		OpenApiConstants.MinLength, OpenApiConstants.MaxLength, OpenApiConstants.MinItems,
		OpenApiConstants.MaxItems, OpenApiConstants.MinProperties, OpenApiConstants.MaxProperties
	];

	private static readonly string[] EmptyReferences = ["", "#/"];

	/// <summary>
	/// Removes the invalid values of a specification.
	/// </summary>
	/// <returns>The names of the fields that had them.</returns>
	public static List<string> Remove(JsonObject specification)
	{
		var removedNames = new List<string>();

		SpecificationWalker.Visit(specification, (obj, section) =>
		{
			RemoveOtherValuesFromSchemas(obj, removedNames);

			var invalidKeywords = IntegerKeywords.Where(keyword => obj[keyword] is { } value && !IsInteger(value)).ToList();
			if (obj[OpenApiConstants.AdditionalProperties] is JsonValue additionalProperties && !IsBoolean(additionalProperties))
				invalidKeywords.Add(OpenApiConstants.AdditionalProperties);
			RemoveFields(obj, invalidKeywords, removedNames);

			bool hasEmptyReference = EmptyReferences.Contains(obj.GetText(OpenApiConstants.DollarRef));
			if (hasEmptyReference)
				RemoveFields(obj, [OpenApiConstants.DollarRef], removedNames);

			bool hasCallbackWithoutUrl = section == OpenApiConstants.Callbacks && obj.ContainsKey("");
			if (hasCallbackWithoutUrl)
			{
				obj.Remove("");
				removedNames.Add(OpenApiConstants.Callbacks);
			}
		});

		return removedNames;
	}

	/// <summary>
	/// Adds the slash that is missing at the start of a path.
	/// </summary>
	/// <returns>The original paths.</returns>
	public static List<string> CompletePaths(JsonObject specification)
	{
		if (specification[OpenApiConstants.Paths] is not JsonObject paths)
			return [];

		var incompletePaths = paths
			.Where(path => !path.Key.StartsWith('/') && !paths.ContainsKey($"/{path.Key}"))
			.Where(path => path.Value is JsonObject pathItem && pathItem.Any(field => OlderVersionOutput.IsOperation(field.Key)))
			.Select(path => path.Key)
			.ToList();

		paths.RenameKeys(path => incompletePaths.Contains(path) ? $"/{path}" : path);
		return incompletePaths;
	}

	/// <summary>
	/// Removes the named values that are not schemas, such as a "required" list inside "properties".
	/// </summary>
	private static void RemoveOtherValuesFromSchemas(JsonObject obj, List<string> removedNames)
	{
		foreach (var schemas in BooleanSchemas.Maps.Select(map => obj[map]).OfType<JsonObject>())
			RemoveFields(schemas, schemas.Where(schema => schema.Value is not JsonObject).Select(schema => schema.Key).ToList(), removedNames);
	}

	private static void RemoveFields(JsonObject obj, List<string> names, List<string> removedNames)
	{
		names.ForEach(name => obj.Remove(name));
		removedNames.AddRange(names);
	}

	private static bool IsBoolean(JsonValue value) => bool.TryParse(value.ToString(), out _);

	private static bool IsInteger(JsonNode value) =>
		int.TryParse(value.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out _);
}
