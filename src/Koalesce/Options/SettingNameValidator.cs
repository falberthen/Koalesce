namespace Koalesce.Options;

/// <summary>
/// Finds names in the configuration that are not Koalesce settings.
/// </summary>
internal class SettingNameValidator(IConfigurationSection configuration) : IValidateOptions<KoalesceOptions>
{
	private static readonly Dictionary<string, string> _replacedSettings = new(StringComparer.OrdinalIgnoreCase)
	{
		["SkipIdenticalPaths"] = $"Use '{nameof(KoalesceOptions.PathConflictStrategy)}' with the value KeepFirst or Fail.",
		["FailOnServiceLoadError"] = $"Use '{nameof(KoalesceOptions.FailOnSourceLoadError)}'.",
		["MinExpirationSeconds"] = "It was removed. The other cache settings accept any value greater than zero."
	};

	/// <summary>
	/// Validates the names of the main settings and of the ones inside them.
	/// </summary>
	public ValidateOptionsResult Validate(string? name, KoalesceOptions options)
	{
		var info = configuration.GetSection(nameof(KoalesceOptions.Info));
		var cache = configuration.GetSection(nameof(KoalesceOptions.Cache));
		var sources = configuration.GetSection(nameof(KoalesceOptions.Sources)).GetChildren();

		List<string> errors =
		[
			.. FindUnknownSettings(configuration, typeof(KoalesceOptions)),
			.. FindUnknownSettings(info, typeof(OpenApiInfo)),
			.. FindUnknownSettings(info.GetSection(nameof(OpenApiInfo.Contact)), typeof(OpenApiContact)),
			.. FindUnknownSettings(info.GetSection(nameof(OpenApiInfo.License)), typeof(OpenApiLicense)),
			.. FindUnknownSettings(cache, typeof(CacheOptions)),
			.. sources.SelectMany(source => FindUnknownSettings(source, typeof(ApiSource)))
		];

		return errors.Count > 0 ? ValidateOptionsResult.Fail(errors) : ValidateOptionsResult.Success;
	}

	/// <summary>
	/// Describes the settings of a section that are not properties of its type.
	/// </summary>
	private static IEnumerable<string> FindUnknownSettings(IConfigurationSection section, Type type)
	{
		var knownNames = type.GetProperties().Select(property => property.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

		return section.GetChildren()
			.Where(setting => !knownNames.Contains(setting.Key))
			.Select(Describe);
	}

	private static string Describe(IConfigurationSection setting)
	{
		string replacement = _replacedSettings.GetValueOrDefault(setting.Key, "Check its spelling.");
		return $"Unknown setting '{setting.Path}'. {replacement}";
	}
}
