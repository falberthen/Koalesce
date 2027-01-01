namespace Koalesce.Services.ConflictResolution;

/// <summary>
/// Identifies a component by its section and name, such as "schemas" and "Product".
/// </summary>
internal readonly record struct ComponentKey(string Kind, string Name);

/// <summary>
/// Visits every component reference in an OpenAPI JSON document.
/// </summary>
internal static class ComponentReferences
{
	private const string Prefix = "#/components/";
	private const string DefaultMapping = "defaultMapping";
	public const string SchemaPrefix = $"{Prefix}{OpenApiConstants.Schemas}/";

	/// <summary>
	/// Calls <paramref name="visit"/> for each reference and points the reference to the returned name.
	/// </summary>
	public static void Visit(JsonNode? node, Func<ComponentKey, string> visit) =>
		SpecificationWalker.Visit(node, (obj, _) =>
		{
			RewriteValue(obj, OpenApiConstants.DollarRef, visit);

			if (obj[OpenApiConstants.Security] is JsonArray requirements)
				VisitSecurity(requirements, visit);

			if (obj[OpenApiConstants.Discriminator] is JsonObject discriminator)
				VisitDiscriminator(discriminator, visit);

			foreach (var (key, value) in obj.ToList())
			{
				if (key.StartsWith(OpenApiConstants.ExtensionFieldNamePrefix))
					VisitExtension(value, visit);
			}
		});

	/// <summary>
	/// Visits the references inside an extension, which can have any content.
	/// </summary>
	private static void VisitExtension(JsonNode? node, Func<ComponentKey, string> visit)
	{
		if (node is JsonArray array)
		{
			foreach (var item in array)
				VisitExtension(item, visit);
		}
		else if (node is JsonObject obj)
		{
			RewriteValue(obj, OpenApiConstants.DollarRef, visit);

			foreach (var (_, value) in obj.ToList())
				VisitExtension(value, visit);
		}
	}

	/// <summary>
	/// Returns the name of the schema that a node references, or null when it is not a schema reference.
	/// </summary>
	public static string? GetReferencedSchema(JsonNode? node) =>
		node is JsonObject obj && obj[OpenApiConstants.DollarRef] is JsonValue value && value.TryGetValue(out string? reference)
			&& reference.StartsWith(SchemaPrefix)
			? Unescape(reference[SchemaPrefix.Length..])
			: null;

	/// <summary>
	/// Visits the security schemes used by a list of security requirements.
	/// </summary>
	private static void VisitSecurity(JsonArray requirements, Func<ComponentKey, string> visit)
	{
		foreach (var requirement in requirements.OfType<JsonObject>())
			requirement.RenameKeys(name => visit(new ComponentKey(OpenApiConstants.SecuritySchemes, name)));
	}

	/// <summary>
	/// Visits the schemas mapped by a discriminator.
	/// </summary>
	private static void VisitDiscriminator(JsonObject discriminator, Func<ComponentKey, string> visit)
	{
		if (discriminator[OpenApiConstants.Mapping] is JsonObject mapping)
		{
			foreach (var (value, _) in mapping.ToList())
				RewriteValue(mapping, value, visit, NormalizeMapping);
		}

		if (discriminator.ContainsKey(DefaultMapping))
			RewriteValue(discriminator, DefaultMapping, visit, NormalizeMapping);
	}

	/// <summary>
	/// Expands a mapping written as a plain schema name to a full reference.
	/// </summary>
	private static string NormalizeMapping(string target)
	{
		// Microsoft.OpenApi writes the plain name "Cat" as "Cat#/components/schemas/Cat".
		string name = target.Split('#')[0];
		return target == name + SchemaPrefix + name ? SchemaPrefix + name : target;
	}

	/// <summary>
	/// Visits the reference stored in a property and updates it when the component has a new name.
	/// </summary>
	private static void RewriteValue(
		JsonObject obj, string key, Func<ComponentKey, string> visit, Func<string, string>? normalize = null)
	{
		if (obj[key] is not JsonValue value || !value.TryGetValue(out string? original))
			return;

		string reference = normalize?.Invoke(original) ?? original;

		if (reference.StartsWith(Prefix))
		{
			string[] segments = reference[Prefix.Length..].Split('/', 3);
			if (segments.Length > 1)
			{
				string name = Unescape(segments[1]);
				string newName = visit(new ComponentKey(segments[0], name));

				if (newName != name)
				{
					segments[1] = newName;
					reference = Prefix + string.Join('/', segments);
				}
			}
		}

		if (reference != original)
			obj[key] = reference;
	}

	/// <summary>
	/// Decodes a JSON Pointer segment.
	/// </summary>
	private static string Unescape(string segment) =>
		Uri.UnescapeDataString(segment).Replace("~1", "/").Replace("~0", "~");
}
