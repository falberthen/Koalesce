namespace Koalesce.Extensions;

/// <summary>
/// Extension methods for configuring Koalesce
/// </summary>
public static class KoalesceExtensions
{
	/// <summary>
	/// Adds Koalesce services for OpenAPI specification merging.
	/// </summary>
	/// <param name="services">The service collection.</param>
	/// <param name="configuration">The configuration containing the Koalesce section.</param>
	/// <param name="configureOptions">Optional delegate to configure options programmatically.</param>
	/// <param name="configureHttpClient">Optional delegate to configure the HttpClient used for fetching API specs.
	/// Use this to customize SSL/TLS settings, add handlers, or configure other HTTP behaviors.</param>
	public static IServiceCollection AddKoalesce(
		this IServiceCollection services,
		IConfiguration configuration,
		Action<KoalesceOptions>? configureOptions = null,
		Action<IHttpClientBuilder>? configureHttpClient = null)
	{
		ArgumentNullException.ThrowIfNull(services);
		ArgumentNullException.ThrowIfNull(configuration);

		// Ensure Koalesce section exists
		var koalesceSection = configuration.GetSection(CoreOptions.ConfigurationSectionName);
		if (!koalesceSection.Exists())
			throw new KoalesceConfigurationNotFoundException();

		// Register options with validation
		services.AddOptions<KoalesceOptions>()
			.Bind(koalesceSection)
			.ValidateDataAnnotations()
			.ValidateOnStart();

		services.AddSingleton<IValidateOptions<KoalesceOptions>>(new SettingNameValidator(koalesceSection));

		// Apply code-based configuration if provided
		if (configureOptions != null)
			services.PostConfigure(configureOptions);

		// Derive CoreOptions (used by middleware) from the fully-configured KoalesceOptions.
		// This ensures programmatic overrides via configureOptions are visible to the middleware.
		services.AddSingleton<IOptions<CoreOptions>>(sp =>
		{
			CoreOptions opts = sp.GetRequiredService<IOptions<KoalesceOptions>>().Value;
			return Microsoft.Extensions.Options.Options.Create(opts);
		});

		// Core services
		services.AddMemoryCache();

		// Merge services
		services.TryAddSingleton<OpenApiDocumentMerger>();
		services.TryAddSingleton<OpenApiDocumentSerializer>();
		services.TryAddSingleton<IKoalesceMergeService, OpenApiMergeService>();

		// Supporting services for merging
		services.TryAddSingleton<OpenApiDefinitionLoader>();
		services.TryAddSingleton<OpenApiPathMerger>();
		services.TryAddSingleton<OpenApiDocumentFinalizer>();

		services.TryAddSingleton<ComponentConflictResolver>();

		// Configure HttpClient for fetching API specs
		AddHttpClient(services, CoreConstants.KoalesceClient, configureHttpClient);

		// A redirect could open an address that the source is not allowed to reference.
		AddHttpClient(services, OpenApiDefinitionLoader.FilesClient, configureHttpClient)
			.ConfigurePrimaryHttpMessageHandler((handler, _) => DisableRedirects(handler));

		return services;
	}

	/// <summary>
	/// Adds an HTTP client with the configured timeout.
	/// </summary>
	private static IHttpClientBuilder AddHttpClient(IServiceCollection services, string name, Action<IHttpClientBuilder>? configure)
	{
		var httpClientBuilder = services.AddHttpClient(name, (provider, client) =>
		{
			var options = provider.GetRequiredService<IOptions<KoalesceOptions>>().Value;
			client.DefaultRequestVersion = HttpVersion.Version11;
			client.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower;
			client.Timeout = TimeSpan.FromSeconds(options.HttpTimeoutSeconds);
		});

		// Allow consumer to customize HttpClient (e.g., SSL/TLS, handlers, etc.)
		configure?.Invoke(httpClientBuilder);

		return httpClientBuilder;
	}

	/// <summary>
	/// Makes an HTTP handler return the redirects instead of following them.
	/// </summary>
	private static void DisableRedirects(HttpMessageHandler handler)
	{
		if (handler is HttpClientHandler clientHandler)
			clientHandler.AllowAutoRedirect = false;
		else if (handler is SocketsHttpHandler socketsHandler)
			socketsHandler.AllowAutoRedirect = false;
	}

	/// <summary>
	/// Uses Koalesce middleware in the request pipeline.
	/// </summary>
	public static IApplicationBuilder UseKoalesce(this IApplicationBuilder app)
	{
		app.UseMiddleware<KoalesceMiddleware>();
		return app;
	}
}