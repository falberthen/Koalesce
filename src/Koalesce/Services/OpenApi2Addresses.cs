namespace Koalesce.Services;

/// <summary>
/// Combines the servers of the sources into the single address of a OpenAPI 2.0 document.
/// </summary>
internal static class OpenApi2Addresses
{
	private const string SchemeDelimiter = "://";

	/// <summary>
	/// Moves the base paths of the sources to their paths, when they have the same host and different base paths.
	/// </summary>
	public static void MoveBasePaths(List<LoadedSource> sources)
	{
		var addresses = sources.ConvertAll(GetFirstServerUrl);
		string host = GetHost(FindMainUrl(addresses));

		var sameHost = sources.Where((_, index) => GetHost(addresses[index]) == host).ToList();
		var basePaths = sameHost.Select(source => GetBasePath(GetFirstServerUrl(source))).Distinct().ToList();

		// A variable in a path would become a parameter.
		bool hasVariable = basePaths.Exists(basePath => basePath.Contains('{'));
		if (basePaths.Count <= 1 || hasVariable)
			return;

		foreach (var source in sameHost)
			MoveBasePath(source);
	}

	/// <summary>
	/// Indicates whether a source has a server that is not the one of the merged document.
	/// </summary>
	public static bool HasOtherAddress(LoadedSource source, OpenApiDocument document)
	{
		string mainAddress = GetAddress(FindMainUrl(document.Servers!.Select(server => server.Url ?? "").ToList()));
		bool hasOtherAddress = GetAddress(GetFirstServerUrl(source)) != mainAddress;

		SpecificationWalker.Visit(ConversionLosses.GetMergedParts(source.Specification, source.Options.ExcludePaths), (obj, section) =>
		{
			bool isServer = section == OpenApiConstants.Servers;
			hasOtherAddress |= isServer && GetAddress(obj.GetText(OpenApiConstants.Url) ?? "") != mainAddress;
		});

		return hasOtherAddress;
	}

	private static void MoveBasePath(LoadedSource source)
	{
		string url = GetFirstServerUrl(source);
		string basePath = GetBasePath(url);
		if (basePath.Length == 0)
			return;

		string hostUrl = url.TrimEnd('/')[..^basePath.Length];
		source.MovedBasePath = basePath;
		source.Specification[OpenApiConstants.Servers]![0]![OpenApiConstants.Url] = hostUrl.Length == 0 ? "/" : hostUrl;
	}

	private static string GetFirstServerUrl(LoadedSource source) =>
		(source.Specification[OpenApiConstants.Servers] as JsonArray)?.OfType<JsonObject>().FirstOrDefault()?.GetText(OpenApiConstants.Url)
			?? source.DefaultServerUrl;

	/// <summary>
	/// Returns the URL that gives the address of the document, which is the first absolute one.
	/// </summary>
	private static string FindMainUrl(List<string> urls) => urls.Find(url => url.Contains(SchemeDelimiter)) ?? urls[0];

	/// <summary>
	/// Returns the URL of a server without its scheme, because OpenAPI 2.0 accepts several schemes.
	/// </summary>
	private static string GetAddress(string url) => url.Split(SchemeDelimiter, 2)[^1].TrimEnd('/');

	private static string GetHost(string url) => GetAddress(url).Split('/')[0];

	private static string GetBasePath(string url) => GetAddress(url)[GetHost(url).Length..];
}
