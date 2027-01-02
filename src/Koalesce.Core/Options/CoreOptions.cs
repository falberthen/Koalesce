namespace Koalesce.Core.Options;

/// <summary>
/// Main configuration settings for Koalesce.
/// </summary>
public class CoreOptions : IValidatableObject
{
	public const string ConfigurationSectionName = "Koalesce";

	/// <summary>
	/// Source URLs. At least one source is required.
	/// </summary>
	[Required]
	public List<ApiSource> Sources { get; set; } = [];

	/// <summary>
	/// The endpoint path where the merged definition should be exposed.
	/// Required only when using Koalesce middleware.
	/// </summary>
	public string? MergedEndpoint { get; set; } = default!;

	/// <summary>
	/// Optional endpoint path where the merge report is exposed as JSON.
	/// When configured, the middleware serves a structured report at this path.
	/// </summary>
	public string? MergeReportEndpoint { get; set; }

	/// <summary>
	/// Caching configuration settings for Koalesce.
	/// </summary>
	public CacheOptions Cache { get; set; } = new();

	/// <summary>
	/// What to do when two sources define the same path and method.
	/// </summary>
	public PathConflictStrategy PathConflictStrategy { get; set; } = PathConflictStrategy.KeepFirst;

	/// <summary>
	/// Pattern for resolving schema name conflicts.
	/// Available placeholders: {Prefix}, {SchemaName}
	/// Default: "{Prefix}{SchemaName}"
	/// </summary>
	public string SchemaConflictPattern { get; set; } = CoreConstants.DefaultSchemaConflictPattern;

	/// <summary>
	/// If true, the merge process will fail and throw an exception if ANY source API cannot be loaded.
	/// If false (default), unreachable sources are logged and skipped, allowing the Gateway to start partially.
	/// </summary>
	public bool FailOnServiceLoadError { get; set; } = false;

	/// <summary>
	/// HTTP request timeout in seconds for fetching API specifications.
	/// Default: 15 seconds.
	/// </summary>
	public int HttpTimeoutSeconds { get; set; } = CoreConstants.DefaultHttpTimeoutSeconds;

	/// <summary>
	/// Validates the settings that data annotations cannot express.
	/// </summary>
	public virtual IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
	{
		if (Sources is not { Count: > 0 })
			yield return Error("At least one source must be defined in Sources.", nameof(Sources));
		else
		{
			foreach (var error in ValidateSources())
				yield return error;
		}

		if (!string.IsNullOrWhiteSpace(MergedEndpoint) && !MergedEndpoint.StartsWith('/'))
			yield return Error("MergedEndpoint must start with '/'.", nameof(MergedEndpoint));

		if (!string.IsNullOrWhiteSpace(MergeReportEndpoint))
		{
			if (!MergeReportEndpoint.StartsWith('/'))
				yield return Error("MergeReportEndpoint must start with '/'.", nameof(MergeReportEndpoint));

			if (string.Equals(MergeReportEndpoint, MergedEndpoint, StringComparison.OrdinalIgnoreCase))
				yield return Error("MergeReportEndpoint must be different from MergedEndpoint.", nameof(MergeReportEndpoint));
		}

		if (!Enum.IsDefined(PathConflictStrategy))
			yield return Error(CoreConstants.InvalidPathConflictStrategy, nameof(PathConflictStrategy));

		foreach (var error in ValidateCache())
			yield return error;

		if (!string.IsNullOrWhiteSpace(SchemaConflictPattern) &&
			!(SchemaConflictPattern.Contains(CoreConstants.PrefixPlaceholder) &&
			SchemaConflictPattern.Contains(CoreConstants.SchemaNamePlaceholder)))
			yield return Error(CoreConstants.SchemaConflictPatternValidationError, nameof(SchemaConflictPattern));

		if (HttpTimeoutSeconds <= 0)
			yield return Error(CoreConstants.HttpTimeoutMustBePositive, nameof(HttpTimeoutSeconds));
	}

	/// <summary>
	/// Creates a validation error for a member.
	/// </summary>
	protected static ValidationResult Error(string message, string member) => new(message, [member]);

