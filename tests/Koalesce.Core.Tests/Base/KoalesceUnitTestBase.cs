namespace Koalesce.Core.Tests.Base;

/// <summary>
/// Base class for Koalesce unit tests.
/// </summary>
public abstract class KoalesceUnitTestBase
{
	protected readonly IServiceCollection Services = new ServiceCollection();
}
