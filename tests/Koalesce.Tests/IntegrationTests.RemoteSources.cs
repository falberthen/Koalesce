namespace Koalesce.Tests;

public partial class IntegrationTests
{
	private const string _remoteSourceUrl = "https://orders.test/docs/openapi.json";
	private const string _ordersUrl = "https://orders.test/openapi.json";
	private const string _stockUrl = "https://stock.test/openapi.json";

	[Theory]
	[InlineData("/api/v3", "https://orders.test/api/v3")]
	[InlineData("v3", "https://orders.test/docs/v3")]
	[InlineData("/", "https://orders.test")]
	[InlineData("//api.test/v3", "https://api.test/v3")]
	[InlineData("/api/{version}", "https://orders.test/api/{version}")]
	[InlineData("{scheme}://api.test", "{scheme}://api.test")]
	[InlineData("http://api.test/", "http://api.test/")]
	public async Task Koalesce_WhenServerUrlIsRelative_ShouldCompleteItWithTheSourceAddress(string url, string expectedUrl)
	{
		// Arrange & Act
		var document = await MergeRemoteSourceAsync($$"""
			{
				"openapi": "3.0.1",
				"info": { "title": "Orders", "version": "v1" },
				"servers": [{ "url": "{{url}}" }],
				"paths": { "/orders": { "get": { "responses": { "200": { "description": "OK" } } } } }
			}
			""");

		// Assert
		Assert.Equal(expectedUrl, (string?)document["servers"]![0]!["url"]);
		Assert.Equal(expectedUrl, (string?)document["paths"]!["/orders"]!["get"]!["servers"]![0]!["url"]);
	}

	[Theory]
	[InlineData(OpenApi30, """{"minimum":0,"exclusiveMinimum":true}""")]
	[InlineData(OpenApi31, """{"exclusiveMinimum":0}""")]
	public async Task Koalesce_WhenExclusiveLimitIsANumberInOpenApi30_ShouldKeepTheSourceAndTheLimit(string version, string expectedSchema)
	{
		// Arrange & Act
		var document = await MergeRemoteSourceAsync("""
			{
				"openapi": "3.0.1",
				"info": { "title": "Orders", "version": "v1" },
				"paths": {
					"/orders": {
						"get": {
							"parameters": [{ "name": "page", "in": "query", "schema": { "exclusiveMinimum": 0 } }],
							"responses": { "200": { "description": "OK" } }
						}
					}
				}
			}
			""", version);

		// Assert
		AssertJson(expectedSchema, document["paths"]!["/orders"]!["get"]!["parameters"]![0]!["schema"]);
	}

	[Theory]
	[InlineData("""{ "type": "integer", "minimum": 1, "exclusiveMinimum": true, "maximum": 9, "multipleOf": 2 }""",
		"""{ "type": "integer", "exclusiveMinimum": 1, "maximum": 9, "multipleOf": 2 }""")]
	[InlineData("""{ "type": "integer", "minimum": 1, "exclusiveMinimum": false }""", """{ "type": "integer", "minimum": 1 }""")]
	[InlineData("""{ "type": "integer", "exclusiveMaximum": 9 }""", """{ "type": "integer", "exclusiveMaximum": 9 }""")]
	[InlineData("""{ "type": "integer", "minimum": 5, "exclusiveMinimum": 0 }""", """{ "type": "integer", "minimum": 5 }""")]
	[InlineData("""{ "type": "integer", "maximum": 9, "exclusiveMaximum": 5 }""", """{ "type": "integer", "exclusiveMaximum": 5 }""")]
	[InlineData("""{ "type": "array", "items": { "type": "string" }, "minItems": 1, "maxItems": 5, "uniqueItems": true }""",
		"""{ "type": "array", "items": { "type": "string" }, "minItems": 1, "maxItems": 5, "uniqueItems": true }""")]
	public async Task Koalesce_WhenOpenApi2ParameterHasRestrictions_ShouldKeepThem(string parameter, string expectedSchema)
	{
		// Arrange
		var queryParameter = CreateParameter("query", parameter);
		var formField = CreateParameter("formData", parameter);

		// Act
		var operation = await MergeSwaggerOperationAsync([queryParameter, formField]);

		// Assert
		var content = operation["requestBody"]!["content"]!.AsObject().Single().Value!;
		AssertJson(expectedSchema, operation["parameters"]![0]!["schema"]);
		AssertJson(expectedSchema, content["schema"]!["properties"]!["formData"]);
	}

