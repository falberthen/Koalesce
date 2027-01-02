namespace Koalesce.Services;

/// <summary>
/// Keeps the values of a OpenAPI 2.0 source that Microsoft.OpenApi changes when it converts the source to OpenAPI 3.
/// </summary>
internal static partial class OpenApi2Input
{
	private const string BodyLocation = "body";
	private const string FormLocation = "formData";

	// These keys hold the values until the source is converted.
	private const string NoContentKey = $"{KoalesceConstants.PreservedKeyPrefix}no-content";

	// A response without these fields has no content.
	private static readonly string[] ResponseContentFields =
		[OpenApiConstants.Schema, OpenApiConstants.Examples, OpenApiConstants.DollarRef];

	// The library reads these keywords in schemas, but not in parameters.
	private static readonly string[] DiscardedKeywords =
	[
		OpenApiConstants.ExclusiveMinimum, OpenApiConstants.ExclusiveMaximum, OpenApiConstants.MultipleOf,
		OpenApiConstants.MinItems, OpenApiConstants.MaxItems, OpenApiConstants.UniqueItems
	];

	/// <summary>
	/// Prepares a source before its conversion.
	/// </summary>
	/// <param name="specification">The OpenAPI 2.0 document.</param>
	/// <param name="address">The address of the document.</param>
	public static void Prepare(JsonObject specification, Uri address)
	{
		CompleteAddress(specification, address);
		CompleteResponseFormat(specification);

		foreach (var (_, path) in specification[OpenApiConstants.Paths] as JsonObject ?? [])
		{
			if (path is JsonObject pathItem)
				MoveBodyToOperations(pathItem, specification);
		}

		SpecificationWalker.Visit(specification, (obj, section) =>
		{
			bool isParameter = obj[OpenApiConstants.In] is JsonValue && obj.ContainsKey(OpenApiConstants.Type);
			bool isResponse = section == OpenApiConstants.Responses;
			bool hasContent = ResponseContentFields.Any(obj.ContainsKey);

			if (isParameter)
				KeepParameter(obj);
			else if (isResponse && !hasContent)
				obj[NoContentKey] = true;

			KeepServers(obj, specification);
			ConvertExtensionReferences(obj);
			CopySharedBody(obj, specification);
			CopySharedResponses(obj, specification);
		});
	}

	/// <summary>
	/// Writes the kept values in the converted source.
	/// </summary>
	public static void Restore(JsonObject specification) => SpecificationWalker.Visit(specification, (obj, _) =>
	{
		if (obj.Remove(NoContentKey))
			obj.Remove(OpenApiConstants.Content);

		RestoreField(obj, obj, OpenApiConstants.Explode);
		RestoreField(obj, obj, OpenApiConstants.Servers);

		// A form field becomes a schema, and any other parameter has one.
		var schema = obj[OpenApiConstants.Schema] as JsonObject ?? obj;
		foreach (string keyword in DiscardedKeywords)
			RestoreField(obj, schema, keyword);

		ConvertExclusiveLimit(schema, OpenApiConstants.ExclusiveMinimum, OpenApiConstants.Minimum);
		ConvertExclusiveLimit(schema, OpenApiConstants.ExclusiveMaximum, OpenApiConstants.Maximum);
	});

	private static void RestoreField(JsonObject owner, JsonObject target, string name)
	{
		if (owner.Remove(KoalesceConstants.PreservedKeyPrefix + name, out var value))
			target[name] = value;
	}

	/// <summary>
	/// Uses the host that serves the document when it does not declare one.
	/// </summary>
	private static void CompleteAddress(JsonObject specification, Uri address)
	{
		bool hasHost = !string.IsNullOrEmpty(specification.GetText(OpenApiConstants.Host));
		if (hasHost)
			return;

		if (address.IsFile)
		{
			// The library would write an address such as "https:///api".
			specification.Remove(OpenApiConstants.Schemes);
			return;
		}

		specification[OpenApiConstants.Host] = address.Authority;
		specification[OpenApiConstants.Schemes] ??= new JsonArray(address.Scheme);
	}

