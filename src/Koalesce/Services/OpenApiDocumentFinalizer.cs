namespace Koalesce.Services;

/// <summary>
/// Removes unused elements from the merged document and reports unresolved references.
/// </summary>
internal class OpenApiDocumentFinalizer(IOptions<KoalesceOptions> options, ILogger<OpenApiDocumentFinalizer> logger)
{
	private readonly KoalesceOptions _options = options.Value;

	/// <summary>
	/// Removes unused tags and components, and defines the final servers.
	/// </summary>
	public async Task FinalizeAsync(OpenApiDocument document)
	{
		RemoveOrphanedTags(document);
		RemoveOrphanedComponents(document.Components!, await CollectReferencedComponentsAsync(document));
		ConsolidateServers(document);
	}

	/// <summary>
	/// Removes the tags that no operation uses.
	/// </summary>
	private static void RemoveOrphanedTags(OpenApiDocument document)
	{
		var referenced = document.Paths.Values
			.SelectMany(path => path.Operations?.Values ?? Enumerable.Empty<OpenApiOperation>())
			.SelectMany(operation => operation.Tags ?? Enumerable.Empty<OpenApiTagReference>())
			.Select(tag => tag.Name)
			.ToHashSet(StringComparer.OrdinalIgnoreCase);

		document.Tags = document.Tags!.Where(tag => referenced.Contains(tag.Name)).ToHashSet();
	}

	/// <summary>
	/// Collects the components reachable from the paths of the document.
	/// </summary>
	private async Task<HashSet<ComponentKey>> CollectReferencedComponentsAsync(OpenApiDocument document)
	{
		string json = await OpenApiDocumentSerializer.SerializeAsJsonAsync(document, OpenApiSpecVersion.OpenApi3_2);
		var specification = JsonNode.Parse(json)!.AsObject();

		var components = specification[OpenApiConstants.Components];
		specification.Remove(OpenApiConstants.Components);

		var referenced = new HashSet<ComponentKey>();
		var pending = new Queue<ComponentKey>();
		ComponentReferences.Visit(specification, Collect);

		while (pending.TryDequeue(out var key))
		{
			if (components?[key.Kind]?[key.Name] is { } component)
				ComponentReferences.Visit(component, Collect);
			else
				logger.LogWarning("The merged document references '{Name}' in {Kind}, which no source defines.", key.Name, key.Kind);
		}

		return referenced;

		string Collect(ComponentKey key)
		{
			if (referenced.Add(key))
				pending.Enqueue(key);
			return key.Name;
		}
	}

	/// <summary>
	/// Removes the components that are not referenced.
	/// </summary>
	private static void RemoveOrphanedComponents(OpenApiComponents components, HashSet<ComponentKey> referenced)
	{
		RemoveOrphans(components.Schemas, OpenApiConstants.Schemas);
		RemoveOrphans(components.Responses, OpenApiConstants.Responses);
		RemoveOrphans(components.Parameters, OpenApiConstants.Parameters);
		RemoveOrphans(components.Examples, OpenApiConstants.Examples);
		RemoveOrphans(components.RequestBodies, OpenApiConstants.RequestBodies);
		RemoveOrphans(components.Headers, OpenApiConstants.Headers);
		RemoveOrphans(components.SecuritySchemes, OpenApiConstants.SecuritySchemes);
		RemoveOrphans(components.Links, OpenApiConstants.Links);
		RemoveOrphans(components.Callbacks, OpenApiConstants.Callbacks);
		RemoveOrphans(components.PathItems, OpenApiConstants.PathItems);
		RemoveOrphans(components.MediaTypes, OpenApiConstants.MediaTypes);

		void RemoveOrphans<T>(IDictionary<string, T>? section, string kind)
		{
			foreach (string name in section?.Keys.Where(name => !referenced.Contains(new ComponentKey(kind, name))).ToList() ?? [])
				section!.Remove(name);
		}
	}

	/// <summary>
	/// Replaces the servers with the gateway URL, or adds a default when there are none.
	/// </summary>
	private void ConsolidateServers(OpenApiDocument document)
	{
		if (!string.IsNullOrEmpty(_options.ApiGatewayBaseUrl))
			document.Servers = [new OpenApiServer { Url = _options.ApiGatewayBaseUrl, Description = "API Gateway" }];
		else if (document.Servers!.Count == 0)
			document.Servers.Add(new OpenApiServer { Url = "/" });
	}
}
