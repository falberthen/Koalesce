namespace Koalesce.Core;

/// <summary>
/// Serves the merged OpenAPI document and its merge report.
/// </summary>
public class KoalesceMiddleware
{
	private readonly string? _mergedEndpoint;
	private readonly string? _mergeReportEndpoint;
	private readonly bool _reportAsHtml;
	private readonly string _documentContentType;
	private readonly IKoalesceMergeService _mergeService;
	private readonly ILogger<KoalesceMiddleware> _logger;
	private readonly RequestDelegate _next;

	private readonly IMemoryCache _cache;
	private readonly CacheOptions _cacheOptions;

	// Kept outside the cache, so it never expires.
	private volatile MergeReport? _lastReport;

	private static readonly JsonSerializerOptions _reportJsonOptions = new()
	{
		PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
		DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
		WriteIndented = true
	};

	/// <summary>
	/// Initializes the middleware from the configured options.
	/// </summary>
	public KoalesceMiddleware(
		IOptions<CoreOptions> options,
		ILogger<KoalesceMiddleware> logger,
		IKoalesceMergeService mergeService,
		RequestDelegate next,
		IMemoryCache cache)
	{
		ArgumentNullException.ThrowIfNull(mergeService);
		ArgumentNullException.ThrowIfNull(logger);
		ArgumentNullException.ThrowIfNull(next);
		ArgumentNullException.ThrowIfNull(cache);

		_mergeService = mergeService;
		_logger = logger;
		_next = next;
		_cache = cache;

		var opts = options.Value;
		_cacheOptions = opts.Cache;
		_mergedEndpoint = opts.MergedEndpoint;
		_mergeReportEndpoint = opts.MergeReportEndpoint;
		_reportAsHtml = _mergeReportEndpoint?.EndsWith(".html", StringComparison.OrdinalIgnoreCase) == true;
		_documentContentType = Path.GetExtension(_mergedEndpoint)?.ToLowerInvariant() is ".yaml" or ".yml"
			? "application/yaml"
			: MediaTypeNames.Application.Json;
	}

	/// <summary>
	/// Serves the merged document and the merge report on their configured endpoints.
	/// </summary>
	public async Task InvokeAsync(HttpContext context)
	{
		if (string.IsNullOrEmpty(_mergedEndpoint))
			throw new KoalesceInvalidConfigurationValuesException(CoreConstants.MergedEndpointCannotBeEmpty);

		if (context.Request.Path.Equals(_mergedEndpoint, StringComparison.OrdinalIgnoreCase))
			await ServeMergedDocumentAsync(context);
		else if (!string.IsNullOrEmpty(_mergeReportEndpoint) && context.Request.Path.Equals(_mergeReportEndpoint, StringComparison.OrdinalIgnoreCase))
			await ServeReportAsync(context);
		else
			await _next(context);
	}

	/// <summary>
	/// Serves the report of the last merge, and never triggers a new one.
	/// </summary>
	private Task ServeReportAsync(HttpContext context)
	{
		var report = _lastReport;

		if (_reportAsHtml)
		{
			return WriteAsync(context, $"{MediaTypeNames.Text.Html}; charset=utf-8", report is null
				? "<html><body><p>No merge has been performed yet.</p></body></html>"
				: MergeReportHtmlRenderer.Render(report));
		}

		return WriteAsync(context, MediaTypeNames.Application.Json, report is null ? "{}" : JsonSerializer.Serialize(report, _reportJsonOptions));
	}

	/// <summary>
	/// Serves the merged document from the cache, or merges the sources when it is not cached.
	/// </summary>
	private async Task ServeMergedDocumentAsync(HttpContext context)
	{
		try
		{
			if (_cacheOptions.DisableCache || !_cache.TryGetValue(_mergedEndpoint!, out string? document))
			{
				_logger.LogInformation("Building the Koalesced document.");
				var result = await _mergeService.MergeSpecificationsAsync();
				document = result.SerializedDocument;
				_lastReport = result.Report ?? _lastReport;

				bool isPartial = result.FailedCount > 0;
				if (!_cacheOptions.DisableCache)
					_cache.Set(_mergedEndpoint!, document, BuildCacheEntryOptions(isPartial));
			}

			await WriteAsync(context, _documentContentType, document!);
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Failed to generate Koalesced specification.");
			context.Response.StatusCode = StatusCodes.Status500InternalServerError;

			await WriteAsync(context, MediaTypeNames.Application.Json, JsonSerializer.Serialize(new
			{
				error = "Failed to Koalesce API specifications.",
				message = "An error occurred while generating the merged OpenAPI specification. Check server logs for details.",
				traceId = context.TraceIdentifier
			}));
		}
	}

	/// <summary>
	/// Writes a response with the given content type.
	/// </summary>
	private static Task WriteAsync(HttpContext context, string contentType, string content)
	{
		context.Response.ContentType = contentType;
		return context.Response.WriteAsync(content);
	}

	/// <summary>
	/// Creates the cache settings, respecting the minimum expiration.
	/// A partial document expires soon, because the failed source may be available again.
	/// </summary>
	private MemoryCacheEntryOptions BuildCacheEntryOptions(bool isPartial)
	{
		if (isPartial)
		{
			var shortExpiration = TimeSpan.FromSeconds(Math.Max(_cacheOptions.MinExpirationSeconds, 1));
			return new MemoryCacheEntryOptions().SetAbsoluteExpiration(shortExpiration);
		}

		var safeAbsoluteExpiration = Math.Max(
			_cacheOptions.AbsoluteExpirationSeconds,
			_cacheOptions.MinExpirationSeconds);

		var safeSlidingExpiration = Math.Max(
			_cacheOptions.SlidingExpirationSeconds,
			_cacheOptions.MinExpirationSeconds);

		return new MemoryCacheEntryOptions()
			.SetAbsoluteExpiration(TimeSpan.FromSeconds(safeAbsoluteExpiration))
			.SetSlidingExpiration(TimeSpan.FromSeconds(safeSlidingExpiration));
	}
}
