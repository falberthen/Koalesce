namespace Koalesce.Services;

/// <summary>
/// Simplifies the parameters, headers, forms and responses that OpenAPI 2.0 cannot describe.
/// </summary>
internal static class OpenApi2Schemas
{
	private const string ConstantKey = KoalesceConstants.PreservedKeyPrefix + OpenApiConstants.Const;
	private const string ExampleKey = KoalesceConstants.PreservedKeyPrefix + OpenApiConstants.Example;
	private const string ObjectType = "object";
	public const string ArrayType = "array";
	public const string StringType = "string";

	// A schema can reference itself.
	private const int MaxDepth = 10;

	// The fields that OpenAPI 2.0 accepts outside the body.
	private static readonly string[] SimpleFields =
	[
		OpenApiConstants.Type, OpenApiConstants.Format, OpenApiConstants.Items, OpenApiConstants.Default, OpenApiConstants.Enum, OpenApiConstants.Const,
		OpenApiConstants.Maximum, OpenApiConstants.ExclusiveMaximum, OpenApiConstants.Minimum, OpenApiConstants.ExclusiveMinimum,
		OpenApiConstants.MaxLength, OpenApiConstants.MinLength, OpenApiConstants.Pattern, OpenApiConstants.MaxItems, OpenApiConstants.MinItems,
		OpenApiConstants.UniqueItems, OpenApiConstants.MultipleOf
	];

	/// <summary>
	/// Simplifies every part of a specification that OpenAPI 2.0 restricts.
	/// </summary>
	public static void Simplify(JsonObject specification)
	{
		ReplaceAliases(specification);
		NestedReferences.Replace(specification, specification, address => IsUnsupportedReference(address, specification));

		SpecificationWalker.Visit(specification, (obj, _) =>
		{
			RemoveNullOption(obj, OpenApiConstants.AnyOf);
			RemoveNullOption(obj, OpenApiConstants.OneOf);
			RemoveRepeatedValues(obj);
		});

		SpecificationWalker.Visit(specification, (obj, section) =>
		{
			bool isReference = obj.ContainsKey(OpenApiConstants.DollarRef);
			bool isValue = section is OpenApiConstants.Parameters or OpenApiConstants.Headers;

			if (isValue && !isReference)
				SimplifyValue(obj, specification, isHeader: section == OpenApiConstants.Headers);
			else if (obj[OpenApiConstants.Content] is JsonObject content)
				SimplifyForms(content, specification);

			if (OlderVersionOutput.IsOperation(section))
				ReplaceResponseRanges(obj);
		});
	}

	/// <summary>
	/// Replaces the components that only reference another one, which OpenAPI 2.0 accepts only for schemas.
	/// </summary>
	private static void ReplaceAliases(JsonObject specification)
	{
		var sections = (specification[OpenApiConstants.Components] as JsonObject ?? []).Where(section => section.Key != OpenApiConstants.Schemas);
		var components = sections.Select(section => section.Value).OfType<JsonObject>().SelectMany(section => section);

		foreach (var component in components.Select(component => component.Value).OfType<JsonObject>().ToList())
		{
			for (int depth = 0; depth < MaxDepth && NestedReferences.FindTarget(specification, component) is { } target; depth++)
				NestedReferences.ReplaceWithCopy(component, target);
		}
	}

	/// <summary>
	/// Removes the repeated values of a list, which OpenAPI 2.0 does not accept.
	/// </summary>
	private static void RemoveRepeatedValues(JsonObject schema)
	{
		if (schema[OpenApiConstants.Enum] is JsonArray values)
			schema[OpenApiConstants.Enum] = new JsonArray([.. values.DistinctBy(value => value?.ToJsonString()).Select(value => value?.DeepClone())]);
	}

	/// <summary>
	/// Indicates whether a reference is to a header, an example or a form, which OpenAPI 2.0 cannot share.
	/// </summary>
	private static bool IsUnsupportedReference(string address, JsonObject specification)
	{
		bool isForm = address.StartsWith(OlderVersionOutput.GetPrefix(OpenApiConstants.RequestBodies))
			&& NestedReferences.FindNode(specification, address)?[OpenApiConstants.Content] is JsonObject content
			&& content.Any(format => OpenApi2Output.IsForm(format.Key));

		return isForm
			|| address.StartsWith(OlderVersionOutput.GetPrefix(OpenApiConstants.Headers))
			|| address.StartsWith(OlderVersionOutput.GetPrefix(OpenApiConstants.Examples));
	}

