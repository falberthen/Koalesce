namespace Koalesce.Core.Tests.Base;

/// <summary>
/// Base class for Koalesce unit tests.
/// </summary>
public abstract class KoalesceUnitTestBase
{
	protected const string _mergedEndpoint = "/v1/mergedapidefinition.json";
	protected const string _api1Url = "https://api1.com/v1/apidefinition.json";
	protected const string _api2Url = "https://api2.com/v1/apidefinition.json";

	protected readonly IServiceCollection Services = new ServiceCollection();
}
