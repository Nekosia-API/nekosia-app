using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AnimeImages.Core;
using AnimeImages.Data.Repositories;
using AnimeImages.Helpers;
using AnimeImages.Models;

namespace AnimeImages.Services;

internal static partial class NekosiaService
{
	private const int MaxCachedPreviews = 200;
	private static readonly string[] ImageExtensions = [".jpg", ".jpeg", ".png", ".gif", ".webp", ".bmp"];
	private static (string Css, string Script, string ScriptHash)? _previewAssets;
	internal static string GradientDirectory => Path.Combine(Program.AppData, "gradients");
	private static string CollectionPagePath => Path.Combine(Program.AppData, "collection-preview.html");

	public static async Task<NekosiaResponse> FetchAsync(string category, CancellationToken cancellationToken, bool compressedPreview = false)
	{
		if (string.IsNullOrEmpty(category)) category = "random";
		var query = new List<string>();
		string session = ConfigHelper.GetSetting("SessionType", "1");
		if (session == "1" && !string.IsNullOrEmpty(SessionHelper.SessionId))
			query.Add($"session=id&id={Uri.EscapeDataString(SessionHelper.SessionId)}");
		else if (session == "2") query.Add("session=ip");
		if (compressedPreview || ConfigHelper.GetSetting("CompressedImages", "False") == "True") query.Add("compressed=true");
		if (ConfigHelper.GetSetting("HideAI", "False") == "True") query.Add("hideAI=true");
		string url = $"https://api.nekosia.cat/api/v1/images/{Uri.EscapeDataString(category)}";
		if (query.Count > 0) url += "?" + string.Join('&', query);
		NekosiaResponse? response = await Program.NekoHttpClient.GetFromJsonAsync<NekosiaResponse>(url, cancellationToken);
		return Validate(response);
	}

	internal static NekosiaResponse Validate(NekosiaResponse? response)
	{
		if (string.IsNullOrWhiteSpace(response?.Id) || response.Id.Length > 128 ||
		    !Uri.TryCreate(response.Image?.Original?.Url, UriKind.Absolute, out Uri? uri) || uri.Scheme != "https")
			throw new InvalidDataException("The API returned incomplete image data.");
		return response;
	}

	public static async Task<string> CreateImagePageAsync(NekosiaResponse response, CancellationToken cancellationToken)
	{
		string original = response.Image!.Original!.Url!;
		await Task.Run(() => ImageIdsRepository.SaveImageIdToDatabase(response.Id!, original,
			BooruUrl(response), response.Colors?.Main ?? "#B9A0FF", response.Colors?.Palette ?? []), cancellationToken);
		string imageUrl = ConfigHelper.GetSetting("CompressedImages", "False") == "True" &&
		                  Uri.TryCreate(response.Image.Compressed?.Url, UriKind.Absolute, out Uri? compressedUri) && compressedUri.Scheme == "https"
			? compressedUri.AbsoluteUri
			: original;
		if (ConfigHelper.GetSetting("GradientBackground", "True") != "True") return imageUrl;
		string[] palette = (response.Colors?.Palette ?? []).Where(c => HexColor().IsMatch(c)).Take(6).ToArray();
		if (palette.Length == 0) palette = ["#11131D", "#222638"];
		if (palette.Length == 1) palette = [palette[0], palette[0]];
		string gradientStops = string.Join(',', palette);
		Directory.CreateDirectory(GradientDirectory);
		string path = Path.Combine(GradientDirectory, Uri.EscapeDataString(response.Id!) + ".html");
		(string css, string script, string scriptHash) = await LoadPreviewAssetsAsync(cancellationToken);
		string html = $$"""
		                <!doctype html><html><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
		                <meta http-equiv="Content-Security-Policy" content="default-src 'none'; img-src https:; style-src 'unsafe-inline'; script-src 'sha256-{{scriptHash}}'">
		                <title>{{WebUtility.HtmlEncode(response.Category ?? "Nekosia image")}}</title>
		                <style>{{css}}
		                body{background:linear-gradient(#00000040,#00000040),radial-gradient(ellipse at top left,{{gradientStops}}),radial-gradient(ellipse at bottom right,{{gradientStops}});background-blend-mode:normal,screen,normal}
		                @media(prefers-reduced-motion:reduce){*{animation:none!important;transition:none!important}img{opacity:1} }</style>
		                </head><body><div class="loader"></div><div class="image-container"><img src="{{WebUtility.HtmlEncode(imageUrl)}}" alt="{{WebUtility.HtmlEncode(response.Category)}}"></div><div class="zoom-indicator"></div>
		                <script>{{script}}</script></body></html>
		                """;
		await File.WriteAllTextAsync(path, html, cancellationToken);
		await Task.Run(() => PruneGradientCache(path), cancellationToken);
		return new Uri(path).AbsoluteUri;
	}

	internal static string BooruUrl(NekosiaResponse response)
	{
		return $"https://nekosia.cat/booru/tags/{Uri.EscapeDataString(response.Category ?? "catgirl")}/{Uri.EscapeDataString(response.Id!)}";
	}

