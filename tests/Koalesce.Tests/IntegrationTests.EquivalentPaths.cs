namespace Koalesce.Tests;

public partial class IntegrationTests
{
	private const string _readUserSpecification = """
		{
			"openapi": "3.0.1",
			"info": { "title": "Reader", "version": "v1" },
			"paths": {
				"/users/{id}": {
					"get": {
						"parameters": [{ "name": "id", "in": "path", "required": true, "schema": { "type": "integer" } }],
						"responses": { "200": { "description": "OK" } }
					}
				}
			}
		}
		""";

	private const string _writeUserSpecification = """
		{
			"openapi": "3.0.1",
			"info": { "title": "Writer", "version": "v1" },
			"paths": {
				"/users/{userId}": {
					"parameters": [{ "$ref": "#/components/parameters/User" }],
					"put": {
						"operationId": "updateUser",
						"responses": {
							"200": {
								"description": "OK",
								"links": { "self": { "operationId": "updateUser", "parameters": { "userId": "$request.path.userId" } } }
							}
						}
					}
				},
				"/teams/{userId}": {
					"parameters": [{ "$ref": "#/components/parameters/User" }],
					"get": {
						"responses": {
							"200": {
								"description": "OK",
								"links": {
									"user": {
										"operationRef": "#/paths/~1users~1{userId}/put",
										"parameters": { "path.userId": "$request.path.userId" }
									}
								}
							}
						}
					}
				}
			},
			"components": {
				"parameters": { "User": { "name": "userId", "in": "path", "required": true, "schema": { "type": "string" } } }
			}
		}
		""";

	[Theory]
	[InlineData(null, "")]
	[InlineData("/api", "/api")]
	public async Task Koalesce_WhenPathsOnlyDifferInParameterNames_ShouldMergeThem(string? virtualPrefix, string prefix)
	{
		// Arrange & Act
		var document = await MergeUserSpecificationsAsync(virtualPrefix);

		// Assert
		var paths = document["paths"]!.AsObject();
		Assert.Equal([$"{prefix}/users/{{id}}", $"{prefix}/teams/{{userId}}"], paths.Select(path => path.Key));

		var user = paths[$"{prefix}/users/{{id}}"]!;
		Assert.Equal("integer", (string?)user["get"]!["parameters"]![0]!["schema"]!["type"]);
		Assert.Equal("id", (string?)user["put"]!["parameters"]![0]!["name"]);
		Assert.Equal("string", (string?)user["put"]!["parameters"]![0]!["schema"]!["type"]);

		var ownLink = user["put"]!["responses"]!["200"]!["links"]!["self"]!;
		AssertJson("""{ "id": "$request.path.id" }""", ownLink["parameters"]);
	}

	[Fact]
	public async Task Koalesce_WhenAnEquivalentPathIsRenamed_ShouldUpdateTheLinksAndKeepTheSharedParameter()
	{
		// Arrange & Act
		var document = await MergeUserSpecificationsAsync(virtualPrefix: null);

		// Assert
		var team = document["paths"]!["/teams/{userId}"]!;
		var parameter = Resolve(document, team["parameters"]![0]!);
		Assert.Equal("userId", (string?)parameter["name"]);

		var link = team["get"]!["responses"]!["200"]!["links"]!["user"]!;
		Assert.Equal("#/paths/~1users~1{id}/put", (string?)link["operationRef"]);
		AssertJson("""{ "path.id": "$request.path.userId" }""", link["parameters"]);
	}

	[Fact]
	public async Task Koalesce_WhenEquivalentPathsAreInTheSameSource_ShouldKeepBoth()
	{
		// Arrange
		const string specification = """
			{
				"openapi": "3.0.1",
				"info": { "title": "Users", "version": "v1" },
				"paths": {
					"/users/{id}": { "get": { "responses": { "200": { "description": "OK" } } } },
					"/users/{name}": { "put": { "responses": { "200": { "description": "OK" } } } }
				}
			}
			""";
		var handler = new RemoteFilesHandler(new() { [_ordersUrl] = _readUserSpecification, [_stockUrl] = specification });

		// Act
		var document = await MergeRemoteSourcesAsync(handler, OpenApi31, new ApiSource { Url = _ordersUrl }, new ApiSource { Url = _stockUrl });

		// Assert
		Assert.Equal(["/users/{id}", "/users/{name}"], document["paths"]!.AsObject().Select(path => path.Key));
	}

	private Task<JsonNode> MergeUserSpecificationsAsync(string? virtualPrefix)
	{
		string readSpecification = _readUserSpecification.Replace("/users", $"{virtualPrefix}/users");
		var handler = new RemoteFilesHandler(new() { [_ordersUrl] = readSpecification, [_stockUrl] = _writeUserSpecification });

		return MergeRemoteSourcesAsync(handler, OpenApi31,
			new ApiSource { Url = _ordersUrl },
			new ApiSource { Url = _stockUrl, VirtualPrefix = virtualPrefix });
	}
}
