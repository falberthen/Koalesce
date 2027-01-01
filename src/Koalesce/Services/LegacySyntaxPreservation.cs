namespace Koalesce.Services;

/// <summary>
/// Preserves values of Swagger 2.0 and OpenAPI 3.0 sources that Microsoft.OpenApi discards or rejects.
/// </summary>
internal static partial class LegacySyntaxPreservation
{
	// These keys hold the original values until they are restored.
	private const string PreservedKeyPrefix = "x-koalesce-";
	private const string PreservedExplodeKey = $"{PreservedKeyPrefix}{OpenApiConstants.Explode}";
	private const string PreservedNoContentKey = $"{PreservedKeyPrefix}no-content";
	private const string PreservedSchemesKey = $"{PreservedKeyPrefix}{OpenApiConstants.Schemes}";

	private const string CollectionFormat = "collectionFormat";
	private const string SchemeDelimiter = "://";

	// The library reads these keywords in schemas, but not in parameters.
	private static readonly string[] DiscardedKeywords =
	[
		OpenApiConstants.ExclusiveMinimum, OpenApiConstants.ExclusiveMaximum, OpenApiConstants.MultipleOf,
		OpenApiConstants.MinItems, OpenApiConstants.MaxItems, OpenApiConstants.UniqueItems
	];

	/// <summary>
	/// Preserves the exclusive limits that are numbers, as in OpenAPI 3.1. Earlier versions only accept true or false.
	/// </summary>
	public static string PreserveNumericLimits(string content) =>
		NumericLimitRegex().Replace(content, $"{PreservedKeyPrefix}$0");

	/// <summary>
	/// Matches the name of an exclusive limit that is a number, in JSON and YAML.
	/// </summary>
	[GeneratedRegex("""(?<=["'\s{,])exclusive(Minimum|Maximum)(?=["']?\s*:\s*[-.\d])""")]
	private static partial Regex NumericLimitRegex();

	/// <summary>
	/// Preserves the list formats that the library does not support, as an extension.
	/// </summary>
	public static string PreserveListFormats(string content) =>
		UnsupportedListFormatRegex().Replace(content, $"{OpenApiConstants.ExtensionFieldNamePrefix}$0");

	/// <summary>
	/// Matches the name of a list format that the library does not support, in JSON and YAML.
	/// </summary>
	[GeneratedRegex("""(?<=["'\s{,])collectionFormat(?=["']?\s*:\s*["']?(?!["'\s]|(csv|ssv|pipes|multi)\b))""")]
	private static partial Regex UnsupportedListFormatRegex();

	/// <summary>
	/// Preserves the address, the parameters and the responses without content of Swagger 2.0.
	/// </summary>
	/// <param name="specification">The Swagger 2.0 document.</param>
	/// <param name="address">The URL of the document, or null when it is a file.</param>
	/// <returns>True when at least one value was preserved.</returns>
	public static bool PreserveSwagger(JsonObject specification, Uri? address)
	{
		bool hasPreserved = CompleteAddress(specification, address);
		hasPreserved |= CompleteResponseFormat(specification);

		string? defaultSchemes = specification[OpenApiConstants.Schemes]?.ToJsonString();

		SpecificationWalker.Visit(specification, (obj, section) =>
		{
			bool isParameter = obj[OpenApiConstants.In] is JsonValue && obj.ContainsKey(OpenApiConstants.Type);
			bool isResponse = section == OpenApiConstants.Responses;

			if (isParameter)
				hasPreserved |= PreserveParameter(obj);
			else if (isResponse)
				hasPreserved |= PreserveNoContent(obj);

			hasPreserved |= ConvertExtensionReferences(obj);
			hasPreserved |= CopySharedFormFields(obj, specification);
			hasPreserved |= PreserveSchemes(obj, defaultSchemes);
		});

		return hasPreserved;
	}

	/// <summary>
	/// Completes the address of a document without a host, which is the host that serves the document.
	/// </summary>
	private static bool CompleteAddress(JsonObject specification, Uri? address)
	{
		bool hasHost = !string.IsNullOrEmpty((string?)specification[OpenApiConstants.Host]);
		if (hasHost)
			return false;

		// Without a host, the library would write an address such as "https:///api".
		if (address is null)
			return specification.Remove(OpenApiConstants.Schemes);

		specification[OpenApiConstants.Host] = address.Authority;
		specification[OpenApiConstants.Schemes] ??= new JsonArray(address.Scheme);
		return true;
	}

