namespace Koalesce.Tests;

public partial class IntegrationTests
{
	// Orders, Stock and Billing define components with the same names.
	// Their "code" and "Price" types are string, integer and number, respectively.
	private const string _contractSettings = "RestAPIs/appsettings.contract.json";

	#region TESTS USING Component References

	[Fact]
	public async Task Koalesce_WhenEqualSchemasReferenceDifferentSchemas_ShouldKeepEachSourceContract()
	{
		// Arrange & Act
		var document = await GetContractDocumentAsync();

		// Assert: "Item" is textually equal in both sources, but its "Category" is not.
		Assert.Equal("string", GetCategoryType("/orders/api/items"));
		Assert.Equal("integer", GetCategoryType("/stock/api/items"));

		string? GetCategoryType(string path)
		{
			var item = Resolve(document, GetResponseSchema(document, path));
			var category = Resolve(document, item["properties"]!["category"]!);
			return (string?)category["properties"]!["code"]!["type"];
		}
	}

	[Fact]
	public async Task Koalesce_WhenRecursiveSchemasAreIdentical_ShouldDeduplicateNotRename()
	{
		// Arrange & Act
		var document = await GetContractDocumentAsync();

		// Assert
		Assert.Equal("#/components/schemas/Node", (string?)GetResponseSchema(document, "/orders/api/nodes")["$ref"]);
		Assert.Equal("#/components/schemas/Node", (string?)GetResponseSchema(document, "/stock/api/nodes")["$ref"]);
	}

	[Fact]
	public async Task Koalesce_WhenThreeSourcesHaveVirtualPrefix_ShouldRenameAllConflictingSchemas()
	{
		// Arrange & Act
		var schemas = GetSchemaNames(await GetContractDocumentAsync());

		// Assert: Orders already defines "StockPrice", so the renamed schema of Stock receives a suffix.
		Assert.Contains("OrdersPrice", schemas);
		Assert.Contains("StockPrice", schemas);
		Assert.Contains("StockPrice_1", schemas);
		Assert.Contains("BillingPrice", schemas);
		Assert.DoesNotContain("Price", schemas);
	}

	[Fact]
	public async Task Koalesce_WhenSourcesUseReusableComponents_ShouldMergeAndRenameThem()
	{
		// Arrange & Act
		var document = await GetContractDocumentAsync();

		// Assert
		AssertAllReferencesResolve(document);
		AssertComponentTypes("/orders/api/items", "string");
		AssertComponentTypes("/stock/api/items", "integer");

		void AssertComponentTypes(string path, string expectedType)
		{
			var operation = document["paths"]![path]!["post"]!;
			var parameter = Resolve(document, operation["parameters"]![0]!);
			var requestBody = Resolve(document, operation["requestBody"]!);
			var response = Resolve(document, operation["responses"]!["200"]!);
			var category = Resolve(document, requestBody["content"]!["application/json"]!["schema"]!);
			var price = Resolve(document, response["headers"]!["X-Price"]!["schema"]!);

			Assert.Equal(expectedType, (string?)parameter["schema"]!["type"]);
			Assert.Equal(expectedType, (string?)category["properties"]!["code"]!["type"]);
			Assert.Equal(expectedType, (string?)price["type"]);
		}
	}

	[Fact]
	public async Task Koalesce_WhenSchemasAreReferencedInHeadersNotAndCallbacks_ShouldKeepThem()
	{
		// Arrange & Act
		var schemas = GetSchemaNames(await GetContractDocumentAsync());

		// Assert
		Assert.Contains("InHeader", schemas);
		Assert.Contains("InNot", schemas);
		Assert.Contains("InCallback", schemas);
		Assert.DoesNotContain("Unused", schemas);
	}

	[Fact]
	public async Task Koalesce_WhenSchemaIsRenamed_ShouldUpdateDiscriminatorMapping()
	{
		// Arrange & Act
		var document = await GetContractDocumentAsync();

		// Assert
		Assert.Equal("#/components/schemas/OrdersItemCreated", GetMapping("OrdersItemEvent"));
		Assert.Equal("#/components/schemas/StockItemCreated", GetMapping("StockItemEvent"));

		string? GetMapping(string schema) =>
			(string?)document["components"]!["schemas"]![schema]!["discriminator"]!["mapping"]!["created"];
	}

