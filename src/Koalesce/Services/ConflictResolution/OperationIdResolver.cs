namespace Koalesce.Services.ConflictResolution;

/// <summary>
/// Gives a unique id to the operations of all sources and updates the links to them.
/// </summary>
internal static class OperationIdResolver
{
	private const string PathPrefix = "#/paths/";

	/// <summary>
	/// Renames the operation ids, and the links to them, in the given sources.
	/// </summary>
	public static void Resolve(IReadOnlyList<LoadedSource> sources)
	{
		var usedIds = new HashSet<string>();
		foreach (var source in sources)
			UpdateLinks(source, RenameOperations(source, usedIds));
	}

	/// <summary>
	/// Renames the operations of a source.
	/// </summary>
	/// <returns>The new id of each original id.</returns>
	private static Dictionary<string, string> RenameOperations(LoadedSource source, HashSet<string> usedIds)
	{
		var newIds = new Dictionary<string, string>();

		SpecificationWalker.Visit(source.Specification, (obj, section) =>
		{
			if (section == OpenApiConstants.Links || GetText(obj, OpenApiConstants.OperationId) is not { Length: > 0 } id)
				return;

			if (!newIds.TryGetValue(id, out string? newId))
				newIds[id] = newId = CreateUniqueId(source, id, usedIds);
			obj[OpenApiConstants.OperationId] = newId;
		});

		return newIds;
	}

	/// <summary>
	/// Points the links of a source to the new operation ids and paths.
	/// </summary>
	private static void UpdateLinks(LoadedSource source, Dictionary<string, string> newIds)
	{
		SpecificationWalker.Visit(source.Specification, (obj, section) =>
		{
			if (section != OpenApiConstants.Links)
				return;

			if (GetText(obj, OpenApiConstants.OperationId) is { } id && newIds.TryGetValue(id, out string? newId))
				obj[OpenApiConstants.OperationId] = newId;

			if (source.HasVirtualPrefix && GetText(obj, OpenApiConstants.OperationRef) is { } reference && reference.StartsWith(PathPrefix))
			{
				string virtualPrefix = $"/{source.Options.VirtualPrefix!.Trim('/')}".Replace("~", "~0").Replace("/", "~1");
				obj[OpenApiConstants.OperationRef] = PathPrefix + virtualPrefix + reference[PathPrefix.Length..];
			}
		});
	}

	/// <summary>
	/// Prefixes an id when its source has a virtual prefix or when another source already uses it.
	/// </summary>
	private static string CreateUniqueId(LoadedSource source, string id, HashSet<string> usedIds)
	{
		if (!source.HasVirtualPrefix && usedIds.Add(id))
			return id;

		string prefix = source.HasVirtualPrefix
			? source.Options.VirtualPrefix!.Replace("/", "").Replace("-", "")
			: source.NamePrefix;
		string baseId = $"{prefix}_{id}";

		string uniqueId = baseId;
		for (int suffix = 1; !usedIds.Add(uniqueId); suffix++)
			uniqueId = $"{baseId}_{suffix}";

		return uniqueId;
	}

	/// <summary>
	/// Returns the text of a property, or null when it is not a text.
	/// </summary>
	private static string? GetText(JsonObject obj, string key) =>
		obj[key] is JsonValue value && value.TryGetValue(out string? text) ? text : null;
}
