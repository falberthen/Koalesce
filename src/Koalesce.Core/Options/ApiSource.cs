namespace Koalesce.Core.Options;

/// <summary>
/// Represents a single API source to be merged.
/// Either Url or FilePath must be specified, but not both.
/// </summary>
public record class ApiSource
{
	private string? _url;
	private string? _filePath;
	private string? _virtualPrefix;
	private string? _prefixTagsWith;

	/// <summary>
	/// The HTTP/HTTPS URL of the source API definition.
	/// Mutually exclusive with FilePath.
	/// </summary>
	public string? Url { get => _url; set => _url = NullIfBlank(value); }

	/// <summary>
	/// The local file path to the source API definition (JSON or YAML).
	/// Mutually exclusive with Url.
	/// </summary>
	public string? FilePath { get => _filePath; set => _filePath = NullIfBlank(value); }

	/// <summary>
	/// Optional virtual prefix to apply to routes and avoid collisions.
	/// </summary>
	public string? VirtualPrefix { get => _virtualPrefix; set => _virtualPrefix = NullIfBlank(value); }

	/// <summary>
	/// Optional list of paths to exclude from the merged document.
	/// Supports exact matches (e.g., "/api/internal") and wildcard patterns (e.g., "/api/admin/*").
	/// </summary>
	public List<string>? ExcludePaths { get; set; }

	/// <summary>
	/// Optional prefix to prepend to all tags from this source.
	/// Example: "Payments" will transform tag "Users" into "Payments - Users".
	/// </summary>
	public string? PrefixTagsWith { get => _prefixTagsWith; set => _prefixTagsWith = NullIfBlank(value); }

	/// <summary>
	/// Treats blank values as not set, because .NET 8 binds a JSON null as an empty string.
	/// </summary>
	private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
