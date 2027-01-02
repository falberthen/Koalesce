namespace Koalesce.Tests;

public partial class IntegrationTests
{
	[Fact]
	public async Task Koalesce_WhenSourcesHaveWebhooks_ShouldKeepAllOfThemWithTheirSchemas()
	{
		// Arrange
		var handler = new RemoteFilesHandler(new()
		{
			[_ordersUrl] = CreateWebhookSpecification("Orders", "string"),
			[_stockUrl] = CreateWebhookSpecification("Stock", "integer")
		});

		// Act
		var document = await MergeRemoteSourcesAsync(handler, OpenApi31,
			new ApiSource { Url = _ordersUrl, PrefixTagsWith = "Sales" },
			new ApiSource { Url = _stockUrl });

		// Assert
		Assert.Equal("string", GetEventType("changed"));
		Assert.Equal("integer", GetEventType("Stock_changed"));
		AssertJson("""[{ "Key": [] }]""", document["webhooks"]!["changed"]!["post"]!["security"]);
		AssertJson("""["Sales - Events"]""", document["webhooks"]!["changed"]!["post"]!["tags"]);
		Assert.Null(document["webhooks"]!["changed"]!["post"]!["servers"]);
		AssertAllReferencesResolve(document);

		string? GetEventType(string webhook)
		{
			var content = document["webhooks"]![webhook]!["post"]!["requestBody"]!["content"]!["application/json"]!;
			return (string?)Resolve(document, content["schema"]!)["type"];
		}
	}

	[Theory]
	[InlineData(OpenApi30)]
	[InlineData("2.0")]
	public async Task Koalesce_WhenOutputHasNoWebhooks_ShouldWriteThemAsAnExtension(string version)
	{
		// Arrange & Act
		var document = await MergeRemoteSourcesAsync(
			new RemoteSourceHandler(CreateWebhookSpecification("Orders", "string")),
			options =>
			{
				options.OpenApiVersion = version;
				options.AllowMajorVersionDowngrade = true;
			},
			new ApiSource { Url = _ordersUrl });

		// Assert
		Assert.Null(document["webhooks"]);
		Assert.NotNull(document["x-webhooks"]!["changed"]!["post"]);
		Assert.NotNull(document["x-webhooks"]!["shared"]!["post"]!["responses"]!["202"]);
		Assert.NotNull(document["paths"]!["/shared"]!["post"]!["responses"]!["202"]);
	}

	[Theory]
	[InlineData("webhooks")]
	[InlineData("x-webhooks")]
	public async Task Koalesce_WhenSourceBeforeOpenApi31HasWebhooks_ShouldReadThem(string key)
	{
		// Arrange
		string source = CreateWebhookSpecification("Orders", "string").Replace("3.1.0", "3.0.1").Replace("\"webhooks\"", $"\"{key}\"");

		// Act
		var document = await MergeRemoteSourceAsync(source);

		// Assert
		Assert.Null(document["x-webhooks"]);
		Assert.Equal(["/shared"], document["paths"]!.AsObject().Select(path => path.Key));
		Assert.Equal("#/components/schemas/Event", (string?)document["webhooks"]!["changed"]!["post"]!["requestBody"]!["content"]!["application/json"]!["schema"]!["$ref"]);
	}

	[Fact]
	public async Task Koalesce_WhenSourceOnlyHasWebhooks_ShouldNotSkipIt()
	{
		// Arrange & Act
		var document = await MergeRemoteSourceAsync("""
			{
				"openapi": "3.1.0",
				"info": { "title": "Orders", "version": "v1" },
				"webhooks": { "created": { "post": { "responses": { "200": { "description": "OK" } } } } }
			}
			""");

		// Assert
		Assert.NotNull(document["webhooks"]!["created"]!["post"]);
	}

	/// <summary>
	/// Creates a specification with a webhook that sends an event, and a path item shared by a path and a webhook.
	/// </summary>
	private static string CreateWebhookSpecification(string title, string eventType) => $$"""
		{
			"openapi": "3.1.0",
			"info": { "title": "{{title}}", "version": "v1" },
			"security": [{ "Key": [] }],
			"tags": [{ "name": "Events" }],
			"paths": { "/shared": { "$ref": "#/components/pathItems/Shared" } },
			"webhooks": {
				"changed": {
					"post": {
						"tags": ["Events"],
						"requestBody": { "content": { "application/json": { "schema": { "$ref": "#/components/schemas/Event" } } } },
						"responses": { "200": { "description": "OK" } }
					}
				},
				"shared": { "$ref": "#/components/pathItems/Shared" }
			},
			"components": {
				"pathItems": { "Shared": { "post": { "tags": ["Events"], "responses": { "202": { "description": "Accepted" } } } } },
				"schemas": { "Event": { "type": "{{eventType}}" } },
				"securitySchemes": { "Key": { "type": "apiKey", "in": "header", "name": "X-Key" } }
			}
		}
		""";
}
