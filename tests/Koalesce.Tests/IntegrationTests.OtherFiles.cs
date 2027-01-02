namespace Koalesce.Tests;

public partial class IntegrationTests
{
	[Fact]
	public async Task Koalesce_WhenSourceReferencesOtherFiles_ShouldCopyTheirContent()
	{
		// Arrange
		var handler = new RemoteFilesHandler(new()
		{
			["https://orders.test/docs/openapi.yaml"] = """
				openapi: 3.0.1
				info: { title: Orders, version: v1 }
				paths:
				  /orders:
				    $ref: paths/orders.yaml
				components:
				  schemas:
				    Order:
				      $ref: schemas/Order.yaml
				    Customer:
				      type: integer
				""",
			["https://orders.test/docs/paths/orders.yaml"] = """
				put:
				  $ref: '../common.json#/operations/replace'
				get:
				  description:
				    $ref: '../common.json#/texts/list'
				  parameters:
				    - $ref: '../common.json#/parameters/Page'
				  callbacks:
				    changed:
				      '{$request.query.url}':
				        $ref: callback.yaml
				  responses:
				    '200':
				      description: OK
				      content:
				        application/json:
				          schema:
				            $ref: ../schemas/Order.yaml
				    default:
				      $ref: '../common.json#/responses/Failure'
				""",
			["https://orders.test/docs/paths/callback.yaml"] = """
				post:
				  responses:
				    '204':
				      description: Received
				""",
			["https://orders.test/docs/schemas/Order.yaml"] = """
				type: object
				properties:
				  parent:
				    $ref: Order.yaml
				  customer:
				    $ref: '#/definitions/Customer'
				  product:
				    $ref: '../openapi.yaml#/components/schemas/Customer'
				  callbacks:
				    properties:
				      last:
				        $ref: '#/definitions/Customer'
				definitions:
				  Customer:
				    type: string
				""",
			["https://orders.test/docs/common.json"] = """
				{
					"parameters": { "Page": { "name": "page", "in": "query", "schema": { "type": "integer" } } },
					"responses": { "Failure": { "description": "Failure" } },
					"operations": { "replace": { "responses": { "default": { "$ref": "#/responses/Failure" } } } },
					"texts": { "list": "Lists the orders" }
				}
				"""
		});

		// Act
		var document = await MergeRemoteSourcesAsync(handler, OpenApi30, new ApiSource { Url = "https://orders.test/docs/openapi.yaml" });

		// Assert
		var operation = document["paths"]!["/orders"]!["get"]!;
		Assert.Equal("Lists the orders", (string?)operation["description"]);
		Assert.Equal("#/components/responses/Failure", (string?)document["paths"]!["/orders"]!["put"]!["responses"]!["default"]!["$ref"]);
		Assert.Equal("page", (string?)Resolve(document, operation["parameters"]![0]!)["name"]);
		Assert.Equal("Failure", (string?)Resolve(document, operation["responses"]!["default"]!)["description"]);

		var content = operation["responses"]!["200"]!["content"]!["application/json"]!;
		Assert.Equal("#/components/schemas/Order", (string?)content["schema"]!["$ref"]);

		var fields = Resolve(document, content["schema"]!)["properties"]!;
		Assert.Equal("#/components/schemas/Order", (string?)fields["parent"]!["$ref"]);
		Assert.Equal("string", (string?)Resolve(document, fields["customer"]!)["type"]);
		Assert.Equal("integer", (string?)Resolve(document, fields["product"]!)["type"]);
		Assert.Equal("#/components/schemas/Customer_1", (string?)fields["callbacks"]!["properties"]!["last"]!["$ref"]);
		Assert.NotNull(operation["callbacks"]!["changed"]!["{$request.query.url}"]!["post"]);
		AssertAllReferencesResolve(document);
	}

	[Fact]
	public async Task Koalesce_WhenAReferenceReplacesAGroup_ShouldCopyIt()
	{
		// Arrange
		var handler = new RemoteFilesHandler(new()
		{
			[_ordersUrl] = """
				{
					"openapi": "3.0.1",
					"info": { "title": "Orders", "version": "v1" },
					"paths": { "$ref": "paths.json" },
					"components": { "schemas": { "$ref": "schemas.json" } }
				}
				""",
			["https://orders.test/paths.json"] = """
				{
					"/orders": {
						"get": {
							"x-samples": [{ "$ref": "samples.json#/get" }],
							"responses": {
								"200": {
									"description": "OK",
									"headers": { "$ref": "headers.json" },
									"content": {
										"application/json": {
											"schema": { "$ref": "other.json#/Order" },
											"example": { "$ref": "samples.json#/get" }
										}
									}
								}
							}
						}
					}
				}
				""",
			["https://orders.test/schemas.json"] = """{ "Order": { "type": "integer" }, "Orders": { "items": { "$ref": "#/Order" } } }""",
			["https://orders.test/other.json"] = """{ "Order": { "type": "string" } }""",
			["https://orders.test/headers.json"] = """{ "X-Total": { "schema": { "$ref": "schemas.json#/Order" } } }""",
			["https://orders.test/samples.json"] = """{ "get": { "code": "A1" } }"""
		});

		// Act
		var document = await MergeRemoteSourcesAsync(handler, OpenApi31, new ApiSource { Url = _ordersUrl });

		// Assert
		var operation = document["paths"]!["/orders"]!["get"]!;
		var response = operation["responses"]!["200"]!;
		var content = response["content"]!["application/json"]!;
		AssertJson("""[{ "code": "A1" }]""", operation["x-samples"]);
		AssertJson("""{ "code": "A1" }""", content["example"]);
		Assert.Equal("string", (string?)Resolve(document, content["schema"]!)["type"]);
		Assert.Equal("integer", (string?)Resolve(document, response["headers"]!["X-Total"]!["schema"]!)["type"]);
	}

