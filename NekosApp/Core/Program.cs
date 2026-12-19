using System.Reflection;
using AnimeImages.Helpers;
using NLog;

namespace AnimeImages.Core;

internal static class Program
{
	private static readonly Assembly ExecutingAssembly = Assembly.GetExecutingAssembly();
	private static readonly string BaseDirectory = AppDomain.CurrentDomain.BaseDirectory;

	// App
	internal static readonly string AppName = ExecutingAssembly.GetName().Name!;
	internal static readonly string AppVersion = ExecutingAssembly.GetName().Version?.ToString()!;
	internal static readonly string VersionLabel = AppVersion + (ExecutingAssembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+') is [_, { Length: >= 7 } commit] ? $" ({commit[..7]})" : "");
	internal static readonly string WelcomePage = Path.Combine(BaseDirectory, "Resources", "Web", "home.html");
	internal static Logger Logger = null!;

	// Store packages are installed under Program Files\WindowsApps
	internal static bool IsStorePackage { get; } =
		OperatingSystem.IsWindows() && BaseDirectory.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase);

	// Paths
	internal static string AppData { get; private set; } =
		Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Nekosia API");

	internal static string Config => Path.Combine(AppData, "config.ini");

	// Services
	internal static HttpClient NekoHttpClient { get; private set; } = CreateHttpClient();

	internal static bool UseFileSession { get; private set; }

	internal static void UseEnvironment(string appData, HttpClient client)
	{
		AppData = appData;
		UseFileSession = true;
		NekoHttpClient = client;
	}

	private static HttpClient CreateHttpClient()
	{
		return new HttpClient
		{
			Timeout = TimeSpan.FromSeconds(30),
			DefaultRequestHeaders =
			{
				{ "User-Agent", $"AnimeImages/{AppVersion} (+https://nekosia.cat)" }
			}
		};
	}

	internal static string? ShouldShowUpdateWindow()
	{
		try
		{
			string lastVersion = ConfigHelper.GetSetting("LastVersion");
			if (lastVersion == AppVersion) return null;

			ConfigHelper.SetSetting("LastVersion", AppVersion);

			if (string.IsNullOrEmpty(lastVersion)) return null;
			Logger.Info("Version updated from {OldVersion} to {NewVersion}", lastVersion, AppVersion);
			return lastVersion;
		}
		catch (Exception ex)
		{
			Logger.Warn(ex, "Failed to check version for update window");
			return null;
		}
	}

	internal static bool ShouldShowWelcomeWindow()
	{
		try
		{
			string firstRunCompleted = ConfigHelper.GetSetting("FirstRunCompleted", "False");
			if (firstRunCompleted.Equals("True", StringComparison.OrdinalIgnoreCase)) return false;

			Logger.Info("First run detected - showing welcome window");
			return true;
		}
		catch (Exception ex)
		{
			Logger.Warn(ex, "Failed to check first run status");
			return false;
		}
	}
}
