namespace Koalesce.Tests;

public partial class IntegrationTests
{
	private const string _sharedPathSettings = "RestAPIs/appsettings.sharedpath.json";

	[Fact]
	public async Task Koalesce_WhenSourcesDefineDifferentMethodsOfAPath_ShouldKeepBothOperations()
	{
		// Arrange
		var koalescingApi = await StartWebApplicationAsync(_sharedPathSettings,
			builder => builder.Services
				.AddKoalesce(builder.Configuration, options => options.PathConflictStrategy = PathConflictStrategy.Fail));

		// Act
		var document = JsonNode.Parse(await _httpClient.GetStringAsync(_mergedOpenApiPath))!;

		// Assert: The parameters and servers of a source must not reach the operation of the other one.
		var path = document["paths"]!["/api/notes/{id}"]!;
		Assert.Equal(["id:integer", "X-Reader:string"], GetParameters("get"));
		Assert.Equal(["id:string"], GetParameters("post"));
		Assert.Equal(["https://reader.test", "https://reader-backup.test"], GetServers("get"));
		Assert.Equal(["https://writer.test"], GetServers("post"));
		Assert.Null(path["parameters"]);

		var content = path["get"]!["responses"]!["200"]!["content"]!["application/json"]!;
		Assert.Equal("{}", content["example"]?.ToJsonString());

		await koalescingApi.StopAsync();

		IEnumerable<string> GetParameters(string method) =>
			path[method]!["parameters"]!.AsArray().Select(parameter => $"{parameter!["name"]}:{parameter["schema"]!["type"]}");

		IEnumerable<string?> GetServers(string method) =>
			path[method]!["servers"]!.AsArray().Select(server => (string?)server!["url"]);
	}

	[Fact]
	public async Task Koalesce_WhenSourcesDefineTheSameMethodOfAPath_ShouldReportTheSkippedOperation()
	{
		// Arrange
		var koalescingApi = await StartWebApplicationAsync(_sharedPathSettings,
			builder => builder.Services
				.AddKoalesce(builder.Configuration, options =>
					options.Sources.Add(new ApiSource { FilePath = "./Fixtures/shared-path-api-b.json" })));

		// Act
		await _httpClient.GetStringAsync(_mergedOpenApiPath);
		var report = JsonNode.Parse(await _httpClient.GetStringAsync("/swagger/v1/report.json"))!;

		// Assert
		var skipped = report["removals"]!["skippedPaths"]!.AsArray().Single()!;
		Assert.Equal("/api/notes/{id}", (string?)skipped["path"]);
		Assert.Equal("POST", (string?)skipped["method"]);

		await koalescingApi.StopAsync();
	}
}