	/// <summary>
	/// Uses JSON in the responses of a document that does not declare their format, which the library reads as a file.
	/// </summary>
	private static void CompleteResponseFormat(JsonObject specification)
	{
		bool hasFormat = specification[OpenApiConstants.Produces] is JsonArray { Count: > 0 };
		if (hasFormat)
			return;

		specification[OpenApiConstants.Produces] = new JsonArray(MediaTypeNames.Application.Json);

		SpecificationWalker.Visit(specification, (obj, _) =>
		{
			bool isOperation = obj != specification && obj[OpenApiConstants.Responses] is JsonObject;
			if (!isOperation)
				return;

			bool returnsFile = obj[OpenApiConstants.Responses]!.AsObject().Any(response => IsFile(response.Value));
			if (returnsFile)
				obj[OpenApiConstants.Produces] ??= new JsonArray(MediaTypeNames.Application.Octet);
		});
	}

	private static bool IsFile(JsonNode? response) =>
		response?[OpenApiConstants.Schema] is JsonObject schema && schema.GetText(OpenApiConstants.Type) == "file";

	/// <summary>
	/// Replaces the references to shared form fields, and to the body of an operation with its own formats, with a copy.
	/// </summary>
	private static void CopySharedBody(JsonObject operation, JsonObject specification)
	{
		if (operation[OpenApiConstants.Parameters] is not JsonArray parameters)
			return;

		for (int i = 0; i < parameters.Count; i++)
		{
			var shared = NestedReferences.FindTarget(specification, parameters[i]);
			string? location = shared?.GetText(OpenApiConstants.In);
			bool isBodyWithOwnFormats = location == BodyLocation && operation.ContainsKey(OpenApiConstants.Consumes);
			if (location == FormLocation || isBodyWithOwnFormats)
				parameters[i] = shared!.DeepClone();
		}
	}

	/// <summary>
	/// Moves the body and the form fields of a path to its operations, because the library does not read them in a path.
	/// </summary>
	private static void MoveBodyToOperations(JsonObject pathItem, JsonObject specification)
	{
		if (pathItem[OpenApiConstants.Parameters] is not JsonArray parameters)
			return;

		var bodies = parameters.OfType<JsonObject>().Where(parameter => IsBodyOrForm(Resolve(parameter, specification))).ToList();
		var operations = pathItem.Where(field => OlderVersionOutput.IsOperation(field.Key)).Select(field => field.Value).OfType<JsonObject>().ToList();

		foreach (var body in bodies)
		{
			parameters.Remove(body);
			foreach (var operation in operations)
				AddBody(operation, body, specification);
		}
	}

	/// <summary>
	/// Adds a body or a form field to an operation that does not declare its own.
	/// </summary>
	private static void AddBody(JsonObject operation, JsonObject body, JsonObject specification)
	{
		var parameters = operation.GetOrAddArray(OpenApiConstants.Parameters);
		var resolvedBody = Resolve(body, specification);
		bool isDeclared = parameters.OfType<JsonObject>().Select(parameter => Resolve(parameter, specification)).Any(parameter =>
			parameter.GetText(OpenApiConstants.In) == resolvedBody.GetText(OpenApiConstants.In)
			&& (parameter.GetText(OpenApiConstants.In) == BodyLocation || parameter.GetText(OpenApiConstants.Name) == resolvedBody.GetText(OpenApiConstants.Name)));

		if (!isDeclared)
			parameters.Add(body.DeepClone());
	}

	private static bool IsBodyOrForm(JsonObject parameter) => parameter.GetText(OpenApiConstants.In) is BodyLocation or FormLocation;

	/// <summary>
	/// Returns the object that a reference points to, or the same object when it is not a reference.
	/// </summary>
	private static JsonObject Resolve(JsonObject obj, JsonObject specification) =>
		NestedReferences.FindTarget(specification, obj) ?? obj;

	/// <summary>
	/// Replaces the references to shared responses with a copy when the operation has its own formats.
	/// </summary>
	private static void CopySharedResponses(JsonObject operation, JsonObject specification)
	{
		bool hasOwnFormats = operation != specification && operation[OpenApiConstants.Produces] is JsonArray formats
			&& !JsonNode.DeepEquals(formats, specification[OpenApiConstants.Produces]);
		if (!hasOwnFormats)
			return;

		foreach (var (status, response) in (operation[OpenApiConstants.Responses] as JsonObject ?? []).ToList())
		{
			if (NestedReferences.FindTarget(specification, response) is { } shared)
				operation[OpenApiConstants.Responses]![status] = shared.DeepClone();
		}
	}

