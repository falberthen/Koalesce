namespace Koalesce.Tests;

public partial class IntegrationTests
{
	private const string _openApi2Source = """
		{
			"swagger": "2.0",
			"info": { "title": "Stock", "version": "v1" },
			"host": "shop.test",
			"schemes": ["https"],
			"paths": { "/stock": { "get": { "responses": { "200": { "description": "OK" } } } } }
		}
		""";

	private const string _simpleSource = """
		{
			"openapi": "3.0.1",
			"info": { "title": "Orders", "version": "v1" },
			"servers": [{ "url": "https://shop.test" }],
			"paths": { "/orders": { "get": { "responses": { "200": { "description": "OK" } } } } }
		}
		""";

	[Fact]
	public async Task Koalesce_WhenASourceHasANewerMajorVersion_ShouldStopTheMerge()
	{
		// Arrange
		var files = new Dictionary<string, string> { [_ordersUrl] = _simpleSource, [_stockUrl] = _openApi2Source };

		// Act
		var exception = await Assert.ThrowsAsync<KoalesceMajorVersionDowngradeException>(
			() => MergeWithReportAsync(files, options => options.OpenApiVersion = "2.0"));

		// Assert
		Assert.Contains("- Orders (3.0.1)", exception.Message);
		Assert.DoesNotContain("Stock", exception.Message);
		Assert.Contains(nameof(KoalesceOptions.AllowMajorVersionDowngrade), exception.Message);
	}

	[Theory]
	[InlineData("2.0", "2.0")]
	[InlineData("2.0", OpenApi31)]
	[InlineData("3.0.1", OpenApi31)]
	[InlineData("3.0.1", OpenApi30)]
	public async Task Koalesce_WhenTheMajorVersionIsNotLower_ShouldMergeWithoutLosses(string sourceVersion, string outputVersion)
	{
		// Arrange
		string source = sourceVersion == "2.0" ? _openApi2Source : _simpleSource;

		// Act
		var result = await MergeWithReportAsync(new() { [_ordersUrl] = source }, options => options.OpenApiVersion = outputVersion);

		// Assert
		Assert.Null(result.Report!.Sources.Single().ConversionLosses);
	}

	[Fact]
	public async Task Koalesce_WhenDowngradeIsAllowed_ShouldReportTheLossesOfEachSource()
	{
		// Arrange
		string source = """
			{
				"openapi": "3.1.0",
				"info": { "title": "Orders", "version": "v1" },
				"servers": [
					{ "url": "https://shop.test" },
					{ "url": "https://{region}.shop.test", "variables": { "region": { "default": "eu" } } }
				],
				"paths": {
					"/orders": {
						"post": {
							"parameters": [
								{ "name": "session", "in": "cookie", "schema": { "type": "string" } },
								{ "name": "filter", "in": "query", "style": "deepObject", "schema": { "type": "object" } }
							],
							"requestBody": {
								"content": {
									"application/json": { "schema": { "oneOf": [{ "type": "string" }, { "type": "integer" }] } },
									"text/csv": { "schema": { "type": "string" } }
								}
							},
							"callbacks": { "done": { "https://shop.test": { "post": { "responses": { "200": { "description": "OK" } } } } } },
							"responses": { "200": { "description": "OK", "links": { "self": { "operationRef": "#/paths/~1orders/post" } } } }
						}
					},
					"/customers": {
						"get": {
							"security": [{ "Login": [] }],
							"responses": {
								"200": {
									"description": "OK",
									"content": { "application/json": { "schema": { "properties": { "id": { "$ref": "#/components/schemas/Id" }, "name": { "$ref": "#/components/schemas/Name" } } } } }
								}
							}
						}
					},
					"/internal": {
						"get": {
							"responses": {
								"200": { "description": "OK", "content": { "application/json": { "schema": { "not": { "type": "string" } } } } }
							}
						}
					}
				},
				"components": {
					"schemas": { "Id": { "type": ["string", "integer"] }, "Name": { "type": ["string", "null"] }, "Unused": { "writeOnly": true } },
					"securitySchemes": { "Login": { "type": "openIdConnect", "openIdConnectUrl": "https://shop.test/login" } }
				}
			}
			""";

		// Act
		var result = await MergeWithReportAsync(
			new() { [_ordersUrl] = source, [_stockUrl] = _simpleSource },
			options =>
			{
				options.OpenApiVersion = "2.0";
				options.AllowMajorVersionDowngrade = true;
				options.Sources[0].ExcludePaths = ["/internal"];
			});

		// Assert
		string[] expected =
		[
			"oneOf or anyOf", "schemas with several types", "callbacks", "links", "parameters in cookies", "parameters with objects",
			"different content for each format", "OpenID Connect or several OAuth flows", "server variables", "servers with another address"
		];
		Assert.Equal(expected, result.Report!.Sources[0].ConversionLosses);
		Assert.Null(result.Report.Sources[1].ConversionLosses);
		Assert.DoesNotContain("session", result.SerializedDocument);
		Assert.Contains("oneOf or anyOf, schemas with several types", MergeReportHtmlRenderer.Render(result.Report));
	}

