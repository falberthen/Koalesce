using Keyword = Microsoft.OpenApi.OpenApiConstants;

namespace Koalesce.Tests.Helpers;

/// <summary>
/// Writes a specification in a single form, because OpenAPI has many ways to say the same thing.
/// </summary>
internal static class SpecificationNormalizer
{
	// Holds the only option of a nullable schema, whichever keyword had it.
	private const string OnlyOption = "only";

	// The keys of these objects are user-defined names, not OpenAPI keywords.
	private static readonly HashSet<string> NameMaps =
	[
		Keyword.Paths, Keyword.Content, Keyword.Encoding, Keyword.Headers, Keyword.Links, Keyword.Callbacks,
		Keyword.Responses, Keyword.Examples, Keyword.Mapping, Keyword.Variables, Keyword.Scopes,
		Keyword.Properties, Keyword.PatternProperties, Keyword.DependentSchemas, Keyword.Defs,
		Keyword.Schemas, Keyword.Parameters, Keyword.RequestBodies, Keyword.SecuritySchemes, Keyword.PathItems
	];

	private static readonly HashSet<string> Literals =
		[Keyword.Example, Keyword.Default, Keyword.Enum, Keyword.Value, Keyword.Security];

	private static readonly string[] Methods =
		[Keyword.Get, Keyword.Put, Keyword.Post, Keyword.Delete, Keyword.Options, Keyword.Head, Keyword.Patch, Keyword.Trace, "query"];

	private static readonly string[] Restrictions =
		[Keyword.Type, Keyword.Enum, Keyword.AnyOf, Keyword.OneOf, Keyword.AllOf, OnlyOption];

	public static bool IsNameMap(string key) => NameMaps.Contains(key);

	/// <summary>
	/// Indicates whether a value is plain data, which must not change.
	/// </summary>
	public static bool IsLiteral(string key, JsonNode? value)
	{
		bool isExtension = key.StartsWith(Keyword.ExtensionFieldNamePrefix);
		bool isExampleList = key == Keyword.Examples && value is JsonArray;
		return isExtension || isExampleList || Literals.Contains(key);
	}

	public static void Normalize(JsonObject document)
	{
		ApplyDocumentSettings(document);
		NormalizeObject(document);
	}

	/// <summary>
	/// Returns the tags that at least one operation uses.
	/// </summary>
	public static IEnumerable<JsonNode> GetUsedTags(JsonObject document)
	{
		var usedNames = GetOperations(document)
			.SelectMany(item => GetItems(item.Operation, Keyword.Tags))
			.Select(name => (string?)name)
			.ToHashSet();

		return GetItems(document, Keyword.Tags).Where(tag => usedNames.Contains((string?)tag[Keyword.Name]));
	}

	private static IEnumerable<JsonNode> GetItems(JsonNode owner, string key) =>
		(owner[key]?.AsArray() ?? []).OfType<JsonNode>();

	private static IEnumerable<(JsonNode Path, JsonNode Operation)> GetOperations(JsonObject document) =>
		from path in document[Keyword.Paths]!.AsObject()
		where path.Key.StartsWith('/')
		from method in Methods
		let operation = path.Value![method]
		where operation is not null
		select (path.Value, operation);

	/// <summary>
	/// Copies the servers and the security of the document to the operations that do not define their own.
	/// </summary>
	private static void ApplyDocumentSettings(JsonObject document)
	{
		var info = document[Keyword.Info]!;
		string defaultDescription = $"{info[Keyword.Title]} ({info[Keyword.Version]})";

		foreach (var server in GetItems(document, Keyword.Servers))
			server[Keyword.Description] ??= defaultDescription;

		foreach (var (path, operation) in GetOperations(document))
		{
			var inheritedServers = path[Keyword.Servers] ?? document[Keyword.Servers];
			operation[Keyword.Servers] ??= inheritedServers?.DeepClone();
			operation[Keyword.Security] ??= document[Keyword.Security]?.DeepClone();
		}

		foreach (var (_, webhook) in document[Keyword.Webhooks] as JsonObject ?? [])
			webhook![Keyword.Post]![Keyword.Security] ??= document[Keyword.Security]?.DeepClone();
	}

