using NLog;
using NLog.Config;

namespace AnimeImages.Helpers;

internal static class LogHelper
{
	internal static Logger Initialize(string configPath, string appVersion)
	{
		var configuration = new XmlLoggingConfiguration(configPath);
#if !DEBUG
		foreach (var rule in configuration.LoggingRules) rule.SetLoggingLevels(LogLevel.Info, LogLevel.Fatal);
#endif
		if (!Desktop.IsSmokeTest && BugsnagTarget.Create() is { } bugsnag)
			configuration.AddRule(LogLevel.Error, LogLevel.Fatal, bugsnag, "Nekosia");
		LogManager.Configuration = configuration;
		return LogManager.GetLogger("Nekosia").WithProperty("AppVersion", appVersion);
	}
}