	[Theory]
	[InlineData(null, null, false)]
	[InlineData("csv", null, false)]
	[InlineData("multi", null, null)]
	[InlineData("pipes", "pipeDelimited", null)]
	public async Task Koalesce_WhenOpenApi2ParameterIsAList_ShouldKeepItsFormat(string? format, string? expectedStyle, bool? expectedExplode)
	{
		// Arrange
		var parameter = CreateParameter("query", """{ "type": "array", "items": { "type": "string" } }""");
		if (format is not null)
			parameter["collectionFormat"] = format;

		// Act
		var operation = await MergeSwaggerOperationAsync([parameter]);

		// Assert
		var merged = operation["parameters"]![0]!;
		Assert.Equal(expectedStyle, (string?)merged["style"]);
		Assert.Equal(expectedExplode, (bool?)merged["explode"]);
	}

	[Fact]
	public async Task Koalesce_WhenOpenApi2ResponseHasNoSchema_ShouldNotAddContent()
	{
		// Arrange & Act
		var operation = await MergeSwaggerOperationAsync([]);

		// Assert
		Assert.Null(operation["responses"]!["204"]!["content"]);
		Assert.NotNull(operation["responses"]!["200"]!["content"]);
	}

	[Theory]
	[InlineData("Null")]
	[InlineData("no")]
	[InlineData(".NaN")]
	[InlineData("16_9")]
	[InlineData("0x1F")]
	[InlineData("1e3")]
	[InlineData("+01:00")]
	public async Task Koalesce_WhenTextLooksLikeAnotherTypeInYaml_ShouldWriteItWithQuotes(string title)
	{
		// Arrange
		var koalescingApi = await StartWebApplicationAsync(_contractSettings,
			builder => builder.Services.AddKoalesce(builder.Configuration, options =>
			{
				options.MergedEndpoint = "/merged.yaml";
				options.Info.Title = title;
			}));

		// Act
		string document = await _httpClient.GetStringAsync("/merged.yaml");

		// Assert
		Assert.Contains($"title: '{title}'", document);

		await koalescingApi.StopAsync();
	}

	[Fact]
	public async Task Koalesce_WhenFieldNamesLookLikeAnotherTypeInYaml_ShouldKeepThem()
	{
		// Arrange
		const string example = """{ "NULL": "a", "items": [{ "on": "b", "no": { "off": "c" } }] }""";
		string file = Path.GetTempFileName();
		await File.WriteAllTextAsync(file, $$"""
			{
				"openapi": "3.0.1",
				"info": { "title": "Orders", "version": "v1" },
				"paths": { "/orders": { "get": { "x-sample": {{example}}, "responses": { "200": { "description": "OK" } } } } }
			}
			""");

		try
		{
			var koalescingApi = await StartWebApplicationAsync(_contractSettings,
				builder => builder.Services.AddKoalesce(builder.Configuration, options =>
				{
					options.MergedEndpoint = "/merged.yaml";
					options.Sources = [new ApiSource { FilePath = file }];
				}));

			// Act
			string document = await _httpClient.GetStringAsync("/merged.yaml");
			await koalescingApi.StopAsync();

			// Assert
			string[] lines = document.Split('\n', StringSplitOptions.TrimEntries);
			Assert.Contains("'NULL': a", lines);
			Assert.Contains("- 'on': b", lines);
			Assert.Contains("'no':", lines);
			Assert.Contains("'off': c", lines);
		}
		finally
		{
			File.Delete(file);
		}
	}

	[Fact]
	public async Task Koalesce_WhenTextHasAControlCharacter_ShouldEscapeItInYaml()
	{
		// Arrange
		var koalescingApi = await StartWebApplicationAsync(_contractSettings,
			builder => builder.Services.AddKoalesce(builder.Configuration, options =>
			{
				options.MergedEndpoint = "/merged.yaml";
				options.Info.Title = "a\u001ab";
			}));

		// Act
		string document = await _httpClient.GetStringAsync("/merged.yaml");

		// Assert
		Assert.Contains("title: \"a\\u001Ab\"", document);

		await koalescingApi.StopAsync();
	}

	[Fact]
	public async Task Koalesce_WhenXmlFlagsAreFalse_ShouldKeepTheElementName()
	{
		// Arrange
		var specification = """
			{
				"openapi": "3.0.1",
				"info": { "title": "Orders", "version": "v1" },
				"paths": {
					"/orders": {
						"get": {
							"parameters": [{
								"name": "id",
								"in": "query",
								"schema": { "type": "string", "xml": { "name": "order", "attribute": false, "wrapped": false } }
							}],
							"responses": { "200": { "description": "OK" } }
						}
					}
				}
			}
			""";

		// Act
		var document = await MergeRemoteSourceAsync(specification, version: "3.2.0");

		// Assert
		var schema = document["paths"]!["/orders"]!["get"]!["parameters"]![0]!["schema"]!;
		AssertJson("""{ "name": "order" }""", schema["xml"]);
	}

