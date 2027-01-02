namespace Koalesce.Services;

/// <summary>
/// Replaces the references to parts of a path or of a component with a copy, because Microsoft.OpenApi changes their address.
/// </summary>
internal static partial class NestedReferences
{
	// A copy can have other references, and a recursive one never ends.
	private const int MaxNestedReferences = 5;

	/// <summary>
	/// Replaces every reference to a part of a path or of a component. Parts of schemas are kept.
	/// </summary>
	public static void Replace(JsonObject specification) =>
		Replace(specification, specification, address => NestedAddressRegex().IsMatch(address));

	/// <summary>
	/// Replaces the references inside a node whose address meets a condition.
	/// </summary>
	public static void Replace(JsonObject node, JsonObject specification, Func<string, bool> condition)
	{
		for (int i = 0; i < MaxNestedReferences; i++)
		{
			var references = new List<(JsonObject Owner, string Address)>();
			SpecificationWalker.Visit(node, (obj, _) =>
			{
				if (obj.GetText(OpenApiConstants.DollarRef) is { } address && condition(address))
					references.Add((obj, address));
			});

			foreach (var (owner, address) in references)
			{
				if (FindNode(specification, address)?.DeepClone() is JsonObject copy)
					ReplaceWithCopy(owner, copy);
			}
		}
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
	public static JsonNode? FindNode(JsonNode? node, string address)
	{
		foreach (string key in address.Split('/').Skip(1).Select(segment => segment.FromPointerSegment()))
		{
			node = node switch
			{
				JsonObject obj => obj[key],
				JsonArray list when int.TryParse(key, out int index) => list.ElementAtOrDefault(index),
				_ => null
			};
		}

		return node;
	}

	/// <summary>
	/// Matches an address inside a path, or inside a component that is not a schema.
	/// </summary>
	[GeneratedRegex("^#/(paths/|components/(?!schemas/)[^/]+/[^/]+/)")]
	private static partial Regex NestedAddressRegex();
}
