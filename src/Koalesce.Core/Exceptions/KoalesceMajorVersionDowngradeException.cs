namespace Koalesce.Core.Exceptions;

/// <summary>
/// Exception thrown when a source has a newer major version than the merged document, and AllowMajorVersionDowngrade is disabled.
/// </summary>
public class KoalesceMajorVersionDowngradeException : Exception
{
	/// <summary>
	/// Initializes the exception with the output version and the description of each source.
	/// </summary>
	public KoalesceMajorVersionDowngradeException(string outputVersion, IEnumerable<string> sources)
		: base($"OpenApiVersion is '{outputVersion}', but these sources use a newer major version:{Environment.NewLine}" +
			   $"{string.Join(Environment.NewLine, sources.Select(source => $"- {source}"))}{Environment.NewLine}" +
			   "Use a newer 'OpenApiVersion', or set 'AllowMajorVersionDowngrade' to true to accept the losses listed in the report.")
	{
	}
}