	[Fact]
	public async Task Koalesce_WhenListFormatComesBeforeLocation_ShouldKeepTheFormat()
	{
		// Arrange
		var parameter = JsonNode.Parse("""
			{ "collectionFormat": "csv", "in": "query", "name": "ids", "type": "array", "items": { "type": "string" } }
			""");

		// Act
		var operation = await MergeSwaggerOperationAsync([parameter]);

		// Assert
		var merged = operation["parameters"]![0]!;
		Assert.Null(merged["style"]);
		Assert.False((bool?)merged["explode"]);
	}

	[Fact]
	public async Task Koalesce_WhenOpenApi2HasNoHost_ShouldUseTheHostOfTheSource()
	{
		// Arrange
		var specification = """
			{
				"swagger": "2.0",
				"info": { "title": "Orders", "version": "v1" },
				"basePath": "/api",
				"schemes": ["https"],
				"paths": {
					"/orders": { "get": { "responses": { "200": { "description": "OK" } } } },
					"/legacy": { "get": { "schemes": ["http"], "responses": { "200": { "description": "OK" } } } }
				}
			}
			""";

		// Act
		var document = await MergeRemoteSourceAsync(specification);

		// Assert
		var legacyServer = document["paths"]!["/legacy"]!["get"]!["servers"]![0]!;
		Assert.Equal("https://orders.test/api", (string?)document["servers"]![0]!["url"]);
		Assert.Equal("http://orders.test/api", (string?)legacyServer["url"]);
	}

	[Fact]
	public async Task Koalesce_WhenFormFieldsAreShared_ShouldKeepAllOfThem()
	{
		// Arrange
		var specification = """
			{
				"swagger": "2.0",
				"info": { "title": "Orders", "version": "v1" },
				"host": "orders.example.com",
				"parameters": {
					"code": { "name": "code", "in": "formData", "type": "string" },
					"size": { "name": "size", "in": "formData", "type": "integer" }
				},
				"paths": {
					"/orders": {
						"post": {
							"parameters": [{ "$ref": "#/parameters/code" }, { "$ref": "#/parameters/size" }],
							"responses": { "200": { "description": "OK" } }
						}
					}
				}
			}
			""";

		// Act
		var document = await MergeRemoteSourceAsync(specification);

		// Assert
		var content = document["paths"]!["/orders"]!["post"]!["requestBody"]!["content"]!.AsObject().Single().Value!;
		AssertJson("""{ "code": { "type": "string" }, "size": { "type": "integer" } }""", content["schema"]!["properties"]);
	}

	[Fact]
	public async Task Koalesce_WhenABodyIsShared_ShouldKeepTheFormatsOfTheOperation()
	{
		// Arrange
		var specification = """
			{
				"swagger": "2.0",
				"info": { "title": "Orders", "version": "v1" },
				"parameters": { "order": { "name": "order", "in": "body", "schema": { "type": "string" } } },
				"paths": {
					"/orders": {
						"post": {
							"consumes": ["text/xml"],
							"parameters": [{ "$ref": "#/parameters/order" }],
							"responses": { "200": { "description": "OK" } }
						}
					}
				}
			}
			""";

		// Act
		var document = await MergeRemoteSourceAsync(specification);

		// Assert
		var content = document["paths"]!["/orders"]!["post"]!["requestBody"]!["content"]!.AsObject();
		Assert.Equal("text/xml", content.Single().Key);
	}