	/// <summary>
	/// Indicates whether an option of a schema only accepts null.
	/// </summary>
	public static bool IsNullOption(JsonNode? option) => (option as JsonObject)?.GetText(OpenApiConstants.Type) == OpenApiConstants.Null;

	/// <summary>
	/// Indicates whether the value of a schema, or of its items, is an object.
	/// </summary>
	public static bool HasObject(JsonNode? schema, JsonObject specification)
	{
		var gathered = Gather(schema, specification);
		for (int depth = 0; depth < MaxDepth && GetSimpleType(gathered) == ArrayType; depth++)
			gathered = Gather(gathered[OpenApiConstants.Items], specification);

		return GetSimpleType(gathered) == ObjectType;
	}

	/// <summary>
	/// Returns the fields of a form, including the ones of its parts.
	/// </summary>
	public static JsonObject GetFields(JsonNode? schema, JsonObject specification) =>
		Gather(schema, specification)[OpenApiConstants.Properties] as JsonObject ?? [];

	/// <summary>
	/// Marks a schema as nullable instead of having an option for null.
	/// </summary>
	private static void RemoveNullOption(JsonObject schema, string key)
	{
		if (schema[key] is not JsonArray options || options.FirstOrDefault(IsNullOption) is not { } nullOption)
			return;

		options.Remove(nullOption);
		schema[SchemaPreservation.NullableKey] = true;

		if (options.Count != 1)
			return;

		schema.Remove(key);
		var onlyOption = options[0]!.DeepClone().AsObject();
		bool canMerge = !onlyOption.ContainsKey(OpenApiConstants.DollarRef) && !onlyOption.Any(field => schema.ContainsKey(field.Key));

		if (canMerge)
			NestedReferences.ReplaceWithCopy(schema, onlyOption);
		else
			schema.GetOrAddArray(OpenApiConstants.AllOf).Add(onlyOption);
	}

	/// <summary>
	/// Simplifies the schema of a parameter or header, and keeps the fields that do not exist in OpenAPI 2.0 as extensions.
	/// </summary>
	private static void SimplifyValue(JsonObject value, JsonObject specification, bool isHeader)
	{
		RenameToExtension(value, OpenApiConstants.Deprecated);
		RenameToExtension(value, OpenApiConstants.Example);
		if (isHeader)
		{
			RenameToExtension(value, OpenApiConstants.Required);
			value.Remove(OpenApiConstants.Style);
			value.Remove(OpenApiConstants.Explode);
		}

		value.Remove(OpenApiConstants.Content, out var content);
		var schema = value[OpenApiConstants.Schema] ?? (content as JsonObject)?.FirstOrDefault().Value?[OpenApiConstants.Schema];
		value[OpenApiConstants.Schema] = SimplifySchema(schema, specification);
	}

	private static void RenameToExtension(JsonObject obj, string field)
	{
		if (obj.Remove(field, out var value))
			obj[OpenApiConstants.ExtensionFieldNamePrefix + field] = value;
	}

	/// <summary>
	/// Gathers the fields of each form in a single schema, where every field has a simple type.
	/// </summary>
	private static void SimplifyForms(JsonObject content, JsonObject specification)
	{
		// An empty example has no place in a response of OpenAPI 2.0.
		foreach (var format in content.Select(format => format.Value).OfType<JsonObject>())
			format.Remove(ExampleKey);

		foreach (var (_, form) in content.Where(format => OpenApi2Output.IsForm(format.Key)).ToList())
		{
			if (form?[OpenApiConstants.Schema] is not { } schema)
				continue;

			var fields = Gather(schema, specification);
			foreach (var (name, field) in (fields[OpenApiConstants.Properties] as JsonObject)?.ToList() ?? [])
				fields[OpenApiConstants.Properties]![name] = SimplifySchema(field, specification);

			form[OpenApiConstants.Schema] = fields;
		}
	}

