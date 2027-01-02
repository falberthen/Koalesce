namespace Koalesce.Services;

/// <summary>
/// Describes the components that a source references and does not define.
/// </summary>
internal static class MissingComponents
{
	private const string Description = "The source does not define this component.";

	// A parameter needs a name and a location, which are unknown.
	private static readonly string[] DescribedKinds =
	[
		OpenApiConstants.Schemas, OpenApiConstants.Responses, OpenApiConstants.RequestBodies,
		OpenApiConstants.Headers, OpenApiConstants.Examples, OpenApiConstants.Links
	];

	/// <summary>
	/// Adds the missing components and removes the references to missing parameters. Without this, a reference could find the component of another source.
	/// </summary>
	/// <returns>The addresses of the missing components.</returns>
	public static List<string> Define(JsonObject specification)
	{
		var missing = new HashSet<string>();

		SpecificationWalker.Visit(specification, (obj, _) =>
		{
			if (obj[OpenApiConstants.Parameters] is JsonArray parameters)
				RemoveMissingParameters(parameters, specification, missing);

			if (obj.GetText(OpenApiConstants.DollarRef) is { } address && IsMissing(address, DescribedKinds, specification))
				missing.Add(address);
		});

		foreach (string address in missing.Where(address => !IsParameter(address)))
			AddComponent(specification, address);

		return [.. missing];
	}

	private static void RemoveMissingParameters(JsonArray parameters, JsonObject specification, HashSet<string> missing)
	{
		foreach (var parameter in parameters.OfType<JsonObject>().ToList())
		{
			if (parameter.GetText(OpenApiConstants.DollarRef) is { } address && IsMissing(address, [OpenApiConstants.Parameters], specification))
			{
				parameters.Remove(parameter);
				missing.Add(address);
			}
		}
	}

	private static bool IsParameter(string address) => address.StartsWith(OlderVersionOutput.GetPrefix(OpenApiConstants.Parameters));

	/// <summary>
	/// Indicates whether an address is of a whole component that does not exist.
	/// </summary>
	private static bool IsMissing(string address, string[] kinds, JsonObject specification)
	{
		string[] segments = address.Split('/');
		bool isComponent = segments.Length == 4 && segments[0] == "#" && segments[1] == OpenApiConstants.Components && kinds.Contains(segments[2]);
		return isComponent && !SourceUrls.IsPlaceholder(address) && NestedReferences.FindNode(specification, address) is null;
	}

	private static void AddComponent(JsonObject specification, string address)
	{
		string[] segments = address.Split('/');
		string kind = segments[2];

		var component = new JsonObject { [OpenApiConstants.Description] = Description };
		if (kind == OpenApiConstants.RequestBodies)
			component[OpenApiConstants.Content] = new JsonObject { [MediaTypeNames.Application.Json] = new JsonObject() };
		else if (kind == OpenApiConstants.Headers)
			component[OpenApiConstants.Schema] = new JsonObject();

		var section = specification.GetOrAddObject(OpenApiConstants.Components).GetOrAddObject(kind);
		section[segments[3].FromPointerSegment()] = component;
	}
}