	[Theory]
	[InlineData("""{ "type": "object", "properties": { "id": { "type": "string" }, "extra": false } }""",
		"""{ "type": "object", "properties": { "id": { "type": "string" }, "extra": { "not": { } } } }""")]
	[InlineData("""{ "type": "array", "items": true }""", """{ "type": "array", "items": { } }""")]
	[InlineData("""{ "type": "string", "example": "a\u001ab" }""", """{ "type": "string", "example": "a\u001ab" }""")]
	[InlineData("""{ "definitions": { "Id": { "nullable": true } } }""", """{ "definitions": { "Id": { "nullable": true } } }""")]
	public async Task Koalesce_WhenSchemaHasUncommonSyntax_ShouldKeepIt(string schema, string expectedSchema)
	{
		// Arrange
		var specification = $$"""
			{
				"openapi": "3.1.0",
				"info": { "title": "Orders", "version": "v1" },
				"paths": {
					"/orders": {
						"post": {
							"requestBody": { "nullable": true, "content": { "application/json": { "schema": {{schema}} } } },
							"responses": { "200": { "description": "OK" } }
						}
					}
				}
			}
			""";

		// Act
		var document = await MergeRemoteSourceAsync(specification);

		// Assert
		var requestBody = document["paths"]!["/orders"]!["post"]!["requestBody"]!;
		AssertJson(expectedSchema, requestBody["content"]!["application/json"]!["schema"]);
		Assert.DoesNotContain("x-koalesce", document.ToJsonString());
	}

	[Fact]
	public async Task Koalesce_WhenManyOpenApi2SourcesUseOAuth_ShouldKeepAllOfThem()
	{
		// Arrange
		const int sourceCount = 60;
		var directory = Directory.CreateTempSubdirectory("koalesce-");

		try
		{
			for (int i = 0; i < sourceCount; i++)
			{
				await File.WriteAllTextAsync(Path.Combine(directory.FullName, $"{i}.json"), $$"""
					{
						"swagger": "2.0",
						"info": { "title": "Api{{i}}", "version": "v1" },
						"securityDefinitions": {
							"oauth{{i}}": {
								"type": "oauth2",
								"flow": "implicit",
								"authorizationUrl": "https://login.example.com/{{i}}",
								"scopes": { "read": "Read" }
							}
						},
						"security": [{ "oauth{{i}}": ["read"] }],
						"paths": { "/api{{i}}": { "get": { "responses": { "200": { "description": "OK" } } } } }
					}
					""");
			}

			var koalescingApi = await StartWebApplicationAsync(_contractSettings,
				builder => builder.Services.AddKoalesce(builder.Configuration, options =>
					options.Sources = [.. Enumerable.Range(0, sourceCount)
						.Select(i => new ApiSource { FilePath = Path.Combine(directory.FullName, $"{i}.json") })]));

			// Act
			var document = JsonNode.Parse(await _httpClient.GetStringAsync(_mergedOpenApiPath))!;
			await koalescingApi.StopAsync();

			// Assert
			Assert.Equal(sourceCount, document["paths"]!.AsObject().Count);
			Assert.All(Enumerable.Range(0, sourceCount), i =>
			{
				var flow = document["components"]!["securitySchemes"]![$"oauth{i}"]!["flows"]!["implicit"]!;
				Assert.Equal($"https://login.example.com/{i}", (string?)flow["authorizationUrl"]);
			});
		}
		finally
		{
			directory.Delete(recursive: true);
		}
	}

	[Theory]
	[InlineData("object", "application/json")]
	[InlineData("file", "application/octet-stream")]
	public async Task Koalesce_WhenOpenApi2DoesNotDeclareTheResponseFormat_ShouldUseTheOneOfItsType(string type, string expectedFormat)
	{
		// Arrange & Act
		var document = await MergeRemoteSourceAsync($$"""
			{
				"swagger": "2.0",
				"info": { "title": "Orders", "version": "v1" },
				"paths": {
					"/orders": { "get": { "responses": { "200": { "description": "OK", "schema": { "type": "{{type}}" } } } } }
				}
			}
			""");

		// Assert
		var content = document["paths"]!["/orders"]!["get"]!["responses"]!["200"]!["content"]!.AsObject();
		Assert.Equal(expectedFormat, content.Single().Key);
	}

	[Fact]
	public async Task Koalesce_WhenReferencePointsToPartOfAnotherObject_ShouldReplaceItWithACopy()
	{
		// Arrange & Act
		var document = await MergeRemoteSourceAsync("""
			{
				"openapi": "3.0.1",
				"info": { "title": "Orders", "version": "v1" },
				"components": {
					"responses": {
						"Failure": { "description": "Failure", "content": { "application/json": { "schema": { "type": "integer" } } } }
					}
				},
				"paths": {
					"/orders": {
						"get": { "responses": { "400": { "$ref": "#/paths/~1items/get/responses/400" } } }
					},
					"/items": {
						"get": {
							"responses": {
								"400": {
									"description": "Invalid",
									"content": {
										"application/json": {
											"schema": { "$ref": "#/components/responses/Failure/content/application~1json/schema" }
										}
									}
								}
							}
						}
					}
				}
			}
			""");

		// Assert
		var response = document["paths"]!["/orders"]!["get"]!["responses"]!["400"];
		AssertJson("""{ "description": "Invalid", "content": { "application/json": { "schema": { "type": "integer" } } } }""", response);
	}

