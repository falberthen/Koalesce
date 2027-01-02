namespace Koalesce.Services.ConflictResolution;

/// <summary>
/// Gives the same parameter names to the paths of different sources that only differ in them, such as "/users/{id}" and "/users/{userId}".
/// </summary>
internal static partial class EquivalentPaths
{
	private const string PathPrefix = $"#/{OpenApiConstants.Paths}/";
	private const string PathLocation = "path";
	private const string PathExpression = "$request.path.";

	/// <summary>
	/// Renames the parameters of each path that is equivalent to one of an earlier source.
	/// </summary>
	public static void Resolve(IReadOnlyList<LoadedSource> sources)
	{
		var mergedPaths = new HashSet<string>();
		var firstPaths = new Dictionary<string, string>();

		foreach (var source in sources)
		{
			RenamePaths(source, FindRenames(source, mergedPaths, firstPaths));

			foreach (string path in GetPaths(source).Select(source.GetMergedPath))
			{
				mergedPaths.Add(path);
				firstPaths.TryAdd(GetTemplate(path), path);
			}
		}
	}

	/// <summary>
	/// Finds the paths of a source that need the parameter names of an earlier source.
	/// </summary>
	private static Dictionary<string, PathRename> FindRenames(
		LoadedSource source, HashSet<string> mergedPaths, Dictionary<string, string> firstPaths)
	{
		var renames = new Dictionary<string, PathRename>();
		var ownPaths = GetPaths(source).ToHashSet();
		string prefix = source.GetMergedPath("");

		foreach (string path in ownPaths.ToList())
		{
			string mergedPath = source.GetMergedPath(path);
			bool isShared = mergedPaths.Contains(mergedPath);
			if (isShared || !firstPaths.TryGetValue(GetTemplate(mergedPath), out string? firstPath))
				continue;

			// A parameter in the virtual prefix belongs to the settings, not to the source.
			bool hasSamePrefix = firstPath.StartsWith(prefix);
			if (!hasSamePrefix)
				continue;

			string newPath = firstPath[prefix.Length..];
			if (ownPaths.Add(newPath))
				renames[path] = new PathRename(newPath, GetNewNames(path, newPath));
		}

		return renames;
	}

	private static void RenamePaths(LoadedSource source, Dictionary<string, PathRename> renames)
	{
		if (renames.Count == 0)
			return;

		var specification = source.Specification;
		var paths = specification[OpenApiConstants.Paths]!.AsObject();
		var operations = new Dictionary<string, PathRename>();

		foreach (var (path, rename) in renames)
		{
			var pathItem = paths[path]!.AsObject();
			NestedReferences.Replace(pathItem, specification, address => UsesPathParameters(address, specification));
			RenameParameters(pathItem, rename.Names);
			paths[path] = RenameExpressions(pathItem, rename.Names);

			foreach (string id in GetOperations(pathItem).Select(operation => operation.GetText(OpenApiConstants.OperationId)).OfType<string>())
				operations[id] = rename;
		}

		paths.RenameKeys(path => renames.TryGetValue(path, out var rename) ? rename.NewPath : path);
		UpdateLinks(specification, renames, operations);
	}

	/// <summary>
	/// Indicates whether a shared component has the name of a path parameter, which other paths can still need.
	/// </summary>
	private static bool UsesPathParameters(string address, JsonObject specification)
	{
		bool isSchema = address.StartsWith(ComponentReferences.SchemaPrefix);
		if (isSchema || NestedReferences.FindNode(specification, address) is not JsonObject component)
			return false;

		bool isPathItem = address.StartsWith($"#/{OpenApiConstants.Components}/{OpenApiConstants.PathItems}/");
		return isPathItem || IsPathParameter(component) || component.ToJsonString().Contains(PathExpression);
	}

	private static void RenameParameters(JsonObject pathItem, Dictionary<string, string> names)
	{
		var parameters = GetOperations(pathItem)
			.Prepend(pathItem)
			.SelectMany(owner => owner[OpenApiConstants.Parameters] as JsonArray ?? [])
			.OfType<JsonObject>();

		foreach (var parameter in parameters.Where(IsPathParameter))
		{
			if (names.TryGetValue(parameter.GetText(OpenApiConstants.Name) ?? "", out string? newName))
				parameter[OpenApiConstants.Name] = newName;
		}
	}

