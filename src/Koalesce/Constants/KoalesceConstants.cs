namespace Koalesce.Constants;

/// <summary>
/// Defaults, supported versions and messages of the OpenAPI merge.
/// </summary>
internal static class KoalesceConstants
{
	#region OpenApiOptions Validation Messages
	public const string ApiGatewayBaseUrlValidationError =
		"ApiGatewayBaseUrl must be a valid absolute URL (http:// or https://).";
	#endregion

	#region OpenApiDocumentMerger
	public const string OpenApi2Version = "2.0";
	public const string DefaultOpenApiVersion = "3.1.0";
	public const string DefaultTitle = "My Koalesced API";
	public const string DefaultVersion = "v1";
	public const string UnknownApi = "Unknown API";

	/// <summary>
	/// Prefix of the keys that hold the original values of a source during the merge.
	/// </summary>
	public const string PreservedKeyPrefix = "x-koalesce-";
	#endregion

	#region OpenAPI Supported Versions
	/// <summary>
	/// Supported OpenAPI specification versions for input and output.
	/// </summary>
	public static readonly HashSet<string> SupportedOpenApiVersions =
	[
		OpenApi2Version,
		"3.0.0", "3.0.1", "3.0.2", "3.0.3", "3.0.4",
		"3.1.0", "3.1.1", "3.1.2",
		"3.2.0"
	];

	public const string UnsupportedOpenApiVersionError =
		"Unsupported OpenApiVersion: '{0}'. Supported versions: {1}. The last number is optional, as in '3.1'.";
	#endregion
}
