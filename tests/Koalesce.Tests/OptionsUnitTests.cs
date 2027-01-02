namespace Koalesce.Tests;

[Collection("Koalesce Options Unit Tests")]
public class OptionsUnitTests : KoalesceUnitTestBase
{
	[Fact]
	public void Koalesce_WhenValidConfiguration_ShouldBindKoalesceOptions()
	{
		// Arrange
		var appSettingsStub = new
		{
			Koalesce = new
			{
				Info = new { Title = "My Koalesced API" },
				MergedEndpoint = "/v1/mergedapidefinition.yaml",
				Sources = new List<ApiSource>
				{
					new ApiSource { Url = "https://localhost:5001/v1/apidefinition.json" },
					new ApiSource { Url = "https://localhost:5002/v1/apidefinition.json" }
				}
			}
		};

		var configuration = ConfigurationHelper
			.BuildConfigurationFromObject(appSettingsStub);

		Services.AddKoalesce(configuration);

		var provider = Services.BuildServiceProvider();

		var expectedRoutes = new List<ApiSource>()
		{
			new ApiSource { Url = "https://localhost:5001/v1/apidefinition.json" },
			new ApiSource { Url = "https://localhost:5002/v1/apidefinition.json" }
		};

		// Act
		var options = provider.GetService<IOptions<KoalesceOptions>>()?.Value;

		// Assert
		Assert.NotNull(options);
		Assert.Equal("My Koalesced API", options.Info.Title);
		Assert.Equal("/v1/mergedapidefinition.yaml", options.MergedEndpoint);

		Assert.Equal(expectedRoutes.Count, options.Sources.Count);
		Assert.Equal(expectedRoutes[0].Url, options.Sources[0].Url);
		Assert.Equal(expectedRoutes[1].Url, options.Sources[1].Url);
	}

	[Fact]
	public void Koalesce_WhenNonRequiredConfigValuesAreMissing_ShouldUseDefaultValues()
	{
		// Arrange
		var appSettingsStub = new
		{
			Koalesce = new
			{
				MergedEndpoint = _mergedEndpoint,
				Sources = new List<ApiSource>
			{
				new ApiSource { Url = "https://localhost:5001/v1/apidefinition.json" }
			}
			}
		};

		var configuration = ConfigurationHelper
			.BuildConfigurationFromObject(appSettingsStub);

		Services.AddKoalesce(configuration);

		var provider = Services.BuildServiceProvider();

		// Act
		var options = provider.GetService<IOptions<KoalesceOptions>>()?.Value;

		// Assert
		Assert.NotNull(options);
		Assert.Equal("My Koalesced API", options.Info.Title); // Default title should be set
	}

	[Fact]
	public void Koalesce_WithInvalidGatewayUrl_ShouldThrowValidationException()
	{
		// Arrange
		var appSettingsStub = new
		{
			Koalesce = new
			{
				MergedEndpoint = _mergedEndpoint,
				Sources = new[]
				{
					new { Url = _api1Url }
				},
				ApiGatewayBaseUrl = "localhost:5000" // Invalid URL (no scheme http/https)
			}
		};

		var configuration = ConfigurationHelper
			.BuildConfigurationFromObject(appSettingsStub);

		Services.AddKoalesce(configuration);

		var provider = Services.BuildServiceProvider();

		// Act & Assert
		var exception = Assert.Throws<OptionsValidationException>(() =>
		{
			var options = provider.GetRequiredService<IOptions<Options.KoalesceOptions>>().Value;
		});

		Assert.Contains("ApiGatewayBaseUrl must be a valid absolute URL", exception.Message);
	}

	[Fact]
	public void Koalesce_WithEmptyGatewayUrl_ShouldNotThrowValidationException()
	{
		// Arrange - Empty string is treated as Aggregation Mode
		var appSettingsStub = new
		{
			Koalesce = new
			{
				MergedEndpoint = _mergedEndpoint,
				Sources = new[]
				{
					new { Url = _api1Url }
				},
				ApiGatewayBaseUrl = "" // Empty = Aggregation Mode
			}
		};

		var configuration = ConfigurationHelper
			.BuildConfigurationFromObject(appSettingsStub);

		Services.AddKoalesce(configuration);

		var provider = Services.BuildServiceProvider();

		// Act & Assert - Should NOT throw
		var options = provider.GetRequiredService<IOptions<Options.KoalesceOptions>>().Value;

		Assert.NotNull(options);
		Assert.Empty(options.ApiGatewayBaseUrl);
	}

