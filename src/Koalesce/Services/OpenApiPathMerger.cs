namespace Koalesce.Services;

/// <summary>
/// Merges the paths of a source into the merged document.
/// </summary>
internal partial class OpenApiPathMerger(IOptions<KoalesceOptions> options, ILogger<OpenApiPathMerger> logger)
{
	private readonly KoalesceOptions _options = options.Value;

	/// <summary>
	/// Merges the paths of a source, applying exclusions, the virtual prefix and collision handling.
	/// Excluded paths are removed from the source document.
	/// </summary>
	public void MergePaths(
		LoadedSource source, OpenApiDocument document, OpenApiPaths target, IList<OpenApiServer> servers, MergeReportBuilder report)
	{
		foreach (var (path, pathItem) in document.Paths.ToList())
		{
			if (GetMatchedExclusionPattern(path, source.Options.ExcludePaths) is { } pattern)
			{
				document.Paths.Remove(path);
				report.AddExcludedPath(path, source.ApiName, pattern);
				logger.LogInformation("Excluding path '{Path}' from '{ApiName}'", path, source.ApiName);
				continue;
			}

			string mergedPath = string.IsNullOrEmpty(source.Options.VirtualPrefix)
				? path
				: $"/{source.Options.VirtualPrefix.Trim('/')}{path}";

			if (!string.IsNullOrEmpty(_options.ApiGatewayBaseUrl))
				pathItem.Servers?.Clear();

			foreach (var operation in pathItem.Operations?.Values ?? Enumerable.Empty<OpenApiOperation>())
				ProcessOperation(operation, pathItem, servers, document.Security);

			WarnAboutEquivalentPath(mergedPath, document.Paths, target, source.ApiName);

			if (target.TryAdd(mergedPath, pathItem))
				report.IncrementPathsMerged();
			else
				MergeOperations(mergedPath, pathItem, target[mergedPath], source, report);
		}
	}

	/// <summary>
	/// Logs a path of another source that only differs in the names of its parameters, because a gateway cannot tell them apart.
	/// </summary>
	private void WarnAboutEquivalentPath(string path, OpenApiPaths sourcePaths, OpenApiPaths target, string apiName)
	{
		bool hasParameters = path.Contains('{');
		if (!hasParameters || target.ContainsKey(path))
			return;

		string template = ParameterNameRegex().Replace(path, "{}");
		string? equivalentPath = target.Keys.FirstOrDefault(other =>
			!sourcePaths.ContainsKey(other) && ParameterNameRegex().Replace(other, "{}") == template);

		if (equivalentPath is not null)
			logger.LogWarning("The path '{Path}' from '{ApiName}' is equivalent to '{OtherPath}'.", path, apiName, equivalentPath);
	}

	/// <summary>
	/// Matches a path parameter, such as "{id}".
	/// </summary>
	[GeneratedRegex(@"\{[^}]*\}")]
	private static partial Regex ParameterNameRegex();

	/// <summary>
	/// Adds the operations of a path that another source already defines. An operation with the same method is a conflict.
	/// </summary>
	private void MergeOperations(
		string path, IOpenApiPathItem source, IOpenApiPathItem target, LoadedSource api, MergeReportBuilder report)
	{
		MoveSettingsToOperations(source);
		MoveSettingsToOperations(target);

		foreach (var (method, operation) in source.Operations ?? [])
		{
			bool isNewMethod = target.Operations?.ContainsKey(method) != true;
			if (isNewMethod)
			{
				AddOperation(target, method, operation);
				continue;
			}

			if (!_options.SkipIdenticalPaths)
				throw new KoalesceIdenticalPathFoundException(path, api.ApiName);

			report.AddSkippedPath(path, method.Method, api.ApiName);
			logger.LogWarning("Skipping identical path '{Method} {Path}' from '{ApiName}'.", method, path, api.ApiName);
		}
	}

	/// <summary>
	/// Adds an operation to a path, which can have none.
	/// </summary>
	private static void AddOperation(IOpenApiPathItem path, HttpMethod method, OpenApiOperation operation)
	{
		if (path is OpenApiPathItem pathItem)
			pathItem.AddOperation(method, operation);
		else
			path.Operations?.Add(method, operation);
	}