	[Theory]
	[InlineData("Card")]
	[InlineData("CreditCard")]
	public async Task Koalesce_WhenDiscriminatorHasNoMapping_ShouldMapRenamedSchemas(string value)
	{
		// Arrange & Act
		var document = await GetContractDocumentAsync();

		// Assert: Without a mapping, the discriminator value is the original schema name.
		Assert.Equal($"#/components/schemas/Orders{value}", GetMapping("OrdersPayment"));
		Assert.Equal($"#/components/schemas/Stock{value}", GetMapping("StockPayment"));
		Assert.Contains($"Orders{value}", GetSchemaNames(document));
		Assert.Contains($"Stock{value}", GetSchemaNames(document));

		string? GetMapping(string schema) =>
			(string?)document["components"]!["schemas"]![schema]!["discriminator"]!["mapping"]![value];
	}

	[Fact]
	public async Task Koalesce_WhenSchemaIsRenamed_ShouldNotChangeExampleValues()
	{
		// Arrange & Act
		var document = await GetContractDocumentAsync();

		// Assert: A property named "example" is a schema, but the "example" keyword is plain data.
		var item = document["components"]!["schemas"]!["OrdersItem"]!;
		Assert.Equal("#/components/schemas/OrdersCategory", (string?)item["properties"]!["example"]!["$ref"]);
		Assert.Equal("#/components/schemas/Category", (string?)item["example"]!["$ref"]);
	}

	#endregion

	#region TESTS USING Operation Ids

	[Theory]
	[InlineData("orders")]
	[InlineData("stock")]
	public async Task Koalesce_WhenSourceHasVirtualPrefix_ShouldUpdateLinks(string prefix)
	{
		// Arrange & Act
		var document = await GetContractDocumentAsync();

		// Assert
		var links = GetNodeLinks(document, $"/{prefix}/api/nodes");
		Assert.Equal($"{prefix}_getItems", (string?)document["paths"]![$"/{prefix}/api/items"]!["get"]!["operationId"]);
		Assert.Equal($"{prefix}_getItems", (string?)links["byId"]!["operationId"]);
		Assert.Equal($"{prefix}_getItems", (string?)Resolve(document, links["shared"]!)["operationId"]);
		Assert.Equal($"#/paths/~1{prefix}~1api~1items/get", (string?)links["byRef"]!["operationRef"]);
	}

	[Fact]
	public async Task Koalesce_WhenSourcesWithoutVirtualPrefixRepeatOperationIds_ShouldKeepThemUnique()
	{
		// Arrange & Act
		var document = await GetContractDocumentAsync(options => options.Sources.ForEach(source => source.VirtualPrefix = null));

		// Assert
		Assert.Equal("getItems", (string?)document["paths"]!["/api/items"]!["get"]!["operationId"]);
		Assert.Equal("BillingAPI_getItems", (string?)document["paths"]!["/api/invoices"]!["get"]!["operationId"]);
	}

	private static JsonObject GetNodeLinks(JsonNode document, string path) =>
		document["paths"]![path]!["get"]!["responses"]!["200"]!["links"]!.AsObject();

	#endregion

	#region TESTS USING Security Requirements

	[Fact]
	public async Task Koalesce_WhenOAuthFlowsDiffer_ShouldNotDeduplicateSecuritySchemes()
	{
		// Arrange & Act
		var document = await GetContractDocumentAsync();

		// Assert
		Assert.Equal("https://orders.test/token", GetTokenUrl("/orders/api/nodes"));
		Assert.Equal("https://stock.test/token", GetTokenUrl("/stock/api/nodes"));

		string? GetTokenUrl(string path)
		{
			string scheme = document["paths"]![path]!["get"]!["security"]![0]!.AsObject().Single().Key;
			return (string?)document["components"]!["securitySchemes"]![scheme]!["flows"]!["clientCredentials"]!["tokenUrl"];
		}
	}