	private static void Normalize(JsonNode? node)
	{
		if (node is JsonArray array)
			NormalizeAll(array);
		else if (node is JsonObject obj)
			NormalizeObject(obj);
	}

	private static void NormalizeAll(IEnumerable<JsonNode?> nodes)
	{
		foreach (var node in nodes)
			Normalize(node);
	}

	private static void NormalizeObject(JsonObject obj)
	{
		foreach (var (key, value) in obj.ToList())
		{
			if (IsLiteral(key, value))
				continue;

			if (IsNameMap(key) && value is JsonObject items)
				NormalizeAll(items.Select(item => item.Value));
			else
				Normalize(value);
		}

		NormalizeSchema(obj);
		NormalizeParameter(obj);
		RemoveDefaults(obj);
		RemoveImplicitMappings(obj);
	}

	/// <summary>
	/// Uses "nullable" and a single list of types, whichever syntax the schema has.
	/// </summary>
	private static void NormalizeSchema(JsonObject schema)
	{
		bool hasNullableKeyword = IsTrue(schema[Keyword.Nullable]);
		schema.Remove(Keyword.Nullable);

		WriteTypeAsList(schema);
		bool hadNullOption = RemoveNullOption(schema, Keyword.AnyOf) | RemoveNullOption(schema, Keyword.OneOf);
		WriteOptionsAsTypes(schema, Keyword.AnyOf);
		WriteOptionsAsTypes(schema, Keyword.OneOf);
		bool hadNullType = RemoveNullType(schema);
		SortTypes(schema);
		bool hadNullValue = RemoveNullValue(schema);

		if (hasNullableKeyword || hadNullOption || hadNullType || hadNullValue)
			MarkAsNullable(schema);
	}

	private static void WriteTypeAsList(JsonObject schema)
	{
		if (schema[Keyword.Type] is JsonValue type)
			schema[Keyword.Type] = new JsonArray(type.DeepClone());
	}

	/// <summary>
	/// Writes a choice between simple types as a list of types.
	/// </summary>
	private static void WriteOptionsAsTypes(JsonObject schema, string key)
	{
		if (schema[key] is not JsonArray options || !options.All(IsSimpleType))
			return;

		schema.Remove(key);
		var types = options.SelectMany(option => option![Keyword.Type]!.AsArray()).ToList();

		if (types.Count > 0)
			schema[Keyword.Type] ??= new JsonArray([.. types.Select(type => type!.DeepClone())]);
	}

	private static void SortTypes(JsonObject schema)
	{
		if (schema[Keyword.Type] is not JsonArray types)
			return;

		var sortedTypes = types.Select(type => (string?)type).Distinct().Order();
		schema[Keyword.Type] = new JsonArray([.. sortedTypes.Select(type => JsonValue.Create(type))]);
	}

	private static bool RemoveNullOption(JsonObject schema, string key) =>
		schema[key] is JsonArray options && RemoveAny(options, IsNullSchema);

	private static bool RemoveNullType(JsonObject schema) =>
		schema[Keyword.Type] is JsonArray { Count: > 1 } types && RemoveAny(types, IsNullType);

	private static bool RemoveNullValue(JsonObject schema) =>
		schema[Keyword.Enum] is JsonArray { Count: > 1 } values && RemoveAny(values, value => value is null);

	private static bool IsSimpleType(JsonNode? schema) =>
		schema is JsonObject { Count: 1 } && schema[Keyword.Type] is JsonArray;

	private static bool IsNullSchema(JsonNode? schema) =>
		IsSimpleType(schema) && schema![Keyword.Type] is JsonArray { Count: 1 } types && IsNullType(types[0]);

