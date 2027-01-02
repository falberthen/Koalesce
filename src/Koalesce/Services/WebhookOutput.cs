namespace Koalesce.Services;

/// <summary>
/// Writes the webhooks of a document in the versions before OpenAPI 3.1, which do not have them.
/// </summary>
internal static class WebhookOutput
{
	public const string WebhooksExtension = $"{OpenApiConstants.ExtensionFieldNamePrefix}{OpenApiConstants.Webhooks}";

	/// <summary>
	/// Writes the webhooks as "x-webhooks".
	/// </summary>
	public static void Prepare(OpenApiDocument document)
	{
		if (document.Webhooks is not { Count: > 0 } webhooks)
			return;

		document.Extensions ??= new Dictionary<string, IOpenApiExtension>();
		document.Extensions[WebhooksExtension] = new PathItemMap(webhooks);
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
