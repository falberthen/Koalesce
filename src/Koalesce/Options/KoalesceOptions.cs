namespace Koalesce.Options;

/// <summary>
/// Options for configuring OpenAPI middleware
/// </summary>
public class KoalesceOptions : CoreOptions
{
	/// <summary>
	/// The OpenAPI specification version
	/// </summary>
	public string OpenApiVersion { get; set; } = KoalesceConstants.DefaultOpenApiVersion;

	/// <summary>
	/// Additional metadata for the merged OpenAPI document's info section.
	/// </summary>
	public OpenApiInfo Info { get; set; } = new() { Title = KoalesceConstants.DefaultTitle };

	/// <summary>
	/// The public URL of the API Gateway
	/// </summary>
	public string? ApiGatewayBaseUrl { get; set; } = default!;

	/// <summary>
	/// Validates the core settings and the gateway URL.
	/// </summary>
	public override IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
	{
		foreach (var result in base.Validate(validationContext))
			yield return result;

		if (!string.IsNullOrWhiteSpace(ApiGatewayBaseUrl) && !IsHttpUrl(ApiGatewayBaseUrl))
			yield return Error(KoalesceConstants.ApiGatewayBaseUrlValidationError, nameof(ApiGatewayBaseUrl));
	}
}
