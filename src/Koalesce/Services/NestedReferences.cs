namespace Koalesce.Services;

/// <summary>
/// Replaces the references to parts of a path or of a component with a copy, because Microsoft.OpenApi changes their address.
/// </summary>
internal static class NestedReferences
{
	private const string PathPrefix = $"#/{OpenApiConstants.Paths}/";
	private const string ComponentPrefix = $"#/{OpenApiConstants.Components}/";
	private const string SchemaPrefix = $"{ComponentPrefix}{OpenApiConstants.Schemas}/";

	// A copy can have other references, and a recursive one never ends.
	private const int MaxNestedReferences = 5;

	/// <summary>
	/// Replaces every reference to a part of a path or of a component. Parts of schemas are kept.
	/// </summary>
	/// <returns>True when at least one reference was replaced.</returns>
	public static bool Replace(JsonNode specification)
	{
		bool hasReplaced = false;

		for (int i = 0; i < MaxNestedReferences; i++)
		{
			var references = FindReferences(specification);
			foreach (var reference in references)
				hasReplaced |= ReplaceWithCopy(reference, specification);
		}

		return hasReplaced;
	}

	private static List<JsonObject> FindReferences(JsonNode specification)
	{
		var references = new List<JsonObject>();

		SpecificationWalker.Visit(specification, (obj, _) =>
		{
			bool isNestedReference = GetReference(obj) is { } address && IsNested(address);
			if (isNestedReference)
				references.Add(obj);
		});

		return references;
	}

	private static bool IsNested(string address)
	{
		// The address of a component is "#/components/{kind}/{name}".
		const int componentSegmentCount = 4;

		bool isComponent = address.StartsWith(ComponentPrefix) && !address.StartsWith(SchemaPrefix);
		bool isComponentPart = isComponent && address.Split('/').Length > componentSegmentCount;

		return isComponentPart || address.StartsWith(PathPrefix);
	}

	private static bool ReplaceWithCopy(JsonObject reference, JsonNode specification)
	{
		if (FindNode(specification, GetReference(reference)!)?.DeepClone() is not JsonObject copy)
			return false;

		reference.Remove(OpenApiConstants.DollarRef);

		foreach (var (key, value) in copy.ToList())
		{
			copy.Remove(key);
			reference.TryAdd(key, value);
		}

		return true;
	}

	private static string? GetReference(JsonObject obj) =>
		obj[OpenApiConstants.DollarRef] is JsonValue value && value.TryGetValue(out string? reference) ? reference : null;

	/// <summary>
	/// Returns the node at an address such as "#/paths/~1orders/get", or null when it does not exist.
	/// </summary>
	private static JsonNode? FindNode(JsonNode specification, string address)
	{
		JsonNode? node = specification;

		foreach (string segment in address.Split('/').Skip(1))
		{
			string key = Uri.UnescapeDataString(segment).Replace("~1", "/").Replace("~0", "~");

			node = node switch
			{
				JsonObject obj => obj[key],
				JsonArray list => int.TryParse(key, out int index) ? list.ElementAtOrDefault(index) : null,
				_ => null
			};
		}

		return node;
	}
}
