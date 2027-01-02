namespace Koalesce.Tests;

public partial class IntegrationTests
{
	const string _identicalPathSettings = "RestAPIs/appsettings.identicalpaths.json";	

	[Fact]
	public async Task KoalesceForOpenAPI_WhenIdenticalPaths_AndPathConflictStrategyIsFail_ShouldReturnHttp500()
	{
		// Arrange
		var koalescingApi = await StartWebApplicationAsync(_identicalPathSettings, builder =>
		{
			builder.Services
				.AddKoalesce(builder.Configuration);
		});

		// Act
		var response = await _httpClient.GetAsync(_mergedApiGatewayPath);
		var responseContent = await response.Content.ReadAsStringAsync();

		// Assert
		Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
		// Middleware now returns structured error without exposing internal details
		Assert.Contains("Failed to Koalesce API specifications", responseContent);
		Assert.Contains("traceId", responseContent);

		await koalescingApi.StopAsync();
	}

	[Fact]
	public async Task Koalesce_WhenNoSourceCanBeLoaded_ShouldReturnInternalServerError()
	{
		// Arrange
		var koalescingApi = await StartWebApplicationAsync(_contractSettings,
			builder => builder.Services
				.AddKoalesce(builder.Configuration, options =>
				{
					options.Sources = [new ApiSource { FilePath = "Fixtures/non-existent.json" }];
				}));

		// Act
		var response = await _httpClient.GetAsync(_mergedOpenApiPath);

		// Assert
		Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);

		await koalescingApi.StopAsync();
	}
}
