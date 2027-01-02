namespace Koalesce.Services;

/// <summary>
/// Corrects the references that point to another kind of object, such as a response that references a schema.
/// </summary>
internal static class MisplacedReferences
{
	private static readonly string[] SchemaSections =
	[
		OpenApiConstants.Schema, OpenApiConstants.Schemas, OpenApiConstants.Properties, OpenApiConstants.Items, OpenApiConstants.AdditionalProperties,
		OpenApiConstants.AllOf, OpenApiConstants.AnyOf, OpenApiConstants.OneOf, OpenApiConstants.Not
	];

	private static readonly string[] OtherSections =
		[OpenApiConstants.Parameters, OpenApiConstants.Headers, OpenApiConstants.Responses, OpenApiConstants.RequestBodies];

	// OpenAPI 2.0 has these sections at the root of the document.
	private static readonly Dictionary<string, string> RootSections = new()
	{
		[OpenApiConstants.Definitions] = OpenApiConstants.Schemas,
		[OpenApiConstants.Parameters] = OpenApiConstants.Parameters,
		[OpenApiConstants.Responses] = OpenApiConstants.Responses
	};

	/// <summary>
	/// Corrects the references of an OpenAPI 3.x specification.
	/// </summary>
	public static void Correct(JsonObject specification)
	{
		MoveRootSections(specification);

		SpecificationWalker.Visit(specification, (obj, section) =>
		{
			string? address = obj.GetText(OpenApiConstants.DollarRef);
			if (address is null)
				return;

			bool isSchema = SchemaSections.Contains(section);
			bool isSchemaAddress = address.StartsWith(ComponentReferences.SchemaPrefix);

			var target = NestedReferences.FindTarget(specification, obj);
			bool isParameter = section == OpenApiConstants.Parameters && target?[OpenApiConstants.In] is JsonValue;
			bool isBody = section is OpenApiConstants.Responses or OpenApiConstants.RequestBody;

			if (isBody && isSchemaAddress)
				DescribeBody(obj, address, isResponse: section == OpenApiConstants.Responses);
			else if (isParameter && isSchemaAddress)
				NestedReferences.ReplaceWithCopy(obj, target!);
			else if (isSchema && !isSchemaAddress && FindSchema(target, address) is { } schema)
				NestedReferences.ReplaceWithCopy(obj, schema);
		});
	}

	/// <summary>
	/// Moves the sections of OpenAPI 2.0 to the components and updates their references.
	/// </summary>
	private static void MoveRootSections(JsonObject specification)
	{
		var sections = RootSections.Where(section => specification[section.Key] is JsonObject).ToList();
		if (sections.Count == 0)
			return;

		var components = specification.GetOrAddObject(OpenApiConstants.Components);
		foreach (var (rootName, name) in sections)
		{
			var target = components.GetOrAddObject(name);
			foreach (var (key, value) in specification[rootName]!.AsObject())
				target.TryAdd(key, value?.DeepClone());
			specification.Remove(rootName);
		}

		SpecificationWalker.Visit(specification, (obj, _) =>
		{
			string? address = obj.GetText(OpenApiConstants.DollarRef);
			foreach (var (rootName, name) in sections)
			{
				string prefix = $"#/{rootName}/";
				if (address?.StartsWith(prefix) == true)
					obj[OpenApiConstants.DollarRef] = $"#/{OpenApiConstants.Components}/{name}/{address[prefix.Length..]}";
			}
		});
	}

	/// <summary>
	/// Writes a response or a request body whose JSON content has the schema at an address.
	/// </summary>
	private static void DescribeBody(JsonObject body, string schemaAddress, bool isResponse)
	{
		var schema = new JsonObject { [OpenApiConstants.DollarRef] = schemaAddress };

		body.Remove(OpenApiConstants.DollarRef);
		if (isResponse)
			body.TryAdd(OpenApiConstants.Description, "");
		body[OpenApiConstants.Content] = new JsonObject
		{
			[MediaTypeNames.Application.Json] = new JsonObject { [OpenApiConstants.Schema] = schema }
		};
	}

	/// <summary>
	/// Returns the schema of another kind of component, or null when the address is not of one.
	/// </summary>
	private static JsonObject? FindSchema(JsonObject? component, string address)
	{
		string[] segments = address.Split('/');
		bool isComponent = segments.Length == 4 && OtherSections.Contains(segments[2]);
		if (!isComponent || component is null)
			return null;

		var formats = component[OpenApiConstants.Content] as JsonObject ?? [];
		var schema = component[OpenApiConstants.Schema] ?? formats.Select(format => format.Value?[OpenApiConstants.Schema]).FirstOrDefault(schema => schema is not null);

		// Some documents write schemas in these sections.
		return (schema ?? component) as JsonObject;
	}
}
