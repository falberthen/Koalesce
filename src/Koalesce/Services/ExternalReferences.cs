namespace Koalesce.Services;

/// <summary>
/// Copies to a specification the parts of other files that it references.
/// </summary>
internal sealed partial class ExternalReferences(JsonObject specification, Uri address, Func<Uri, Task<JsonNode>> readFile)
{
	// Files can reference each other without an end.
	private const int MaxCopies = 50_000;
	private const int MaxParallelReads = 8;

	private readonly bool _isOpenApi2 = specification.ContainsKey(OpenApiConstants.Swagger);
	private readonly ConcurrentDictionary<Uri, JsonNode?> _files = new();
	private readonly Dictionary<(string Kind, string Address), string> _names = [];
	private readonly List<string> _unresolved = [];
	private int _copies;

	/// <summary>
	/// Copies the referenced parts that are in the address or folder of the specification.
	/// </summary>
	/// <returns>The references that could not be resolved.</returns>
	public async Task<List<string>> ResolveAsync()
	{
		// The components of the specification keep their names.
		var pending = FindReferences(specification, address, field: null, isNameMap: false).OrderBy(GetComponentDepth).ToList();

		while (pending.Count > 0 && _copies < MaxCopies)
		{
			await ReadFilesAsync(pending);
			pending = [.. pending.SelectMany(Resolve)];
		}

		return _unresolved;
	}

	private async Task ReadFilesAsync(List<Reference> references)
	{
		var files = references.Select(reference => reference.File).OfType<Uri>()
			.Distinct()
			.Where(file => !_files.ContainsKey(file));
		var options = new ParallelOptions { MaxDegreeOfParallelism = MaxParallelReads };

		await Parallel.ForEachAsync(files, options, async (file, _) =>
		{
			try
			{
				_files[file] = IsAllowed(file) ? await readFile(file) : null;
			}
			catch (Exception)
			{
				_files[file] = null;
			}
		});
	}

