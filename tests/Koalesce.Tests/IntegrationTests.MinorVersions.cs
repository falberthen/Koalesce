namespace Koalesce.Tests;

public partial class IntegrationTests
{
	private const string _latestOpenApi32 = "3.2.1";

	[Theory]
	[InlineData(OpenApi30, """
		{ "allOf": [{ "$ref": "#/components/schemas/Id" }], "description": "Main key", "minLength": 3, "enum": [4], "x-jsonschema-hint": 1 }
		""")]
	[InlineData(OpenApi31, """
		{ "$ref": "#/components/schemas/Id", "description": "Main key", "minLength": 3, "const": 4, "hint": 1 }
		""")]
	public async Task Koalesce_WhenSchemaReferenceHasOtherFields_ShouldKeepThem(string version, string expected)
	{
		// Arrange
		string source = CreateSourceWithSchema("""
			{ "$ref": "#/components/schemas/Id", "description": "Main key", "minLength": 3, "const": 4, "hint": 1 }
			""", """ "Id": { "type": "string" } """);

		// Act
		var (operation, losses, _) = await ConvertAsync(source, version);

		// Assert
		AssertJson(expected, GetSchema(operation));
		Assert.Null(losses);
	}

	[Theory]
	[InlineData("""{ "type": "array", "prefixItems": [{ "const": 2 }] }""",
		"""{ "type": "array", "items": {}, "x-jsonschema-prefixItems": [{ "const": 2 }] }""", "prefixItems")]
	[InlineData("""{ "type": "object", "dependentRequired": { "a": ["b"] } }""",
		"""{ "type": "object", "x-jsonschema-dependentRequired": { "a": ["b"] } }""", "dependentRequired")]
	[InlineData("""{ "if": { "properties": { "a": { "const": true } } } }""",
		"""{ "x-jsonschema-if": { "properties": { "a": { "enum": [true] } } } }""", "if")]
	[InlineData("""{ "propertyNames": { "const": 1, "hint": 5 } }""",
		"""{ "x-jsonschema-propertyNames": { "enum": [1], "x-jsonschema-hint": 5 } }""", "propertyNames")]
	[InlineData("""{ "type": "string", "contentEncoding": "base64" }""",
		"""{ "type": "string", "format": "byte", "x-jsonschema-contentEncoding": "base64" }""", "contentEncoding")]
	[InlineData("""{ "contains": true }""", """{ "x-jsonschema-contains": {} }""", "contains")]
	public async Task Koalesce_WhenSchemaHasKeywordsOfOpenApi31_ShouldKeepThemAndReportTheOlderVersion(string schema, string expected, string loss)
	{
		// Arrange
		string source = CreateSourceWithSchema(schema);

		// Act
		var (operation, losses, log) = await ConvertAsync(source, OpenApi30);
		var (sameVersion, noLosses, _) = await ConvertAsync(source, OpenApi31);

		// Assert
		AssertJson(expected, GetSchema(operation));
		Assert.Equal([loss], losses);
		Assert.Contains($"OpenAPI {OpenApi30} cannot fully describe 'Orders'. Changed or lost: {loss}.", log);
		AssertJson(schema.Replace("true }", loss == "contains" ? "{} }" : "true }"), GetSchema(sameVersion));
		Assert.Null(noLosses);
	}

	[Theory]
	[InlineData("$defs")]
	[InlineData("definitions")]
	public async Task Koalesce_WhenReferenceIsToADefinitionOfASchema_ShouldMoveItToAComponent(string keyword)
	{
		// Arrange
		string source = CreateSourceWithSchema("""{ "$ref": "#/components/schemas/Order/DEFS/Item" }""".Replace("DEFS", keyword), """
			"Order": { "DEFS": { "Item": { "properties": { "next": { "$ref": "#/components/schemas/Order/DEFS/Item" }, "kind": { "const": 1 } } } } }
			""".Replace("DEFS", keyword));

		// Act
		var (operation, _, document) = await ConvertToDocumentAsync(source, OpenApi30);

		// Assert
		AssertJson("""{ "$ref": "#/components/schemas/Order_Item" }""", GetSchema(operation));
		AssertJson("""{ "Order_Item": { "properties": { "next": { "$ref": "#/components/schemas/Order_Item" }, "kind": { "enum": [1] } } } }""",
			document["components"]!["schemas"]);
	}

	[Fact]
	public async Task Koalesce_WhenOutputIsOpenApi30_ShouldReplaceTheReferencesThatDoNotExistInIt()
	{
		// Arrange
		string source = CreateSource("""
			"callbacks": { "done": { "https://shop.test": { "$ref": "#/components/pathItems/Done" } } },
			"responses": {
				"200": { "description": "OK", "content": { "application/json": { "schema": { "$dynamicRef": "#node" } } } },
				"404": { "$ref": "#/components/responses/Error", "description": "No order" }
			}
			""", """
			"pathItems": { "Done": { "post": { "responses": { "200": { "description": "Received" } } } } },
			"responses": { "Error": { "description": "Error" } },
			"schemas": { "Node": { "$dynamicAnchor": "node", "type": "string" } }
			""", OpenApi31);

		// Act
		var (operation, losses, _) = await ConvertAsync(source, OpenApi30);

		// Assert
		Assert.Equal("Received", (string?)operation["callbacks"]!["done"]!["https://shop.test"]!["post"]!["responses"]!["200"]!["description"]);
		Assert.Equal("#/components/schemas/Node", (string?)GetSchema(operation)["$ref"]);
		AssertJson("""{ "description": "No order" }""", operation["responses"]!["404"]);
		Assert.Equal(["$dynamicRef"], losses);
	}

