using Keyword = Microsoft.OpenApi.OpenApiConstants;

namespace Koalesce.Tests.Helpers;

/// <summary>
/// Finds what a merged specification lost or changed from one of its sources.
/// </summary>
internal class SpecificationComparer
{
	private const int MaxDescriptionLength = 100;

	private readonly JsonObject _source;
	private readonly JsonObject _merged;
	private readonly string? _prefix;
	private readonly HashSet<(string, string)> _comparedReferences = [];
	private readonly Queue<(JsonNode? Source, JsonNode? Merged, string Location)> _pending = new();
	private readonly List<(string Location, string Change)> _differences = [];

	private SpecificationComparer(JsonObject source, JsonObject merged, string? prefix)
	{
		_source = source;
		_merged = merged;
		_prefix = prefix;
	}

	/// <summary>
	/// Compares each path and webhook of the source, and everything it references, with the merged specification.
	/// </summary>
	public static List<(string Location, string Change)> Compare(JsonObject source, JsonObject merged, string? prefix = null)
	{
		SpecificationNormalizer.Normalize(source);
		SpecificationNormalizer.Normalize(merged);

		var comparer = new SpecificationComparer(source, merged, prefix);
		comparer.EnqueuePaths();
		comparer.EnqueueWebhooks();
		comparer.EnqueueTags();
		comparer.ComparePending();
		return comparer._differences;
	}

	private void EnqueuePaths()
	{
		var mergedPaths = _merged[Keyword.Paths]!;
		var sourcePaths = _source[Keyword.Paths]!.AsObject().Where(path => path.Key.StartsWith('/'));

		foreach (var (path, item) in sourcePaths)
			_pending.Enqueue((item, mergedPaths[_prefix + path], $"paths{path}"));
	}

	private void EnqueueWebhooks()
	{
		foreach (var (name, webhook) in _source[Keyword.Webhooks] as JsonObject ?? [])
			_pending.Enqueue((webhook, _merged[Keyword.Webhooks]?[name], $"webhooks/{name}"));
	}

	private void EnqueueTags()
	{
		var mergedTags = _merged[Keyword.Tags]?.AsArray() ?? [];

		foreach (var tag in SpecificationNormalizer.GetUsedTags(_source))
		{
			string? name = (string?)tag[Keyword.Name];
			var mergedTag = mergedTags.FirstOrDefault(other => (string?)other![Keyword.Name] == name);
			_pending.Enqueue((tag, mergedTag, $"tags/{name}"));
		}
	}

	private void ComparePending()
	{
		while (_pending.TryDequeue(out var pair))
			CompareNodes(pair.Source, pair.Merged, pair.Location);
	}

	private void CompareNodes(JsonNode? source, JsonNode? merged, string location)
	{
		if (HaveSameLength(source, merged))
			CompareItems(source!.AsArray(), merged!.AsArray(), location);
		else if (source is JsonObject sourceObject && merged is JsonObject mergedObject)
			CompareFields(sourceObject, mergedObject, location);
		else
			CompareValues(source, merged, location);
	}

	private void CompareItems(JsonArray source, JsonArray merged, string location)
	{
		for (int i = 0; i < source.Count; i++)
			CompareNodes(source[i], merged[i], $"{location}/{i}");
	}

	private void CompareFields(JsonObject source, JsonObject merged, string location)
	{
		foreach (string key in GetKeys(source, merged))
			CompareField(key, source[key], merged[key], $"{location}/{key}");
	}

	private void CompareField(string key, JsonNode? source, JsonNode? merged, string location)
	{
		bool isReference = key == Keyword.DollarRef && AreReferences(source, merged);
		bool isSecurity = key == Keyword.Security && HaveSameLength(source, merged);
		bool isPrefixedId = key == Keyword.OperationId && source is not null && _prefix is not null;
		bool isExtension = key.StartsWith(Keyword.ExtensionFieldNamePrefix);
		bool isNameMap = SpecificationNormalizer.IsNameMap(key) && source is JsonObject && merged is JsonObject;

		if (isReference)
			CompareReferences((string)source!, (string)merged!, location);
		else if (isSecurity)
			CompareSecurity(source!.AsArray(), merged!.AsArray(), location);
		else if (isPrefixedId)
			CompareValues($"{_prefix!.Trim('/')}_{source}", merged, location);
		else if (isExtension)
			CompareExtensions(source, merged, location);
		else if (SpecificationNormalizer.IsLiteral(key, source))
			CompareValues(source, merged, location);
		else if (isNameMap)
			CompareNamedItems(source!.AsObject(), merged!.AsObject(), location);
		else
			CompareNodes(source, merged, location);
	}

	/// <summary>
	/// Compares the content of an extension, where only the references can change.
	/// </summary>
	private void CompareExtensions(JsonNode? source, JsonNode? merged, string location)
	{
		if (HaveSameLength(source, merged))
		{
			for (int i = 0; i < source!.AsArray().Count; i++)
				CompareExtensions(source[i], merged![i], $"{location}/{i}");
		}
		else if (source is JsonObject sourceObject && merged is JsonObject mergedObject)
		{
			foreach (string key in GetKeys(sourceObject, mergedObject))
				CompareExtensionField(key, sourceObject[key], mergedObject[key], $"{location}/{key}");
		}
		else
		{
			CompareValues(source, merged, location);
		}
	}