	/// <summary>
	/// Keeps the keywords and the list format of a parameter.
	/// </summary>
	private static void KeepParameter(JsonObject parameter)
	{
		const string collectionFormat = "collectionFormat";

		foreach (string keyword in DiscardedKeywords)
			SchemaPreservation.Preserve(parameter, keyword);

		bool isQueryList = parameter.GetText(OpenApiConstants.In) == "query" && parameter.GetText(OpenApiConstants.Type) == "array";
		bool usesSeparator = isQueryList && parameter.GetText(collectionFormat) != "multi";
		if (usesSeparator)
			parameter[KoalesceConstants.PreservedKeyPrefix + OpenApiConstants.Explode] = false;

		// The library needs to read the location of the parameter before its list format, and rejects an unknown format.
		if (parameter.Remove(collectionFormat, out var format))
		{
			bool isSupported = format?.ToString() is "csv" or "ssv" or "pipes" or "multi";
			parameter[isSupported ? collectionFormat : OpenApiConstants.ExtensionFieldNamePrefix + collectionFormat] = format;
		}
	}

	/// <summary>
	/// Keeps the servers of an operation that has other schemes than the document.
	/// </summary>
	private static void KeepServers(JsonObject operation, JsonObject specification)
	{
		var schemes = operation[OpenApiConstants.Schemes] as JsonArray ?? [];
		bool usesDefault = schemes.Count == 0 || JsonNode.DeepEquals(schemes, specification[OpenApiConstants.Schemes]);
		if (usesDefault || specification.GetText(OpenApiConstants.Host) is not { Length: > 0 } host)
			return;

		string address = $"{host}{specification.GetText(OpenApiConstants.BasePath)}".TrimEnd('/');
		operation[KoalesceConstants.PreservedKeyPrefix + OpenApiConstants.Servers] = new JsonArray(
			[.. schemes.Select(scheme => new JsonObject { [OpenApiConstants.Url] = $"{scheme}://{address}" })]);
	}

	/// <summary>
	/// Changes the references inside extensions, which the library copies without reading.
	/// </summary>
	private static void ConvertExtensionReferences(JsonObject obj)
	{
		foreach (var (key, value) in obj.ToList())
		{
			bool isExtension = key.StartsWith(OpenApiConstants.ExtensionFieldNamePrefix);
			if (!isExtension || value is null)
				continue;

			string original = value.ToJsonString();
			string converted = ReferenceRegex().Replace(original, GetComponentAddress);

			if (converted != original)
				obj[key] = JsonNode.Parse(converted);
		}
	}

	/// <summary>
	/// Returns the start of an OpenAPI 3 reference, such as "#/components/schemas/" for "#/definitions/".
	/// </summary>
	private static string GetComponentAddress(Match reference)
	{
		string originalSection = reference.Groups["section"].Value;
		string section = originalSection == OpenApiConstants.Definitions ? OpenApiConstants.Schemas : originalSection;

		return $"#/{OpenApiConstants.Components}/{section}/";
	}

	/// <summary>
	/// Matches the start of a reference to a shared definition, parameter or response.
	/// </summary>
	[GeneratedRegex("""(?<="\$ref":")#/(?<section>definitions|parameters|responses)/""")]
	private static partial Regex ReferenceRegex();

	/// <summary>
	/// Replaces a true or false exclusive limit with the limit itself.
	/// </summary>
	private static void ConvertExclusiveLimit(JsonObject schema, string exclusiveKeyword, string limitKeyword)
	{
		if (schema[exclusiveKeyword]?.GetValueKind() is not (JsonValueKind.True or JsonValueKind.False))
			return;

		schema.Remove(exclusiveKeyword, out var isExclusive);
		if ((bool)isExclusive! && schema.Remove(limitKeyword, out var limit))
			schema[exclusiveKeyword] = limit;
	}
}