	[Theory]
	[InlineData(OpenApi30)]
	[InlineData(OpenApi31)]
	public async Task Koalesce_WhenOperationUsesOpenApi32_ShouldWriteItInOlderVersions(string version)
	{
		// Arrange
		string source = CreateSource("""
			"security": [{ "Certificate": [] }],
			"parameters": [
				{ "name": "query", "in": "querystring", "content": { "application/x-www-form-urlencoded": { "schema": { "type": "object" } } } },
				{ "name": "session", "in": "cookie", "style": "cookie", "schema": { "type": "string" } }
			],
			"responses": { "200": { "summary": "Order found" } }
			""", """ "securitySchemes": { "Certificate": { "type": "mutualTLS" } } """, _latestOpenApi32);

		// Act
		var (operation, losses, document) = await ConvertToDocumentAsync(source, version);

		// Assert
		AssertJson("""
			[
				{ "name": "query", "in": "query", "schema": { "type": "object" } },
				{ "name": "session", "in": "cookie", "schema": { "type": "string" } }
			]
			""", operation["parameters"]);
		Assert.Equal("Order found", (string?)operation["responses"]!["200"]!["description"]);

		bool isOpenApi30 = version == OpenApi30;
		Assert.Equal(isOpenApi30 ? "http" : "mutualTLS", (string?)document["components"]!["securitySchemes"]!["Certificate"]!["type"]);
		Assert.Equal(isOpenApi30 ? ["mutual TLS", "querystring parameters", "cookie style"] : ["querystring parameters", "cookie style"], losses);
	}

	[Theory]
	[InlineData(OpenApi31)]
	[InlineData(_latestOpenApi32)]
	public async Task Koalesce_WhenVersionIsTheSame_ShouldKeepTheWholeContract(string version)
	{
		// Arrange
		string source = CreateSourceWithSchema("""
			{
				"patternProperties": { "^x": { "const": 5 } },
				"properties": {
					"amount": { "type": "integer", "minimum": 5, "exclusiveMinimum": 1 },
					"total": { "type": "integer", "maximum": 5, "exclusiveMaximum": 5 },
					"id": { "type": "string", "xml": { "attribute": true } }
				}
			}
			""", version: version)
			.Replace("\"responses\"", "\"tags\": [\"cards\"], \"responses\"")
			.Replace("\"info\"", "\"tags\": [{ \"name\": \"payments\" }, { \"name\": \"cards\", \"parent\": \"payments\" }], \"info\"");

		// Act
		var (operation, losses, document) = await ConvertToDocumentAsync(source, version);

		// Assert
		string xml = version == OpenApi31 ? """{ "attribute": true }""" : """{ "nodeType": "attribute" }""";
		AssertJson($$"""
			{
				"patternProperties": { "^x": { "const": 5 } },
				"properties": {
					"amount": { "type": "integer", "minimum": 5 },
					"total": { "type": "integer", "exclusiveMaximum": 5 },
					"id": { "type": "string", "xml": {{xml}} }
				}
			}
			""", GetSchema(operation));
		Assert.Null(losses);

		bool supportsParents = version == _latestOpenApi32;
		Assert.Equal(version, (string?)document["openapi"]);
		Assert.Equal(supportsParents ? ["payments", "cards"] : ["cards"], document["tags"]!.AsArray().Select(tag => (string?)tag!["name"]));
	}

	[Fact]
	public async Task Koalesce_WhenPathReferenceHasParameters_ShouldKeepThem()
	{
		// Arrange
		string source = """
			{
				"openapi": "3.1.0",
				"info": { "title": "Orders", "version": "v1" },
				"paths": {
					"/orders": {
						"$ref": "#/components/pathItems/Orders",
						"parameters": [{ "name": "page", "in": "query", "schema": { "type": "integer" } }]
					}
				},
				"components": { "pathItems": { "Orders": { "get": { } } } }
			}
			""";

		// Act
		var (operation, _, document) = await ConvertToDocumentAsync(source, OpenApi31);

		// Assert: An operation must have a response.
		Assert.Equal("page", (string?)document["paths"]!["/orders"]!["parameters"]![0]!["name"]);
		AssertJson("""{ "default": { "description": "Undocumented response." } }""", operation["responses"]);
	}

	[Theory]
	[InlineData("2.0")]
	[InlineData(OpenApi30)]
	[InlineData(OpenApi31)]
	public async Task Koalesce_WhenSecuritySchemeIsNotDefined_ShouldNotMakeTheOperationPublic(string version)
	{
		// Arrange
		string source = CreateSource("""
			"security": [{ "Login": [] }], "responses": { "200": { "description": "OK" } }
			""", "", OpenApi30);

		// Act
		var (operation, _, log) = await ConvertAsync(source, version);

		// Assert
		AssertJson("""[{ "Login": [] }]""", operation["security"]);
		Assert.Contains("Described security schemes that are not defined correctly (1 in total, such as Login)", log);
	}

