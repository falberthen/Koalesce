namespace Koalesce.Services.ConflictResolution;

/// <summary>
/// Gives a unique name to each distinct component that shares its name with others across sources.
/// </summary>
internal class ComponentConflictResolver(IOptions<KoalesceOptions> options, ILogger<ComponentConflictResolver> logger)
{
	private readonly KoalesceOptions _options = options.Value;

	/// <summary>
	/// Renames conflicting components, and the references to them, in the given sources.
	/// </summary>
	public void Resolve(IReadOnlyList<LoadedSource> sources, MergeReportBuilder report)
	{
		foreach (var source in sources)
			DiscriminatorMappings.Expand(source.Specification);

		var components = sources.SelectMany(ReadComponents).ToList();
		AssignContracts(components);

		var usedNames = components.Select(c => c.Key).ToHashSet();
		foreach (var sameName in components.GroupBy(c => c.Key).ToList())
			AssignNames(sameName, usedNames, report);

		foreach (var sourceComponents in components.GroupBy(c => c.Source))
			ApplyNames(sourceComponents.Key, sourceComponents.ToDictionary(c => c.Key, c => c.NewName));
	}

	/// <summary>
	/// Reads all components declared by a source.
	/// </summary>
	private static IEnumerable<Component> ReadComponents(LoadedSource source) =>
		from section in source.Components
		from component in section.Value
		select new Component(source, new ComponentKey(section.Key, component.Key), component.Value);

	/// <summary>
	/// Assigns the same contract to components that are equal, including everything they reference.
	/// </summary>
	private static void AssignContracts(List<Component> components)
	{
		var lookup = components.ToDictionary(c => (c.Source, c.Key));
		int previousCount;
		int count = 0;

		// Each pass separates components whose references were separated by the previous one.
		do
		{
			previousCount = count;
			var contracts = new Dictionary<string, int>();

			var assigned = components.ConvertAll(component =>
			{
				var references = component.References
					.Select(key => lookup.TryGetValue((component.Source, key), out var target) ? target.Contract : -1);
				string signature = $"{component.Key}|{string.Join(',', references)}|{component.Content}";

				contracts.TryAdd(signature, contracts.Count);
				return contracts[signature];
			});

			for (int i = 0; i < components.Count; i++)
				components[i].Contract = assigned[i];

			count = contracts.Count;
		}
		while (count != previousCount);
	}

	/// <summary>
	/// Chooses the final name of components that share the same original name.
	/// </summary>
	private void AssignNames(
		IGrouping<ComponentKey, Component> sameName, HashSet<ComponentKey> usedNames, MergeReportBuilder report)
	{
		// Sources without a VirtualPrefix have priority to keep the original name.
		var contracts = sameName
			.GroupBy(c => c.Contract)
			.Select(group => (Members: group.ToList(), Owner: group.FirstOrDefault(c => !c.Source.HasVirtualPrefix) ?? group.First()))
			.ToList();
		var keeper = contracts.Count == 1
			? contracts[0].Owner
			: contracts.Select(c => c.Owner).FirstOrDefault(owner => !owner.Source.HasVirtualPrefix);

		foreach (var (members, owner) in contracts)
		{
			foreach (var duplicate in members.Skip(1))
				report.AddDeduplication(duplicate.Key, duplicate.Source.ApiName);

			if (owner == keeper)
				continue;

			string newName = CreateUniqueName(owner, usedNames);
			foreach (var member in members)
			{
				member.NewName = newName;
				report.AddConflict(member.Key, newName, member.Source.ApiName);
				logger.LogInformation("Renaming '{Name}' in {Kind} from '{ApiName}' to '{NewName}'.",
					member.Key.Name, member.Key.Kind, member.Source.ApiName, newName);
			}
		}
	}

	/// <summary>
	/// Builds a name from the conflict pattern, with a numeric suffix when it is already in use.
	/// </summary>
	private string CreateUniqueName(Component component, HashSet<ComponentKey> usedNames)
	{
		string pattern = string.IsNullOrWhiteSpace(_options.SchemaConflictPattern)
			? CoreConstants.DefaultSchemaConflictPattern
			: _options.SchemaConflictPattern;

		string baseName = pattern
			.Replace(CoreConstants.PrefixPlaceholder, component.Source.NamePrefix)
			.Replace(CoreConstants.SchemaNamePlaceholder, component.Key.Name);

		string name = baseName;
		for (int suffix = 1; !usedNames.Add(component.Key with { Name = name }); suffix++)
			name = $"{baseName}_{suffix}";

		return name;
	}

	/// <summary>
	/// Writes the chosen names to the components and references of a source.
	/// </summary>
	private static void ApplyNames(LoadedSource source, Dictionary<ComponentKey, string> names)
	{
		ComponentReferences.Visit(source.Specification, key => names.GetValueOrDefault(key, key.Name));

		foreach (var (kind, section) in source.Components)
			section.RenameKeys(name => names[new ComponentKey(kind, name)]);
	}

	/// <summary>
	/// A component declared by a source.
	/// </summary>
	private sealed class Component
	{
		/// <summary>
		/// Reads the comparable content and the references of a component.
		/// </summary>
		public Component(LoadedSource source, ComponentKey key, JsonNode? value)
		{
			Source = source;
			Key = key;
			NewName = key.Name;
			Content = GetComparableContent(key.Kind, value);
			ComponentReferences.Visit(value, reference =>
			{
				References.Add(reference);
				return reference.Name;
			});
		}

		public LoadedSource Source { get; }
		public ComponentKey Key { get; }
		public string Content { get; }
		public List<ComponentKey> References { get; } = [];
		public int Contract { get; set; }
		public string NewName { get; set; }

		/// <summary>
		/// Returns the text used to compare two components.
		/// </summary>
		private static string GetComparableContent(string kind, JsonNode? value)
		{
			if (kind != OpenApiConstants.SecuritySchemes || value is not JsonObject)
				return value?.ToJsonString() ?? string.Empty;

			// Descriptions and casing do not change how a client authenticates.
			var scheme = value.DeepClone().AsObject();
			scheme.Remove(OpenApiConstants.Description);

			foreach (string key in new[] { OpenApiConstants.Scheme, OpenApiConstants.BearerFormat, OpenApiConstants.Name })
			{
				if (scheme[key] is { } property)
					scheme[key] = property.ToString().ToLowerInvariant();
			}

			return scheme.ToJsonString();
		}
	}
}