	[Fact]
	public async Task Koalesce_WhenOperationIsExplicitlyPublic_ShouldNotApplyGlobalSecurity()
	{
		// Arrange & Act
		var document = await GetContractDocumentAsync();

		// Assert
		var items = document["paths"]!["/orders/api/items"]!;
		Assert.Empty(items["get"]!["security"]?.AsArray() ?? []);
		Assert.Single(items["post"]!["security"]!.AsArray());
	}

	#endregion

	#region TESTS USING Output Format

	[Theory]
	[InlineData(OpenApi30, true)]
	[InlineData(OpenApi31, false)]
	[InlineData(OpenApi32, false)]
	public async Task Koalesce_WhenOpenApiVersionIsSet_ShouldUseTheSyntaxOfThatVersion(string version, bool usesNullableKeyword)
	{
		// Arrange & Act
		var document = await GetContractDocumentAsync(options => options.OpenApiVersion = version);

		// Assert: "nullable" exists only in 3.0. Later versions use a list of types.
		var price = document["components"]!["schemas"]!["OrdersPrice"]!;
		Assert.Equal(version, (string?)document["openapi"]);
		Assert.Equal(usesNullableKeyword, price["nullable"] is not null);
		Assert.Equal(!usesNullableKeyword, price["type"] is JsonArray);
	}

	[Theory]
	[InlineData(OpenApi30)]
	[InlineData(OpenApi31)]
	[InlineData(OpenApi32)]
	public async Task Koalesce_WhenNullableSchemaHasNoType_ShouldKeepItNullable(string version)
	{
		// Arrange & Act
		var document = await GetContractDocumentAsync(options => options.OpenApiVersion = version);

		// Assert
		var invoice = document["components"]!["schemas"]!["Invoice"]!["properties"]!;
		Assert.DoesNotContain("x-koalesce", document.ToJsonString());

		if (version == OpenApi30)
		{
			Assert.All(["address", "shipping", "status", "reference"], name => Assert.True((bool?)invoice[name]!["nullable"]));
			Assert.Equal("#/components/schemas/Address", (string?)invoice["address"]!["allOf"]![0]!["$ref"]);
			Assert.Equal("#/components/schemas/Address", (string?)invoice["shipping"]!["oneOf"]![0]!["$ref"]);
			return;
		}

		AssertAddressOrNull(invoice["address"]!["anyOf"]);
		AssertAddressOrNull(invoice["shipping"]!["oneOf"]);
		Assert.Contains(null, invoice["status"]!["enum"]!.AsArray());
		Assert.Contains("null", invoice["reference"]!["type"]!.AsArray().Select(type => (string?)type));

		static void AssertAddressOrNull(JsonNode? options)
		{
			Assert.Equal("#/components/schemas/Address", (string?)options![0]!["$ref"]);
			Assert.Equal("null", (string?)options[1]!["type"]);
		}
	}

	[Theory]
	[InlineData(OpenApi30)]
	[InlineData(OpenApi31)]
	[InlineData(OpenApi32)]
	public async Task Koalesce_WhenVersion31SourceUsesNullableKeyword_ShouldKeepItNullable(string version)
	{
		// Arrange & Act
		var document = await GetContractDocumentAsync(options => options.OpenApiVersion = version);

		// Assert
		var delivery = document["components"]!["schemas"]!["Delivery"]!["properties"]!;
		Assert.DoesNotContain("unrecognizedKeywords", document.ToJsonString());

		if (version == OpenApi30)
		{
			Assert.True((bool?)delivery["note"]!["nullable"]);
			Assert.True((bool?)delivery["window"]!["nullable"]);
			Assert.Null(delivery["note"]!["precision"]);
			return;
		}

		Assert.Contains("null", delivery["note"]!["type"]!.AsArray().Select(type => (string?)type));
		Assert.Equal("#/components/schemas/Window", (string?)delivery["window"]!["anyOf"]![0]!["$ref"]);
		Assert.Equal("null", (string?)delivery["window"]!["anyOf"]![1]!["type"]);
		Assert.Equal(2, (int?)delivery["note"]!["precision"]);
	}

	[Fact]
	public async Task Koalesce_WhenSecurityRequirementHasNoScopeList_ShouldKeepTheOperationProtected()
	{
		// Arrange & Act
		var document = await GetContractDocumentAsync();

		// Assert
		var requirement = document["paths"]!["/billing/api/prices"]!["get"]!["security"]!.AsArray().Single()!.AsObject();
		Assert.Equal("[]", requirement.Single().Value!.ToJsonString());
	}