	[Theory]
	[InlineData(OpenApi31, "Page_Order")]
	[InlineData("2.0", "Page[Order]")]
	public async Task Koalesce_WhenComponentNameIsNotValid_ShouldRenameItWithItsReferences(string version, string expectedName)
	{
		// Arrange
		string source = CreateSourceWithSchema("""{ "$ref": "#/components/schemas/Page[Order]" }""", """
			"Page[Order]": { "type": "string" }
			""", OpenApi30);

		// Act
		var (operation, _, log) = await ConvertAsync(source, version);

		// Assert
		string? reference = (string?)(operation["responses"]!["200"]!["schema"] ?? GetSchema(operation))["$ref"];
		Assert.EndsWith($"/{expectedName}", reference);
		Assert.Equal(version == OpenApi31, log.Contains("Renamed components"));
	}

	[Theory]
	[InlineData("""["string", "null"]""", """{ "type": "string", "nullable": true }""")]
	[InlineData("""["string", "integer"]""", """{ "anyOf": [{ "type": "integer" }, { "type": "string" }] }""")]
	public async Task Koalesce_WhenOpenApi30SourceHasAListOfTypes_ShouldKeepThem(string types, string expected)
	{
		// Arrange
		string source = CreateSourceWithSchema($$"""{ "type": {{types}} }""", version: OpenApi30);

		// Act
		var (operation, _, _) = await ConvertToDocumentAsync(source, OpenApi30);

		// Assert
		AssertJson(expected, GetSchema(operation));
	}

	[Fact]
	public async Task Koalesce_WhenPropertiesHaveAMisplacedKeyword_ShouldReportItAndKeepTheOthers()
	{
		// Arrange
		string source = CreateSourceWithSchema("""
			{ "type": "object", "properties": { "id": { "type": "string" }, "required": ["id"] } }
			""", version: OpenApi30);

		// Act
		var (operation, _, log) = await ConvertAsync(source, OpenApi30);

		// Assert
		AssertJson("""{ "type": "object", "properties": { "id": { "type": "string" } } }""", GetSchema(operation));
		Assert.Contains("Removed invalid values in schemas, references or callbacks (1 in total, such as required)", log);
	}

	[Fact]
	public async Task Koalesce_WhenSourceUsesEveryNewFeature_ShouldReportAllOfThem()
	{
		// Arrange
		const string source = """
			{
				"openapi": "3.2.0",
				"info": { "title": "Shop", "version": "v1" },
				"servers": [{ "url": "https://{shop}.test", "variables": { "shop": { "default": "main" } } }],
				"tags": [{ "name": "all" }, { "name": "orders", "parent": "all", "kind": "nav" }],
				"webhooks": { "created": { "post": { "responses": { "200": { "description": "OK" } } } } },
				"paths": { "/orders": {
					"query": { "responses": { "200": { "description": "OK" } } },
					"trace": { "responses": { "200": { "description": "OK" } } },
					"get": {
						"tags": ["orders"],
						"security": [{ "Certificate": [] }, { "Login": [] }, { "Device": [] }],
						"parameters": [
							{ "name": "q", "in": "querystring", "content": { "application/json": { "schema": { "type": "object" } } } },
							{ "name": "session", "in": "cookie", "style": "cookie", "schema": { "type": "string" } },
							{ "name": "filter", "in": "query", "schema": { "type": "object", "properties": { "id": { "type": "string" } } } }
						],
						"responses": {
							"200": {
								"description": "OK",
								"links": { "next": { "operationId": "next" } },
								"content": {
									"application/json": { "schema": { "$ref": "#/components/schemas/Order" } },
									"application/jsonl": { "itemSchema": { "type": "string" } },
									"text/plain": { "schema": { "type": "string" } }
								}
							},
							"4XX": { "description": "Error" }
						}
					},
					"post": {
						"requestBody": { "content": { "multipart/form-data": {
							"schema": { "type": "object", "properties": { "data": { "type": "object", "properties": { "id": { "type": "string" } } } } },
							"encoding": { "data": { "contentType": "application/json" } }
						} } },
						"callbacks": { "done": { "https://shop.test": { "post": { "responses": { "200": { "description": "OK" } } } } } },
						"responses": { "200": { "description": "OK" } }
					}
				} },
				"components": {
					"securitySchemes": {
						"Certificate": { "type": "mutualTLS" },
						"Login": { "type": "openIdConnect", "openIdConnectUrl": "https://shop.test/login" },
						"Device": { "type": "oauth2", "flows": { "deviceAuthorization": {
							"deviceAuthorizationUrl": "https://shop.test/device", "tokenUrl": "https://shop.test/token", "scopes": {}
						} } }
					},
					"schemas": {
						"Order": {
							"oneOf": [{ "$ref": "#/components/schemas/Online" }, { "$ref": "#/components/schemas/Store" }],
							"discriminator": {
								"propertyName": "kind",
								"mapping": { "online": "#/components/schemas/Online" },
								"defaultMapping": "#/components/schemas/Store"
							}
						},
						"Online": {
							"type": "object",
							"xml": { "nodeType": "cdata" },
							"not": { "required": ["cash"] },
							"if": { "required": ["card"] },
							"propertyNames": { "type": "string" },
							"patternProperties": { "^x": { "type": "string" } },
							"dependentSchemas": { "card": { "type": "object" } },
							"dependentRequired": { "card": ["name"] },
							"unevaluatedProperties": false,
							"properties": {
								"kind": { "type": ["string", "integer"] },
								"password": { "type": "string", "writeOnly": true },
								"old": { "type": "string", "deprecated": true },
								"items": { "type": "array", "prefixItems": [{ "type": "string" }], "contains": { "type": "string" }, "unevaluatedItems": false },
								"photo": { "type": "string", "contentEncoding": "base64", "contentMediaType": "application/json", "contentSchema": { "type": "object" } }
							}
						},
						"Store": { "type": "object", "$dynamicAnchor": "store", "properties": { "parent": { "$dynamicRef": "#store" } } }
					}
				}
			}
			""";

		string[] expected =
		[
			"oneOf or anyOf", "not", "schemas with several types", "writeOnly", "deprecated outside operations", "discriminator mapping", "callbacks", "links",
			"webhooks", "TRACE", "parameters in cookies", "parameters with objects", "forms with objects or without fields", "encoding of form fields",
			"different content for each format", "response ranges such as 4XX", "OpenID Connect or several OAuth flows", "mutual TLS", "OAuth device flow",
			"server variables", "querystring parameters", "cookie style", "QUERY and custom methods", "itemSchema", "defaultMapping", "xml nodeType",
			"parent and kind of tags", "if", "contains", "propertyNames", "patternProperties", "dependentSchemas", "dependentRequired", "unevaluatedProperties",
			"unevaluatedItems", "prefixItems", "contentEncoding", "contentMediaType", "contentSchema", "$dynamicRef"
		];

		// Act
		var result = await MergeWithReportAsync(new() { [_ordersUrl] = source }, options =>
		{
			options.OpenApiVersion = "2.0";
			options.AllowMajorVersionDowngrade = true;
		});

		// Assert
		Assert.Equal(expected, Assert.Single(result.Report!.Sources).ConversionLosses);
	}