	private static bool IsNullType(JsonNode? type) => (string?)type == Keyword.Null;

	private static void MarkAsNullable(JsonObject schema)
	{
		if (schema.Remove(Keyword.DollarRef, out var reference))
			schema[OnlyOption] = new JsonArray(new JsonObject { [Keyword.DollarRef] = reference });

		foreach (string key in new[] { Keyword.AnyOf, Keyword.OneOf, Keyword.AllOf })
		{
			bool hasSingleOption = schema[key] is JsonArray { Count: 1 };
			if (hasSingleOption && schema.Remove(key, out var option))
				schema[OnlyOption] = option;
		}

		// Without any restriction, the schema already accepts null.
		bool hasRestriction = Restrictions.Any(schema.ContainsKey);
		if (hasRestriction)
			schema[Keyword.Nullable] = true;
	}

	/// <summary>
	/// Writes the style of a parameter, which depends on its location when it is not defined.
	/// </summary>
	private static void NormalizeParameter(JsonObject parameter)
	{
		if (parameter[Keyword.In] is not JsonValue location)
			return;

		bool usesForm = (string?)location is "query" or "cookie";
		string defaultStyle = usesForm ? "form" : "simple";
		string style = (string?)parameter[Keyword.Style] ?? defaultStyle;

		bool defaultExplode = style == "form";
		bool explode = parameter[Keyword.Explode] is { } value ? IsTrue(value) : defaultExplode;

		parameter[Keyword.Style] = style;
		// A "false" would be removed with the default values.
		parameter[Keyword.Explode] = explode ? "yes" : "no";
	}

	/// <summary>
	/// Removes the values that mean the same as not having the field.
	/// </summary>
	private static void RemoveDefaults(JsonObject obj)
	{
		foreach (var (key, value) in obj.ToList())
		{
			if (IsDefault(key, value))
				obj.Remove(key);
		}
	}

	private static bool IsDefault(string key, JsonNode? value)
	{
		bool isEmptyExampleList = key == Keyword.Examples && value is JsonArray { Count: 0 };
		if (isEmptyExampleList)
			return true;

		if (IsLiteral(key, value))
			return false;

		bool isEmptyList = value is JsonArray { Count: 0 };
		bool isEmptyMap = IsNameMap(key) && value is JsonObject { Count: 0 };
		bool isEmptySummary = key == Keyword.Summary && (string?)value == "";

		// Additional properties are allowed by default, unlike the other flags.
		bool defaultFlag = key == Keyword.AdditionalProperties;
		bool isDefaultFlag = defaultFlag ? IsTrue(value) : IsFalse(value);

		return isEmptyList || isEmptyMap || isEmptySummary || isDefaultFlag;
	}

	/// <summary>
	/// Removes the discriminator entries that only repeat the name of the schema.
	/// </summary>
	private static void RemoveImplicitMappings(JsonObject discriminator)
	{
		bool isDiscriminator = discriminator.ContainsKey(Keyword.PropertyName);
		if (!isDiscriminator || discriminator[Keyword.Mapping] is not JsonObject mapping)
			return;

		foreach (var (name, reference) in mapping.ToList())
		{
			bool repeatsSchemaName = ((string?)reference)!.EndsWith($"/{name}");
			if (repeatsSchemaName)
				mapping.Remove(name);
		}

		if (mapping.Count == 0)
			discriminator.Remove(Keyword.Mapping);
	}

	private static bool RemoveAny(JsonArray array, Func<JsonNode?, bool> condition)
	{
		var removed = array.Where(condition).ToList();
		foreach (var item in removed)
			array.Remove(item);

		return removed.Count > 0;
	}

	private static bool IsTrue(JsonNode? node) => node?.GetValueKind() == JsonValueKind.True;

	private static bool IsFalse(JsonNode? node) => node?.GetValueKind() == JsonValueKind.False;
}
