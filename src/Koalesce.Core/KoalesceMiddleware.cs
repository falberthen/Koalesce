namespace Koalesce.Core;

/// <summary>
/// Serves the merged OpenAPI document and its merge report.
/// </summary>
public class KoalesceMiddleware
{
	private readonly string _mergedEndpoint;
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
		if (string.IsNullOrWhiteSpace(opts.MergedEndpoint))
			throw new KoalesceInvalidConfigurationValuesException(CoreConstants.MergedEndpointCannotBeEmpty);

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
			bool usesCache = !_cacheOptions.DisableCache;
			string? document = usesCache ? _cache.Get<string>(_mergedEndpoint) : null;

			if (document is null)
			{
				_logger.LogInformation("Building the Koalesced document.");
				var result = await _mergeService.MergeSpecificationsAsync();
				document = result.SerializedDocument;
				_lastReport = result.Report ?? _lastReport;

				bool isPartial = result.FailedCount > 0;
				if (usesCache)
					_cache.Set(_mergedEndpoint, document, BuildCacheEntryOptions(isPartial));
			}

			await WriteAsync(context, _documentContentType, document);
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
	/// Creates the cache settings of a merged document.
	/// </summary>
	private MemoryCacheEntryOptions BuildCacheEntryOptions(bool isPartial)
	{
		var absoluteExpiration = TimeSpan.FromSeconds(_cacheOptions.AbsoluteExpirationSeconds);

		if (isPartial)
		{
			var sourceLoadErrorExpiration = TimeSpan.FromSeconds(_cacheOptions.SourceLoadErrorExpirationSeconds);
			bool isShorter = sourceLoadErrorExpiration < absoluteExpiration;
			return new MemoryCacheEntryOptions().SetAbsoluteExpiration(isShorter ? sourceLoadErrorExpiration : absoluteExpiration);
		}

		return new MemoryCacheEntryOptions()
			.SetAbsoluteExpiration(absoluteExpiration)
			.SetSlidingExpiration(TimeSpan.FromSeconds(_cacheOptions.SlidingExpirationSeconds));
	}
}
