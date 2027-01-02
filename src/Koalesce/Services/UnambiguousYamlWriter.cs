namespace Koalesce.Services;

/// <summary>
/// Writes YAML with quotes around every text that could be read as another type, such as "Null", "no" or "16_9".
/// </summary>
internal partial class UnambiguousYamlWriter(TextWriter textWriter) : OpenApiYamlWriter(textWriter)
{
	/// <summary>
	/// Writes a text value.
	/// </summary>
	public override void WriteValue(string value)
	{
		if (GetQuotedText(value) is not { } quotedValue)
		{
			base.WriteValue(value);
			return;
		}

		WriteValueSeparator();
		Writer.Write(quotedValue);
	}

	/// <summary>
	/// Writes the name of a field.
	/// </summary>
	public override void WritePropertyName(string name)
	{
		if (GetQuotedText(name) is not { } quotedName)
		{
			base.WritePropertyName(name);
			return;
		}

		VerifyCanWritePropertyName(name);
		var scope = CurrentScope()!;

		// The first field of the document, or of an item in a list, continues the current line.
		bool isFirstField = scope.ObjectCount == 0;
		bool continuesLine = isFirstField && (IsTopLevelScope() || scope.IsInArray);
		if (!continuesLine)
		{
			Writer.WriteLine();
			WriteIndentation();
		}

		Writer.Write($"{quotedName}:");
		scope.ObjectCount++;
	}

	/// <summary>
	/// Returns the text with quotes, or null when the library already writes it correctly.
	/// </summary>
	private static string? GetQuotedText(string text)
	{
		bool hasControlCharacter = text.Any(character => char.IsControl(character) && character is not ('\n' or '\r' or '\t'));

		// A JSON text is also valid in YAML.
		if (hasControlCharacter)
			return JsonSerializer.Serialize(text);

		return AmbiguousTextRegex().IsMatch(text) ? $"'{text}'" : null;
	}

	/// <summary>
	/// Matches the texts that mean null, a boolean, a number, a date or a special key in YAML 1.1 or 1.2.
	/// </summary>
	[GeneratedRegex(@"^(null|true|false|yes|no|on|off|y|n|[-+]?\.inf|\.nan|[-+]?\.?[0-9][0-9_.,:]*(e[-+]?[0-9]+)?|[-+]?0x[0-9a-f_]+|[-+]?0b[01_]+|0o[0-7]+|[0-9]{4}-[0-9]{1,2}-[0-9]{1,2}[-+ tz0-9:.]*|=|<<)$", RegexOptions.IgnoreCase)]
	private static partial Regex AmbiguousTextRegex();
}
