using Keyword = Microsoft.OpenApi.OpenApiConstants;

namespace Koalesce.Tests.Helpers;

/// <summary>
/// Converts Swagger 2.0 specifications to OpenAPI 3.0 without the library that Koalesce uses.
/// </summary>
internal static class OpenApi2Converter
{
	private static readonly string[] ParameterFields = [Keyword.Name, Keyword.In, Keyword.Description, Keyword.Required];

	public static JsonObject Convert(string content)
	{
		string json = content
			.Replace($"#/{Keyword.Definitions}/", $"#/{Keyword.Components}/{Keyword.Schemas}/")
			.Replace($"#/{Keyword.Parameters}/", $"#/{Keyword.Components}/{Keyword.Parameters}/")
			.Replace($"#/{Keyword.Responses}/", $"#/{Keyword.Components}/{Keyword.Responses}/");

		var document = JsonNode.Parse(json)!.AsObject();
		var operations = document[Keyword.Paths]!.AsObject()
			.SelectMany(path => path.Value!.AsObject())
			.Select(method => method.Value)
			.OfType<JsonObject>();

		foreach (var operation in operations)
			ConvertOperation(operation, document);

		document[Keyword.OpenApi] = "3.0.0";
		document[Keyword.Servers] = CreateServers(document);
		document[Keyword.Components] = new JsonObject
		{
			[Keyword.Schemas] = Take(document, Keyword.Definitions),
			[Keyword.SecuritySchemes] = ConvertSecuritySchemes(Take(document, Keyword.SecurityDefinitions))
		};
		return document;
	}

	private static JsonArray CreateServers(JsonObject document)
	{
		var servers =
			from scheme in document[Keyword.Schemes]!.AsArray()
			select new JsonObject { [Keyword.Url] = $"{scheme}://{document[Keyword.Host]}{document[Keyword.BasePath]}" };

		return new JsonArray([.. servers]);
	}

	private static void ConvertOperation(JsonObject operation, JsonObject document)
	{
		var requestFormats = Take(operation, Keyword.Consumes) ?? document[Keyword.Consumes];
		var responseFormats = Take(operation, Keyword.Produces) ?? document[Keyword.Produces];
		var parameters = (Take(operation, Keyword.Parameters)?.AsArray() ?? []).Select(parameter => parameter!.DeepClone().AsObject()).ToList();

		var body = parameters.SingleOrDefault(parameter => (string?)parameter[Keyword.In] == "body");
		if (body is not null)
		{
			parameters.Remove(body);
			operation[Keyword.RequestBody] = ConvertBody(body, requestFormats);
		}

		operation[Keyword.Parameters] = new JsonArray([.. parameters.Select(ConvertParameter)]);

		foreach (var (_, response) in operation[Keyword.Responses]!.AsObject())
			MoveSchemaToContent(response!.AsObject(), responseFormats);
	}

	private static JsonObject ConvertBody(JsonObject body, JsonNode? formats)
	{
		// The library keeps the name of the body in this extension.
		body["x-bodyName"] = Take(body, Keyword.Name);
		body.Remove(Keyword.In);
		MoveSchemaToContent(body, formats);
		return body;
	}

	/// <summary>
	/// Moves the fields that describe the value of a parameter to its schema.
	/// </summary>
	private static JsonObject ConvertParameter(JsonObject parameter)
	{
		bool isQuery = (string?)parameter[Keyword.In] == "query";
		bool isList = (string?)parameter[Keyword.Type] == "array";
		bool repeatsName = (string?)Take(parameter, "collectionFormat") == "multi";

		var schema = new JsonObject();
		foreach (string field in parameter.Select(field => field.Key).Except(ParameterFields).ToList())
			schema[field] = Take(parameter, field);

		parameter[Keyword.Schema] = schema;
		if (isQuery && isList)
			parameter[Keyword.Explode] = repeatsName;

		return parameter;
	}

	/// <summary>
	/// Moves the schema of a body or of a response to each of its formats, which are JSON when not declared.
	/// </summary>
	private static void MoveSchemaToContent(JsonObject owner, JsonNode? formats)
	{
		if (Take(owner, Keyword.Schema) is not { } schema)
			return;

		var content = new JsonObject();
		foreach (var format in formats?.AsArray() ?? [MediaTypeNames.Application.Json])
			content[(string)format!] = new JsonObject { [Keyword.Schema] = schema.DeepClone() };

		owner[Keyword.Content] = content;
	}

	/// <summary>
	/// Moves the addresses and scopes of the OAuth schemes to their flow.
	/// </summary>
	private static JsonNode? ConvertSecuritySchemes(JsonNode? schemes)
	{
		foreach (var (_, scheme) in schemes?.AsObject() ?? [])
		{
			var fields = scheme!.AsObject();
			if (Take(fields, Keyword.Flow) is not { } flow)
				continue;

			fields[Keyword.Flows] = new JsonObject
			{
				[(string)flow!] = new JsonObject
				{
					[Keyword.AuthorizationUrl] = Take(fields, Keyword.AuthorizationUrl),
					[Keyword.Scopes] = Take(fields, Keyword.Scopes)
				}
			};
		}

		return schemes;
	}

	private static JsonNode? Take(JsonObject obj, string field)
	{
		obj.Remove(field, out var value);
		return value;
	}
}
