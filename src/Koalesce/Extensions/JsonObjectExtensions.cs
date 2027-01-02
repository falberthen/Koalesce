namespace Koalesce.Extensions;

/// <summary>
/// Extension methods for JSON objects.
/// </summary>
internal static class JsonObjectExtensions
{
	/// <summary>
	/// Returns the text of a field, or null when it is not a text.
	/// </summary>
	public static string? GetText(this JsonObject obj, string key) =>
		obj[key] is JsonValue value && value.TryGetValue(out string? text) ? text : null;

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