	internal static async Task<string?> CreateCollectionPageAsync()
	{
		List<(string Id, string ImageUrl, string BooruUrl, string MainColor, string[] ColorPalette, DateTime FetchDate)> images = await Task.Run(ImageIdsRepository.GetAllImageIds);
		if (images.Count == 0) return null;
		string template = await ReadWebAssetAsync("collection.html", CancellationToken.None);
		template = template.Replace("{{USER_LOCALE}}", CultureInfo.CurrentCulture.Name);
		int scriptStart = template.IndexOf("<script>", StringComparison.Ordinal) + "<script>".Length;
		int scriptEnd = template.IndexOf("</script>", scriptStart, StringComparison.Ordinal);
		template = template.Replace("{{SCRIPT_HASH}}", Sha256(template[scriptStart..scriptEnd]));
		string path = CollectionPagePath;
		await Task.Run(() =>
		{
			IEnumerable<CollectionItem> items = images.Where(image => IsHttps(image.ImageUrl) && IsHttps(image.BooruUrl)).Select(image => new CollectionItem(
				image.Id, image.ImageUrl, ThumbnailUrl(image.ImageUrl), image.BooruUrl, ColorOrNull(image.MainColor),
				ColorOrNull(image.ColorPalette.ElementAtOrDefault(0)),
				ColorOrNull(image.ColorPalette.ElementAtOrDefault(1) ?? image.ColorPalette.ElementAtOrDefault(0)),
				image.FetchDate.ToUniversalTime()));
			File.WriteAllText(path, template.Replace("{{DATA}}", JsonSerializer.Serialize(items, JsonSerializerOptions.Web)));
		});
		return new Uri(path).AbsoluteUri;
	}

	internal static bool IsCollectionPage(string url)
	{
		return Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) && uri.IsFile &&
		       Path.GetFullPath(uri.LocalPath).Equals(Path.GetFullPath(CollectionPagePath), StringComparison.OrdinalIgnoreCase);
	}

	internal static string ThumbnailUrl(string imageUrl)
	{
		if (!Uri.TryCreate(imageUrl, UriKind.Absolute, out Uri? uri) || uri.Host != "cdn.nekosia.cat") return imageUrl;
		string path = uri.AbsolutePath;
		string extension = Path.GetExtension(path);
		if (extension.Length == 0 || Path.GetFileNameWithoutExtension(path).EndsWith("-compressed", StringComparison.Ordinal))
			return imageUrl;
		return new UriBuilder(uri) { Path = $"{path[..^extension.Length]}-compressed.jpg" }.Uri.AbsoluteUri;
	}

	private static bool IsHttps(string url)
	{
		return Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) && uri.Scheme == Uri.UriSchemeHttps;
	}

	private static string? ColorOrNull(string? color)
	{
		return color != null && HexColor().IsMatch(color) ? color : null;
	}

	internal static bool OpensInImageBrowser(Uri uri)
	{
		if (uri.IsFile && IsInGradientDirectory(uri.LocalPath)) return true;
		if (!uri.IsFile && uri.Scheme is not ("http" or "https")) return false;
		return ImageExtensions.Contains(Path.GetExtension(uri.AbsolutePath), StringComparer.OrdinalIgnoreCase) ||
		       uri.Host is "api.nekosia.cat" or "127.0.0.1";
	}

	internal static string? ResolveHistoryUrl(string url)
	{
		if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)) return null;
		if (uri.IsFile && !File.Exists(uri.LocalPath) && IsInGradientDirectory(uri.LocalPath))
			return ImageIdsRepository.GetImageUrlById(Uri.UnescapeDataString(Path.GetFileNameWithoutExtension(uri.LocalPath)));
		return url;
	}

	internal static void ClearLocalData()
	{
		SessionHelper.Reset();
		BrowserHistoryRepository.ClearHistory();
		FaviconService.ClearCache();
		ImageIdsRepository.ClearCollection();
		File.Delete(CollectionPagePath);
		ClearGradientCache();
	}

	internal static int ClearGradientCache()
	{
		if (!Directory.Exists(GradientDirectory)) return 0;
		string[] files = Directory.GetFiles(GradientDirectory, "*.html");
		foreach (string file in files) File.Delete(file);
		return files.Length;
	}

	private static bool IsInGradientDirectory(string path)
	{
		return Path.GetFullPath(path).StartsWith(GradientDirectory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
	}

	private static async Task<(string Css, string Script, string ScriptHash)> LoadPreviewAssetsAsync(CancellationToken cancellationToken)
	{
		if (_previewAssets is { } cached) return cached;
		string css = await ReadWebAssetAsync("gradient.css", cancellationToken);
		string script = await ReadWebAssetAsync("gradient.js", cancellationToken);
		(string css, string script, string) assets = (css, script, Sha256(script));
		_previewAssets = assets;
		return assets;
	}

	private static async Task<string> ReadWebAssetAsync(string name, CancellationToken cancellationToken)
	{
		return (await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Resources", "Web", name), cancellationToken))
			.ReplaceLineEndings("\n");
	}

	private static string Sha256(string text)
	{
		return Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
	}

	private static void PruneGradientCache(string current)
	{
		try
		{
			foreach (FileInfo file in new DirectoryInfo(GradientDirectory).GetFiles("*.html")
				         .Where(file => !file.FullName.Equals(current, StringComparison.OrdinalIgnoreCase))
				         .OrderByDescending(file => file.LastWriteTimeUtc)
				         .Skip(MaxCachedPreviews - 1))
				file.Delete();
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			Program.Logger.Warn(ex, "Unable to prune image previews");
		}
	}

	[GeneratedRegex("^#[0-9a-fA-F]{6}$")]
	private static partial Regex HexColor();

	private sealed record CollectionItem(
		string Id,
		string Image,
		string Thumbnail,
		string Booru,
		string? Accent,
		string? From,
		string? To,
		DateTime Added);
}
