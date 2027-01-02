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
	public static bool Replace(JsonNode specification) => Replace(specification, specification, IsNested);

	/// <summary>
	/// Replaces the references inside a node whose address meets a condition.
	/// </summary>
	/// <returns>True when at least one reference was replaced.</returns>
	public static bool Replace(JsonNode node, JsonNode specification, Func<string, bool> condition)
	{
		bool hasReplaced = false;

		for (int i = 0; i < MaxNestedReferences; i++)
		{
			var references = FindReferences(node, condition);
			foreach (var reference in references)
				hasReplaced |= ReplaceWithCopy(reference, specification);
		}

		return hasReplaced;
	}

	private static List<JsonObject> FindReferences(JsonNode node, Func<string, bool> condition)
	{
		var references = new List<JsonObject>();

		SpecificationWalker.Visit(node, (obj, _) =>
		{
			bool mustReplace = obj.GetText(OpenApiConstants.DollarRef) is { } address && condition(address);
			if (mustReplace)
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
		if (FindNode(specification, reference.GetText(OpenApiConstants.DollarRef)!)?.DeepClone() is not JsonObject copy)
			return false;

		ReplaceWithCopy(reference, copy);
		return true;
	}

	/// <summary>
	/// Moves the fields of a copy to the reference. The fields next to the reference take precedence.
	/// </summary>
	public static void ReplaceWithCopy(JsonObject reference, JsonObject copy)
	{
		reference.Remove(OpenApiConstants.DollarRef);

		foreach (var (key, value) in copy.ToList())
		{
			copy.Remove(key);
			reference.TryAdd(key, value);
		}
	}

	/// <summary>
	/// Returns the node at an address such as "#/paths/~1orders/get", or null when it does not exist.
	/// </summary>
	public static JsonNode? FindNode(JsonNode specification, string address)
	{
		JsonNode? node = specification;

		foreach (string segment in address.Split('/').Skip(1))
		{
			string key = segment.FromPointerSegment();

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