	/// <summary>
	/// Moves the parameters and servers of a path to its operations, so they do not apply to the ones of another source.
	/// </summary>
	private static void MoveSettingsToOperations(IOpenApiPathItem path)
	{
		if (path is not OpenApiPathItem pathItem)
			return;

		foreach (var operation in pathItem.Operations?.Values ?? Enumerable.Empty<OpenApiOperation>())
		{
			operation.Parameters = CombineParameters(pathItem.Parameters, operation.Parameters);

			bool hasOwnServers = operation.Servers is { Count: > 0 };
			if (!hasOwnServers)
				operation.Servers = pathItem.Servers;
		}

		pathItem.Parameters = null;
		pathItem.Servers = null;
	}

	/// <summary>
	/// Adds the parameters of a path to the ones of an operation, which take precedence.
	/// </summary>
	private static IList<IOpenApiParameter>? CombineParameters(IList<IOpenApiParameter>? pathParameters, IList<IOpenApiParameter>? operationParameters)
	{
		if (pathParameters is null || operationParameters is null)
			return operationParameters ?? pathParameters?.ToList();

		var ownParameters = operationParameters.Select(GetIdentity).ToHashSet();
		var inheritedParameters = pathParameters.Where(parameter => !ownParameters.Contains(GetIdentity(parameter)));
		return [.. inheritedParameters, .. operationParameters];

		static (string?, ParameterLocation?) GetIdentity(IOpenApiParameter parameter) => (parameter.Name, parameter.In);
	}

	/// <summary>
	/// Applies to an operation the settings that its source declared for the whole document.
	/// </summary>
	private void ProcessOperation(
		OpenApiOperation operation,
		IOpenApiPathItem pathItem,
		IList<OpenApiServer> servers,
		IList<OpenApiSecurityRequirement>? globalSecurity)
	{
		bool usesGateway = !string.IsNullOrEmpty(_options.ApiGatewayBaseUrl);
		bool hasOwnServers = operation.Servers is { Count: > 0 } || pathItem.Servers is { Count: > 0 };

		if (usesGateway)
			operation.Servers?.Clear();
		else if (!hasOwnServers && servers.Count > 0)
			operation.Servers = servers;

		// An empty list means that the operation is public.
		operation.Security ??= globalSecurity;
		operation.Summary ??= string.Empty;
	}

	/// <summary>
	/// Returns the first exclusion pattern that matches the given path, or null if no pattern matches.
	/// </summary>
	internal static string? GetMatchedExclusionPattern(string path, List<string>? excludePaths)
	{
		if (excludePaths == null || excludePaths.Count == 0)
			return null;

		foreach (var pattern in excludePaths)
		{
			if (string.IsNullOrWhiteSpace(pattern))
				continue;

			if (MatchesWildcardPattern(path, pattern))
				return pattern;
		}

		return null;
	}

	private static readonly ConcurrentDictionary<string, Regex> _wildcardRegexCache = new();

	/// <summary>
	/// Matches a path against a pattern, where a wildcard (*) can be anywhere.
	/// </summary>
	private static bool MatchesWildcardPattern(string path, string pattern)
	{
		string normalizedPath = path.Trim('/');
		string normalizedPattern = pattern.Trim('/');

		// Fast path: no wildcards, do exact match
		if (!normalizedPattern.Contains('*'))
			return normalizedPath.Equals(normalizedPattern, StringComparison.OrdinalIgnoreCase);

		var regex = _wildcardRegexCache.GetOrAdd(normalizedPattern, BuildWildcardRegex);
		return regex.IsMatch(normalizedPath);
	}

	/// <summary>
	/// Builds the expression of a pattern. At its start or end, a wildcard matches any number of segments.
	/// </summary>
	private static Regex BuildWildcardRegex(string pattern)
	{
		const string wildcard = @"\*";
		string expression = Regex.Escape(pattern);

		// "*/admin" also matches "admin", and "*admin" also matches "superadmin".
		if (expression.StartsWith($"{wildcard}/"))
			expression = "(.*/)?" + expression[3..];
		else if (expression.StartsWith(wildcard))
			expression = ".*" + expression[2..];

		// "admin/*" also matches "admin", and "admin*" also matches "administrators".
		if (expression.EndsWith($"/{wildcard}"))
			expression = expression[..^3] + "(/.*)?";
		else if (expression.EndsWith(wildcard))
			expression = expression[..^2] + ".*";

		// In the middle, a wildcard stays within its segment.
		expression = expression.Replace($"/{wildcard}/", "/[^/]+/").Replace(wildcard, "[^/]*");

		return new Regex($"^{expression}$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
	}
}