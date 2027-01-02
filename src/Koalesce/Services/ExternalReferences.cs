namespace Koalesce.Services;

/// <summary>
/// Copies to a specification the parts of other files that it references.
/// </summary>
internal sealed partial class ExternalReferences
{
	// Files can reference each other without an end.
	private const int MaxRounds = 100;
	private const int MaxCopies = 50_000;
	private const int MaxParallelReads = 8;

	// The fields that are not here, or in the copied ones, contain schemas.
	private static readonly HashSet<string> ComponentKinds =
	[
		OpenApiConstants.Parameters, OpenApiConstants.Responses, OpenApiConstants.Headers, OpenApiConstants.Examples,
		OpenApiConstants.RequestBodies, OpenApiConstants.Links, OpenApiConstants.Callbacks,
		OpenApiConstants.SecuritySchemes, OpenApiConstants.MediaTypes
	];

	// These fields cannot point to a component in every version.
	private static readonly HashSet<string> CopiedFields =
	[
		OpenApiConstants.Paths, OpenApiConstants.Webhooks, OpenApiConstants.PathItems,
		OpenApiConstants.Get, OpenApiConstants.Put, OpenApiConstants.Post, OpenApiConstants.Delete, OpenApiConstants.Options,
		OpenApiConstants.Head, OpenApiConstants.Patch, OpenApiConstants.Trace, OpenApiConstants.AdditionalOperations,
		OpenApiConstants.Components, OpenApiConstants.Info, OpenApiConstants.Tags, OpenApiConstants.Servers, OpenApiConstants.Summary, OpenApiConstants.Description
	];

	private readonly JsonObject _specification;
	private readonly Uri _address;
	private readonly Func<Uri, Task<JsonNode>> _readFile;
	private readonly bool _isSwagger;

	private readonly ConcurrentDictionary<string, JsonNode?> _files = new();
	private readonly Dictionary<(string Kind, string Address), string> _componentNames = [];
	private readonly Dictionary<string, string> _originalReferences = [];
	private readonly HashSet<string> _unresolved = [];
	private int _copies;

	private ExternalReferences(JsonObject specification, Uri address, Func<Uri, Task<JsonNode>> readFile)
	{
		_specification = specification;
		_address = address;
		_readFile = readFile;
		_isSwagger = specification.ContainsKey(OpenApiConstants.Swagger);
	}

	/// <summary>
	/// Indicates whether a JSON or YAML text may have references to other files.
	/// </summary>
	public static bool MayExist(string content) => ExternalReferenceRegex().IsMatch(content);

	/// <summary>
	/// Copies the referenced parts that are in the address or folder of the specification.
	/// </summary>
	/// <param name="specification">The specification to change.</param>
	/// <param name="address">The URL or file address of the specification.</param>
	/// <param name="readFile">Reads another file.</param>
	/// <returns>The references that could not be resolved.</returns>
	public static async Task<List<string>> ResolveAsync(JsonObject specification, Uri address, Func<Uri, Task<JsonNode>> readFile)
	{
		var references = new ExternalReferences(specification, address, readFile);
		references.CompleteAddresses(specification, address);

		for (int round = 0; round < MaxRounds; round++)
		{
			bool hasPending = await references.ResolvePendingAsync();
			if (!hasPending)
				break;
		}

		return references.RestoreUnresolved();
	}

	/// <summary>
	/// Resolves the references that are in the specification now. The copied parts can have others.
	/// </summary>
	/// <returns>True when there was at least one reference.</returns>
	private async Task<bool> ResolvePendingAsync()
	{
		var pending = FindReferences(_specification)
			.Where(reference => !reference.IsLocal && !_unresolved.Contains(reference.Address))
			.ToList();

		// The names in the components must be known before adding others.
		bool hasPendingSections = pending.Any(IsSection);
		if (hasPendingSections)
			pending.RemoveAll(reference => !IsSection(reference));

		await ReadFilesAsync(pending);

		// The components that are in the specification keep their names.
		foreach (var reference in pending.OrderByDescending(IsComponent))
		{
			if (!Resolve(reference))
				_unresolved.Add(reference.Address);
		}

		return pending.Count > 0;
	}

	private async Task ReadFilesAsync(List<Reference> references)
	{
		var files = references
			.Select(reference => new Uri(reference.File))
			.Distinct()
			.Where(file => !_files.ContainsKey(file.AbsoluteUri));

		var options = new ParallelOptions { MaxDegreeOfParallelism = MaxParallelReads };
		await Parallel.ForEachAsync(files, options, async (file, _) => _files[file.AbsoluteUri] = await ReadFileAsync(file));
	}

	/// <summary>
	/// Reads a file, or returns null when it cannot be read or is in another address or folder.
	/// </summary>
	private async Task<JsonNode?> ReadFileAsync(Uri file)
	{
		try
		{
			return IsAllowed(file) ? await _readFile(file) : null;
		}
		catch (Exception)
		{
			return null;
		}
	}