	[Theory]
	[InlineData(OpenApi31, "x-oai-allowReserved")]
	[InlineData(_latestOpenApi32, "allowReserved")]
	public async Task Koalesce_WhenPathParameterAllowsReservedCharacters_ShouldUseAnExtensionBeforeOpenApi32(string version, string expectedKey)
	{
		// Arrange
		string source = CreateSource("""
			"parameters": [{ "name": "id", "in": "header", "allowReserved": true, "schema": { "type": "string" } }],
			"responses": { "200": { "description": "OK" } }
			""", "", OpenApi30);

		// Act
		var (operation, _, _) = await ConvertToDocumentAsync(source, version);

		// Assert
		Assert.True((bool?)operation["parameters"]![0]![expectedKey]);
	}

	[Fact]
	public async Task Koalesce_WhenResponseReferencesASchema_ShouldDescribeItsContent()
	{
		// Arrange
		string source = CreateSource("""
			"responses": { "400": { "$ref": "#/components/schemas/Error" } }
			""", """ "schemas": { "Error": { "type": "string" } } """, OpenApi31);

		// Act
		var (operation, _, document) = await ConvertToDocumentAsync(source, OpenApi31);

		// Assert
		AssertJson("""{ "$ref": "#/components/schemas/Error" }""", operation["responses"]!["400"]!["content"]!["application/json"]!["schema"]);
		Assert.NotNull(document["components"]!["schemas"]!["Error"]);
	}

	[Theory]
	[InlineData("parameters", """{ "name": "id", "in": "query", "schema": { "type": "string" } }""")]
	[InlineData("responses", """{ "description": "OK", "content": { "application/json": { "schema": { "type": "string" } } } }""")]
	public async Task Koalesce_WhenSchemaReferencesAnotherKindOfComponent_ShouldUseTheSchemaOfIt(string section, string component)
	{
		// Arrange
		string schema = $$"""{ "type": "object", "properties": { "id": { "$ref": "#/components/{{section}}/Id" } } }""";
		string source = CreateSource($$"""
			"responses": { "200": { "description": "OK", "content": { "application/json": { "schema": {{schema}} } } } }
			""", $$""" "{{section}}": { "Id": {{component}} } """, OpenApi31);

		// Act
		var (operation, _, _) = await ConvertToDocumentAsync(source, OpenApi31);

		// Assert
		AssertJson("""{ "type": "object", "properties": { "id": { "type": "string" } } }""", GetSchema(operation));
	}