	[Fact]
	public async Task Koalesce_WhenFileHasNoServer_ShouldNotUseTheServerOfAnotherSource()
	{
		// Arrange
		var directory = Directory.CreateTempSubdirectory("koalesce-");
		string CreateSource(string path, string servers)
		{
			string file = Path.Combine(directory.FullName, $"{path}.json");
			File.WriteAllText(file, $$"""
				{
					"openapi": "3.0.1",
					"info": { "title": "{{path}}", "version": "v1" },
					{{servers}}
					"paths": { "/{{path}}": { "get": { "responses": { "200": { "description": "OK" } } } } }
				}
				""");
			return file;
		}

		try
		{
			string orders = CreateSource("orders", """ "servers": [{ "url": "https://orders.test" }], """);
			string items = CreateSource("items", "");

			var koalescingApi = await StartWebApplicationAsync(_contractSettings,
				builder => builder.Services.AddKoalesce(builder.Configuration, options =>
					options.Sources = [new ApiSource { FilePath = orders }, new ApiSource { FilePath = items }]));

			// Act
			var document = JsonNode.Parse(await _httpClient.GetStringAsync(_mergedOpenApiPath))!;
			await koalescingApi.StopAsync();

			// Assert
			Assert.Equal("/", (string?)document["paths"]!["/items"]!["get"]!["servers"]![0]!["url"]);
		}
		finally
		{
			directory.Delete(recursive: true);
		}
	}

	[Theory]
	[InlineData("/api/v1", null, "/api/v1")]
	[InlineData("https://orders.test/api", "orders.test", "/api")]
	[InlineData("//orders.test/api", "orders.test", "/api")]
	public async Task Koalesce_WhenOutputIsOpenApi2_ShouldWriteTheAddress(string url, string? expectedHost, string expectedBasePath)
	{
		// Arrange
		string file = Path.GetTempFileName();
		await File.WriteAllTextAsync(file, $$"""
			{
				"openapi": "3.0.1",
				"info": { "title": "Orders", "version": "v1" },
				"servers": [{ "url": "{{url}}" }],
				"paths": { "/orders": { "get": { "responses": { "200": { "description": "OK" } } } } }
			}
			""");

		try
		{
			var koalescingApi = await StartWebApplicationAsync(_contractSettings,
				builder => builder.Services.AddKoalesce(builder.Configuration, options =>
				{
					options.Sources = [new ApiSource { FilePath = file }];
					options.OpenApiVersion = "2.0";
					options.AllowMajorVersionDowngrade = true;
				}));

			// Act
			var document = JsonNode.Parse(await _httpClient.GetStringAsync(_mergedOpenApiPath))!;
			await koalescingApi.StopAsync();

			// Assert
			Assert.Equal(expectedHost, (string?)document["host"]);
			Assert.Equal(expectedBasePath, (string?)document["basePath"]);
		}
		finally
		{
			File.Delete(file);
		}
	}

	[Fact]
	public async Task Koalesce_WhenOutputIsOpenApi2_ShouldKeepUploadsAndUniqueItems()
	{
		// Arrange
		var specification = """
			{
				"swagger": "2.0",
				"info": { "title": "Orders", "version": "v1" },
				"paths": {
					"/orders": {
						"post": {
							"consumes": ["multipart/form-data"],
							"parameters": [
								{ "name": "ids", "in": "query", "type": "array", "items": { "type": "string" }, "uniqueItems": true },
								{ "name": "photo", "in": "formData", "type": "file" }
							],
							"responses": { "200": { "description": "OK" } }
						}
					}
				}
			}
			""";

		// Act
		var document = await MergeRemoteSourceAsync(specification, version: "2.0");

		// Assert
		var parameters = document["paths"]!["/orders"]!["post"]!["parameters"]!.AsArray();
		Assert.True((bool?)parameters.Single(parameter => (string?)parameter!["name"] == "ids")!["uniqueItems"]);
		Assert.Equal("file", (string?)parameters.Single(parameter => (string?)parameter!["name"] == "photo")!["type"]);
	}

