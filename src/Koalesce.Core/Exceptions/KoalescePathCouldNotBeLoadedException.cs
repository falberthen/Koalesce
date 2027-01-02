namespace Koalesce.Core.Exceptions;


/// <summary>
/// Exception thrown when no source could be loaded, or when one failed and FailOnSourceLoadError is enabled.
/// </summary>
public class KoalescePathCouldNotBeLoadedException : Exception
{
	/// <summary>
	/// The URL of the API source that caused the failure.
	/// </summary>
	public string? SourceUrl { get; }

	/// <summary>
	/// Initializes the exception with the default message.
	/// </summary>
	public KoalescePathCouldNotBeLoadedException()
		: base("One or more API sources could not be loaded.")
	{
	}

	/// <summary>
	/// Initializes the exception with a message.
	/// </summary>
	public KoalescePathCouldNotBeLoadedException(string message)
		: base(message)
	{
	}

	/// <summary>
	/// Initializes the exception with a message and the underlying error.
	/// </summary>
	public KoalescePathCouldNotBeLoadedException(string message, Exception innerException)
		: base(message, innerException)
	{
	}

	/// <summary>
	/// Initializes a new instance with the failing URL and the underlying error.
	/// </summary>
	public KoalescePathCouldNotBeLoadedException(string sourceUrl, string message, Exception? innerException = null)
		: base($"Failed to load API definition from '{sourceUrl}'. {message}", innerException)
	{
		SourceUrl = sourceUrl;
	}
}