	[Fact]
	public async Task Koalesce_WhenSourceHasSectionsOfOpenApi2_ShouldMoveThemToTheComponents()
	{
		// Arrange
		string source = CreateSource("""
			"parameters": [{ "$ref": "#/parameters/Limit" }],
			"responses": { "200": { "description": "OK", "content": { "application/json": { "schema": { "$ref": "#/definitions/Order" } } } } }
			""", "", OpenApi30)
			.Replace("\"paths\"", """
				"parameters": { "Limit": { "name": "limit", "in": "query", "schema": { "type": "integer" } } },
				"definitions": { "Order": { "type": "string" } }, "paths"
				""");

		// Act
		var (_, _, document) = await ConvertToDocumentAsync(source, OpenApi30);

		// Assert
		AssertJson("""{ "type": "string" }""", document["components"]!["schemas"]!["Order"]);
		Assert.NotNull(document["components"]!["parameters"]!["Limit"]);
	}

	[Theory]
	[InlineData("2.0", "definitions")]
	[InlineData(OpenApi31, "components/schemas")]
	public async Task Koalesce_WhenOpenApi2SourceReferencesPartOfADefinition_ShouldKeepThePart(string version, string section)
	{
		// Arrange
		const string source = """
			{
				"swagger": "2.0",
				"info": { "title": "Shop", "version": "v1" },
				"host": "shop.test",
				"x-host": { "parameters": [{ "$ref": "#/parameters/Region" }] },
				"parameters": { "Region": { "name": "region", "in": "query", "type": "string" } },
				"paths": { "/orders": { "get": { "responses": { "200": {
					"description": "OK", "schema": { "$ref": "#/definitions/Order/properties/item/allOf/0" }
				} } } } },
				"definitions": { "Order": { "properties": { "item": { "allOf": [{ "type": "string", "maxLength": 5 }] } } } }
			}
			""";

		// Act
		var (operation, _, document) = await ConvertToDocumentAsync(source, version);

		// Assert
		string? reference = (string?)(operation["responses"]!["200"]!["schema"] ?? GetSchema(operation))["$ref"];
		Assert.Equal($"#/{section}/Order_0", reference);
		AssertJson("""{ "type": "string", "maxLength": 5 }""", section.Split('/').Aggregate(document, (node, key) => node[key]!)["Order_0"]);

		string expectedParameter = version == "2.0" ? "#/parameters/Region" : "#/components/parameters/Region";
		Assert.Equal(expectedParameter, (string?)document["x-host"]!["parameters"]![0]!["$ref"]);
	}

	[Theory]
	[InlineData(OpenApi30, """{ "nullable": true, "oneOf": [{ "type": "string", "nullable": true }, { "type": "integer" }] }""")]
	[InlineData(OpenApi31, """{ "nullable": true, "oneOf": [{ "type": "null" }, { "type": "object" }] }""")]
	public async Task Koalesce_WhenAnOptionOfANullableSchemaAlreadyAcceptsNull_ShouldNotAddAnother(string sourceVersion, string schema)
	{
		// Act
		var (operation, _, _) = await ConvertToDocumentAsync(CreateSourceWithSchema(schema, version: sourceVersion), OpenApi31);

		// Assert
		Assert.Equal(2, GetSchema(operation)["oneOf"]!.AsArray().Count);
	}

	[Fact]
	public async Task Koalesce_WhenOutputIsOpenApi2_ShouldWriteSharedBodiesAndListsThatAreValid()
	{
		// Arrange
		string source = CreateSource("""
			"requestBody": { "$ref": "#/components/requestBodies/Alias" }, "responses": { "200": { "description": "OK" } }
			""", """
			"requestBodies": {
				"Alias": { "$ref": "#/components/requestBodies/Order" },
				"Order": { "content": { "application/json": { "schema": { "type": "string", "enum": ["a", "b", "a"] } } } }
			}
			""", OpenApi30);

		// Act
		var (_, _, document) = await ConvertToDocumentAsync(source, "2.0");

		// Assert
		AssertJson("""{ "type": "string", "enum": ["a", "b"] }""", document["parameters"]!["Alias"]!["schema"]);
	}

	[Theory]
	[InlineData("""{ "type": "array", "items": [{ "type": "string" }] }""", """{ "type": "array", "prefixItems": [{ "type": "string" }] }""")]
	[InlineData("""{ "type": "string", "const": "a" }""", """{ "type": "string", "const": "a" }""")]
	public async Task Koalesce_WhenOpenApi30SchemaUsesOtherKeywords_ShouldWriteThemInOpenApi31(string schema, string expected)
	{
		// Act
		var (operation, _, _) = await ConvertToDocumentAsync(CreateSourceWithSchema(schema, version: OpenApi30), OpenApi31);

		// Assert
		AssertJson(expected, GetSchema(operation));
	}

	[Fact]
	public async Task Koalesce_WhenOpenApi2PathHasABodyAndSharedResponses_ShouldDescribeThemInTheOperation()
	{
		// Arrange
		const string source = """
			{
				"swagger": "2.0",
				"info": { "title": "Shop", "version": "v1" },
				"host": "shop.test",
				"produces": ["application/json"],
				"paths": { "/orders": {
					"parameters": [{ "name": "order", "in": "body", "schema": { "type": "string" } }, { "name": "region", "in": "query", "type": "string" }],
					"get": { "produces": ["text/csv"], "responses": { "200": { "$ref": "#/responses/Orders" } } }
				} },
				"responses": { "Orders": { "description": "OK", "schema": { "type": "string" } } }
			}
			""";

		// Act
		var (operation, _, _) = await ConvertToDocumentAsync(source, OpenApi31);

		// Assert
		AssertJson("""{ "type": "string" }""", operation["requestBody"]!["content"]!["application/json"]!["schema"]);
		AssertJson("""{ "text/csv": { "schema": { "type": "string" } } }""", operation["responses"]!["200"]!["content"]);
	}

