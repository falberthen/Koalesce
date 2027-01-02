namespace Koalesce.Core.Options;

/// <summary>
/// What to do when two sources define the same path and method.
/// </summary>
public enum PathConflictStrategy
{
	/// <summary>
	/// Keeps the operation of the first source and skips the others.
	/// </summary>
	KeepFirst,

	/// <summary>
	/// Fails the merge.
	/// </summary>
	Fail
}
