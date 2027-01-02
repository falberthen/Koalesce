namespace Koalesce.Services;

/// <summary>
/// Keeps the URLs that the library rejects or changes, such as "https://{tenant}.test/token" and the references to other documents.
/// </summary>
internal static partial class SourceUrls
{
	private const string PlaceholderScheme = "koalesce-url:";
	private const string PlaceholderName = "koalesce-url-";

	// The references in these sections use a component of another section.
	private static readonly Dictionary<string, string> ReferenceSections = new()
	{
		[OpenApiConstants.Parameters] = OpenApiConstants.Parameters,
		[OpenApiConstants.Headers] = OpenApiConstants.Headers,
		[OpenApiConstants.Examples] = OpenApiConstants.Examples,
		[OpenApiConstants.Links] = OpenApiConstants.Links,
		[OpenApiConstants.Responses] = OpenApiConstants.Responses,
		[OpenApiConstants.RequestBody] = OpenApiConstants.RequestBodies,
		[OpenApiConstants.RequestBodies] = OpenApiConstants.RequestBodies
	};

	// The library keeps the address of these references.
	private static readonly string[] OtherSections =
	[
		OpenApiConstants.Paths, OpenApiConstants.PathItems, OpenApiConstants.Webhooks, OpenApiConstants.Callbacks,
		OpenApiConstants.SecuritySchemes, OpenApiConstants.MediaTypes, OpenApiConstants.Content
	];

	private static readonly string[] Fields =
	[
		OpenApiConstants.AuthorizationUrl, OpenApiConstants.TokenUrl, OpenApiConstants.RefreshUrl,
		OpenApiConstants.OpenIdConnectUrl, OpenApiConstants.DeviceAuthorizationUrl, OpenApiConstants.TermsOfService
	];

	private static readonly JsonSerializerOptions KeepCharacters = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

	private static readonly string[] SectionsWithUrl = [OpenApiConstants.Contact, OpenApiConstants.License, OpenApiConstants.ExternalDocs];

	/// <summary>
	/// Replaces the URLs with placeholders that any URI parser accepts.
	/// </summary>
	public static void Hide(JsonObject specification, bool isOpenApi2) => SpecificationWalker.Visit(specification, (obj, section) =>
	{
		HideReference(obj, section, isOpenApi2);

		foreach (string field in Fields)
			HideField(obj, field);

		if (SectionsWithUrl.Contains(section))
			HideField(obj, OpenApiConstants.Url);

		if (section == OpenApiConstants.Xml)
			HideField(obj, OpenApiConstants.Namespace);
	});

	/// <summary>
	/// Indicates whether a local address replaces a reference to another document.
	/// </summary>
	public static bool IsPlaceholder(string address) => address.Contains(PlaceholderName);

	/// <summary>
	/// Writes the original URLs in a JSON or YAML document.
	/// </summary>
	public static string Restore(string document) => PlaceholderRegex().Replace(document, match =>
	{
		string url = Encoding.UTF8.GetString(Convert.FromHexString(match.Groups["url"].Value));
		return JsonValue.Create(url).ToJsonString(KeepCharacters);
	});

	/// <summary>
	/// Writes a reference to another document as a local one.
	/// </summary>
	private static void HideReference(JsonObject obj, string? section, bool isOpenApi2)
	{
		string address = obj.GetText(OpenApiConstants.DollarRef) ?? "";
		bool isExternal = address.Length > 0 && !address.StartsWith('#');
		if (!isExternal || OtherSections.Contains(section))
			return;

		string placeholder = PlaceholderName + Encode(address);
		string newSection = ReferenceSections.GetValueOrDefault(section ?? "", OpenApiConstants.Schemas);
		string openApi2Section = newSection == OpenApiConstants.Schemas ? OpenApiConstants.Definitions : newSection;
		obj[OpenApiConstants.DollarRef] = isOpenApi2 ? $"#/{openApi2Section}/{placeholder}" : OlderVersionOutput.GetPrefix(newSection) + placeholder;
	}

	private static string Encode(string url) => Convert.ToHexString(Encoding.UTF8.GetBytes(url));

	private static void HideField(JsonObject obj, string field)
	{
		if (obj.GetText(field) is { } url && !IsKeptByUri(url))
			obj[field] = PlaceholderScheme + Encode(url);
	}

	private static bool IsKeptByUri(string url)
	{
		bool isValid = Uri.TryCreate(url, UriKind.RelativeOrAbsolute, out var uri);
		if (!isValid || url.Length == 0 || uri!.ToString() != url)
			return false;

		return !uri.IsAbsoluteUri || uri.AbsoluteUri == url;
	}

	/// <summary>
	/// Matches a placeholder with its quotes, and the local address before it.
	/// </summary>
	[GeneratedRegex("""(?<quote>["']?)[^"'\s]*koalesce-url[:-](?<url>[0-9A-Fa-f]*)\k<quote>""")]
	private static partial Regex PlaceholderRegex();
}