	[Theory]
	[InlineData("2.0")]
	[InlineData(OpenApi30)]
	[InlineData(OpenApi31)]
	public async Task Koalesce_WhenOpenApi2SourceReferencesAnotherAddress_ShouldKeepTheReference(string version)
	{
		// Arrange
		const string source = """
			{
				"swagger": "2.0",
				"info": { "title": "Shop", "version": "v1" },
				"host": "shop.test",
				"paths": { "/orders": { "get": {
					"parameters": [{ "$ref": "https://other.test/models/1.0#/parameters/region" }],
					"responses": { "200": { "description": "OK", "schema": { "$ref": "https://other.test/models/1.0#/definitions/Order" } } }
				} } }
			}
			""";

		// Act
		var (operation, _, _) = await ConvertToDocumentAsync(source, version);

		// Assert
		Assert.Equal("https://other.test/models/1.0#/parameters/region", (string?)operation["parameters"]![0]!["$ref"]);
		var schema = operation["responses"]!["200"]!["schema"] ?? GetSchema(operation);
		Assert.Equal("https://other.test/models/1.0#/definitions/Order", (string?)schema["$ref"]);
	}

	[Theory]
	[InlineData("2.0", "x-examples")]
	[InlineData(OpenApi30, "examples")]
	[InlineData(OpenApi31, "examples")]
	public async Task Koalesce_WhenExampleIsInAnotherDocument_ShouldKeepTheReference(string version, string expectedKey)
	{
		// Arrange
		string source = CreateSource("""
			"responses": { "200": { "description": "OK", "content": { "application/json": {
				"schema": { "type": "string" }, "examples": { "first": { "$ref": "https://other.test/example.json" } }
			} } } }
			""", "", OpenApi31);

		// Act
		var (operation, _, _) = await ConvertToDocumentAsync(source, version);

		// Assert
		var response = operation["responses"]!["200"]!;
		var examples = response[expectedKey] ?? response["content"]!["application/json"]![expectedKey];
		Assert.Equal("https://other.test/example.json", (string?)examples!["first"]!["$ref"]);
	}

	[Fact]
	public async Task Koalesce_WhenSchemaIsDeeperThanTheLimitOfTheJsonReader_ShouldLoadTheSource()
	{
		// Arrange
		string schema = Enumerable.Range(0, 60).Aggregate("""{ "type": "string" }""", (inner, _) => $$"""{ "properties": { "a": {{inner}} } }""");

		// Act
		var result = await MergeWithReportAsync(new() { [_ordersUrl] = CreateSourceWithSchema(schema) }, options => options.OpenApiVersion = OpenApi31);

		// Assert
		Assert.Equal(60, result.SerializedDocument.Split("\"properties\"").Length - 1);
	}

	[Theory]
	[InlineData("""{ "type": "string", "xml": { "namespace": "" } }""")]
	[InlineData("""{ "type": "array", "items": {}, "example": [{ "mapping": { "a": "b.json" } }] }""")]
	public async Task Koalesce_WhenSchemaHasUnusualFields_ShouldKeepThem(string schema)
	{
		// Act
		var (operation, _, _) = await ConvertToDocumentAsync(CreateSourceWithSchema(schema), OpenApi31);

		// Assert
		AssertJson(schema, GetSchema(operation));
	}

	[Fact]
	public async Task Koalesce_WhenPathDoesNotStartWithASlash_ShouldAddItAndReportIt()
	{
		// Arrange
		string source = CreateSource(""" "responses": { "200": { "description": "OK" } } """, "", OpenApi30).Replace("/orders", "orders");

		// Act
		var (operation, _, log) = await ConvertAsync(source, OpenApi30);

		// Assert
		Assert.NotNull(operation);
		Assert.Contains("Added the slash at the start of paths (1 in total, such as orders)", log);
	}

	[Fact]
	public async Task Koalesce_WhenSourceDoesNotDefineAComponent_ShouldNotUseTheOneOfAnotherSource()
	{
		// Arrange
		string broken = CreateSource("""
			"parameters": [{ "$ref": "#/components/parameters/Region" }],
			"responses": { "200": { "$ref": "#/components/responses/Order" } }
			""", "", OpenApi31);
		string complete = CreateSource("""
			"parameters": [{ "$ref": "#/components/parameters/Region" }],
			"responses": { "200": { "$ref": "#/components/responses/Order" } }
			""", """
			"parameters": { "Region": { "name": "region", "in": "query", "schema": { "type": "string" } } },
			"responses": { "Order": { "description": "Order of the other API" } }
			""", OpenApi31).Replace("/orders", "/stock");

		// Act
		var result = await MergeWithReportAsync(new() { [_ordersUrl] = broken, [_stockUrl] = complete }, options => options.OpenApiVersion = OpenApi31);
		var document = JsonNode.Parse(result.SerializedDocument)!;

		// Assert
		var operation = document["paths"]!["/orders"]!["get"]!;
		string address = (string)operation["responses"]!["200"]!["$ref"]!;
		Assert.Equal("The source does not define this component.", (string?)document["components"]!["responses"]![address.Split('/')[^1]]!["description"]);
		Assert.Empty(operation["parameters"]?.AsArray() ?? []);
	}

