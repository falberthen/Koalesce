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
	public const string DefaultMapping = "defaultMapping";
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

			SpecificationWalker.VisitExtensions(obj, item => RewriteValue(item, OpenApiConstants.DollarRef, visit));
		});

	/// <summary>
	/// Returns the components that the paths and webhooks of a specification use, directly or through other components.
	/// </summary>
	public static HashSet<ComponentKey> FindReachable(JsonObject specification)
	{
		var reachable = new HashSet<ComponentKey>();
		var pending = new Queue<ComponentKey>();
		var components = specification[OpenApiConstants.Components];

		foreach (var (section, value) in specification.ToList())
		{
			if (section != OpenApiConstants.Components)
				Visit(new JsonObject { [section] = value?.DeepClone() }, Collect);
		}

		while (pending.TryDequeue(out var key))
			Visit(components?[key.Kind]?[key.Name], Collect);

		return reachable;

		string Collect(ComponentKey key)
		{
			if (reachable.Add(key))
				pending.Enqueue(key);
			return key.Name;
		}
	}

	/// <summary>
	/// Returns the name of the schema that a node references, or null when it is not a schema reference.
	/// </summary>
	public static string? GetReferencedSchema(JsonNode? node) =>
		(node as JsonObject)?.GetText(OpenApiConstants.DollarRef) is { } reference && reference.StartsWith(SchemaPrefix)
			? reference[SchemaPrefix.Length..].FromPointerSegment()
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
				string name = segments[1].FromPointerSegment();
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
}