	[Theory]
	[InlineData(null, true)]
	[InlineData("https://gateway.test", false)]
	public async Task Koalesce_WhenOpenApi2SourcesHaveDifferentHosts_ShouldReportTheLostAddress(string? gateway, bool isLost)
	{
		// Arrange
		var files = new Dictionary<string, string>
		{
			[_ordersUrl] = _openApi2Source,
			[_stockUrl] = _openApi2Source.Replace("shop.test", "stock.test").Replace("/stock", "/items")
		};

		// Act
		var result = await MergeWithReportAsync(files, options =>
		{
			options.OpenApiVersion = "2.0";
			options.ApiGatewayBaseUrl = gateway;
		});

		// Assert
		string[]? expected = isLost ? ["servers with another address"] : null;
		Assert.Null(result.Report!.Sources[0].ConversionLosses);
		Assert.Equal(expected, result.Report.Sources[1].ConversionLosses);
	}

	[Fact]
	public async Task Koalesce_WhenOpenApi2SourcesHaveDifferentBasePaths_ShouldKeepTheAddressOfEachOperation()
	{
		// Arrange: The path is the same, but its address is different.
		string source = _openApi2Source.Replace("\"host\"", "\"basePath\": \"/v1\", \"host\"");
		var files = new Dictionary<string, string> { [_ordersUrl] = source, [_stockUrl] = source.Replace("/v1", "/v2") };

		// Act
		var result = await MergeWithReportAsync(files, options => options.OpenApiVersion = "2.0");

		// Assert
		var document = JsonNode.Parse(result.SerializedDocument)!;
		Assert.Equal("shop.test", (string?)document["host"]);
		Assert.Null(document["basePath"]);
		Assert.Equal(["/v1/stock", "/v2/stock"], document["paths"]!.AsObject().Select(path => path.Key));
		Assert.All(result.Report!.Sources, loaded => Assert.Null(loaded.ConversionLosses));
	}

	[Theory]
	[InlineData("""{ "type": "http", "scheme": "bearer" }""", "Authorization")]
	[InlineData("""{ "type": "apiKey", "in": "cookie", "name": "session" }""", "Cookie")]
	public async Task Koalesce_WhenOutputIsOpenApi2_ShouldDescribeSecurityByItsHeader(string security, string expectedHeader)
	{
		// Arrange
		string source = _simpleSource.Replace("\"paths\"", $$"""
			"security": [{ "Token": [] }],
			"components": { "securitySchemes": { "Token": {{security}} } },
			"paths"
			""");

		// Act
		var result = await MergeWithReportAsync(new() { [_ordersUrl] = source }, options =>
		{
			options.OpenApiVersion = "2.0";
			options.AllowMajorVersionDowngrade = true;
		});

		// Assert
		var scheme = JsonNode.Parse(result.SerializedDocument)!["securityDefinitions"]!["Token"]!;
		Assert.Equal("apiKey", (string?)scheme["type"]);
		Assert.Equal("header", (string?)scheme["in"]);
		Assert.Equal(expectedHeader, (string?)scheme["name"]);
		Assert.Null(result.Report!.Sources.Single().ConversionLosses);
	}