	/// <summary>
	/// Uses JSON in the responses of a document that does not declare their format, which the library reads as a file.
	/// </summary>
	private static bool CompleteResponseFormat(JsonObject specification)
	{
		bool hasFormat = specification[OpenApiConstants.Produces] is JsonArray { Count: > 0 };
		if (hasFormat)
			return false;

		specification[OpenApiConstants.Produces] = new JsonArray(MediaTypeNames.Application.Json);

		SpecificationWalker.Visit(specification, (obj, _) =>
		{
			if (obj[OpenApiConstants.Responses] is not JsonObject responses || obj.ContainsKey(OpenApiConstants.Paths))
				return;

			bool hasOwnFormat = obj.ContainsKey(OpenApiConstants.Produces);
			bool returnsFile = responses.Any(response =>
				(response.Value?[OpenApiConstants.Schema] as JsonObject)?[OpenApiConstants.Type]?.ToString() == "file");

			if (returnsFile && !hasOwnFormat)
				obj[OpenApiConstants.Produces] = new JsonArray(MediaTypeNames.Application.Octet);
		});

		return true;
	}

	/// <summary>
	/// Changes the references inside extensions to the addresses of OpenAPI 3, because the library copies extensions without reading them.
	/// </summary>
	private static bool ConvertExtensionReferences(JsonObject obj)
	{
		bool hasConverted = false;

		foreach (var (key, value) in obj.ToList())
		{
			bool isExtension = key.StartsWith(OpenApiConstants.ExtensionFieldNamePrefix);
			if (!isExtension || value is null)
				continue;

			string original = value.ToJsonString();
			string converted = SwaggerReferenceRegex().Replace(original, GetComponentAddress);

			if (converted == original)
				continue;

			obj[key] = JsonNode.Parse(converted);
			hasConverted = true;
		}

		return hasConverted;
	}

	/// <summary>
	/// Returns the start of an OpenAPI 3 reference, such as "#/components/schemas/".
	/// </summary>
	private static string GetComponentAddress(Match reference)
	{
		string swaggerSection = reference.Groups["section"].Value;
		bool isSchema = swaggerSection == OpenApiConstants.Definitions;
		string section = isSchema ? OpenApiConstants.Schemas : swaggerSection;

		return $"#/{OpenApiConstants.Components}/{section}/";
	}

	/// <summary>
	/// Matches the start of a reference to a shared definition, parameter or response of Swagger 2.0.
	/// </summary>
	[GeneratedRegex("""(?<="\$ref":")#/(?<section>definitions|parameters|responses)/""")]
	private static partial Regex SwaggerReferenceRegex();

	/// <summary>
	/// Replaces the references to shared form fields with the fields, because the library only keeps one of them.
	/// </summary>
	private static bool CopySharedFormFields(JsonObject obj, JsonObject specification)
	{
		const string referencePrefix = "#/parameters/";

		if (obj[OpenApiConstants.Parameters] is not JsonArray parameters)
			return false;

		bool hasCopied = false;
		for (int i = 0; i < parameters.Count; i++)
		{
			string? reference = (string?)parameters[i]?[OpenApiConstants.DollarRef];
			if (reference?.StartsWith(referencePrefix) != true)
				continue;

			string name = reference[referencePrefix.Length..].Replace("~1", "/").Replace("~0", "~");
			var shared = specification[OpenApiConstants.Parameters]?[name];

			bool isFormField = (string?)shared?[OpenApiConstants.In] == "formData";
			if (!isFormField)
				continue;

			parameters[i] = shared!.DeepClone();
			hasCopied = true;
		}

		return hasCopied;
	}

	/// <summary>
	/// Preserves the schemes of an operation when they differ from the schemes of the document.
	/// </summary>
	private static bool PreserveSchemes(JsonObject obj, string? defaultSchemes)
	{
		bool isOperation = obj.ContainsKey(OpenApiConstants.Responses) && !obj.ContainsKey(OpenApiConstants.Paths);
		if (!isOperation || obj[OpenApiConstants.Schemes] is not JsonArray { Count: > 0 } schemes)
			return false;

		bool usesDefault = schemes.ToJsonString() == defaultSchemes;
		if (usesDefault)
			return false;

		obj[PreservedSchemesKey] = schemes.DeepClone();
		return true;
	}