	/// <summary>
	/// Indicates whether a file is in the address or folder of the specification.
	/// </summary>
	private bool IsAllowed(Uri file)
	{
		if (!_address.IsFile)
			return Uri.Compare(file, _address, UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0;

		if (!file.IsFile)
			return false;

		// An escaped address can still have "..".
		string folder = Path.GetDirectoryName(_address.LocalPath)!;
		string relativePath = Path.GetRelativePath(folder, file.LocalPath);
		bool isOutside = relativePath.StartsWith("..") || Path.IsPathRooted(relativePath);
		return !isOutside;
	}

	/// <summary>
	/// Replaces a reference with a copy, or points it to a component that has the copy.
	/// </summary>
	/// <returns>False when the referenced part does not exist.</returns>
	private bool Resolve(Reference reference)
	{
		var node = FindTarget(reference);

		// Without a pointer, the text can be any page that the server returns.
		bool isText = node?.GetValueKind() == JsonValueKind.String && reference.Pointer.Length > 0;
		if (isText && MustCopy(reference))
		{
			reference.Owner.ReplaceWith(node!.DeepClone());
			return true;
		}

		if (node is not JsonObject target)
			return false;

		if (MustCopy(reference))
			return ReplaceWithCopy(reference, target);

		return PointToComponent(reference, target);
	}

	/// <summary>
	/// Points a reference to the component that has a copy of its target.
	/// </summary>
	private bool PointToComponent(Reference reference, JsonObject target)
	{
		string? ownName = IsComponent(reference) ? reference.Owner.GetPropertyName() : null;

		bool isFirst = ownName is not null && _componentNames.TryAdd((reference.Kind, reference.Address), ownName);
		if (isFirst)
			return ReplaceWithCopy(reference, target);

		string? name = GetComponentName(reference, target);
		bool isRecursive = name == ownName;
		if (name is null || isRecursive)
			return false;

		reference.Owner[reference.Key] = GetComponentAddress(reference.Kind, name);
		return true;
	}

	/// <summary>
	/// Returns the name of the component with the referenced part, and creates it the first time.
	/// </summary>
	private string? GetComponentName(Reference reference, JsonObject target)
	{
		var key = (reference.Kind, reference.Address);
		if (_componentNames.TryGetValue(key, out string? existingName))
			return existingName;

		if (Copy(reference, target) is not { } copy)
			return null;

		var section = GetSection(reference.Kind);
		string name = CreateName(reference.Address).ToUniqueName(section.ContainsKey);
		section[name] = copy;
		return _componentNames[key] = name;
	}

	private bool ReplaceWithCopy(Reference reference, JsonObject target)
	{
		if (Copy(reference, target) is not { } copy)
			return false;

		NestedReferences.ReplaceWithCopy(reference.Owner, copy);
		return true;
	}

	private JsonObject? Copy(Reference reference, JsonObject target)
	{
		if (++_copies > MaxCopies)
			return null;

		var copy = target.DeepClone().AsObject();
		CompleteAddresses(copy, new Uri(reference.File));
		return copy;
	}

	private JsonNode? FindTarget(Reference reference)
	{
		var file = _files[new Uri(reference.File).AbsoluteUri];
		bool isWholeFile = reference.Pointer.Length == 0;
		bool isPointer = reference.Pointer.StartsWith('/');

		if (isWholeFile)
			return file;

		return file is not null && isPointer
			? NestedReferences.FindNode(file, $"#{reference.Pointer}")
			: null;
	}

	/// <summary>
	/// Writes the references of a node as absolute addresses. The ones to the specification itself stay local.
	/// </summary>
	private void CompleteAddresses(JsonNode node, Uri file)
	{
		foreach (var reference in FindReferences(node))
		{
			bool isInSpecification = reference.IsLocal && file == _address;
			if (isInSpecification)
				continue;

			if (!Uri.TryCreate(file, reference.File, out var target))
			{
				_unresolved.Add(reference.Address);
				continue;
			}

			string pointer = reference.Address[reference.File.Length..];
			string address = target == _address && pointer.Length > 0 ? pointer : target.AbsoluteUri + pointer;

			string original = reference.IsLocal ? _address.MakeRelativeUri(target) + pointer : reference.Address;
			_originalReferences.TryAdd(address, original);
			reference.Owner[reference.Key] = address;
		}
	}

	/// <summary>
	/// Writes the unresolved references as they were.
	/// </summary>
	private List<string> RestoreUnresolved()
	{
		var unresolved = FindReferences(_specification).Where(reference => !reference.IsLocal).ToList();

		foreach (var reference in unresolved)
			reference.Owner[reference.Key] = _originalReferences.GetValueOrDefault(reference.Address, reference.Address);

		return unresolved.ConvertAll(reference => (string)reference.Owner[reference.Key]!);
	}

	/// <summary>
	/// Returns the references of a node, including the schemas mapped by discriminators.
	/// </summary>
	private static List<Reference> FindReferences(JsonNode node)
	{
		var references = new List<Reference>();

		SpecificationWalker.Visit(node, (obj, field) =>
		{
			if (obj.GetText(OpenApiConstants.DollarRef) is { } address)
				references.Add(new Reference(obj, OpenApiConstants.DollarRef, field, address));

			if (obj[OpenApiConstants.Discriminator] is not JsonObject discriminator || discriminator[OpenApiConstants.Mapping] is not JsonObject mapping)
				return;

			foreach (string value in mapping.Select(item => item.Key))
			{
				if (mapping.GetText(value) is { } schema && IsAddress(schema))
					references.Add(new Reference(mapping, value, OpenApiConstants.Schemas, schema));
			}
		});

		AddOtherReferences(node, references);
		return references;
	}

	/// <summary>
	/// Adds the references that are in extensions, in examples or in the place of a group, such as all the headers.
	/// </summary>
	private static void AddOtherReferences(JsonNode node, List<Reference> references)
	{
		var knownOwners = references.Select(reference => reference.Owner).ToHashSet();
		AddFrom(node);

		void AddFrom(JsonNode? current)
		{
			if (current is JsonObject obj)
			{
				bool isNew = !knownOwners.Contains(obj);
				if (isNew && obj.GetText(OpenApiConstants.DollarRef) is { } address)
					references.Add(new Reference(obj, OpenApiConstants.DollarRef, Field: null, address));

				foreach (var (_, value) in obj)
					AddFrom(value);
			}
			else if (current is JsonArray items)
			{
				foreach (var item in items)
					AddFrom(item);
			}
		}
	}

	/// <summary>
	/// Indicates whether the value of a mapping is an address, and not the name of a schema.
	/// </summary>
	private static bool IsAddress(string value) =>
		value.Contains('#') || value.Contains('/') || value.GetFormatFromLocation() is not null;

	/// <summary>
	/// Indicates whether a reference is replaced with a copy, and not with the address of a component.
	/// </summary>
	private static bool MustCopy(Reference reference)
	{
		// The path items of a callback are in an expression, such as "{$request.body#/url}".
		bool isInExpression = reference.Field?.IndexOfAny(['{', '/', '.']) >= 0;
		return isInExpression || reference.Field is null || CopiedFields.Contains(reference.Field);
	}

	/// <summary>
	/// Indicates whether a reference is the whole content of a component.
	/// </summary>
	private bool IsComponent(Reference reference) => reference.Owner.Parent is { } parent && parent == FindSection(reference.Kind);

	/// <summary>
	/// Indicates whether a reference is in the place of all components, or of all of a kind.
	/// </summary>
	private bool IsSection(Reference reference)
	{
		var components = FindComponents();
		return components is not null && (reference.Owner == components || reference.Owner.Parent == components);
	}

	private JsonObject? FindComponents() =>
		_isSwagger ? _specification : _specification[OpenApiConstants.Components] as JsonObject;

	private JsonObject GetSection(string kind)
	{
		if (FindSection(kind) is { } section)
			return section;

		var components = FindComponents();
		if (components is null)
			_specification[OpenApiConstants.Components] = components = [];

		components[GetSectionName(kind)] = section = [];
		return section;
	}

	private JsonObject? FindSection(string kind) => FindComponents()?[GetSectionName(kind)] as JsonObject;

	private string GetSectionName(string kind) =>
		_isSwagger && kind == OpenApiConstants.Schemas ? OpenApiConstants.Definitions : kind;

	private string GetComponentAddress(string kind, string name) =>
		_isSwagger ? $"#/{GetSectionName(kind)}/{name}" : $"#/{OpenApiConstants.Components}/{kind}/{name}";

	/// <summary>
	/// Returns the last part of an address, such as "Pet" in "schemas.yaml#/Pet" or "schemas/Pet.yaml".
	/// </summary>
	private static string CreateName(string address)
	{
		string name = Uri.UnescapeDataString(address.Split('/', '#').Last(part => part.Length > 0));
		bool isFile = !address.Contains('#');
		if (isFile)
			name = Path.GetFileNameWithoutExtension(name);

		return InvalidNameRegex().Replace(name, "_");
	}

	/// <summary>
	/// Matches a reference that does not start with "#", in JSON and YAML.
	/// </summary>
	[GeneratedRegex("""\$ref["']?\s*:\s*["']?[^"'#\s]""")]
	private static partial Regex ExternalReferenceRegex();

	/// <summary>
	/// Matches the characters that the name of a component cannot have.
	/// </summary>
	[GeneratedRegex("[^a-zA-Z0-9._-]")]
	private static partial Regex InvalidNameRegex();

	/// <summary>
	/// A reference, the object that has it and the field that contains this object. The field is null where OpenAPI does not expect a reference.
	/// </summary>
	private sealed record Reference(JsonObject Owner, string Key, string? Field, string Address)
	{
		public bool IsLocal => Address.StartsWith('#');
		public string File => Address.Split('#')[0];
		public string Pointer => Address.Contains('#') ? Address[(File.Length + 1)..] : "";
		public string Kind => Field switch
		{
			OpenApiConstants.RequestBody => OpenApiConstants.RequestBodies,
			OpenApiConstants.Content => OpenApiConstants.MediaTypes,
			not null when ComponentKinds.Contains(Field) => Field,
			_ => OpenApiConstants.Schemas
		};
	}
}
