namespace Koalesce.Services;

/// <summary>
/// Gives a name to the parts of schemas that are referenced, such as "#/definitions/Order/properties/item".
/// </summary>
internal static class ReferencedParts
{
	/// <summary>
	/// Copies the referenced parts to the named schemas and updates the references.
	/// </summary>
	/// <param name="specification">The document that has the references.</param>
	/// <param name="schemas">The named schemas of the document.</param>
	/// <param name="prefix">The start of the address of a named schema.</param>
	/// <param name="isMoved">Receives the path of a part inside its schema and indicates whether the part is copied. By default, all are.</param>
	/// <param name="prepareCopy">Changes the copy of a part.</param>
	public static void Move(JsonObject specification, JsonObject schemas, string prefix,
		Func<string[], bool>? isMoved = null, Action<JsonObject>? prepareCopy = null)
	{
		var names = new Dictionary<string, string>();
		var copies = new List<KeyValuePair<string, JsonNode?>>();

		do
		{
			copies.Clear();
			SpecificationWalker.Visit(specification, (obj, _) =>
			{
				string? address = obj.GetText(OpenApiConstants.DollarRef);
				if (address?.StartsWith(prefix) != true)
					return;

				string[] segments = address[prefix.Length..].Split('/');
				bool isPart = segments.Length > 1 && isMoved?.Invoke(segments[1..]) != false;
				if (!isPart)
					return;

				if (!names.ContainsKey(address) && NestedReferences.FindNode(specification, address) is JsonObject part)
				{
					names[address] = GetName(segments).ToUniqueName(name => schemas.ContainsKey(name) || names.ContainsValue(name));
					var copy = part.DeepClone().AsObject();
					prepareCopy?.Invoke(copy);
					copies.Add(new(names[address], copy));
				}

				if (names.TryGetValue(address, out string? partName))
					obj[OpenApiConstants.DollarRef] = prefix + partName;
			});

			// A copy can reference other parts.
			foreach (var (name, copy) in copies)
				schemas[name] = copy;
		}
		while (copies.Count > 0);
	}

	/// <summary>
	/// Returns a name such as "Order_Item" for the definition "Item" of the schema "Order".
	/// </summary>
	private static string GetName(string[] segments) =>
		$"{segments[0].FromPointerSegment()}_{segments[^1].FromPointerSegment().CleanName()}";
}
