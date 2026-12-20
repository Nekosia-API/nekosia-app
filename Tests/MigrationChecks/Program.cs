using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AnimeImages.Data.Repositories;
using AnimeImages.Helpers;
using AnimeImages.Models;
using AnimeImages.Services;
using AnimeImages.ViewModels;
using AnimeImages.Views.Controls;
using Avalonia.Platform;
using NLog;
using App = AnimeImages.App;
using TestProgram = AnimeImages.Core.Program;

namespace AnimeImages.MigrationChecks;

internal static class Checks
{
private static bool HasMatchingScriptHash(string html)
{
	var normalized = html.ReplaceLineEndings("\n");
	var start = normalized.IndexOf("<script>", StringComparison.Ordinal) + "<script>".Length;
	var script = normalized[start..normalized.IndexOf("</script>", start, StringComparison.Ordinal)];
	return normalized.Contains($"script-src 'sha256-{Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(script)))}'");
}

[STAThread]
private static async Task<int> Main()
{
	try
	{
		await RunAsync();
		return 0;
	}
	catch (Exception ex)
	{
		Console.Error.WriteLine(ex);
		return 1;
	}
}

private static async Task RunAsync()
{
var passed = 0;
void Check(bool condition, string name)
{
	if (!condition) throw new InvalidOperationException(name);
	passed++;
	Console.WriteLine($"PASS {name}");
}

var handler = new FakeHandler();
var root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "Nekosia.MigrationChecks"));
var directory = Path.Combine(root, Guid.NewGuid().ToString("N"));
TestProgram.UseEnvironment(directory, new HttpClient(handler));
TestProgram.Logger = LogManager.CreateNullLogger();

