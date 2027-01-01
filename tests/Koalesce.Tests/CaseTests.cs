namespace Koalesce.Tests;

/// <summary>
/// Merges the public API specifications in the Cases folder and compares them with the result.
/// </summary>
[Trait("Category", "Cases")]
public class CaseTests : KoalesceIntegrationTestBase
{
	private const string _caseSettings = "RestAPIs/appsettings.cases.json";
	private const string _mergedOpenApiPath = "/swagger/v1/swagger.json";

	/// <summary>
	/// Each specification with its output versions, which are its own and the default one when it is newer.
	/// Swagger 2.0 specifications use OpenAPI 3.0 instead of their own version.
	/// </summary>
	public static TheoryData<string, string> Cases
	{
		get
		{
			var cases = new TheoryData<string, string>();
			foreach (string path in Directory.GetFiles("Cases", "*.openapi-*"))
			{
				string file = Path.GetFileName(path);
				string version = GetVersion(file);
				cases.Add(file, version);

				bool isOlderThanDefault = version == OpenApi30;
				if (isOlderThanDefault)
					cases.Add(file, OpenApi31);
			}
			return cases;
		}
	}

	private static string GetVersion(string file)
	{
		bool isSwagger = file.Contains(".openapi-2.0.");
		if (isSwagger || file.Contains(".openapi-3.0."))
			return OpenApi30;

		return file.Contains(".openapi-3.1.") ? OpenApi31 : OpenApi32;
	}

	[Theory]
	[MemberData(nameof(Cases))]
	public async Task Koalesce_WhenSourceIsPublicSpecification_ShouldKeepItsContract(string file, string outputVersion)
	{
		// Arrange
		var source = new ApiSource { FilePath = $"Cases/{file}" };

		// Act
		string merged = await MergeAsync(outputVersion, source);

		// Assert
		AssertSameContract(source, merged, outputVersion);
	}

	[Theory]
	[InlineData(OpenApi31)]
	public async Task Koalesce_WhenPublicSpecificationsShareComponentNames_ShouldKeepEachContract(string outputVersion)
	{
		// Arrange: Both versions of the GitHub API define hundreds of components with the same names.
		var cloud = new ApiSource { FilePath = "Cases/github.openapi-3.1.0.yaml", VirtualPrefix = "/cloud" };
		var enterprise = new ApiSource { FilePath = "Cases/github-enterprise.openapi-3.0.3.json", VirtualPrefix = "/enterprise" };

		// Act
		string merged = await MergeAsync(outputVersion, cloud, enterprise);

		// Assert
		AssertSameContract(cloud, merged, outputVersion);
		AssertSameContract(enterprise, merged, outputVersion);
	}

	private async Task<string> MergeAsync(string outputVersion, params ApiSource[] sources)
	{
		var koalescingApi = await StartWebApplicationAsync(_caseSettings,
			builder => builder.Services
				.AddKoalesce(builder.Configuration, options =>
				{
					options.OpenApiVersion = outputVersion;
					options.Sources = [.. sources];
				}));

		string merged = await _httpClient.GetStringAsync(_mergedOpenApiPath);
		await koalescingApi.StopAsync();
		return merged;
	}

	private static void AssertSameContract(ApiSource source, string merged, string outputVersion)
	{
		var original = SpecificationReader.Read(source.FilePath!);
		var output = JsonNode.Parse(merged)!.AsObject();
		Assert.Equal(outputVersion, (string?)output[OpenApiConstants.OpenApi]);

		var differences = SpecificationComparer.Compare(original, output, source.VirtualPrefix);

		// The same problem usually repeats in many operations.
		var problems = differences
			.GroupBy(difference => GetFieldName(difference.Location))
			.OrderByDescending(group => group.Count())
			.Select(group => $"{group.Count()}x '{group.Key}', as in {group.First().Location}: {group.First().Change}");

		Assert.True(differences.Count == 0, $"{source.FilePath} changed after the merge to OpenAPI {outputVersion}:\n{string.Join("\n", problems)}");
	}

	private static string GetFieldName(string location) =>
		location.Split('/').Last(segment => !int.TryParse(segment, out _));
}
