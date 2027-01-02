namespace Koalesce.Core.Tests;

[Collection("Koalesce Core Middleware Cache Unit Tests")]
public class MiddlewareCacheUnitTests : KoalesceUnitTestBase
{
	private readonly FakeClock _clock = new();

	[Fact]
	public async Task Koalesce_WhenCacheIsDisabled_ShouldMergeOnEveryRequest()
	{
		// Arrange
		var mergeService = new DummyMergeService();
		var middleware = CreateMiddleware(mergeService, disableCache: true);

		// Act
		await RequestDocumentAsync(middleware);
		await RequestDocumentAsync(middleware);

		// Assert
		Assert.Equal(2, mergeService.CallCount);
	}

	[Fact]
	public async Task Koalesce_WhenDocumentIsNotUsed_ShouldMergeAgainAfterTheSlidingExpiration()
	{
		// Arrange
		var mergeService = new DummyMergeService();
		var middleware = CreateMiddleware(mergeService, absolute: 100, sliding: 10);
		await RequestDocumentAsync(middleware);

		// Act & Assert
		_clock.Advance(seconds: 9);
		await RequestDocumentAsync(middleware);
		Assert.Equal(1, mergeService.CallCount);

		_clock.Advance(seconds: 11);
		await RequestDocumentAsync(middleware);
		Assert.Equal(2, mergeService.CallCount);
	}

	[Fact]
	public async Task Koalesce_WhenDocumentIsAlwaysInUse_ShouldMergeAgainAfterTheAbsoluteExpiration()
	{
		// Arrange
		var mergeService = new DummyMergeService();
		var middleware = CreateMiddleware(mergeService, absolute: 25, sliding: 10);
		await RequestDocumentAsync(middleware);

		// Act & Assert: Each request restarts the sliding expiration.
		for (int request = 0; request < 3; request++)
		{
			_clock.Advance(seconds: 8);
			await RequestDocumentAsync(middleware);
		}

		Assert.Equal(1, mergeService.CallCount);

		_clock.Advance(seconds: 2);
		await RequestDocumentAsync(middleware);
		Assert.Equal(2, mergeService.CallCount);
	}

	[Theory]
	[InlineData(300, 60, 60)]
	[InlineData(10, 60, 10)]
	public async Task Koalesce_WhenSourceFails_ShouldUseTheSourceLoadErrorExpiration(
		int absolute, int sourceLoadError, int expectedSeconds)
	{
		// Arrange
		var failedSource = new SourceLoadResult(new ApiSource(), IsLoaded: false);
		var mergeService = new DummyMergeService(failedSource);
		var middleware = CreateMiddleware(mergeService, absolute, sliding: 5, sourceLoadError);
		await RequestDocumentAsync(middleware);

		// Act & Assert
		_clock.Advance(expectedSeconds - 1);
		await RequestDocumentAsync(middleware);
		Assert.Equal(1, mergeService.CallCount);

		_clock.Advance(seconds: 2);
		await RequestDocumentAsync(middleware);
		Assert.Equal(2, mergeService.CallCount);
	}

	[Fact]
	public void Koalesce_WhenMergedEndpointIsMissing_ShouldFailToStart()
	{
		// Arrange, Act & Assert
		var exception = Assert.Throws<KoalesceInvalidConfigurationValuesException>(() =>
			CreateMiddleware(new DummyMergeService(), mergedEndpoint: null));

		Assert.Contains("MergedEndpoint", exception.Message);
	}

	private KoalesceMiddleware CreateMiddleware(
		DummyMergeService mergeService,
		int absolute = 600,
		int sliding = 300,
		int sourceLoadError = 30,
		bool disableCache = false,
		string? mergedEndpoint = _mergedEndpoint)
	{
		var configuration = ConfigurationHelper.BuildConfigurationFromObject(new
		{
			Koalesce = new
			{
				MergedEndpoint = mergedEndpoint,
				Sources = new[] { new { Url = _api1Url } },
				Cache = new
				{
					AbsoluteExpirationSeconds = absolute,
					SlidingExpirationSeconds = sliding,
					SourceLoadErrorExpirationSeconds = sourceLoadError,
					DisableCache = disableCache
				}
			}
		});

		Services.AddLogging();
		Services.AddMemoryCache(options => options.Clock = _clock);
		Services.AddSingleton<IKoalesceMergeService>(mergeService);
		Services.AddKoalesce(configuration);

		RequestDelegate next = _ => Task.CompletedTask;
		return ActivatorUtilities.CreateInstance<KoalesceMiddleware>(Services.BuildServiceProvider(), next);
	}

	private static Task RequestDocumentAsync(KoalesceMiddleware middleware)
	{
		var context = new DefaultHttpContext();
		context.Request.Path = _mergedEndpoint;
		return middleware.InvokeAsync(context);
	}

	/// <summary>
	/// A clock that only moves when the test asks.
	/// </summary>
	private class FakeClock : ISystemClock
	{
		public DateTimeOffset UtcNow { get; private set; } = DateTimeOffset.UtcNow;

		public void Advance(int seconds) => UtcNow = UtcNow.AddSeconds(seconds);
	}

	/// <summary>
	/// Dummy implementation of IKoalesceMergeService for testing
	/// </summary>
	private class DummyMergeService(params SourceLoadResult[] sourceResults) : IKoalesceMergeService
	{
		public int CallCount { get; private set; }

		public Task<MergeResult> MergeSpecificationsAsync(string? outputPath = null)
		{
			CallCount++;
			return Task.FromResult(new MergeResult(
				"{\"openapi\":\"3.0.1\",\"info\":{\"title\":\"Merged API\",\"version\":\"1.0\"}}",
				sourceResults)
			);
		}
	}
}