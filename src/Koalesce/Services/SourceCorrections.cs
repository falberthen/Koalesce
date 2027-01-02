namespace Koalesce.Services;

/// <summary>
/// Corrects the parts of a source that the library rejects or changes, and logs the errors of the source.
/// </summary>
internal sealed class SourceCorrections(ILogger logger)
{
	/// <summary>
	/// Corrects a source before the library reads it.
	/// </summary>
	public void ApplyBeforeReading(JsonObject specification, string location, Uri address, string version)
	{
		var sourceVersion = version.ToSpecVersion();
		bool isOpenApi2 = sourceVersion == OpenApiSpecVersion.OpenApi2_0;

		SourceUrls.Hide(specification, isOpenApi2);
		SchemaPreservation.Preserve(specification, sourceVersion);
		BooleanSchemas.Replace(specification);

		Report(InvalidValues.Remove(specification), location, "Removed invalid values in schemas, references or callbacks");
		Report(InvalidValues.CompletePaths(specification), location, "Added the slash at the start of paths");

		if (!isOpenApi2)
			MisplacedReferences.Correct(specification);
		NestedReferences.Replace(specification);
		NestedReferences.ReplacePaths(specification);

		Report(MissingSecurity.Define(specification, isOpenApi2), location, "Described security schemes that are not defined correctly");

		if (isOpenApi2)
		{
			MoveReferencedParts(specification);
			OpenApi2Input.Prepare(specification, address);
		}

		if (sourceVersion < OpenApiSpecVersion.OpenApi3_1)
			SourceWebhooks.MoveToPaths(specification);
	}

	/// <summary>
	/// Restores the parts that were kept in extensions, and corrects the components of a source normalized to OpenAPI 3.2.
	/// </summary>
	public void ApplyAfterReading(JsonObject specification, string location, bool isOpenApi2, OpenApiSpecVersion outputVersion)
	{
		SourceWebhooks.Restore(specification);
		SchemaPreservation.RestoreItemLists(specification);
		if (isOpenApi2)
			OpenApi2Input.Restore(specification);

		Report(MissingComponents.Define(specification), location, "Described components that are not defined, or removed the parameters");

		bool restrictsNames = outputVersion >= OpenApiSpecVersion.OpenApi3_0;
		if (restrictsNames)
			Report(ComponentNames.Clean(specification), location, "Renamed components with characters that are not valid in OpenAPI 3.x");
	}

	private void Report(List<string> names, string location, string correction)
	{
		const int maxNames = 5;

		if (names.Count > 0)
			logger.LogWarning("Source with errors at {Location}. {Correction} ({Count} in total, such as {Names}).",
				location, correction, names.Count, string.Join(", ", names.Distinct().Take(maxNames)));
	}

	/// <summary>
	/// Names the referenced parts of definitions, because the library reads only the last name of their address in OpenAPI 2.0.
	/// </summary>
	private static void MoveReferencedParts(JsonObject specification)
	{
		if (specification[OpenApiConstants.Definitions] is JsonObject definitions)
			ReferencedParts.Move(specification, definitions, $"#/{OpenApiConstants.Definitions}/");
	}
}
