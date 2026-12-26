namespace Koalesce.Services;

/// <summary>
/// Merges the paths of a source into the merged document.
/// </summary>
internal class OpenApiPathMerger(IOptions<KoalesceOptions> options, ILogger<OpenApiPathMerger> logger)
{
	private readonly KoalesceOptions _options = options.Value;

	/// <summary>
	/// Merges the paths of a source, applying exclusions, the virtual prefix and collision handling.
	/// Excluded paths are removed from the source document.
	/// </summary>
	public void MergePaths(
		LoadedSource source, OpenApiDocument document, OpenApiPaths target, OpenApiServer? server, MergeReportBuilder report)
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
				: $"/{source.Options.VirtualPrefix.Trim('/')}/{path.TrimStart('/')}";

			if (!target.TryAdd(mergedPath, pathItem))
			{
				if (!_options.SkipIdenticalPaths)
					throw new KoalesceIdenticalPathFoundException(mergedPath, source.ApiName);

				report.AddSkippedPath(mergedPath, source.ApiName);
				logger.LogWarning("Skipping identical path '{Path}' from '{ApiName}'.", mergedPath, source.ApiName);
				continue;
			}

			report.IncrementPathsMerged();

			if (!string.IsNullOrEmpty(_options.ApiGatewayBaseUrl))
				pathItem.Servers?.Clear();

			foreach (var operation in pathItem.Operations?.Values ?? Enumerable.Empty<OpenApiOperation>())
				ProcessOperation(operation, pathItem, server, document.Security);
		}
	}

	/// <summary>
	/// Applies to an operation the settings that its source declared for the whole document.
	/// </summary>
	private void ProcessOperation(
		OpenApiOperation operation,
		IOpenApiPathItem pathItem,
		OpenApiServer? server,
		IList<OpenApiSecurityRequirement>? globalSecurity)
	{
		if (!string.IsNullOrEmpty(_options.ApiGatewayBaseUrl))
			operation.Servers?.Clear();
		else if (server is not null && operation.Servers is not { Count: > 0 } && pathItem.Servers is not { Count: > 0 })
			operation.Servers = [server];

		// An empty list means that the operation is public.
		operation.Security ??= globalSecurity;
		operation.Summary ??= string.Empty;
	}

	/// <summary>
	/// Returns the first exclusion pattern that matches the given path, or null if no pattern matches.
	/// Supports wildcards (*) anywhere in the pattern:
	/// - /api/* matches /api/users, /api/orders, etc.
	/// - /*/health matches /users/health, /orders/health, etc.
	/// - /api/*/details matches /api/users/details, /api/orders/details, etc.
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
	/// Matches a path against a wildcard pattern using regex.
	/// - /admin/* matches /admin/users, /admin/products, etc.
	/// - */admin/* matches /api/admin/users, /v1/admin/products, etc.
	/// - /api/*/details matches /api/users/details, /api/orders/details, etc.
	/// </summary>
	private static bool MatchesWildcardPattern(string path, string pattern)
	{
		string normalizedPath = path.Trim('/');
		string normalizedPattern = pattern.Trim('/');

		// Fast path: no wildcards, do exact match
		if (!normalizedPattern.Contains('*'))
			return normalizedPath.Equals(normalizedPattern, StringComparison.OrdinalIgnoreCase);

		var regex = _wildcardRegexCache.GetOrAdd(normalizedPattern, static p =>
		{
			// Convert pattern to regex:
			// - Leading * means "anything before" (.*/)?
			// - Trailing * means "anything after" (/.*)?
			// - Middle * means "one segment" [^/]+
			string regexPattern = Regex.Escape(p);

			// Handle leading wildcard: */admin -> (.*\/)?admin		
			if (regexPattern.StartsWith(@"\*/"))
				regexPattern = @"(.*/)?" + regexPattern[3..];
			else if (regexPattern.StartsWith(@"\*"))
				regexPattern = @"(.*/)?" + regexPattern[2..];

			// Handle trailing wildcard: admin/* -> admin(/.*)?
			if (regexPattern.EndsWith(@"/\*"))
				regexPattern = regexPattern[..^3] + @"(/.*)?";
			else if (regexPattern.EndsWith(@"\*"))
				regexPattern = regexPattern[..^2] + @"(/.*)?";

			// Handle middle wildcards: /api/*/details -> /api/[^/]+/details
			regexPattern = regexPattern.Replace(@"\*", @"[^/]+");

			return new Regex($"^{regexPattern}$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
		});

		return regex.IsMatch(normalizedPath);
	}
}