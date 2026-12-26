namespace Koalesce.Core.Exceptions;

/// <summary>
/// Exception thrown when Koalesce configuration section is missing
/// </summary>
public class KoalesceConfigurationNotFoundException : Exception
{
	/// <summary>
	/// Initializes the exception with the default message.
	/// </summary>
	public KoalesceConfigurationNotFoundException() 
		: base("Koalesce configuration section was not found. Please check the documentation.") {}
}