	[Theory]
	[InlineData("""{ "url": "https://{shop}.test", "variables": { "shop": { "description": "Your shop" } } }""", "shop.test")]
	[InlineData("""{ "url": "https://{shop}.test" }""", "shop.test")]
	[InlineData("""{ "url": "https://{shop}.test", "variables": { "shop": { "default": "main" } } }""", "main.test")]
	public async Task Koalesce_WhenOutputIsOpenApi2_ShouldWriteTheServerWithoutVariables(string server, string expectedHost)
	{
		// Arrange
		string source = _simpleSource.Replace("""{ "url": "https://shop.test" }""", server);

		// Act
		var result = await MergeWithReportAsync(new() { [_ordersUrl] = source }, options =>
		{
			options.OpenApiVersion = "2.0";
			options.AllowMajorVersionDowngrade = true;
		});

		// Assert
		Assert.Equal(expectedHost, (string?)JsonNode.Parse(result.SerializedDocument)!["host"]);
	}

	[Fact]
	public async Task Koalesce_WhenOutputIsOpenApi2_ShouldWriteFormsParametersAndResponsesThatAreValid()
	{
		// Arrange
		string source = CreateSource("""
			"parameters": [
				{ "name": "status", "in": "query", "schema": { "anyOf": [{ "$ref": "#/components/schemas/Status" }, { "type": "null" }] } },
				{ "name": "filter", "in": "query", "deprecated": true, "schema": { "type": "object", "properties": { "id": { "type": "string" } } } }
			],
			"requestBody": {
				"content": {
					"multipart/form-data": {
						"schema": {
							"allOf": [
								{ "$ref": "#/components/schemas/Upload" },
								{ "type": "object", "required": ["name"], "properties": { "name": { "type": "string" } } }
							]
						}
					}
				}
			},
			"responses": {
				"2XX": { "description": "OK", "headers": { "Limit": { "$ref": "#/components/headers/Limit" } } },
				"4XX": { "description": "Error" }
			}
			""", """
			"headers": { "Limit": { "required": true, "example": 5, "schema": { "type": "integer" } } },
			"schemas": {
				"Status": { "type": "string", "enum": ["open"] },
				"Upload": { "type": "object", "properties": { "file": { "type": "string", "contentMediaType": "application/octet-stream" }, "data": { "type": "object" } } }
			}
			""", OpenApi31);

		// Act
		var (operation, losses, _) = await ConvertAsync(source, "2.0");

		// Assert
		AssertJson("""
			[
				{ "in": "query", "name": "status", "type": "string", "enum": ["open"], "x-nullable": true },
				{ "in": "query", "name": "filter", "type": "string", "x-deprecated": true },
				{ "in": "formData", "name": "file", "type": "file" },
				{ "in": "formData", "name": "data", "type": "string" },
				{ "in": "formData", "name": "name", "required": true, "type": "string" }
			]
			""", operation["parameters"]);
		AssertJson("""
			{
				"200": { "description": "OK", "headers": { "Limit": { "type": "integer", "x-required": true, "x-example": 5 } } },
				"default": { "description": "Error" }
			}
			""", operation["responses"]);
		Assert.Equal(
			["deprecated outside operations", "parameters with objects", "forms with objects or without fields", "response ranges such as 4XX", "contentMediaType"],
			losses);
	}

	/// <summary>
	/// Merges the specifications served at the given URLs and returns the document with its report.
	/// </summary>
	private static async Task<MergeResult> MergeWithReportAsync(
		Dictionary<string, string> files, Action<KoalesceOptions> configure, ILoggerProvider? log = null)
	{
		var services = new ServiceCollection().AddLogging(logging =>
		{
			if (log is not null)
				logging.AddProvider(log);
		});
		services.AddKoalesce(
			new ConfigurationBuilder().AddJsonFile(_contractSettings).Build(),
			options =>
			{
				options.Sources = [.. files.Keys.Select(url => new ApiSource { Url = url })];
				configure(options);
			},
			client => client.ConfigurePrimaryHttpMessageHandler(() => new RemoteFilesHandler(files)));
		using var provider = services.BuildServiceProvider();

		return await provider.GetRequiredService<IKoalesceMergeService>().MergeSpecificationsAsync();
	}
}
