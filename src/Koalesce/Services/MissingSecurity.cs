namespace Koalesce.Services;

/// <summary>
/// Defines the security schemes that a specification uses and does not define.
/// </summary>
internal static class MissingSecurity
{
	private const string UndefinedName = "Undefined";

	private static readonly HashSet<string> Types =
		[OpenApiConstants.Basic, .. Enum.GetValues<SecuritySchemeType>().Select(type => type.GetDisplayName())];

	private static readonly string ApiKey = SecuritySchemeType.ApiKey.GetDisplayName();

	private static readonly string[] ApiKeyLocations =
		[ParameterLocation.Header.GetDisplayName(), ParameterLocation.Query.GetDisplayName(), ParameterLocation.Cookie.GetDisplayName()];

	/// <summary>
	/// Describes each undefined or invalid scheme, because the library would describe the operation as public or reject the source.
	/// </summary>
	/// <returns>The names that were not defined correctly.</returns>
	public static List<string> Define(JsonObject specification, bool isOpenApi2)
	{
		var owner = isOpenApi2 ? specification : specification.GetOrAddObject(OpenApiConstants.Components);
		var schemes = owner.GetOrAddObject(isOpenApi2 ? OpenApiConstants.SecurityDefinitions : OpenApiConstants.SecuritySchemes);
		var missingNames = schemes.Where(scheme => scheme.Value is JsonObject obj && !IsValid(obj)).Select(scheme => scheme.Key).ToHashSet();

		SpecificationWalker.Visit(specification, (obj, _) =>
		{
			var requirements = (obj[OpenApiConstants.Security] as JsonArray ?? []).OfType<JsonObject>().ToList();
			foreach (var requirement in requirements.Where(requirement => requirement.ContainsKey("")))
				requirement.RenameKeys(name => name.Length == 0 ? UndefinedName : name);

			missingNames.UnionWith(requirements.SelectMany(requirement => requirement).Select(scheme => scheme.Key).Where(name => !schemes.ContainsKey(name)));
		});

		foreach (string name in missingNames)
		{
			var scheme = schemes.GetOrAddObject(name);
			scheme[OpenApiConstants.Type] = ApiKey;
			scheme[OpenApiConstants.In] = ParameterLocation.Header.GetDisplayName();
			scheme[OpenApiConstants.Name] = scheme.GetText(OpenApiConstants.Name) ?? HeaderNames.Authorization;
			scheme.TryAdd(OpenApiConstants.Description, "The source does not define this scheme correctly.");
		}

		return [.. missingNames];
	}

	private static bool IsValid(JsonObject scheme)
	{
		bool isReference = scheme.ContainsKey(OpenApiConstants.DollarRef);
		string type = scheme.GetText(OpenApiConstants.Type) ?? "";
		bool hasValidKey = type != ApiKey
			|| (ApiKeyLocations.Contains(scheme.GetText(OpenApiConstants.In)) && scheme.GetText(OpenApiConstants.Name) is not null);
		return isReference || (Types.Contains(type) && hasValidKey);
	}
}