	[Fact]
	public async Task Koalesce_WhenOpenApi2ReferencesOtherFiles_ShouldCopyTheirContent()
	{
		// Arrange
		var handler = new RemoteFilesHandler(new()
		{
			[_ordersUrl] = """
				{
					"swagger": "2.0",
					"info": { "title": "Orders", "version": "v1" },
					"paths": {
						"/orders": { "get": { "responses": { "200": { "description": "OK", "schema": { "$ref": "./stock.json#/definitions/Item" } } } } }
					}
				}
				""",
			["https://orders.test/stock.json"] = """
				{ "definitions": { "Item": { "properties": { "code": { "$ref": "#/definitions/Code" } } }, "Code": { "type": "string" } } }
				"""
		});

		// Act
		var document = await MergeRemoteSourcesAsync(handler, OpenApi31, new ApiSource { Url = _ordersUrl });

		// Assert
		AssertJson("""{ "type": "string" }""", document["components"]!["schemas"]!["Code"]);
		AssertAllReferencesResolve(document);
	}

	[Theory]
	[InlineData("http://localhost/private.json")]
	[InlineData("https://orders.test:8443/private.json")]
	[InlineData("//internal.test/private.json")]
	[InlineData("file:///etc/passwd")]
	[InlineData("http://invalid host/private.json#/Item")]
	public async Task Koalesce_WhenReferenceIsInAnotherAddress_ShouldNotOpenIt(string file)
	{
		// Arrange
		var handler = new RemoteFilesHandler(new() { [_ordersUrl] = CreateSpecificationWithReference(file) });

		// Act
		var document = await MergeRemoteSourcesAsync(handler, OpenApi31, new ApiSource { Url = _ordersUrl });

		// Assert
		Assert.Equal([_ordersUrl], handler.RequestedUrls);
		Assert.NotNull(document["paths"]!["/orders"]!["get"]);
	}

	[Theory]
	[InlineData("schemas/Public.json", true)]
	[InlineData("../Private.json", false)]
	[InlineData("schemas/%2E%2E/%2E%2E/Private.json", false)]
	[InlineData("..%2FPrivate.json", false)]
	public async Task Koalesce_WhenSourceIsAFile_ShouldOnlyReadItsFolder(string file, bool isRead)
	{
		// Arrange
		string root = Directory.CreateTempSubdirectory().FullName;
		Directory.CreateDirectory(Path.Combine(root, "api", "schemas"));
		string sourcePath = Path.Combine(root, "api", "openapi.json");
		await File.WriteAllTextAsync(sourcePath, CreateSpecificationWithReference(file));
		await File.WriteAllTextAsync(Path.Combine(root, "api", "schemas", "Public.json"), """{ "type": "string" }""");
		await File.WriteAllTextAsync(Path.Combine(root, "Private.json"), """{ "type": "string", "description": "secret" }""");

		try
		{
			// Act
			var document = await MergeRemoteSourcesAsync(new RemoteFilesHandler([]), OpenApi31, new ApiSource { FilePath = sourcePath });

			// Assert
			string output = document.ToJsonString();
			Assert.Equal(isRead, document["components"]?["schemas"]?["Public"] is not null);
			Assert.DoesNotContain("secret", output);
			Assert.DoesNotContain("file:", output);
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[Fact]
	public async Task Koalesce_WhenAnotherFileIsRedirected_ShouldNotFollowIt()
	{
		// Arrange
		await using var server = WebApplication.CreateSlimBuilder().Build();
		bool wasFollowed = false;
		server.Urls.Add("http://127.0.0.1:0");
		server.MapGet("/openapi.json", () => CreateSpecificationWithReference("redirect.json"));
		server.MapGet("/redirect.json", () => Results.Redirect("/private.json"));
		server.MapGet("/private.json", () =>
		{
			wasFollowed = true;
			return """{ "type": "string" }""";
		});
		await server.StartAsync();

		var services = new ServiceCollection().AddLogging();
		services.AddKoalesce(
			new ConfigurationBuilder().AddJsonFile(_contractSettings).Build(),
			options => options.Sources = [new ApiSource { Url = $"{server.Urls.Single()}/openapi.json" }]);
		await using var provider = services.BuildServiceProvider();

		// Act
		await provider.GetRequiredService<IKoalesceMergeService>().MergeSpecificationsAsync();

		// Assert
		Assert.False(wasFollowed);
	}

	[Theory]
	[InlineData("""{ "$ref": "schema.json" }""")]
	[InlineData("""{ "properties": { "next": { "$ref": "schema.json" } } }""")]
	public async Task Koalesce_WhenAFileReferencesItself_ShouldNotRepeatItForever(string schema)
	{
		// Arrange
		var handler = new RemoteFilesHandler(new()
		{
			[_ordersUrl] = CreateSpecificationWithReference("schema.json"),
			["https://orders.test/schema.json"] = schema
		});

		// Act
		var document = await MergeRemoteSourcesAsync(handler, OpenApi31, new ApiSource { Url = _ordersUrl });

		// Assert
		Assert.Equal(2, handler.RequestedUrls.Count);
		Assert.NotNull(document["paths"]!["/orders"]!["get"]);
	}

	/// <summary>
	/// Creates a specification with a schema that is in another file.
	/// </summary>
	private static string CreateSpecificationWithReference(string file) => $$"""
		{
			"openapi": "3.0.1",
			"info": { "title": "Orders", "version": "v1" },
			"paths": {
				"/orders": {
					"get": {
						"responses": {
							"200": { "description": "OK", "content": { "application/json": { "schema": { "$ref": "{{file}}" } } } }
						}
					}
				}
			}
		}
		""";
}
