namespace Koalesce.Services;

/// <summary>
/// Reads the webhooks of the sources before OpenAPI 3.1.
/// </summary>
internal static class SourceWebhooks
{
	private const string PathPrefix = $"/{KoalesceConstants.PreservedKeyPrefix}webhooks/";

	/// <summary>
	/// Writes the webhooks as paths, because the library does not read them before OpenAPI 3.1.
	/// </summary>
	public static void MoveToPaths(JsonObject specification)
	{
		string key = specification.ContainsKey(OpenApiConstants.Webhooks) ? OpenApiConstants.Webhooks : WebhookOutput.WebhooksExtension;
		if (specification[key] is not JsonObject webhooks)
			return;

		specification.Remove(key);
		var paths = specification.GetOrAddObject(OpenApiConstants.Paths);
		foreach (var (name, webhook) in webhooks)
			paths[PathPrefix + name] = webhook?.DeepClone();
	}

	/// <summary>
	/// Writes the webhooks in their own section again.
	/// </summary>
	public static void Restore(JsonObject specification)
	{
		if (specification[OpenApiConstants.Paths] is not JsonObject paths)
			return;

		foreach (var (path, webhook) in paths.Where(path => path.Key.StartsWith(PathPrefix)).ToList())
		{
			paths.Remove(path);
			specification.GetOrAddObject(OpenApiConstants.Webhooks)[path[PathPrefix.Length..]] = webhook;
		}
	}
}