	/// <summary>
	/// Preserves the keywords and the list format of a parameter.
	/// </summary>
	private static bool PreserveParameter(JsonObject parameter)
	{
		var keywords = DiscardedKeywords.Where(parameter.ContainsKey).ToList();
		foreach (string keyword in keywords)
		{
			parameter.Remove(keyword, out var value);
			parameter[PreservedKeyPrefix + keyword] = value;
		}

		bool isQueryList = (string?)parameter[OpenApiConstants.In] == "query" && (string?)parameter[OpenApiConstants.Type] == "array";
		bool repeatsName = (string?)parameter[CollectionFormat] == "multi";
		bool usesSeparator = isQueryList && !repeatsName;

		if (usesSeparator)
			parameter[PreservedExplodeKey] = false;

		// The library needs to read the location of the parameter before its list format.
		bool hasFormat = parameter.Remove(CollectionFormat, out var format);
		if (hasFormat)
			parameter[CollectionFormat] = format;

		return keywords.Count > 0 || usesSeparator || hasFormat;
	}

	/// <summary>
	/// Preserves the meaning of a response without a schema, which has no content.
	/// </summary>
	private static bool PreserveNoContent(JsonObject response)
	{
		bool hasContent = response.ContainsKey(OpenApiConstants.Schema) || response.ContainsKey(OpenApiConstants.Examples);
		bool isReference = response.ContainsKey(OpenApiConstants.DollarRef);
		if (hasContent || isReference)
			return false;

		response[PreservedNoContentKey] = true;
		return true;
	}

	/// <summary>
	/// Restores the preserved values in a specification that was converted to OpenAPI 3.2.
	/// </summary>
	public static void Restore(JsonObject specification)
	{
		var defaultServers = specification[OpenApiConstants.Servers] as JsonArray;

		SpecificationWalker.Visit(specification, (obj, _) =>
		{
			if (obj.Remove(PreservedNoContentKey))
				obj.Remove(OpenApiConstants.Content);

			if (obj.Remove(PreservedExplodeKey, out var explode))
				obj[OpenApiConstants.Explode] = explode;

			bool hasOwnSchemes = obj.Remove(PreservedSchemesKey, out var schemes);
			if (hasOwnSchemes && defaultServers is not null)
				obj[OpenApiConstants.Servers] = CreateServers(defaultServers, schemes!.AsArray());

			// The library copies these definitions without reading them.
			if (obj[OpenApiConstants.Definitions] is JsonObject definitions)
				RestoreKeywords(definitions);

			// A form field becomes a schema, and any other parameter has one.
			var schema = obj[OpenApiConstants.Schema] as JsonObject ?? obj;

			foreach (string keyword in DiscardedKeywords)
			{
				if (obj.Remove(PreservedKeyPrefix + keyword, out var value))
					schema[keyword] = value;
			}

			ConvertExclusiveLimit(schema, OpenApiConstants.ExclusiveMinimum, OpenApiConstants.Minimum);
			ConvertExclusiveLimit(schema, OpenApiConstants.ExclusiveMaximum, OpenApiConstants.Maximum);
		});
	}

	/// <summary>
	/// Creates the servers of an operation that has its own schemes.
	/// </summary>
	private static JsonArray CreateServers(JsonArray defaultServers, JsonArray schemes)
	{
		var addresses = defaultServers
			.Select(server => ((string)server![OpenApiConstants.Url]!).Split(SchemeDelimiter).Last())
			.Distinct();

		var servers =
			from address in addresses
			from scheme in schemes
			select new JsonObject { [OpenApiConstants.Url] = $"{scheme}{SchemeDelimiter}{address}" };

		return new JsonArray([.. servers]);
	}

	/// <summary>
	/// Restores the original name of every preserved keyword.
	/// </summary>
	private static void RestoreKeywords(JsonObject definitions)
	{
		SpecificationWalker.Visit(definitions, (obj, _) =>
		{
			var preservedKeys = obj.Select(field => field.Key).Where(key => key.StartsWith(PreservedKeyPrefix)).ToList();

			foreach (string key in preservedKeys)
			{
				obj.Remove(key, out var value);
				obj[key[PreservedKeyPrefix.Length..]] = value;
			}
		});
	}

	/// <summary>
	/// Replaces a true or false exclusive limit with the limit itself.
	/// </summary>
	private static void ConvertExclusiveLimit(JsonObject schema, string exclusiveKeyword, string limitKeyword)
	{
		var kind = schema[exclusiveKeyword]?.GetValueKind();
		bool isFlag = kind is JsonValueKind.True or JsonValueKind.False;
		if (!isFlag)
			return;

		schema.Remove(exclusiveKeyword);

		bool isExclusive = kind == JsonValueKind.True;
		if (isExclusive && schema.Remove(limitKeyword, out var limit))
			schema[exclusiveKeyword] = limit;
	}
}