	/// <summary>
	/// Renames the parameters in the expressions of links and callbacks, such as "$request.path.id".
	/// </summary>
	private static JsonNode RenameExpressions(JsonObject pathItem, Dictionary<string, string> names)
	{
		string content = pathItem.ToJsonString();
		bool hasExpressions = content.Contains(PathExpression);
		if (!hasExpressions)
			return pathItem;

		return JsonNode.Parse(PathExpressionRegex().Replace(content, match => names.GetValueOrDefault(match.Value, match.Value)))!;
	}

	/// <summary>
	/// Updates the addresses and the parameters of the links to the renamed paths.
	/// </summary>
	private static void UpdateLinks(
		JsonObject specification, Dictionary<string, PathRename> paths, Dictionary<string, PathRename> operations)
	{
		SpecificationWalker.Visit(specification, (obj, section) =>
		{
			if (section != OpenApiConstants.Links)
				return;

			string operationId = obj.GetText(OpenApiConstants.OperationId) ?? "";
			if (operations.TryGetValue(operationId, out var rename) || TryUpdateAddress(obj, paths, out rename))
				RenameLinkParameters(obj, rename.Names);
		});
	}

	/// <summary>
	/// Updates the address of a link, such as "#/paths/~1users~1{id}/get", when its path was renamed.
	/// </summary>
	private static bool TryUpdateAddress(JsonObject link, Dictionary<string, PathRename> paths, [NotNullWhen(true)] out PathRename? rename)
	{
		rename = null;
		string address = link.GetText(OpenApiConstants.OperationRef) ?? "";
		if (!address.StartsWith(PathPrefix))
			return false;

		string[] segments = address[PathPrefix.Length..].Split('/', 2);
		string path = segments[0].FromPointerSegment();
		if (!paths.TryGetValue(path, out rename))
			return false;

		segments[0] = rename.NewPath.ToPointerSegment();
		link[OpenApiConstants.OperationRef] = PathPrefix + string.Join('/', segments);
		return true;
	}

	private static void RenameLinkParameters(JsonObject link, Dictionary<string, string> names)
	{
		const string locationPrefix = $"{PathLocation}.";

		(link[OpenApiConstants.Parameters] as JsonObject)?.RenameKeys(key =>
		{
			string prefix = key.StartsWith(locationPrefix) ? locationPrefix : "";
			string name = key[prefix.Length..];
			return prefix + names.GetValueOrDefault(name, name);
		});
	}

	/// <summary>
	/// Returns the paths of a source that are not excluded.
	/// </summary>
	private static IEnumerable<string> GetPaths(LoadedSource source) =>
		from path in source.Specification[OpenApiConstants.Paths] as JsonObject ?? []
		where path.Value is JsonObject
		where OpenApiPathMerger.GetMatchedExclusionPattern(path.Key, source.Options.ExcludePaths) is null
		select path.Key;

	private static IEnumerable<JsonObject> GetOperations(JsonObject pathItem)
	{
		var additionalOperations = pathItem[OpenApiConstants.AdditionalOperations] as JsonObject ?? [];
		return pathItem.Concat(additionalOperations).Select(field => field.Value).OfType<JsonObject>();
	}

	private static Dictionary<string, string> GetNewNames(string path, string newPath) =>
		GetParameterNames(path)
			.Zip(GetParameterNames(newPath))
			.DistinctBy(names => names.First)
			.ToDictionary(names => names.First, names => names.Second);

	private static IEnumerable<string> GetParameterNames(string path) =>
		ParameterRegex().Matches(path).Select(match => match.Value.Trim('{', '}'));

	private static string GetTemplate(string path) => ParameterRegex().Replace(path, "{}");

	private static bool IsPathParameter(JsonObject parameter) => parameter.GetText(OpenApiConstants.In) == PathLocation;

	/// <summary>
	/// Matches a path parameter, such as "{id}".
	/// </summary>
	[GeneratedRegex(@"\{[^}]*\}")]
	private static partial Regex ParameterRegex();

	/// <summary>
	/// Matches the parameter name in an expression such as "$request.path.id".
	/// </summary>
	[GeneratedRegex(@"(?<=\$request\.path\.)[\w.-]+")]
	private static partial Regex PathExpressionRegex();

	/// <summary>
	/// The new address of a path and the new name of each of its parameters.
	/// </summary>
	private sealed record PathRename(string NewPath, Dictionary<string, string> Names);
}