	[Theory]
	[InlineData("""{ "type": "array", "prefixItems": [{ "$ref": "#/components/schemas/Code" }] }""")]
	[InlineData("""{ "type": "object", "x-rules": [{ "x-rule": { "$ref": "#/components/schemas/Code" } }] }""")]
	public async Task Koalesce_WhenExtensionsHaveReferences_ShouldUseTheAddressesOfOpenApi2(string schema)
	{
		// Arrange
		string source = CreateSourceWithSchema(schema, """
			"Code": { "type": "string" }
			""");

		// Act
		var (operation, _, _) = await ConvertToDocumentAsync(source, "2.0");

		// Assert
		string converted = operation["responses"]!["200"]!["schema"]!.ToJsonString();
		Assert.Contains("#/definitions/Code", converted);
		Assert.DoesNotContain("#/components/", converted);
	}

	[Theory]
	[InlineData("3.0", "3.0.9")]
	[InlineData("3.1", "3.1.9")]
	[InlineData("3.2", "3.2.9")]
	public async Task Koalesce_WhenVersionsHaveAnotherLastNumber_ShouldMergeAndWriteTheConfiguredOne(string sourceVersion, string outputVersion)
	{
		// Arrange
		string source = CreateSourceWithSchema("""{ "type": "string" }""", version: sourceVersion);

		// Act
		var (operation, _, document) = await ConvertToDocumentAsync(source, outputVersion);

		// Assert
		Assert.Equal(outputVersion, (string?)document["openapi"]);
		AssertJson("""{ "type": "string" }""", GetSchema(operation));
	}

	[Theory]
	[InlineData("2.0", "x-jsonschema-prefixItems")]
	[InlineData(OpenApi30, "x-jsonschema-prefixItems")]
	[InlineData(OpenApi31, "prefixItems")]
	public async Task Koalesce_WhenOpenApi2SchemaHasAListOfItems_ShouldUseTheKeywordOfTheVersion(string version, string expectedKey)
	{
		// Arrange
		const string source = """
			{
				"swagger": "2.0",
				"info": { "title": "Shop", "version": "v1" },
				"host": "shop.test",
				"paths": { "/orders": { "get": { "responses": { "200": {
					"description": "OK", "schema": { "type": "array", "items": [{ "type": "string" }] }
				} } } } }
			}
			""";

		// Act
		var (operation, _, _) = await ConvertToDocumentAsync(source, version);

		// Assert
		var schema = operation["responses"]!["200"]!["schema"] ?? GetSchema(operation);
		AssertJson("""[{ "type": "string" }]""", schema[expectedKey]);
	}

	[Theory]
	[InlineData("https://{tenant}.test/token")]
	[InlineData("https://shop.test")]
	public async Task Koalesce_WhenUrlHasAVariableOrNoPath_ShouldWriteItAsTheSource(string url)
	{
		// Arrange
		string source = CreateSource("""
			"security": [{ "Login": [] }], "responses": { "200": { "description": "OK" } }
			""", $$"""
			"securitySchemes": { "Login": { "type": "oauth2", "flows": { "clientCredentials": { "tokenUrl": "{{url}}", "scopes": {} } } } }
			""", OpenApi31);

		// Act
		var (_, _, document) = await ConvertToDocumentAsync(source, OpenApi31);

		// Assert
		Assert.Equal(url, (string?)document["components"]!["securitySchemes"]!["Login"]!["flows"]!["clientCredentials"]!["tokenUrl"]);
	}

	[Theory]
	[InlineData("""{ "type": "string", "maxLength": "64kb" }""")]
	[InlineData("""{ "type": "string", "$ref": "#/" }""")]
	[InlineData("""{ "type": "string", "additionalProperties": "boolean" }""")]
	public async Task Koalesce_WhenSchemaHasAnInvalidValue_ShouldReportItAndLoadTheSource(string schema)
	{
		// Act
		var (operation, _, log) = await ConvertAsync(CreateSourceWithSchema(schema, version: OpenApi30), OpenApi30);

		// Assert
		AssertJson("""{ "type": "string" }""", GetSchema(operation));
		Assert.Contains("Removed invalid values", log);
	}

	[Theory]
	[InlineData("""{ "type": "jwt", "name": "token", "in": "header" }""", "token")]
	[InlineData("""{ "type": "apiKey", "name": "token", "in": "body" }""", "token")]
	[InlineData("""{ "type": "jwt" }""", "Authorization")]
	[InlineData("""{ "type": "apiKey", "in": "header" }""", "Authorization")]
	public async Task Koalesce_WhenSecuritySchemeIsNotValid_ShouldKeepTheOperationProtected(string scheme, string expectedName)
	{
		// Arrange
		string source = CreateSource("""
			"security": [{ "Login": [] }], "responses": { "200": { "description": "OK" } }
			""", $$""" "securitySchemes": { "Login": {{scheme}} } """, OpenApi30);

		// Act
		var (operation, _, document) = await ConvertToDocumentAsync(source, OpenApi30);

		// Assert
		AssertJson("""[{ "Login": [] }]""", operation["security"]);
		Assert.Equal(expectedName, (string?)document["components"]!["securitySchemes"]!["Login"]!["name"]);
	}

