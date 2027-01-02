namespace Koalesce.Services;

/// <summary>
/// Prepares the webhooks and the shared paths of a document for the versions before OpenAPI 3.1, which do not have them.
/// </summary>
internal static class PathItemOutput
{
	private const string WebhooksExtension = $"{OpenApiConstants.ExtensionFieldNamePrefix}{OpenApiConstants.Webhooks}";

	/// <summary>
	/// Replaces the shared paths with a copy and writes the webhooks as "x-webhooks".
	/// </summary>
	public static void Prepare(OpenApiDocument document)
	{
		ReplaceReferences(document.Paths);

		if (document.Webhooks is not { Count: > 0 } webhooks)
			return;

		ReplaceReferences(webhooks);
		document.Extensions ??= new Dictionary<string, IOpenApiExtension>();
		document.Extensions[WebhooksExtension] = new PathItemMap(webhooks);
	}

	private static void ReplaceReferences(IDictionary<string, IOpenApiPathItem> pathItems)
	{
		foreach (var (name, pathItem) in pathItems.ToList())
		{
			if (pathItem is OpenApiPathItemReference { Target: { } target })
				pathItems[name] = target;
		}
	}

	/// <summary>
	/// An extension that contains path items.
	/// </summary>
	private sealed class PathItemMap(IDictionary<string, IOpenApiPathItem> pathItems) : IOpenApiExtension
	{
		/// <inheritdoc/>
		public void Write(IOpenApiWriter writer, OpenApiSpecVersion specVersion)
		{
			bool isOpenApi2 = specVersion == OpenApiSpecVersion.OpenApi2_0;
			writer.WriteStartObject();

			foreach (var (name, pathItem) in pathItems)
			{
				writer.WritePropertyName(name);

				if (isOpenApi2)
					pathItem.SerializeAsV2(writer);
				else
					pathItem.SerializeAsV3(writer);
			}

			writer.WriteEndObject();
		}
	}
}
