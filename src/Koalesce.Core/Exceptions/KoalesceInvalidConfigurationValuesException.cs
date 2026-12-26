namespace Koalesce.Core.Exceptions;

/// <summary>
/// Exception thrown Koalesce configuration is invalid
/// </summary>
public class KoalesceInvalidConfigurationValuesException : Exception
{
	/// <summary>
	/// Initializes the exception with the validation message.
	/// </summary>
	public KoalesceInvalidConfigurationValuesException(string message) : base(message) { }
}