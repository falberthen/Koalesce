namespace Koalesce.Services;

/// <summary>
/// Merges multiple OpenAPI documents into a single specification.
/// </summary>
internal class OpenApiDocumentMerger(
	IOptions<KoalesceOptions> options,
	OpenApiDefinitionLoader loader,
	ComponentConflictResolver conflictResolver,
	OpenApiPathMerger pathMerger,
	OpenApiDocumentFinalizer finalizer,
	ILogger<OpenApiDocumentMerger> logger)
{
	private readonly KoalesceOptions _options = options.Value;

	/// <summary>
	/// Loads all configured sources and merges them.
	/// </summary>
	public async Task<(OpenApiDocument Document, IReadOnlyList<SourceLoadResult> SourceResults, MergeReport Report)> MergeIntoSingleSpecificationAsync()
	{
		var report = new MergeReportBuilder();
		var loads = await Task.WhenAll(_options.Sources.Select(loader.LoadAsync));

		var results = _options.Sources
			.Zip(loads, (source, load) => new SourceLoadResult(source, load.Source is not null, load.ErrorMessage))
			.ToList();

		var sources = loads.Select(load => load.Source).OfType<LoadedSource>().ToList();
		if (sources.Count == 0)
		{
			throw new KoalescePathCouldNotBeLoadedException(string.Join(Environment.NewLine,
				results.Select(result => $"- {result.DisplayPath}: {result.ErrorMessage}")
					.Prepend("None of the configured API sources could be loaded.")));
		}

		int outputMajorVersion = GetMajorVersion(_options.OpenApiVersion);
		if (!_options.AllowMajorVersionDowngrade)
			RejectNewerMajorVersions(sources, outputMajorVersion);

		bool isOpenApi2 = outputMajorVersion == GetMajorVersion(KoalesceConstants.OpenApi2Version);
		bool usesGateway = !string.IsNullOrEmpty(_options.ApiGatewayBaseUrl);
		if (isOpenApi2 && !usesGateway)
			OpenApi2Addresses.MoveBasePaths(sources);

		// Links contain the names of path parameters.
		EquivalentPaths.Resolve(sources);

		// Links are part of the components, so the operation ids must be final before comparing them.
		OperationIdResolver.Resolve(sources);
		conflictResolver.Resolve(sources, report);

		var document = CreateDocument();
		foreach (var source in sources)
			MergeSource(source, document, report);

		foreach (var (result, load) in results.Zip(loads))
			report.AddSource(result, load.Source is null ? [] : FindLosses(load.Source, document));

		await finalizer.FinalizeAsync(document);
		return (document, results, report.Build());
	}

	/// <summary>
	/// Fails when a source has a newer major version than the merged document.
	/// </summary>
	private void RejectNewerMajorVersions(List<LoadedSource> sources, int outputMajorVersion)
	{
		var newerSources = sources
			.Where(source => GetMajorVersion(source.OpenApiVersion) > outputMajorVersion)
			.Select(source => $"{source.ApiName} ({source.OpenApiVersion})")
			.ToList();

		if (newerSources.Count > 0)
			throw new KoalesceMajorVersionDowngradeException(_options.OpenApiVersion, newerSources);
	}

	private static int GetMajorVersion(string version) => System.Version.Parse(version).Major;

	/// <summary>
	/// Finds and logs the features of a source that the version of the merged document cannot describe.
	/// </summary>
	private List<string> FindLosses(LoadedSource source, OpenApiDocument document)
	{
		bool usesGateway = !string.IsNullOrEmpty(_options.ApiGatewayBaseUrl);
		bool hasSingleAddress = _options.SpecVersion == OpenApiSpecVersion.OpenApi2_0 && !usesGateway;
		var losses = source.ConversionLosses;

		if (hasSingleAddress && OpenApi2Addresses.HasOtherAddress(source, document))
			losses.Add("servers with another address");

		if (losses.Count > 0)
		{
			logger.LogWarning("OpenAPI {Version} cannot fully describe '{ApiName}'. Changed or lost: {Losses}.",
				_options.OpenApiVersion, source.ApiName, string.Join(", ", losses));
		}

		return losses;
	}

	/// <summary>
	/// Creates the empty document that receives the sources.
	/// </summary>
	private OpenApiDocument CreateDocument()
	{
		_options.Info.Version ??= (_options.MergedEndpoint ?? string.Empty).ExtractVersionFromPath();

		return new OpenApiDocument
		{
			Info = _options.Info,
			Paths = [],
			Components = new OpenApiComponents(),
			Servers = [],
			Tags = new HashSet<OpenApiTag>()
		};
	}

	/// <summary>
	/// Adds the servers, paths, webhooks, components and tags of a source to the merged document.
	/// </summary>
	private void MergeSource(LoadedSource source, OpenApiDocument target, MergeReportBuilder report)
	{
		var document = source.ToDocument();

		bool usesGateway = !string.IsNullOrEmpty(_options.ApiGatewayBaseUrl);
		var servers = usesGateway ? [] : MergeServers(source, document, target.Servers!);

		pathMerger.MergePaths(source, document, target.Paths, servers, report);
		MergeWebhooks(source, document, target);
		MergeComponents(document.Components, target.Components!);
		MergeTags(source.Options, document, target);

		// With more sources, these fields would describe the APIs of the other ones.
		bool hasSingleSource = _options.Sources.Count == 1;
		if (hasSingleSource)
			CopyDocumentFields(document, target);
	}

	/// <summary>
	/// Adds the webhooks of a source. A name that another source already uses receives a prefix.
	/// </summary>
	private static void MergeWebhooks(LoadedSource source, OpenApiDocument document, OpenApiDocument target)
	{
		if (document.Webhooks is not { Count: > 0 } webhooks)
			return;

		target.Webhooks ??= new Dictionary<string, IOpenApiPathItem>();
		var usedNames = target.Webhooks.Keys.ToHashSet();

		foreach (var (name, webhook) in webhooks)
		{
			foreach (var operation in webhook.GetOperations())
				operation.Security ??= document.Security;

			bool isUsed = usedNames.Contains(name);
			string mergedName = isUsed ? $"{source.NamePrefix}_{name}" : name;
			target.Webhooks.Add(mergedName.ToUniqueName(target.Webhooks.ContainsKey), webhook);
		}
	}

	/// <summary>
	/// Copies the fields that describe the whole document.
	/// </summary>
	private static void CopyDocumentFields(OpenApiDocument source, OpenApiDocument target)
	{
		target.ExternalDocs = source.ExternalDocs;
		target.JsonSchemaDialect = source.JsonSchemaDialect;
		target.Extensions = source.Extensions;
		target.Components!.Extensions = source.Components?.Extensions;
	}

	/// <summary>
	/// Adds the servers of a source. When it declares none, they are its URL or the address of the merged document.
	/// </summary>
	/// <returns>The servers that host the operations of the source.</returns>
	private static IList<OpenApiServer> MergeServers(LoadedSource source, OpenApiDocument document, IList<OpenApiServer> target)
	{
		string description = $"{source.ApiName} ({source.ApiVersion})";
		var servers = document.Servers ?? [];

		foreach (var server in servers)
			server.Description ??= description;

		if (servers.Count == 0)
		{
			servers.Add(new OpenApiServer { Url = source.DefaultServerUrl, Description = description });
		}

		foreach (var server in servers.Where(server => target.All(existing => existing.Url != server.Url)))
			target.Add(server);

		return servers;
	}

	/// <summary>
	/// Adds the components of a source. A name that already exists is an equal component.
	/// </summary>
	private static void MergeComponents(OpenApiComponents? source, OpenApiComponents target)
	{
		if (source is null)
			return;

		target.Schemas = Merge(target.Schemas, source.Schemas);
		target.Responses = Merge(target.Responses, source.Responses);
		target.Parameters = Merge(target.Parameters, source.Parameters);
		target.Examples = Merge(target.Examples, source.Examples);
		target.RequestBodies = Merge(target.RequestBodies, source.RequestBodies);
		target.Headers = Merge(target.Headers, source.Headers);
		target.SecuritySchemes = Merge(target.SecuritySchemes, source.SecuritySchemes);
		target.Links = Merge(target.Links, source.Links);
		target.Callbacks = Merge(target.Callbacks, source.Callbacks);
		target.PathItems = Merge(target.PathItems, source.PathItems);
		target.MediaTypes = Merge(target.MediaTypes, source.MediaTypes);

		static IDictionary<string, T>? Merge<T>(IDictionary<string, T>? target, IDictionary<string, T>? source)
		{
			if (target is null || source is null)
				return target ?? source;

			foreach (var (name, component) in source)
				target.TryAdd(name, component);
			return target;
		}
	}

	/// <summary>
	/// Prefixes the tags of a source, tags the untagged operations of its paths and adds the tags to the merged document.
	/// </summary>
	private void MergeTags(ApiSource source, OpenApiDocument document, OpenApiDocument target)
	{
		string ApplyPrefix(string name) => source.PrefixTagsWith is null ? name : $"{source.PrefixTagsWith} - {name}";

		var mergedNames = target.Tags!.Select(tag => tag.Name).ToHashSet();
		var documentTags = document.Tags?.Where(tag => tag.Name is not null).ToList() ?? [];

		foreach (var tag in documentTags)
		{
			tag.Name = ApplyPrefix(tag.Name!);
			if (tag.Parent?.Name is { } parent)
				tag.Parent = new OpenApiTagReference(ApplyPrefix(parent));

			if (mergedNames.Add(tag.Name))
				target.Tags!.Add(tag);
		}

		var defaultTags = GetDefaultTags(source, documentTags);
		var pathOperations = document.Paths.Values.SelectMany(path => path.GetOperations()).ToHashSet();

		foreach (var operation in document.GetOperations())
		{
			bool isUntagged = operation.Tags is not { Count: > 0 };
			bool isWebhook = !pathOperations.Contains(operation);
			if (isUntagged && isWebhook)
				continue;

			var names = isUntagged
				? defaultTags
				: operation.Tags!.Where(tag => tag.Name is not null).Select(tag => ApplyPrefix(tag.Name!));
			operation.Tags = names.Select(name => new OpenApiTagReference(name)).ToHashSet();

			foreach (var tag in operation.Tags.Where(tag => mergedNames.Add(tag.Name)))
				target.Tags!.Add(new OpenApiTag { Name = tag.Name });
		}
	}

	/// <summary>
	/// Returns the tags of the operations that have none.
	/// </summary>
	private List<string> GetDefaultTags(ApiSource source, List<OpenApiTag> documentTags)
	{
		// With more than one tag, the group of an untagged operation is unknown.
		bool hasSingleTag = documentTags.Count == 1;
		if (hasSingleTag)
			return [documentTags[0].Name!];

		bool hasSingleSource = _options.Sources.Count <= 1;
		return hasSingleSource ? [] : [source.PrefixTagsWith ?? GetDefaultTagName(source)];
	}

	/// <summary>
	/// Returns the tag of untagged operations, based on the file name or host of the source.
	/// </summary>
	private static string GetDefaultTagName(ApiSource source) =>
		string.IsNullOrWhiteSpace(source.Url)
			? Path.GetFileNameWithoutExtension(source.FilePath!).CleanName()
			: new Uri(source.Url).Host.Replace(".", "-");
}