	[Fact]
	public async Task Koalesce_WhenOutputIsOpenApi2_ShouldKeepABodyThatAlsoAcceptsAForm()
	{
		// Arrange
		var specification = """
			{
				"swagger": "2.0",
				"info": { "title": "Orders", "version": "v1" },
				"paths": {
					"/orders": {
						"post": {
							"consumes": ["application/json", "multipart/form-data"],
							"parameters": [{ "name": "ids", "in": "body", "schema": { "type": "array", "items": { "type": "string" } } }],
							"responses": { "200": { "description": "OK" } }
						}
					}
				}
			}
			""";

		// Act
		var document = await MergeRemoteSourceAsync(specification, version: "2.0");

		// Assert
		var operation = document["paths"]!["/orders"]!["post"]!;
		Assert.Equal("body", (string?)operation["parameters"]!.AsArray().Single()!["in"]);
		AssertJson("""["application/json"]""", operation["consumes"]);
	}

	[Fact]
	public async Task Koalesce_WhenOnlyAnExtensionReferencesASchema_ShouldKeepTheSchema()
	{
		// Arrange & Act
		var document = await MergeRemoteSourceAsync("""
			{
				"openapi": "3.0.1",
				"info": { "title": "Orders", "version": "v1" },
				"components": { "schemas": { "Event": { "type": "string" }, "Unused": { "type": "string" } } },
				"paths": {
					"/orders": {
						"get": {
							"x-events": [{ "schema": { "$ref": "#/components/schemas/Event" } }],
							"responses": { "200": { "description": "OK" } }
						}
					}
				}
			}
			""");

		// Assert
		Assert.Equal("Event", document["components"]!["schemas"]!.AsObject().Single().Key);
	}

	[Fact]
	public async Task Koalesce_WhenAPathHasNoOperations_ShouldAddTheOnesOfAnotherSource()
	{
		// Arrange
		string emptyPath = Path.GetTempFileName();
		string otherPath = Path.GetTempFileName();
		await File.WriteAllTextAsync(emptyPath, """
			{ "openapi": "3.0.1", "info": { "title": "Empty", "version": "v1" }, "paths": { "/orders": {} } }
			""");
		await File.WriteAllTextAsync(otherPath, """
			{
				"openapi": "3.0.1",
				"info": { "title": "Orders", "version": "v1" },
				"paths": { "/orders": { "get": { "responses": { "200": { "description": "OK" } } } } }
			}
			""");

		try
		{
			var koalescingApi = await StartWebApplicationAsync(_contractSettings,
				builder => builder.Services.AddKoalesce(builder.Configuration, options =>
					options.Sources = [new ApiSource { FilePath = emptyPath }, new ApiSource { FilePath = otherPath }]));

			// Act
			var document = JsonNode.Parse(await _httpClient.GetStringAsync(_mergedOpenApiPath))!;
			await koalescingApi.StopAsync();

			// Assert
			Assert.NotNull(document["paths"]!["/orders"]!["get"]);
		}
		finally
		{
			File.Delete(emptyPath);
			File.Delete(otherPath);
		}
	}

	[Fact]
	public async Task Koalesce_WhenThereIsASingleSource_ShouldKeepTheFieldsOfTheDocument()
	{
		// Arrange & Act
		var document = await MergeRemoteSourceAsync("""
			{
				"openapi": "3.1.0",
				"info": { "title": "Orders", "version": "v1" },
				"externalDocs": { "url": "https://orders.test/docs" },
				"x-maturity": "stable",
				"paths": { "/orders": { "get": { "responses": { "200": { "description": "OK" } } } } }
			}
			""");

		// Assert
		Assert.Equal("https://orders.test/docs", (string?)document["externalDocs"]!["url"]);
		Assert.Equal("stable", (string?)document["x-maturity"]);
	}

	[Fact]
	public async Task Koalesce_WhenAOpenApi2ExtensionHasReferences_ShouldConvertThem()
	{
		// Arrange & Act
		var document = await MergeRemoteSourceAsync("""
			{
				"swagger": "2.0",
				"info": { "title": "Orders", "version": "v1" },
				"definitions": { "Event": { "type": "string" } },
				"parameters": { "Region": { "name": "region", "in": "query", "type": "string" } },
				"paths": {
					"/orders": {
						"get": {
							"x-samples": [{ "$ref": "#/definitions/Event" }, { "$ref": "#/parameters/Region" }],
							"responses": { "200": { "description": "OK" } }
						}
					}
				}
			}
			""");

		// Assert
		AssertJson(
			"""[{ "$ref": "#/components/schemas/Event" }, { "$ref": "#/components/parameters/Region" }]""",
			document["paths"]!["/orders"]!["get"]!["x-samples"]);
		Assert.NotNull(document["components"]!["schemas"]!["Event"]);
		Assert.NotNull(document["components"]!["parameters"]!["Region"]);
	}

