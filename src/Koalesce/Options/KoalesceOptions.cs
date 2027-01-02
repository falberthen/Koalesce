namespace Koalesce.Options;

/// <summary>
/// Options for configuring OpenAPI middleware
/// </summary>
public class KoalesceOptions : CoreOptions
{
	/// <summary>
	/// The OpenAPI version of the merged document, such as "3.1" or "3.1.0".
	/// </summary>
	public string OpenApiVersion { get; set; } = KoalesceConstants.DefaultOpenApiVersion;

	/// <summary>
	/// If true, sources with a newer major version than <see cref="OpenApiVersion"/> are converted, and the report lists what was lost.
	/// If false (default), they stop the merge.
	/// </summary>
	public bool AllowMajorVersionDowngrade { get; set; }

	/// <summary>
	/// Additional metadata for the merged OpenAPI document's info section.
	/// </summary>
	public OpenApiInfo Info { get; set; } = new() { Title = KoalesceConstants.DefaultTitle };

	/// <summary>
	/// The public URL of the API Gateway. It replaces the servers of the sources.
	/// </summary>
	public string? ApiGatewayBaseUrl { get; set; }

	/// <summary>
	/// The version of the merged document in the format of the library.
	/// </summary>
	internal OpenApiSpecVersion SpecVersion => OpenApiVersion.ToSpecVersion();

	/// <summary>
	/// Validates the core settings, the version and the gateway URL.
	/// </summary>
	public override IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
	{
		foreach (var result in base.Validate(validationContext))
			yield return result;

		if (!string.IsNullOrWhiteSpace(ApiGatewayBaseUrl) && !IsHttpUrl(ApiGatewayBaseUrl))
			yield return Error(KoalesceConstants.ApiGatewayBaseUrlValidationError, nameof(ApiGatewayBaseUrl));

		bool isSupportedVersion = OpenApiVersion?.IsSupportedOpenApiVersion() == true;
		if (!isSupportedVersion)
			yield return Error(string.Format(KoalesceConstants.UnsupportedOpenApiVersionError, OpenApiVersion), nameof(OpenApiVersion));
	}
}