	/// <summary>
	/// Returns a schema that only has the fields accepted outside the body. An object is described as text.
	/// </summary>
	private static JsonObject SimplifySchema(JsonNode? schema, JsonObject specification, int depth = 0)
	{
		var simple = Gather(schema, specification);
		string type = GetSimpleType(simple);
		bool isObject = type == ObjectType || depth > MaxDepth;
		bool isItem = depth > 0;

		foreach (string field in simple.Select(field => field.Key).ToList())
		{
			bool isExtension = field.StartsWith(OpenApiConstants.ExtensionFieldNamePrefix) && field != ExampleKey;
			bool isKept = isExtension || (field == OpenApiConstants.Description && !isItem) || (!isObject && SimpleFields.Contains(field));
			if (!isKept)
				simple.Remove(field);
		}

		simple[OpenApiConstants.Type] = isObject ? StringType : type;
		if (simple[OpenApiConstants.Type]!.ToString() == ArrayType)
			simple[OpenApiConstants.Items] = SimplifySchema(simple[OpenApiConstants.Items], specification, depth + 1);

		return simple;
	}

	/// <summary>
	/// Returns the type of a schema, which is a text when it has none or several.
	/// </summary>
	private static string GetSimpleType(JsonObject schema)
	{
		var types = schema[OpenApiConstants.Type] as JsonArray ?? [schema[OpenApiConstants.Type]?.DeepClone()];
		var names = types.Select(type => (string?)type).Where(type => type is not null and not OpenApiConstants.Null).ToList();

		if (names.Count == 1)
			return names[0]!;

		if (names.Count == 0 && schema.ContainsKey(OpenApiConstants.Properties))
			return ObjectType;

		if (names.Count == 0 && schema.ContainsKey(OpenApiConstants.Items))
			return ArrayType;

		var value = schema[ConstantKey] ?? (schema[OpenApiConstants.Enum] as JsonArray)?.FirstOrDefault();
		return value?.GetValueKind() switch
		{
			JsonValueKind.Number => "number",
			JsonValueKind.True or JsonValueKind.False => "boolean",
			_ => StringType
		};
	}

	/// <summary>
	/// Returns a schema with the fields of its reference, of its "allOf" and of the first option of "oneOf" or "anyOf".
	/// </summary>
	private static JsonObject Gather(JsonNode? schema, JsonObject specification, int depth = 0)
	{
		if (schema is not JsonObject original || depth > MaxDepth)
			return [];

		var gathered = original.DeepClone().AsObject();
		gathered.Remove(OpenApiConstants.DollarRef);
		gathered.Remove(OpenApiConstants.AllOf);
		gathered.Remove(OpenApiConstants.OneOf);
		gathered.Remove(OpenApiConstants.AnyOf);

		var referenced = NestedReferences.FindTarget(specification, original);
		var firstOption = (original[OpenApiConstants.OneOf] ?? original[OpenApiConstants.AnyOf]) as JsonArray;
		var parts = (original[OpenApiConstants.AllOf] as JsonArray ?? []).Append(referenced).Append(firstOption?.FirstOrDefault());

		foreach (var part in parts)
			AddFields(gathered, Gather(part, specification, depth + 1));

		return gathered;
	}

	/// <summary>
	/// Adds the fields of a part to a schema, with the properties and required names of both.
	/// </summary>
	private static void AddFields(JsonObject schema, JsonObject part)
	{
		foreach (var (key, value) in part)
		{
			if (schema[key] is JsonObject properties && key == OpenApiConstants.Properties)
				AddFields(properties, value!.AsObject());
			else if (schema[key] is JsonArray required && key == OpenApiConstants.Required)
				AddMissingNames(required, value!.AsArray());
			else
				schema.TryAdd(key, value?.DeepClone());
		}
	}

	private static void AddMissingNames(JsonArray names, JsonArray others)
	{
		foreach (var name in others.Where(name => !names.Any(existing => JsonNode.DeepEquals(existing, name))).ToList())
			names.Add(name?.DeepClone());
	}

	/// <summary>
	/// Replaces ranges such as "2XX" and "4XX" with "200" and "default", when the operation does not have them.
	/// </summary>
	private static void ReplaceResponseRanges(JsonObject operation)
	{
		if (operation[OpenApiConstants.Responses] is not JsonObject responses)
			return;

		foreach (string code in responses.Select(response => response.Key).Where(IsResponseRange).ToList())
		{
			responses.Remove(code, out var response);
			bool isSuccess = code[0] == '2';
			responses.TryAdd(isSuccess ? "200" : OpenApiConstants.Default, response);
		}
	}

	public static bool IsResponseRange(string code) => code.EndsWith("XX", StringComparison.OrdinalIgnoreCase);
}