	[Fact]
	public async Task Koalesce_WhenALinkUsesTheWholeBody_ShouldKeepTheExpression()
	{
		// Arrange & Act
		var document = await MergeRemoteSourceAsync("""
			{
				"openapi": "3.0.1",
				"info": { "title": "Orders", "version": "v1" },
				"paths": {
					"/orders": {
						"get": {
							"operationId": "getOrder",
							"responses": {
								"200": {
									"description": "OK",
									"links": { "self": { "operationId": "getOrder", "parameters": { "id": "$response.body#", "code": "$response.body#/code" } } }
								}
							}
						}
					}
				}
			}
			""");

		// Assert
		var link = document["paths"]!["/orders"]!["get"]!["responses"]!["200"]!["links"]!["self"]!;
		AssertJson("""{ "id": "$response.body#", "code": "$response.body#/code" }""", link["parameters"]);
	}

	[Fact]
	public async Task Koalesce_WhenAListIsSeparatedByTabs_ShouldKeepTheSourceAndTheFormat()
	{
		// Arrange
		var parameter = CreateParameter("query", """{ "type": "array", "items": { "type": "string" }, "collectionFormat": "tsv" }""");

		// Act
		var operation = await MergeSwaggerOperationAsync(new JsonArray(parameter));

		// Assert
		Assert.Equal("tsv", (string?)operation["parameters"]![0]!["x-collectionFormat"]);
	}

	[Fact]
	public async Task Koalesce_WhenAYamlTextIsLong_ShouldKeepIt()
	{
		// Arrange
		string longText = new('a', 70_000);
		string file = Path.ChangeExtension(Path.GetTempFileName(), ".yaml");
		await File.WriteAllTextAsync(file,
			$"openapi: 3.0.1\ninfo:\n  title: Orders\n  version: v1\npaths:\n  /orders:\n    get:\n      description: {longText}\n      responses:\n        '200':\n          description: OK\n");

		try
		{
			var koalescingApi = await StartWebApplicationAsync(_contractSettings,
				builder => builder.Services.AddKoalesce(
					builder.Configuration, options => options.Sources = [new ApiSource { FilePath = file }]));

			// Act
			var document = JsonNode.Parse(await _httpClient.GetStringAsync(_mergedOpenApiPath))!;
			await koalescingApi.StopAsync();

			// Assert
			Assert.Equal(longText, (string?)document["paths"]!["/orders"]!["get"]!["description"]);
		}
		finally
		{
			File.Delete(file);
		}
	}

	[Fact]
	public async Task Koalesce_WhenYamlHasATabInAnEmptyLine_ShouldLoadTheSource()
	{
		// Arrange & Act
		var document = await MergeRemoteSourceAsync(
			"openapi: 3.0.1\ninfo:\n  title: Orders\n  version: v1\n\t\npaths:\n  /orders:\n    get:\n      responses:\n        '200':\n          description: OK\n");

		// Assert
		Assert.NotNull(document["paths"]!["/orders"]!["get"]);
	}

	[Fact]
	public async Task Koalesce_WhenTheLibraryRejectsASource_ShouldReportTheReason()
	{
		// Arrange
		string specification = "openapi: 3.0.1\npaths: {";

		var services = new ServiceCollection().AddLogging();
		services.AddKoalesce(
			new ConfigurationBuilder().AddJsonFile(_contractSettings).Build(),
			options => options.Sources = [new ApiSource { Url = "https://orders.test/openapi.yaml" }],
			client => client.ConfigurePrimaryHttpMessageHandler(() => new RemoteSourceHandler(specification)));
		using var provider = services.BuildServiceProvider();

		// Act
		var mergeService = provider.GetRequiredService<IKoalesceMergeService>();
		var exception = await Assert.ThrowsAsync<KoalescePathCouldNotBeLoadedException>(() => mergeService.MergeSpecificationsAsync());

		// Assert
		Assert.Contains("No paths found. ", exception.Message);
	}

	[Fact]
	public async Task Koalesce_WhenPathsDifferOnlyInTheirSlashes_ShouldKeepBothWithAVirtualPrefix()
	{
		// Arrange & Act
		var document = await MergeRemoteSourceAsync("""
			{
				"openapi": "3.0.1",
				"info": { "title": "Orders", "version": "v1" },
				"paths": {
					"/orders": { "get": { "responses": { "200": { "description": "OK" } } } },
					"//orders": { "get": { "responses": { "200": { "description": "OK" } } } }
				}
			}
			""", virtualPrefix: "/sales");

		// Assert
		Assert.Equal(["/sales/orders", "/sales//orders"], document["paths"]!.AsObject().Select(path => path.Key));
	}