	/// <summary>
	/// Indicates whether the value is an absolute HTTP or HTTPS URL.
	/// </summary>
	protected static bool IsHttpUrl(string? url) =>
		Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

	/// <summary>
	/// Validates the cache expiration settings.
	/// </summary>
	private IEnumerable<ValidationResult> ValidateCache()
	{
		int min = Cache.MinExpirationSeconds, absolute = Cache.AbsoluteExpirationSeconds, sliding = Cache.SlidingExpirationSeconds;

		if (min < 0)
			yield return Error("MinExpirationSeconds must be a positive value.", nameof(Cache.MinExpirationSeconds));

		if (absolute < min)
			yield return Error($"AbsoluteExpirationSeconds ({absolute}) must be at least MinExpirationSeconds ({min}).", nameof(Cache.AbsoluteExpirationSeconds));

		if (sliding < min)
			yield return Error($"SlidingExpirationSeconds ({sliding}) must be at least MinExpirationSeconds ({min}).", nameof(Cache.SlidingExpirationSeconds));

		if (sliding > absolute)
			yield return Error($"SlidingExpirationSeconds ({sliding}) cannot be greater than AbsoluteExpirationSeconds ({absolute}).", nameof(Cache.SlidingExpirationSeconds));
	}

	/// <summary>
	/// Validates each source and looks for duplicates among them.
	/// </summary>
	private IEnumerable<ValidationResult> ValidateSources()
	{
		foreach (var (location, indices) in FindDuplicates(source => source.Url ?? source.FilePath))
			yield return Error(string.Format(CoreConstants.DuplicateSourceFound, location, indices), nameof(Sources));

		foreach (var (prefix, indices) in FindDuplicates(source => source.VirtualPrefix?.Trim('/')))
			yield return Error($"Duplicate VirtualPrefix '/{prefix}' found in Sources at indices [{indices}]. Each source must have a unique VirtualPrefix.", nameof(Sources));

		for (int i = 0; i < Sources.Count; i++)
		{
			var source = Sources[i];
			bool hasUrl = !string.IsNullOrWhiteSpace(source.Url);

			if (hasUrl == !string.IsNullOrWhiteSpace(source.FilePath))
			{
				yield return Error(string.Format(CoreConstants.SourceMustHaveUrlOrFilePath, i), ValidationPath.Source(i));
				continue;
			}

			if (hasUrl && !IsHttpUrl(source.Url))
				yield return Error($"The Source URL at index {i} ('{source.Url}') must be a valid absolute URL (starting with http:// or https://).", ValidationPath.SourceUrl(i));

			foreach (var error in ValidateExcludePaths(source.ExcludePaths ?? [], i))
				yield return error;
		}
	}

	/// <summary>
	/// Finds values used by more than one source, with the indices of these sources.
	/// </summary>
	private IEnumerable<(string Value, string Indices)> FindDuplicates(Func<ApiSource, string?> selector) =>
		Sources
			.Select((source, index) => (Value: selector(source)?.ToLowerInvariant(), Index: index))
			.Where(item => !string.IsNullOrWhiteSpace(item.Value))
			.GroupBy(item => item.Value!, item => item.Index)
			.Where(group => group.Count() > 1)
			.Select(group => (group.Key, string.Join(", ", group)));

	/// <summary>
	/// Validates the exclusion patterns of a source.
	/// </summary>
	private static IEnumerable<ValidationResult> ValidateExcludePaths(List<string> paths, int sourceIndex)
	{
		for (int i = 0; i < paths.Count; i++)
		{
			string path = paths[i];
			string member = ValidationPath.ExcludePath(sourceIndex, i);

			if (string.IsNullOrWhiteSpace(path))
			{
				yield return Error(string.Format(CoreConstants.ExcludePathCannotBeEmpty, i, sourceIndex), member);
				continue;
			}

			if (!path.StartsWith('/') && !path.StartsWith('*'))
				yield return Error(string.Format(CoreConstants.ExcludePathMustStartWithSlashOrWildcard, i, sourceIndex, path), member);

			if (path.Split('/').Any(segment => segment.Count(c => c == '*') > 1))
				yield return Error(string.Format(CoreConstants.ExcludePathInvalidWildcard, i, sourceIndex, path), member);
		}
	}
}