	[Theory]
	[InlineData(OpenApi30)]
	[InlineData(OpenApi31)]
	public async Task Koalesce_WhenSchemaHasConstantValue_ShouldKeepItsType(string version)
	{
		// Arrange & Act
		var document = await GetContractDocumentAsync(options => options.OpenApiVersion = version);

		// Assert: "const" does not exist in 3.0, which uses an enum with a single value.
		var delivery = document["components"]!["schemas"]!["Delivery"]!["properties"]!;
		Assert.Equal("2", GetConstant(delivery["status"]!["oneOf"]![1]!));
		Assert.Equal("\"express\"", GetConstant(delivery["kind"]!));

		string? GetConstant(JsonNode schema) =>
			(version == OpenApi30 ? schema["enum"]?.AsArray().Single() : schema["const"])?.ToJsonString();
	}

	[Theory]
	[InlineData("/swagger/v1/contract.json", MediaTypeNames.Application.Json)]
	[InlineData("/swagger/v1/contract.yaml", "application/yaml")]
	public async Task Koalesce_WhenMergedEndpointHasExtension_ShouldReturnMatchingContentType(string endpoint, string contentType)
	{
		// Arrange
		var koalescingApi = await StartWebApplicationAsync(_contractSettings,
			builder => builder.Services
				.AddKoalesce(builder.Configuration, options => options.MergedEndpoint = endpoint));

		// Act
		var response = await _httpClient.GetAsync(endpoint);

		// Assert
		Assert.Equal(contentType, response.Content.Headers.ContentType?.MediaType);

		await koalescingApi.StopAsync();
	}

	#endregion

	[Theory]
	[InlineData("3.0")]
	[InlineData("3.1")]
	[InlineData("3.2")]
	public async Task Koalesce_WhenOpenApiVersionIsShort_ShouldWriteACompleteVersion(string version)
	{
		// Arrange & Act
		var document = await GetContractDocumentAsync(options => options.OpenApiVersion = version);

		// Assert
		Assert.Matches($@"^{Regex.Escape(version)}\.\d+$", (string?)document["openapi"]);
	}

	/// <summary>
	/// Merges the contract fixtures and returns the merged document.
	/// </summary>
	private async Task<JsonNode> GetContractDocumentAsync(Action<KoalesceOptions>? configureOptions = null)
	{
		var koalescingApi = await StartWebApplicationAsync(_contractSettings,
			builder => builder.Services
				.AddKoalesce(builder.Configuration, configureOptions));

		var mergedResult = await _httpClient.GetStringAsync(_mergedOpenApiPath);
		await koalescingApi.StopAsync();

		return JsonNode.Parse(mergedResult)!;
	}

	private static List<string> GetSchemaNames(JsonNode document) =>
		document["components"]!["schemas"]!.AsObject().Select(schema => schema.Key).ToList();

	private static JsonNode GetResponseSchema(JsonNode document, string path) =>
		document["paths"]![path]!["get"]!["responses"]!["200"]!["content"]!["application/json"]!["schema"]!;

	/// <summary>
	/// Returns the target of a reference, or the node itself when it is not a reference.
	/// </summary>
	private static JsonNode Resolve(JsonNode document, JsonNode node)
	{
		if ((string?)node["$ref"] is not { } reference)
			return node;

		var target = reference.TrimStart('#', '/').Split('/')
			.Aggregate((JsonNode?)document, (current, segment) => current?[segment]);

		Assert.True(target is not null, $"Unresolved reference '{reference}'.");
		return target;
	}

	private static void AssertAllReferencesResolve(JsonNode document)
	{
		Visit(document);

		void Visit(JsonNode? node)
		{
			if (node is JsonArray array)
			{
				foreach (var item in array)
					Visit(item);
			}
			else if (node is JsonObject obj)
			{
				if (obj["$ref"] is JsonValue)
					Resolve(document, obj);

				foreach (var (key, value) in obj)
				{
					if (key != "example" || (value as JsonObject)?["type"] is not null)
						Visit(value);
				}
			}
		}
	}
}
