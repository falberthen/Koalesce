namespace Koalesce.Services;

/// <summary>
/// Merges and serializes the configured OpenAPI sources.
/// </summary>
internal class OpenApiMergeService(
	ILogger<OpenApiMergeService> logger,
	OpenApiDocumentMerger merger,
	OpenApiDocumentSerializer serializer) : IKoalesceMergeService
{
	/// <inheritdoc/>
	public async Task<MergeResult> MergeSpecificationsAsync(string? outputPath = null)
	{
		var (document, sourceResults, report) = await merger.MergeIntoSingleSpecificationAsync();

		logger.LogInformation("Koalescing complete. Loaded {LoadedCount}/{TotalCount} sources.",
			sourceResults.Count(r => r.IsLoaded), sourceResults.Count);

		return new MergeResult(await serializer.SerializeAsync(document, outputPath), sourceResults, report);
	}
}