try
{
	var synchronizationContext = SynchronizationContext.Current;
	try { UiThemeChecks.Run(Check); }
	finally { SynchronizationContext.SetSynchronizationContext(synchronizationContext); }
	Directory.CreateDirectory(TestProgram.AppData);
	var sessionFile = Path.Combine(directory, "session-id");
	await File.WriteAllTextAsync(sessionFile, "regression-session");
	SessionHelper.Initialize();
	ImageIdsRepository.Initialize();
	var response = await NekosiaService.FetchAsync("catgirl", CancellationToken.None);
	Check(handler.LastRequest!.AbsolutePath == "/api/v1/images/catgirl", "Explicit image category");
	Check(handler.LastRequest!.Query.Contains("session=id&id=regression-session"), "Persistent session query");
	SessionHelper.Reset();
	var newId = SessionHelper.SessionId;
	Check(Guid.TryParse(newId, out _) && await File.ReadAllTextAsync(sessionFile) == newId, "Reset persists a new session ID");
	await NekosiaService.FetchAsync("", CancellationToken.None);
	Check(handler.LastRequest!.Query == $"?session=id&id={newId}", "Reset takes effect on the next request");
	Check(handler.LastRequest!.AbsolutePath == "/api/v1/images/random", "Random startup category");
	ConfigHelper.SetSetting("SessionType", "2");
	await NekosiaService.FetchAsync("catgirl", CancellationToken.None);
	Check(handler.LastRequest!.Query == "?session=ip", "IP session query");
	ConfigHelper.SetSetting("SessionType", "0");
	await NekosiaService.FetchAsync("catgirl", CancellationToken.None);
	Check(handler.LastRequest!.Query == "", "No tracking query");
	ConfigHelper.SetSetting("CompressedImages", "True");
	await NekosiaService.FetchAsync("catgirl", CancellationToken.None);
	Check(handler.LastRequest!.Query == "?compressed=true", "Compression without session");
	ConfigHelper.SetSetting("CompressedImages", "False");
	await NekosiaService.FetchAsync("", CancellationToken.None, true);
	Check(handler.LastRequest!.AbsolutePath == "/api/v1/images/random", "Random reminder category");
	Check(handler.LastRequest!.Query == "?compressed=true", "Compressed reminder preview");
	var settings = new AnimeImages.ViewModels.SettingsViewModel();
	settings.Options["HideAI"].Value = true;
	Check(File.ReadLines(TestProgram.Config).Contains("HideAI=True") && new AnimeImages.ViewModels.SettingsViewModel().Options["HideAI"].Value, "AI filter persists in settings");
	await NekosiaService.FetchAsync("catgirl", CancellationToken.None);
	Check(handler.LastRequest!.Query == "?hideAI=true", "Exclude AI images in category requests");
	await NekosiaService.FetchAsync("", CancellationToken.None, true);
	Check(handler.LastRequest!.Query == "?compressed=true&hideAI=true", "Exclude AI images in random reminders");
	settings.Options["HideAI"].Value = false;
	await NekosiaService.FetchAsync("catgirl", CancellationToken.None);
	Check(handler.LastRequest!.Query == "", "Turning off the AI filter restores the default request");
	var invalidRejected = false;
	try { NekosiaService.Validate(new NekosiaResponse { Id = "bad", Image = new ImageUrls(new ImageDetail("http://example.com/image.jpg"), null) }); }
	catch (InvalidDataException) { invalidRejected = true; }
	Check(invalidRejected, "Reject invalid API image address");

	response.Category = "<script>alert(1)</script>";
	response.Colors = new Colors("#aabbcc", ["#aabbcc", "red);}</style><script>alert(1)</script>"]);
	response.Id = "a/b%?test";
	var pageUrl = await NekosiaService.CreateImagePageAsync(response, CancellationToken.None);
	var path = new Uri(pageUrl).LocalPath;
	var html = await File.ReadAllTextAsync(path);
	Check(Path.GetDirectoryName(path) == NekosiaService.GradientDirectory, "Image IDs cannot escape preview directory");
	Check(!html.Contains("<script>alert(1)"), "HTML metadata is escaped");
	Check(!html.Contains("red);}"), "Palette cannot inject CSS or script");
	Check(html.Contains(".image-container") && html.Contains("container.addEventListener('wheel'"), "Zoom and pan preserved");
	Check(html.Contains("const MAX_SCALE = 5.5;"), "Images zoom up to 550%");
	Check(HasMatchingScriptHash(html), "Preview script uses matching CSP hash");
	Check(NekosiaService.OpensInImageBrowser(new Uri(pageUrl)), "Image previews open in the image browser");
	Check(NekosiaService.OpensInImageBrowser(new Uri("https://cdn.nekosia.cat/images/a.JPG?x=1")), "Images open in the image browser");
	Check(NekosiaService.OpensInImageBrowser(new Uri("https://api.nekosia.cat/api/v1/images/catgirl")), "API addresses open in the image browser");
	Check(!NekosiaService.OpensInImageBrowser(new Uri("https://nekosia.cat/booru")), "Websites open in the overlay browser");
	Check(!NekosiaService.OpensInImageBrowser(new Uri(Path.Combine(Path.GetTempPath(), "home.html"))), "Local pages open in the overlay browser");
	File.Delete(path);
	Check(NekosiaService.ResolveHistoryUrl(pageUrl) == response.Image!.Original!.Url, "Deleted preview resolves to saved original image");

	ConfigHelper.SetSetting("CompressedImages", "True");
	ConfigHelper.SetSetting("GradientBackground", "False");
	response.Image = new ImageUrls(response.Image!.Original, new ImageDetail("javascript:alert(1)"));
	Check(await NekosiaService.CreateImagePageAsync(response, CancellationToken.None) == response.Image.Original!.Url, "Invalid compressed URL falls back to HTTPS original");
	using (var model = new MainViewModel())
	{
		var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
		var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var failures = 0;
		model.OperationFailed += _ => failures++;
		model.DisplayPageAsync = (_, token) =>
		{
			started.SetResult(token);
			return resume.Task;
		};
		var display = model.DisplayAsync(response);
		var token = await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
		var stop = model.StopAsync();
		Check(token.IsCancellationRequested && model.Lifetime.IsCancellationRequested && !stop.IsCompleted, "Shutdown cancels and waits for notification images");
		resume.SetResult();
		await Task.WhenAll(display, stop).WaitAsync(TimeSpan.FromSeconds(5));
		await model.DisplayAsync(response);
		Check(!model.IsBusy && !model.HasImage && failures == 0, "Closed windows ignore late image results and new notifications");
	}
	var collectionUrl = await NekosiaService.CreateCollectionPageAsync();
	var collection = await File.ReadAllTextAsync(new Uri(collectionUrl!).LocalPath);
	const string marker = "<script type=\"application/json\" id=\"data\">";
	var dataStart = collection.IndexOf(marker, StringComparison.Ordinal) + marker.Length;
	using (var data = System.Text.Json.JsonDocument.Parse(collection[dataStart..collection.IndexOf("</script>", dataStart, StringComparison.Ordinal)]))
	{
		var item = data.RootElement[0];
		Check(data.RootElement.GetArrayLength() == 1 && item.GetProperty("image").GetString() == response.Image.Original!.Url,
			"Collection data lists the saved images");
		Check(item.GetProperty("thumbnail").GetString() == "https://cdn.nekosia.cat/image-compressed.jpg", "Collection shows compressed thumbnails");
		Check(item.GetProperty("added").GetString()!.EndsWith('Z'), "Collection dates keep their time zone");
	}
	Check(NekosiaService.ThumbnailUrl("https://cdn.nekosia.cat/a/b-compressed.png") == "https://cdn.nekosia.cat/a/b-compressed.png" &&
		NekosiaService.ThumbnailUrl("https://example.com/a.jpg") == "https://example.com/a.jpg", "Only original CDN images get a thumbnail address");
	Check(NekosiaService.ThumbnailUrl("https://cdn.nekosia.cat/images/catgirl/abc.png") == "https://cdn.nekosia.cat/images/catgirl/abc-compressed.jpg",
		"Compressed CDN thumbnails are JPEG files");
	Check(!collection.Contains("{{"), "Collection template is populated");
	Check(HasMatchingScriptHash(collection), "Collection script uses matching CSP hash");
	Check(!collection.Contains("<script src=") && !collection.Contains("fonts.googleapis"), "Collection page loads no remote scripts or fonts");
	await File.WriteAllTextAsync(new Uri(collectionUrl!).LocalPath, "");
	Check(NekosiaService.IsCollectionPage(collectionUrl + "#page=2") && !NekosiaService.IsCollectionPage("https://example.com/collection-preview.html"),
		"Only the generated collection page can handle Escape");
	var instanceName = $@"Local\NekosiaChecks-{Guid.NewGuid():N}";
	using (var first = SingleInstance.TryAcquire(instanceName))
	using (var activated = new ManualResetEventSlim())
	{
		first!.OnActivationRequested(activated.Set);
		Check(SingleInstance.TryAcquire(instanceName) == null, "A second instance is refused");
		Check(activated.Wait(TimeSpan.FromSeconds(5)), "A second instance activates the first one");
	}
	var portableName = $"NekosiaPortableChecks-{Guid.NewGuid():N}";
	using (var first = SingleInstance.TryAcquirePortable(portableName))
	using (var activations = new SemaphoreSlim(0))
	{
		first!.OnActivationRequested(() => activations.Release());
		Check(SingleInstance.TryAcquirePortable(portableName) == null, "A second portable instance is refused");
		Check(await activations.WaitAsync(TimeSpan.FromSeconds(5)), "A second portable instance activates the first one");
		Check(SingleInstance.TryAcquirePortable(portableName) == null && await activations.WaitAsync(TimeSpan.FromSeconds(5)),
			"The portable listener keeps accepting activations");
		var repeated = true;
		for (var attempt = 0; attempt < 200 && repeated; attempt++)
			repeated = SingleInstance.TryAcquirePortable(portableName) == null && await activations.WaitAsync(TimeSpan.FromSeconds(5));
		Check(repeated, "Rapid portable activations all arrive");
	}
	using (var first = SingleInstance.TryAcquirePortable(portableName))
	using (var activations = new SemaphoreSlim(0))
	{
		var early = Task.Run(() => SingleInstance.TryAcquirePortable(portableName));
		await Task.Delay(200);
		first!.OnActivationRequested(() => activations.Release());
		Check(await early == null && await activations.WaitAsync(TimeSpan.FromSeconds(5)),
			"An activation sent before the listener starts is delivered");
		Check(SingleInstance.TryAcquirePortable(portableName) == null && await activations.WaitAsync(TimeSpan.FromSeconds(5)),
			"The listener survives an early activation");
	}
	using (var reacquired = SingleInstance.TryAcquirePortable(portableName))
		Check(reacquired != null, "A closed portable instance releases its lock");
	Check(StartupHelper.DesktopEntry("/opt/Nekosia API/app").Contains("Exec=\"/opt/Nekosia API/app\"\n"), "Linux autostart quotes the executable path");
	Check(System.Xml.Linq.XDocument.Parse(StartupHelper.LaunchAgent("/Applications/A & B/app")).Descendants("array").Single().Value == "/Applications/A & B/app",
		"macOS launch agent escapes the executable path");
	var logging = new NLog.Config.XmlLoggingConfiguration(Path.Combine(AppContext.BaseDirectory, "NLog.config"));
	using var logFactory = new LogFactory { Configuration = logging };
	var layout = ((NLog.Targets.TargetWithLayout)logging.FindTargetByName("file")!).Layout;
	var entry = layout.Render(LogEventInfo.Create(LogLevel.Error, "checks", new InvalidOperationException("inner detail"), null, "Operation context"));
	Check(entry.Contains("Operation context") && entry.Contains("inner detail"), "Log entries keep both the message and the exception");
	RepositoryChecks.Run(Check);
	var visit = BrowserHistoryRepository.AddVisit("https://example.com", "Test");
	BrowserHistoryRepository.SaveFavicon(visit, "https://example.com/favicon.ico", [1, 2]);
	Directory.CreateDirectory(NekosiaService.GradientDirectory);
	await File.WriteAllTextAsync(path, "preview");
	var download = Path.Combine(directory, "saved.jpg");
	await File.WriteAllTextAsync(download, "saved");
	NekosiaService.ClearLocalData();
	Check(ImageIdsRepository.GetImageCount() == 0 && BrowserHistoryRepository.GetHistoryStats() == (0, 0, 0), "Clear local data removes the collection, visits, and favicons");
	Check(!File.Exists(path) && !File.Exists(new Uri(collectionUrl!).LocalPath), "Clear local data removes generated previews");
	Check(SessionHelper.SessionId != newId && SessionHelper.SessionId == await File.ReadAllTextAsync(sessionFile), "Clear local data replaces the saved session ID");
	Check(File.Exists(download) && ConfigHelper.GetSetting("SessionType") == "0", "Clear local data keeps downloads and the selected mode");
	CertificateChecks.Run(Check);

#if BUGSNAG
	using (var factory = new LogFactory())
	{
		const string key = "0123456789abcdef0123456789abcdef";
		var config = new NLog.Config.LoggingConfiguration(factory);
		config.AddRule(LogLevel.Error, LogLevel.Fatal, new BugsnagTarget(key), "Nekosia");
		factory.Configuration = config;
		var logger = factory.GetLogger("Nekosia");
		logger.Error(new OperationCanceledException(), "Canceled");
		factory.Flush();
		Check(handler.Report == null, "Canceled operations skip Bugsnag");
		JsonElement Capture(Exception exception, string context)
		{
			logger.Error(exception, context);
			factory.Flush();
			using var payload = JsonDocument.Parse(handler.Report!);
			var captured = payload.RootElement.GetProperty("events")[0];
			Check(captured.GetProperty("context").GetString() == context && !handler.Report!.Contains("private-value"), $"Safe report for {context}");
			return captured.Clone();
		}
		new BrowserNavigationResult(false, true, "OperationCanceled").EnsureImageNavigationSucceeded();
		new BrowserNavigationResult(true, false, "Success").EnsureImageNavigationSucceeded();
		JsonElement failed;
		try
		{
			new BrowserNavigationResult(false, false, "CannotConnect", 503).EnsureImageNavigationSucceeded();
			throw new InvalidOperationException("Failed navigation was accepted");
		}
		catch (ImageNavigationException ex)
		{
			failed = Capture(ex, "Image navigation failed");
		}
		var web = failed.GetProperty("metaData").GetProperty("diagnostics");
		Check(web.GetProperty("webErrorStatus").GetString() == "CannotConnect" && web.GetProperty("httpStatusCode").GetInt32() == 503 &&
			failed.GetProperty("exceptions")[0].GetProperty("stacktrace").GetArrayLength() > 0, "Navigation reports preserve status and call site");
		var http = Capture(new HttpRequestException(HttpRequestError.HttpProtocolError, "private-value", null, System.Net.HttpStatusCode.BadGateway),
			"Image API request failed").GetProperty("metaData").GetProperty("diagnostics");
		Check(http.GetProperty("httpRequestError").GetString() == "HttpProtocolError" && http.GetProperty("httpStatusCode").GetInt32() == 502, "HTTP diagnostics");
		var offline = Capture(new HttpRequestException(HttpRequestError.NameResolutionError, "private-value"),
			"Image API request failed").GetProperty("metaData").GetProperty("diagnostics");
		Check(offline.GetProperty("httpRequestError").GetString() == "NameResolutionError" && !offline.TryGetProperty("httpStatusCode", out _), "Network failures omit unavailable HTTP status codes");
		var sqlite = Capture(new Microsoft.Data.Sqlite.SqliteException("private-value", 19, 2067),
			"Image collection save failed").GetProperty("metaData").GetProperty("diagnostics");
		Check(sqlite.GetProperty("sqliteErrorCode").GetInt32() == 19 && sqlite.GetProperty("sqliteExtendedErrorCode").GetInt32() == 2067, "SQLite diagnostics");
		logger.Error(new IOException("private-value"), "Unable to save setting {Key}", "private-value");
		factory.Flush();
		using var handled = JsonDocument.Parse(handler.Report!);
		var handledEvent = handled.RootElement.GetProperty("events")[0];
		Check(!handledEvent.GetProperty("unhandled").GetBoolean() && handledEvent.GetProperty("severity").GetString() == "error" && !handler.Report!.Contains("private-value"), "Handled errors omit exception messages and log arguments");
		Check(handledEvent.GetProperty("device").GetProperty("osName").GetString() == System.Runtime.InteropServices.RuntimeInformation.OSDescription, "Bugsnag operating system");
		try
		{
			throw new InvalidOperationException("private-value", new IOException("private-value")) { Data = { ["test"] = "private-value" } };
		}
		catch (InvalidOperationException ex)
		{
			logger.Fatal(ex, "Startup failed");
		}
		factory.Flush();
		Check(handler.LastRequest?.Host == "notify.bugsnag.com" && handler.ReportKey == key, "Bugsnag endpoint and project key");
		using var report = JsonDocument.Parse(handler.Report!);
		var item = report.RootElement.GetProperty("events")[0];
		var errors = item.GetProperty("exceptions");
		Check(item.GetProperty("unhandled").GetBoolean() && errors.GetArrayLength() == 2, "Fatal report preserves nested exceptions");
		Check(errors.EnumerateArray().Any(error => error.GetProperty("stacktrace").GetArrayLength() > 0), "Bugsnag stack trace");
		Check(!handler.Report!.Contains("private-value") && !handler.Report.Contains("MigrationChecks/") && !handler.Report.Contains(@"MigrationChecks\"), "Bugsnag excludes raw messages and source paths");
		Check(item.GetProperty("app").GetProperty("version").GetString() == TestProgram.AppVersion, "Bugsnag application version");
		var runtime = item.GetProperty("metaData").GetProperty("runtime");
		Check(runtime.GetProperty("timeZone").GetString() == TimeZoneInfo.Local.Id && runtime.GetProperty("localTime").GetDateTimeOffset() == item.GetProperty("device").GetProperty("time").GetDateTimeOffset(), "Bugsnag local time, time zone and UTC timestamp");
	}
#endif

	handler.WaitForCancellation = true;
	using var cancellation = new CancellationTokenSource();
	var request = NekosiaService.FetchAsync("catgirl", cancellation.Token);
	cancellation.Cancel();
	var canceled = false;
	try { await request; } catch (OperationCanceledException) { canceled = true; }
	Check(canceled, "Image requests honor cancellation");

	StandardAssetLoader.RegisterResUriParsers();
	var loader = new StandardAssetLoader(typeof(AnimeImages.App).Assembly);
	var resourceUri = new Uri("avares://Nekosia API/Resources/Images/catgirl.ico");
	Check(loader.Exists(resourceUri), "Embedded Avalonia asset resolves with existing assembly name");
	Check(loader.Exists(new Uri("avares://Nekosia API/Resources/Images/day.jpg")), "Splash artwork is embedded");
	var references = typeof(AnimeImages.App).Assembly.GetReferencedAssemblies().Select(a => a.Name).ToArray();
	Check(!references.Any(name => name is "PresentationFramework" or "PresentationCore" or "Microsoft.Web.WebView2.Wpf" or "Microsoft.Web.WebView2.WinForms"), "Application has no WPF or WinForms adapter references");
	Check(AnimeImages.Models.ImageCategory.All.Select(c => c.Tag).Distinct().Count() == AnimeImages.Models.ImageCategory.All.Count, "Category tags are unique");
	Console.WriteLine($"{passed} migration checks passed. No application windows or network requests were opened.");
}
finally
{
	TestProgram.NekoHttpClient.Dispose();
	ImageIdsRepository.Shutdown();
	BrowserHistoryRepository.Shutdown();
	if (!Path.GetFullPath(TestProgram.AppData).StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
		throw new InvalidOperationException("Unexpected test directory.");
	if (Directory.Exists(directory)) Directory.Delete(directory, true);
}
}
}
