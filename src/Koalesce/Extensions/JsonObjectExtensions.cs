namespace Koalesce.Extensions;

/// <summary>
/// Extension methods for JSON objects.
/// </summary>
internal static class JsonObjectExtensions
{
	private static readonly JsonDocumentOptions _deepDocument = new() { MaxDepth = 512 };
	private static readonly OpenApiJsonReader _jsonReader = new();

	// The library only uses this address to find references to other documents.
	private static readonly Uri _baseAddress = new("https://openapi.net/");

	/// <summary>
	/// Returns the text of a field, or null when it is not a text.
	/// </summary>
	public static string? GetText(this JsonObject obj, string key) =>
		obj[key] is JsonValue value && value.TryGetValue(out string? text) ? text : null;

	/// <summary>
	/// Indicates whether a field has the value true.
	/// </summary>
	public static bool IsTrue(this JsonObject obj, string key) => obj[key]?.GetValueKind() == JsonValueKind.True;

	/// <summary>
	/// Returns the list of a field, and creates it when the field does not have one.
	/// </summary>
	public static JsonArray GetOrAddArray(this JsonObject obj, string key)
	{
		if (obj[key] is not JsonArray value)
			obj[key] = value = [];
		return value;
	}

	/// <summary>
	/// Returns the object of a field, and creates it when the field does not have one.
	/// </summary>
	public static JsonObject GetOrAddObject(this JsonObject obj, string key)
	{
		if (obj[key] is not JsonObject value)
			obj[key] = value = [];
		return value;
	}

	/// <summary>
	/// Reads a JSON text, which can be deeper than the limit of .NET.
	/// </summary>
	public static JsonNode ParseDeepJson(this string text) => 
		JsonNode.Parse(text, documentOptions: _deepDocument)!;

	/// <summary>
	/// Converts a specification to a document of the library.
	/// </summary>
	public static ReadResult ReadDocument(this JsonObject specification) =>
		_jsonReader.Read(specification.DeepClone(), _baseAddress, new OpenApiReaderSettings());

	/// <summary>
	/// Renames the keys of an object and preserves their order.
	/// </summary>
	public static void RenameKeys(this JsonObject obj, Func<string, string> rename)
	{
		var entries = obj.ToList();
		obj.Clear();
		foreach (var (key, value) in entries)
			obj[rename(key)] = value;
	}
}
