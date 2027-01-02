namespace Koalesce.Tests.Base;

/// <summary>
/// Base class for Koalesce integration tests.
/// </summary>
[Collection("Koalesce Integration Tests")]
public abstract class KoalesceIntegrationTestBase : IAsyncLifetime
{
	// The library has no constants for these versions.
	protected const string OpenApi30 = "3.0.1";
	protected const string OpenApi31 = "3.1.0";
	protected const string OpenApi32 = "3.2.0";

	protected const string _appSettings = "RestAPIs/appsettings.openapi.json";

	protected WebApplication? _customersApi;
	protected WebApplication? _productsApi;
	protected WebApplication? _inventoryApi;
	protected HttpClient _httpClient = null!;

	private readonly List<WebApplication> _startedApis = [];

	public async Task InitializeAsync()
	{
		// Start the downstream APIs (Customers, Products & Inventory)
		_customersApi = RestAPIs.CustomersApi.Create();
		_productsApi = RestAPIs.ProductsApi.Create();
		_inventoryApi = RestAPIs.InventoryApi.Create();

		await StartAsync(_customersApi);
		await StartAsync(_productsApi);
		await StartAsync(_inventoryApi);
	}

	public async Task DisposeAsync()
	{
		// An application watches its settings files until it is disposed.
		foreach (var api in _startedApis)
			await api.DisposeAsync();
	}

	/// <summary>
	/// Starts an application that is disposed at the end of the test.
	/// </summary>
	private async Task StartAsync(WebApplication api)
	{
		_startedApis.Add(api);
		await api.StartAsync();
	}

	/// <summary>
	/// Starts a Koalesce-powered web application using the given configuration.
	/// </summary>
	protected async Task<WebApplication> StartWebApplicationAsync(string configFile, Action<WebApplicationBuilder> configureServices)
	{
		using var settings = new MemoryStream(Encoding.UTF8.GetBytes(ReadSettings(configFile)));

		WebApplicationBuilder builder = WebApplication.CreateBuilder();
		builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
		builder.Configuration.AddJsonStream(settings);

		configureServices(builder); // Allow subclasses to register their own services

		var app = builder.Build();
		app.UseKoalesce();

		await StartAsync(app);
		_httpClient = new HttpClient { BaseAddress = new Uri(GetUrl(app)) };
		return app;
	}

	/// <summary>
	/// Reads a settings file and replaces the API host names with their running addresses.
	/// </summary>
	protected string ReadSettings(string configFile) =>
		File.ReadAllText(configFile)
			.Replace("http://customers-api", GetUrl(_customersApi!))
			.Replace("http://products-api", GetUrl(_productsApi!))
			.Replace("http://inventory-api", GetUrl(_inventoryApi!));

	/// <summary>
	/// Returns the address of a running API.
	/// </summary>
	protected static string GetUrl(WebApplication api) => api.Urls.First();
}