	[Fact]
	public async Task Koalesce_WhenYamlEndsInsideATextBlock_ShouldNotAddACharacter()
	{
		// Arrange
		const string specification = """
			openapi: 3.0.1
			paths:
			  /orders:
			    get:
			      responses:
			        '200':
			          description: OK
			info:
			  title: Orders
			  version: v1
			x-note: |
			  Last line
			""";
		var source = new ApiSource { Url = "https://orders.test/openapi.yaml" };

		// Act
		var document = await MergeRemoteSourcesAsync(new RemoteSourceHandler(specification), OpenApi31, source);

		// Assert
		Assert.Equal("Last line", ((string?)document["x-note"])?.TrimEnd('\n'));
	}

	/// <summary>
	/// Creates a Swagger 2.0 parameter that is named after its location.
	/// </summary>
	private static JsonObject CreateParameter(string location, string definition)
	{
		var parameter = JsonNode.Parse(definition)!.AsObject();
		parameter["name"] = location;
		parameter["in"] = location;
		return parameter;
	}

	/// <summary>
	/// Merges a Swagger 2.0 operation that has the given parameters.
	/// </summary>
	private async Task<JsonNode> MergeSwaggerOperationAsync(JsonArray parameters)
	{
		var document = await MergeRemoteSourceAsync($$"""
			{
				"swagger": "2.0",
				"info": { "title": "Orders", "version": "v1" },
				"paths": {
					"/orders": {
						"post": {
							"parameters": {{parameters.ToJsonString()}},
							"responses": {
								"200": { "description": "OK", "schema": { "type": "string" } },
								"204": { "description": "No content" }
							}
						}
					}
				}
			}
			""");

		return document["paths"]!["/orders"]!["post"]!;
	}

	private static void AssertJson(string expected, JsonNode? actual) =>
		Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), actual), actual?.ToJsonString());

	/// <summary>
	/// Merges a specification that is served at a fixed URL.
	/// </summary>
	private Task<JsonNode> MergeRemoteSourceAsync(string specification, string version = OpenApi31, string? virtualPrefix = null) =>
		MergeRemoteSourcesAsync(
			new RemoteSourceHandler(specification),
			version,
			new ApiSource { Url = _remoteSourceUrl, VirtualPrefix = virtualPrefix });

	/// <summary>
	/// Merges the given sources and sends their requests to a handler.
	/// </summary>
	private Task<JsonNode> MergeRemoteSourcesAsync(HttpMessageHandler handler, string version, params ApiSource[] sources) =>
		MergeRemoteSourcesAsync(handler, options => options.OpenApiVersion = version, sources);

	/// <summary>
	/// Merges the given sources with other settings.
	/// </summary>
	private async Task<JsonNode> MergeRemoteSourcesAsync(HttpMessageHandler handler, Action<KoalesceOptions> configure, params ApiSource[] sources)
	{
		var koalescingApi = await StartWebApplicationAsync(_contractSettings,
			builder => builder.Services.AddKoalesce(
				builder.Configuration,
				options =>
				{
					options.Sources = [.. sources];
					configure(options);
				},
				client => client.ConfigurePrimaryHttpMessageHandler(() => handler)));

		string document = await _httpClient.GetStringAsync(_mergedOpenApiPath);
		await koalescingApi.StopAsync();

		return JsonNode.Parse(document)!;
	}

	/// <summary>
	/// Answers every request with the same specification.
	/// </summary>
	private class RemoteSourceHandler(string specification) : HttpMessageHandler
	{
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
			Task.FromResult(new HttpResponseMessage { Content = new StringContent(specification) });
	}

	/// <summary>
	/// Answers the requests with the content of each URL, and records them.
	/// </summary>
	private class RemoteFilesHandler(Dictionary<string, string> files) : HttpMessageHandler
	{
		public ConcurrentBag<string> RequestedUrls { get; } = [];

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			string url = request.RequestUri!.AbsoluteUri;
			RequestedUrls.Add(url);

			var response = files.TryGetValue(url, out string? content)
				? new HttpResponseMessage { Content = new StringContent(content) }
				: new HttpResponseMessage(HttpStatusCode.NotFound);
			return Task.FromResult(response);
		}
	}
}
