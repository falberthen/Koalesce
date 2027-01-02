namespace Koalesce.Services.ConflictResolution;

/// <summary>
/// Walks through the objects of an OpenAPI JSON document.
/// </summary>
internal static class SpecificationWalker
{
	// The keys of these objects are user-defined names, not OpenAPI keywords.
	private static readonly HashSet<string> NameMaps =
	[
		OpenApiConstants.Paths, OpenApiConstants.Webhooks, OpenApiConstants.Content, OpenApiConstants.Encoding,
		OpenApiConstants.Properties, OpenApiConstants.PatternProperties, OpenApiConstants.DependentSchemas, OpenApiConstants.Defs, OpenApiConstants.Definitions,
		OpenApiConstants.Schemas, OpenApiConstants.Responses, OpenApiConstants.Parameters, OpenApiConstants.Examples, OpenApiConstants.RequestBodies, OpenApiConstants.Headers,
		OpenApiConstants.SecuritySchemes, OpenApiConstants.Links, OpenApiConstants.Callbacks, OpenApiConstants.PathItems, OpenApiConstants.MediaTypes
	];

	// These values hold user data that may only look like OpenAPI keywords.
	private static readonly HashSet<string> Literals =
		[OpenApiConstants.Example, OpenApiConstants.Default, OpenApiConstants.Enum, OpenApiConstants.Const, OpenApiConstants.Value, OpenApiConstants.Security, OpenApiConstants.Discriminator];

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
				Visit(item, visit, section, isNameMap: false);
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
			else if (!IsLiteral(key, value is JsonArray))
				Visit(value, visit, key, NameMaps.Contains(key));
		}
	}

	/// <summary>
	/// Calls <paramref name="visit"/> for every object inside the extensions of an OpenAPI object.
	/// </summary>
	public static void VisitExtensions(JsonObject obj, Action<JsonObject> visit)
	{
		foreach (var (key, value) in obj.ToList())
		{
			if (key.StartsWith(OpenApiConstants.ExtensionFieldNamePrefix))
				VisitAll(value, visit);
		}
	}

	private static void VisitAll(JsonNode? node, Action<JsonObject> visit)
	{
		if (node is JsonArray array)
		{
			foreach (var item in array)
				VisitAll(item, visit);
		}
		else if (node is JsonObject obj)
		{
			visit(obj);

			foreach (var (_, value) in obj.ToList())
				VisitAll(value, visit);
		}
	}

	/// <summary>
	/// Indicates whether the keys of a field are user-defined names.
	/// </summary>
	public static bool IsNameMap(string key) => NameMaps.Contains(key);

	/// <summary>
	/// Indicates whether an extension field holds user data, such as an example.
	/// </summary>
	public static bool IsUserData(string key) => Literals.Contains(key);

	/// <summary>
	/// Indicates whether a value is user data, which cannot contain OpenAPI objects.
	/// </summary>
	public static bool IsLiteral(string key, bool isArray)
	{
		bool isExtension = key.StartsWith(OpenApiConstants.ExtensionFieldNamePrefix);
		bool isExampleList = key == OpenApiConstants.Examples && isArray;
		return isExtension || isExampleList || Literals.Contains(key);
	}
}
