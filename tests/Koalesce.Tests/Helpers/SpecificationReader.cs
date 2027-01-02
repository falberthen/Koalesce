namespace Koalesce.Tests.Helpers;

/// <summary>
/// Reads JSON and YAML specifications without the library that Koalesce uses.
/// </summary>
internal static class SpecificationReader
{
	public static JsonObject Read(string path)
	{
		bool isSwagger = path.Contains(".openapi-2.0.");
		if (isSwagger)
			return OpenApi2Converter.Convert(File.ReadAllText(path));

		bool isJson = Path.GetExtension(path) == ".json";
		if (isJson)
			return JsonNode.Parse(File.ReadAllText(path))!.AsObject();

		var yaml = new YamlStream();
		using var reader = new StreamReader(path);
		yaml.Load(reader);
		return ToJson(yaml.Documents[0].RootNode)!.AsObject();
	}

	private static JsonNode? ToJson(YamlNode node) => node switch
	{
		YamlMappingNode map => ToObject(map),
		YamlSequenceNode list => new JsonArray([.. list.Children.Select(ToJson)]),
		YamlScalarNode { Style: ScalarStyle.Plain } scalar => ToValue(scalar.Value!),
		_ => ((YamlScalarNode)node).Value
	};

	private static JsonObject ToObject(YamlMappingNode map)
	{
		var result = new JsonObject();
		foreach (var (key, value) in map.Children)
			result.Add(((YamlScalarNode)key).Value!, ToJson(value));

		return result;
	}

	private static JsonNode? ToValue(string value) => value switch
	{
		"" or "~" or "null" => null,
		"true" => true,
		"false" => false,
		_ when decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal number) => number,
		_ => value
	};
}