	[Fact]
	public async Task Koalesce_WhenExtensionsReferenceEachOther_ShouldKeepTheirContent()
	{
		// Arrange
		string source = CreateSource("""
			"x-policy": { "$ref": "#/components/x-policies/Strict" }, "responses": { "200": { "description": "OK" } }
			""", """ "x-policies": { "Strict": { "limit": 5 } } """, OpenApi31);

		// Act
		var (operation, _, document) = await ConvertToDocumentAsync(source, OpenApi31);

		// Assert
		AssertJson("""{ "limit": 5 }""", operation["x-policy"]);
		AssertJson("""{ "Strict": { "limit": 5 } }""", document["components"]!["x-policies"]);
	}

	[Fact]
	public async Task Koalesce_WhenReferenceIsInAnExtensionOfTheDocument_ShouldKeepItsSchema()
	{
		// Arrange
		string source = CreateSourceWithSchema("""{ "$ref": "#/x-shared/Order" }""", version: OpenApi31)
			.Replace("\"paths\"", "\"x-shared\": { \"Order\": { \"type\": \"string\" } }, \"paths\"");

		// Act
		var (operation, _, _) = await ConvertToDocumentAsync(source, OpenApi31);

		// Assert
		AssertJson("""{ "type": "string" }""", GetSchema(operation));
	}

	[Fact]
	public async Task Koalesce_WhenDocumentHasSecurity_ShouldApplyItToCallbacks()
	{
		// Arrange
		string source = CreateSource("""
			"callbacks": { "done": { "https://shop.test": { "post": { "responses": { "200": { "description": "OK" } } } } } },
			"responses": { "200": { "description": "OK" } }
			""", """ "securitySchemes": { "Key": { "type": "apiKey", "name": "key", "in": "header" } } """, OpenApi31)
			.Replace("\"paths\"", "\"security\": [{ \"Key\": [] }], \"paths\"");

		// Act
		var (operation, _, _) = await ConvertToDocumentAsync(source, OpenApi31);

		// Assert
		AssertJson("""[{ "Key": [] }]""", operation["callbacks"]!["done"]!["https://shop.test"]!["post"]!["security"]);
	}

	/// <summary>
	/// Merges a single source and returns its "GET /orders" operation with the reported losses and the log.
	/// </summary>
	private static async Task<(JsonNode Operation, List<string>? Losses, string Log)> ConvertAsync(string source, string version)
	{
		var log = new LogCollector();
		var result = await MergeWithReportAsync(new() { [_ordersUrl] = source }, options =>
		{
			options.OpenApiVersion = version;
			options.AllowMajorVersionDowngrade = true;
		}, log);

		var document = JsonNode.Parse(result.SerializedDocument)!;
		return (document["paths"]!["/orders"]!["get"]!, result.Report!.Sources.Single().ConversionLosses, log.ToString());
	}

	/// <summary>
	/// Merges a single source and returns its "GET /orders" operation with the reported losses and the whole document.
	/// </summary>
	private static async Task<(JsonNode Operation, List<string>? Losses, JsonNode Document)> ConvertToDocumentAsync(string source, string version)
	{
		var result = await MergeWithReportAsync(new() { [_ordersUrl] = source }, options =>
		{
			options.OpenApiVersion = version;
			options.AllowMajorVersionDowngrade = true;
		});
		var document = JsonNode.Parse(result.SerializedDocument)!;
		return (document["paths"]!["/orders"]!["get"]!, result.Report!.Sources.Single().ConversionLosses, document);
	}

	private static JsonNode GetSchema(JsonNode operation) =>
		operation["responses"]!["200"]!["content"]!["application/json"]!["schema"]!;

	private static string CreateSourceWithSchema(string schema, string schemas = "", string version = OpenApi31) => CreateSource(
		$$"""
		"responses": { "200": { "description": "OK", "content": { "application/json": { "schema": {{schema}} } } } }
		""",
		$$"""
		"schemas": { {{schemas}} }
		""",
		version);

	private static string CreateSource(string operation, string components, string version) => $$"""
		{
			"openapi": "{{version}}",
			"info": { "title": "Orders", "version": "v1" },
			"paths": { "/orders": { "get": { {{operation}} } } },
			"components": { {{components}} }
		}
		""";

	/// <summary>
	/// Collects the text of the log.
	/// </summary>
	private sealed class LogCollector : ILoggerProvider, ILogger
	{
		private readonly ConcurrentQueue<string> _messages = new();

		public ILogger CreateLogger(string categoryName) => this;

		public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

		public bool IsEnabled(LogLevel logLevel) => true;

		public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
			_messages.Enqueue(formatter(state, exception));

		public void Dispose()
		{
		}

		public override string ToString() => string.Join(Environment.NewLine, _messages);
	}
}
