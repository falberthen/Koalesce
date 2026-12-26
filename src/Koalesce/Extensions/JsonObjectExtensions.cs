namespace Koalesce.Extensions;

/// <summary>
/// Extension methods for JSON objects.
/// </summary>
internal static class JsonObjectExtensions
{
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