	private void CompareExtensionField(string key, JsonNode? source, JsonNode? merged, string location)
	{
		bool isReference = key == Keyword.DollarRef && AreReferences(source, merged);

		if (isReference)
			CompareReferences((string)source!, (string)merged!, location);
		else
			CompareExtensions(source, merged, location);
	}

	/// <summary>
	/// Compares the items of an object whose keys are user-defined names.
	/// </summary>
	private void CompareNamedItems(JsonObject source, JsonObject merged, string location)
	{
		foreach (string name in GetKeys(source, merged))
		{
			var (sourceItem, mergedItem) = (source[name], merged[name]);
			string itemLocation = $"{location}/{name}";

			if (AreReferences(sourceItem, mergedItem))
				CompareReferences((string)sourceItem!, (string)mergedItem!, itemLocation);
			else
				CompareNodes(sourceItem, mergedItem, itemLocation);
		}
	}

	/// <summary>
	/// Compares the security requirements of an operation and the schemes that they name.
	/// </summary>
	private void CompareSecurity(JsonArray source, JsonArray merged, string location)
	{
		foreach (var (sourceItem, mergedItem) in source.Zip(merged))
		{
			var (requirement, mergedRequirement) = (sourceItem!.AsObject(), mergedItem!.AsObject());

			if (requirement.Count != mergedRequirement.Count)
				AddChange(requirement, mergedRequirement, location);

			foreach (var (scheme, mergedScheme) in requirement.Zip(mergedRequirement))
			{
				CompareReferences(GetSchemeReference(scheme.Key), GetSchemeReference(mergedScheme.Key), location);
				CompareNodes(scheme.Value, mergedScheme.Value, $"{location}/{scheme.Key}");
			}
		}

		static string GetSchemeReference(string name) => $"#/{Keyword.Components}/{Keyword.SecuritySchemes}/{name}";
	}

	/// <summary>
	/// Compares the targets of two references once, because a component can have another name after the merge.
	/// </summary>
	private void CompareReferences(string source, string merged, string location)
	{
		bool isFirstTime = _comparedReferences.Add((source, merged));
		if (!isFirstTime)
			return;

		var target = Resolve(_source, source);
		var mergedTarget = Resolve(_merged, merged);
		bool isBroken = target is not null && mergedTarget is null;

		if (isBroken)
			_differences.Add((location, $"'{merged}' does not exist"));
		else
			_pending.Enqueue((target, mergedTarget, merged));
	}

	private void CompareValues(JsonNode? source, JsonNode? merged, string location)
	{
		if (!AreEqual(source, merged))
			AddChange(source, merged, location);
	}

	private void AddChange(JsonNode? source, JsonNode? merged, string location) =>
		_differences.Add((location, $"{Describe(source)} => {Describe(merged)}"));

	private static string Describe(JsonNode? node)
	{
		string text = node?.ToJsonString() ?? "nothing";
		bool isTooLong = text.Length > MaxDescriptionLength;
		return isTooLong ? text[..MaxDescriptionLength] + "..." : text;
	}

	private static IEnumerable<string> GetKeys(JsonObject source, JsonObject merged) =>
		source.Select(field => field.Key).Union(merged.Select(field => field.Key));

	private static bool HaveSameLength(JsonNode? source, JsonNode? merged) =>
		source is JsonArray sourceItems && merged is JsonArray mergedItems && sourceItems.Count == mergedItems.Count;

	private static bool AreReferences(JsonNode? source, JsonNode? merged) => IsReference(source) && IsReference(merged);

	private static bool IsReference(JsonNode? node) =>
		node is JsonValue value && value.TryGetValue(out string? text) && text.StartsWith("#/");

	private static JsonNode? Resolve(JsonNode document, string reference)
	{
		JsonNode? node = document;

		foreach (string segment in reference.TrimStart('#', '/').Split('/'))
		{
			string name = Uri.UnescapeDataString(segment).Replace("~1", "/").Replace("~0", "~");
			node = node is JsonArray items ? items[int.Parse(name)] : node?[name];
		}

		return node;
	}

	private static bool AreEqual(JsonNode? source, JsonNode? merged) => (source, merged) switch
	{
		(null, null) => true,
		(JsonArray first, JsonArray second) => AreItemsEqual(first, second),
		(JsonObject first, JsonObject second) => AreFieldsEqual(first, second),
		(JsonValue first, JsonValue second) => AreValuesEqual(first, second),
		_ => false
	};

	private static bool AreItemsEqual(JsonArray source, JsonArray merged) =>
		source.Count == merged.Count && source.Zip(merged).All(pair => AreEqual(pair.First, pair.Second));

	private static bool AreFieldsEqual(JsonObject source, JsonObject merged) =>
		source.Count == merged.Count && source.All(field => merged.ContainsKey(field.Key) && AreEqual(field.Value, merged[field.Key]));

	private static bool AreValuesEqual(JsonValue source, JsonValue merged)
	{
		if (source.GetValueKind() != merged.GetValueKind())
			return false;

		bool areNumbers = source.GetValueKind() == JsonValueKind.Number;
		return areNumbers ? ToNumber(source) == ToNumber(merged) : source.ToString() == merged.ToString();
	}

	private static double ToNumber(JsonValue value) => double.Parse(value.ToJsonString(), CultureInfo.InvariantCulture);
}