	/// <summary>
	/// Indicates whether a file is in the address or folder of the specification.
	/// </summary>
	private bool IsAllowed(Uri file)
	{
		if (!address.IsFile)
			return Uri.Compare(file, address, UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0;

		if (!file.IsFile)
			return false;

		// An escaped address can still have "..".
		string relativePath = Path.GetRelativePath(Path.GetDirectoryName(address.LocalPath)!, file.LocalPath);
		return !relativePath.StartsWith("..") && !Path.IsPathRooted(relativePath);
	}

	/// <summary>
	/// Replaces a reference with a copy, or points it to a component that has the copy.
	/// </summary>
	/// <returns>The references that are in the copy.</returns>
	private List<Reference> Resolve(Reference reference)
	{
		bool isInSpecification = reference.File == address && reference.Pointer.Length > 1;
		if (isInSpecification)
		{
			reference.Owner[reference.Key] = reference.Pointer;
			return [];
		}

		var target = reference.File is null ? null : NestedReferences.FindNode(_files[reference.File], reference.Pointer);
		bool isText = target is JsonValue && reference.Pointer.Length > 1;
		if (isText && reference.Kind is null)
		{
			reference.Owner.ReplaceWith(target!.DeepClone());
			return [];
		}

		if (target is not JsonObject)
		{
			bool isLocal = reference.Address.StartsWith('#');
			string original = isLocal ? address.MakeRelativeUri(reference.File!) + reference.Pointer : reference.Address;
			reference.Owner[reference.Key] = original;
			_unresolved.Add(original);
			return [];
		}

		_copies++;
		var copy = target.DeepClone().AsObject();
		var copyReferences = FindReferences(copy, reference.File!, reference.Field, reference.IsNameMap);

		if (MustCopy(reference))
		{
			NestedReferences.MoveFields(copy, reference.Owner);
			return copyReferences.ConvertAll(inner => inner.Owner == copy ? inner with { Owner = reference.Owner } : inner);
		}

		var key = (reference.Kind!, reference.File + reference.Pointer);
		bool isNew = !_names.TryGetValue(key, out string? name);
		if (isNew)
		{
			var section = GetSection(reference.Kind!);
			_names[key] = name = CreateName(reference).ToUniqueName(section.ContainsKey);
			section[name] = copy;
		}

		string sectionAddress = _isOpenApi2 ? "#" : $"#/{OpenApiConstants.Components}";
		reference.Owner[reference.Key] = $"{sectionAddress}/{GetSectionName(reference.Kind!)}/{name}";
		return isNew ? copyReferences : [];
	}

	/// <summary>
	/// Indicates whether a reference is replaced with a copy. A component that is only a reference gives its name to the copy.
	/// </summary>
	private bool MustCopy(Reference reference)
	{
		if (reference.Kind is null)
			return true;

		var section = FindComponents()?[GetSectionName(reference.Kind)];
		bool isComponent = section is not null && reference.Owner.Parent == section;
		if (!isComponent)
			return false;

		string componentName = reference.Owner.GetPropertyName();
		bool isFirstCopy = _names.TryAdd((reference.Kind, reference.File + reference.Pointer), componentName);
		return isFirstCopy;
	}

	/// <summary>
	/// Returns the references of a node, including the schemas mapped by discriminators.
	/// </summary>
	private static List<Reference> FindReferences(JsonObject root, Uri file, string? field, bool isNameMap)
	{
		var references = new List<Reference>();
		Add(root, field, isNameMap);
		return references;

		void Add(JsonNode? node, string? field, bool isNameMap)
		{
			if (node is JsonArray items)
			{
				foreach (var item in items)
					Add(item, field, isNameMap: false);
			}

			if (node is not JsonObject obj)
				return;

			if (obj.GetText(OpenApiConstants.DollarRef) is { } text)
				AddAddress(obj, OpenApiConstants.DollarRef, field, isNameMap, text);

			bool isMapping = field == OpenApiConstants.Mapping && obj.Parent is { Parent: JsonObject } parent
				&& parent.GetPropertyName() == OpenApiConstants.Discriminator;

			foreach (var (key, value) in obj)
			{
				if (isMapping && obj.GetText(key) is { } schema && schema.IndexOfAny(['#', '/', '.']) >= 0)
					AddAddress(obj, key, field, isNameMap: false, schema);

				Add(value, isNameMap ? field : key, !isNameMap && SpecificationWalker.IsNameMap(key));
			}
		}

		void AddAddress(JsonObject owner, string key, string? field, bool isNameMap, string text)
		{
			bool isInRoot = text.StartsWith('#') && root.ContainsKey(OpenApiConstants.Info);
			if (isInRoot)
				return;

			string[] parts = text.Split('#', 2);
			var target = Uri.TryCreate(file, parts[0], out var uri) ? uri : null;
			references.Add(new Reference(owner, key, field, isNameMap, text, target, $"#{parts.ElementAtOrDefault(1)}"));
		}
	}

	/// <summary>
	/// Orders the groups of components first, and then the components.
	/// </summary>
	private int GetComponentDepth(Reference reference)
	{
		var components = FindComponents();
		if (components is null || reference.Owner == components || reference.Owner.Parent == components)
			return 0;

		return reference.Owner.Parent?.Parent == components ? 1 : 2;
	}

	private JsonObject? FindComponents() => _isOpenApi2 ? specification : specification[OpenApiConstants.Components] as JsonObject;

	private JsonObject GetSection(string kind)
	{
		if (FindComponents() is not { } components)
			specification[OpenApiConstants.Components] = components = [];

		string name = GetSectionName(kind);
		if (components[name] is not JsonObject section)
			components[name] = section = [];
		return section;
	}

	private string GetSectionName(string kind) =>
		_isOpenApi2 && kind == OpenApiConstants.Schemas ? OpenApiConstants.Definitions : kind;

	/// <summary>
	/// Returns the last part of an address, such as "Pet" in "schemas.yaml#/Pet" or "schemas/Pet.yaml".
	/// </summary>
	private static string CreateName(Reference reference)
	{
		bool isFile = reference.Pointer.Length == 1;
		string name = isFile
			? Path.GetFileNameWithoutExtension(reference.File!.LocalPath)
			: reference.Pointer.Split('/').Last().FromPointerSegment();

		return InvalidNameRegex().Replace(name, "_");
	}

	/// <summary>
	/// Matches the characters that the name of a component cannot have.
	/// </summary>
	[GeneratedRegex("[^a-zA-Z0-9._-]")]
	private static partial Regex InvalidNameRegex();

	/// <summary>
	/// A reference to a part of a file, and the field that contains it.
	/// </summary>
	private sealed record Reference(JsonObject Owner, string Key, string? Field, bool IsNameMap, string Address, Uri? File, string Pointer)
	{
		/// <summary>
		/// The kind of component that the field accepts, or null when it only accepts a copy.
		/// </summary>
		public string? Kind => IsNameMap ? null : Field switch
		{
			OpenApiConstants.RequestBody => OpenApiConstants.RequestBodies,

			OpenApiConstants.Parameters or OpenApiConstants.Responses or OpenApiConstants.Headers
				or OpenApiConstants.RequestBodies or OpenApiConstants.SecuritySchemes => Field,

			OpenApiConstants.Schema or OpenApiConstants.Schemas or OpenApiConstants.Definitions or OpenApiConstants.Properties
				or OpenApiConstants.AdditionalProperties or OpenApiConstants.Items or OpenApiConstants.Not or OpenApiConstants.Mapping
				or OpenApiConstants.AllOf or OpenApiConstants.AnyOf or OpenApiConstants.OneOf => OpenApiConstants.Schemas,

			_ => null
		};
	}
}
