using NLog;
using NLog.Config;

namespace AnimeImages.Helpers;

internal static class LogHelper
{
	internal const string CrashReportsSetting = "CrashReports";
	private const string CrashReportsRule = "bugsnag";

#if BUGSNAG
	internal static bool CanReportCrashes => BugsnagTarget.EmbeddedKey is not null;
#else
	internal static bool CanReportCrashes => false;
#endif

	internal static Logger Initialize(string configPath, string appVersion)
	{
		var configuration = new XmlLoggingConfiguration(configPath);
#if !DEBUG
		foreach (var rule in configuration.LoggingRules) rule.SetLoggingLevels(LogLevel.Info, LogLevel.Fatal);
#endif
		// On unless switched off in Settings. Reading a missing config would create it, so it is only read when it exists.
		if (!Desktop.IsSmokeTest && CanReportCrashes && (!File.Exists(Core.Program.Config) || ConfigHelper.GetSetting(CrashReportsSetting) != bool.FalseString))
			AddCrashReportsRule(configuration);
		LogManager.Configuration = configuration;
		return LogManager.GetLogger("Nekosia").WithProperty("AppVersion", appVersion);
	}

	internal static void SetCrashReports(bool enabled)
	{
		if (!CanReportCrashes || LogManager.Configuration is not { } configuration) return;

		if (!enabled) configuration.RemoveRuleByName(CrashReportsRule);
		else if (configuration.FindRuleByName(CrashReportsRule) is null) AddCrashReportsRule(configuration);
		LogManager.ReconfigExistingLoggers();
	}

	private static void AddCrashReportsRule(LoggingConfiguration configuration)
	{
#if BUGSNAG
		if (BugsnagTarget.EmbeddedKey is not { } key) return;

		var target = new BugsnagTarget(key);
		configuration.AddTarget(target);
		configuration.LoggingRules.Add(new LoggingRule("Nekosia", LogLevel.Error, LogLevel.Fatal, target) { RuleName = CrashReportsRule });
#endif
	}
}
