namespace Koalesce.Services.ConflictResolution;

/// <summary>
/// Renames the components with characters that OpenAPI 3.x does not accept, such as spaces and brackets.
/// </summary>
internal static partial class ComponentNames
{
	private const string Separator = "_";

	/// <summary>
	/// Replaces the characters that are not valid in the names and references of components.
	/// </summary>
	/// <returns>The original names that changed.</returns>
	public static List<string> Clean(JsonObject specification)
	{
		var newNames = new Dictionary<ComponentKey, string>();
		var sections = (specification[OpenApiConstants.Components] as JsonObject ?? [])
			.Where(section => section.Value is JsonObject && !section.Key.StartsWith(OpenApiConstants.ExtensionFieldNamePrefix))
			.ToDictionary(section => section.Key, section => section.Value!.AsObject());

		foreach (var (kind, components) in sections)
		{
			foreach (string name in components.Select(component => component.Key).Where(name => InvalidCharactersRegex().IsMatch(name)))
			{
				string cleanName = InvalidCharactersRegex().Replace(name, Separator).Trim(Separator[0]);
				newNames[new(kind, name)] = cleanName.ToUniqueName(newName => components.ContainsKey(newName) || newNames.Any(
					renamed => renamed.Key.Kind == kind && renamed.Value == newName));
			}
		}

		if (newNames.Count == 0)
			return [];

		// A discriminator without a mapping uses the original names as values.
		DiscriminatorMappings.Expand(specification);

		foreach (var (kind, components) in sections)
			components.RenameKeys(name => GetName(new(kind, name)));
		ComponentReferences.Visit(specification, GetName);

		return newNames.Keys.Select(key => key.Name).ToList();

		string GetName(ComponentKey key) => newNames.GetValueOrDefault(key, key.Name);
	}

	/// <summary>
	/// Matches the characters that are not valid. Letters of any language are kept as the source wrote them.
	/// </summary>
	[GeneratedRegex(@"[^\p{L}\p{N}._-]+")]
	private static partial Regex InvalidCharactersRegex();
}
