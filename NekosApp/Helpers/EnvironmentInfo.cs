using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security;
using AnimeImages.Core;
using AnimeImages.Models;
using Avalonia;
using Avalonia.Platform;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace AnimeImages.Helpers;

internal static class EnvironmentInfo
{
	private const string WindowsVersionKey = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion";
#if DEBUG
	private const string BuildConfiguration = "Debug";
#else
	private const string BuildConfiguration = "Release";
#endif

	internal static IReadOnlyList<EnvironmentDetail> Collect() =>
	[
		new("Application", typeof(EnvironmentInfo).Assembly.GetCustomAttribute<AssemblyProductAttribute>()?.Product ?? Program.AppName),
		new("Version", $"{Program.VersionLabel}, {BuildConfiguration}"),
		new(".NET runtime", RuntimeInformation.FrameworkDescription),
		new("Avalonia", InformationalVersion(typeof(Application).Assembly)),
		new("Browser engine", $"{BrowserEngine} {BrowserVersion()}"),
		new("Operating system", OperatingSystemName()),
		new("System architecture", RuntimeInformation.OSArchitecture.ToString()),
		new("App architecture", RuntimeInformation.ProcessArchitecture.ToString()),
		new("System locale", CultureInfo.CurrentCulture.Name),
		new("Install directory", AppContext.BaseDirectory),
		new("Data directory", Program.AppData)
	];

	private static string InformationalVersion(Assembly assembly) =>
		assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
		?? assembly.GetName().Version?.ToString()
		?? "Unknown";

	internal static string BrowserEngine =>
		OperatingSystem.IsWindows() ? "Microsoft Edge WebView2" : OperatingSystem.IsMacOS() ? "WKWebView" : "WebKit";

	internal static string BrowserVersion()
	{
		try
		{
			if (OperatingSystem.IsWindows()) return CoreWebView2Environment.GetAvailableBrowserVersionString();
			WebViewAdapterType[] adapters = OperatingSystem.IsMacOS()
				? [WebViewAdapterType.WkWebView]
				: [WebViewAdapterType.WpeWebKit, WebViewAdapterType.WebKitGtk];
			return adapters.Select(WebViewAdapterInfo.GetAdapterInfo).FirstOrDefault(info => info.IsInstalled)?.Version ?? "Unavailable";
		}
		catch (Exception ex)
		{
			Program.Logger.Warn(ex, "Unable to read the browser engine version");
			return "Unavailable";
		}
	}

	private static string OperatingSystemName()
	{
		Version version = Environment.OSVersion.Version;
		if (OperatingSystem.IsMacOS()) return $"macOS {version}";
		if (!OperatingSystem.IsWindows()) return RuntimeInformation.OSDescription;
		try
		{
			if (Registry.GetValue(WindowsVersionKey, "ProductName", null) is not string product)
				return RuntimeInformation.OSDescription;

			// The registry still reports "Windows 10" on Windows 11
			if (version.Build >= 22000) product = product.Replace("Windows 10", "Windows 11", StringComparison.Ordinal);
			string? release = Registry.GetValue(WindowsVersionKey, "DisplayVersion", null) as string;
			string revision = Registry.GetValue(WindowsVersionKey, "UBR", null) is int ubr ? $".{ubr}" : "";
			return $"{product} {release} (build {version.Build}{revision})";
		}
		catch (Exception ex) when (ex is SecurityException or IOException or UnauthorizedAccessException)
		{
			Program.Logger.Warn(ex, "Unable to read the Windows version");
			return RuntimeInformation.OSDescription;
		}
	}
}