	[Theory]
	[InlineData("SkipIdenticalPaths", "Use 'PathConflictStrategy' with the value KeepFirst or Fail")]
	[InlineData("FailOnServiceLoadError", "Use 'FailOnSourceLoadError'")]
	[InlineData("Cache:MinExpirationSeconds", "It was removed")]
	[InlineData("Cache:DisableCach", "Check its spelling")]
	[InlineData("MergedEndpont", "Check its spelling")]
	[InlineData("Info:Titel", "Check its spelling")]
	[InlineData("Info:Contact:Mail", "Check its spelling")]
	[InlineData("Info:License:Uri", "Check its spelling")]
	[InlineData("Sources:0:VirtualPrefx", "Check its spelling")]
	public void Koalesce_WhenSettingIsUnknown_ShouldFailWithItsNameAndSolution(string setting, string solution)
	{
		// Act
		var exception = Assert.Throws<OptionsValidationException>(() => GetOptions((setting, "true")));

		// Assert
		Assert.Contains($"Unknown setting 'Koalesce:{setting}'. {solution}", exception.Message);
	}

	[Fact]
	public void Koalesce_WhenSettingHasAnotherCasing_ShouldAcceptIt()
	{
		// Act
		var options = GetOptions(("cache:slidingexpirationseconds", "10"), ("info:title", "Shop"), ("sources:0:virtualprefix", "/shop"));

		// Assert
		Assert.Equal(10, options.Cache.SlidingExpirationSeconds);
		Assert.Equal("Shop", options.Info.Title);
		Assert.Equal("/shop", options.Sources[0].VirtualPrefix);
	}

	[Theory]
	[InlineData("2.1")]
	[InlineData("3")]
	[InlineData("3.3")]
	[InlineData("3.1.x")]
	[InlineData("2.0.0")]
	[InlineData("latest")]
	public void Koalesce_WhenOpenApiVersionIsNotSupported_ShouldThrowValidationException(string version)
	{
		// Act
		var exception = Assert.Throws<OptionsValidationException>(() => GetOptions(("OpenApiVersion", version)));

		// Assert
		Assert.Contains($"Unsupported OpenApiVersion: '{version}'", exception.Message);
	}

	[Theory]
	[InlineData("2.0")]
	[InlineData("3.2")]
	[InlineData("3.1.9")]
	public void Koalesce_WhenOpenApiVersionIsSupported_ShouldAcceptAnyLastNumber(string version) =>
		Assert.Equal(version, GetOptions(("OpenApiVersion", version)).OpenApiVersion);

	[Theory]
	[InlineData("0", "10", "30", "AbsoluteExpirationSeconds (0) must be greater than zero")]
	[InlineData("10", "-1", "30", "SlidingExpirationSeconds (-1) must be greater than zero")]
	[InlineData("10", "20", "30", "SlidingExpirationSeconds (20) cannot be greater than AbsoluteExpirationSeconds (10)")]
	[InlineData("10", "5", "0", "SourceLoadErrorExpirationSeconds (0) must be greater than zero")]
	public void Koalesce_WhenCacheExpirationIsInvalid_ShouldThrowValidationException(
		string absolute, string sliding, string sourceLoadError, string message)
	{
		// Act
		var exception = Assert.Throws<OptionsValidationException>(() => GetOptions(
			("Cache:AbsoluteExpirationSeconds", absolute),
			("Cache:SlidingExpirationSeconds", sliding),
			("Cache:SourceLoadErrorExpirationSeconds", sourceLoadError)));

		// Assert
		Assert.Contains(message, exception.Message);
	}

	[Fact]
	public void Koalesce_WhenPathConflictStrategyDoesNotExist_ShouldFailWithTheSettingName()
	{
		// Act
		var exception = Assert.ThrowsAny<Exception>(() => GetOptions(("PathConflictStrategy", "KeepLast")));

		// Assert
		Assert.Contains("PathConflictStrategy", exception.Message);
	}

	/// <summary>
	/// Returns the options of a configuration with one source and the given settings.
	/// </summary>
	private KoalesceOptions GetOptions(params (string Name, string Value)[] settings)
	{
		var values = settings.ToDictionary(setting => $"Koalesce:{setting.Name}", setting => (string?)setting.Value);
		values["Koalesce:Sources:0:Url"] = _api1Url;

		var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
		Services.AddKoalesce(configuration);

		return Services.BuildServiceProvider().GetRequiredService<IOptions<KoalesceOptions>>().Value;
	}
}
