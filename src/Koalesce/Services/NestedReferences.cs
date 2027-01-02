namespace Koalesce.Services;

/// <summary>
/// Replaces the references to parts of a path or of a component with a copy, because Microsoft.OpenApi changes their address.
/// </summary>
internal static partial class NestedReferences
{
	// A copy can have other references, and a recursive one never ends.
	private const int MaxNestedReferences = 5;

	/// <summary>
	/// Replaces every reference to a part of a path, of an extension or of a component. Parts of schemas are kept.
	/// </summary>
	public static void Replace(JsonObject specification) =>
		Replace(specification, specification, address => NestedAddressRegex().IsMatch(address));

	/// <summary>
	/// Replaces the references of paths and webhooks that have other fields, because the library discards these fields.
	/// </summary>
	public static void ReplacePaths(JsonObject specification)
	{
		string[] sections = [OpenApiConstants.Paths, OpenApiConstants.Webhooks];
		var pathItems = sections
			.SelectMany(section => specification[section] as JsonObject ?? [])
			.Select(path => path.Value)
			.OfType<JsonObject>();

		foreach (var pathItem in pathItems.ToList())
		{
			bool hasOtherFields = pathItem.Any(field => field.Key
				is not (OpenApiConstants.DollarRef or OpenApiConstants.Summary or OpenApiConstants.Description));

			if (hasOtherFields && FindTarget(specification, pathItem) is { } target)
				ReplaceWithCopy(pathItem, target);
		}
	}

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
				AddReference(obj);
				SpecificationWalker.VisitExtensions(obj, AddReference);
			});

			void AddReference(JsonObject obj)
			{
				if (obj.GetText(OpenApiConstants.DollarRef) is { } address && condition(address))
					references.Add((obj, address));
			}

			foreach (var (owner, address) in references)
			{
				if (FindNode(specification, address) is JsonObject target)
					ReplaceWithCopy(owner, target);
			}
		}
	}

	/// <summary>
	/// Replaces a reference with the fields of its target. The fields next to the reference take precedence.
	/// </summary>
	public static void ReplaceWithCopy(JsonObject reference, JsonObject target) =>
		MoveFields(target.DeepClone().AsObject(), reference);

	/// <summary>
	/// Moves the fields of a copy to the reference that it replaces.
	/// </summary>
	public static void MoveFields(JsonObject copy, JsonObject reference)
	{
		reference.Remove(OpenApiConstants.DollarRef);

		foreach (var (key, value) in copy.ToList())
		{
			copy.Remove(key);
			reference.TryAdd(key, value);
		}
	}

	/// <summary>
	/// Returns the object that a reference points to, or null when it does not exist.
	/// </summary>
	public static JsonObject? FindTarget(JsonObject specification, JsonNode? reference) =>
		(reference as JsonObject)?.GetText(OpenApiConstants.DollarRef) is { } address ? FindNode(specification, address) as JsonObject : null;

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
	/// Matches an address inside a path, an extension, a component that is not a schema, or a section that OpenAPI does not define.
	/// </summary>
	[GeneratedRegex("^#/(paths/|x-|components/((?!schemas/)[^/]+/[^/]+/|(?!(schemas|responses|parameters|examples|requestBodies|headers|securitySchemes|links|callbacks|pathItems|mediaTypes)/)))")]
	private static partial Regex NestedAddressRegex();
}
