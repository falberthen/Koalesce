namespace Koalesce.Services.ConflictResolution;

/// <summary>
/// Walks through the objects of an OpenAPI JSON document.
/// </summary>
internal static class SpecificationWalker
{
	// The keys of these objects are user-defined names, not OpenAPI keywords.
	private static readonly HashSet<string> NameMaps =
	[
		"paths", "webhooks", "content", "encoding",
		"properties", "patternProperties", "dependentSchemas", "$defs", "definitions",
		"schemas", "responses", "parameters", "examples", "requestBodies", "headers",
		"securitySchemes", ComponentKinds.Links, "callbacks", "pathItems", "mediaTypes"
	];

	// These values hold user data that may only look like OpenAPI keywords.
	private static readonly HashSet<string> Literals =
		["example", "default", "enum", "const", "value", "security", "discriminator"];

	/// <summary>
	/// Calls <paramref name="visit"/> for each OpenAPI object, with the name of the section that contains it.
	/// </summary>
	public static void Visit(JsonNode? node, Action<JsonObject, string?> visit) => Visit(node, visit, null, isNameMap: false);

	/// <summary>
	/// Visits a node and its children. A name map has user-defined names as keys.
	/// </summary>
	private static void Visit(JsonNode? node, Action<JsonObject, string?> visit, string? section, bool isNameMap)
	{
		if (node is JsonArray array)
		{
			foreach (var item in array)
				Visit(item, visit, null, isNameMap: false);
			return;
		}

		if (node is not JsonObject obj)
			return;

		if (!isNameMap)
			visit(obj, section);

		foreach (var (key, value) in obj.ToList())
		{
			if (isNameMap)
				Visit(value, visit, section, isNameMap: false);
			else if (!IsLiteral(key, value))
				Visit(value, visit, key, NameMaps.Contains(key));
		}
	}

	/// <summary>
	/// Indicates whether a value is user data, which cannot contain OpenAPI objects.
	/// </summary>
	private static bool IsLiteral(string key, JsonNode? value) =>
		Literals.Contains(key) || key.StartsWith("x-") || (key == "examples" && value is JsonArray);
}
