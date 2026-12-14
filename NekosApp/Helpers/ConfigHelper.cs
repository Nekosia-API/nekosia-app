using AnimeImages.Core;

namespace AnimeImages.Helpers;

internal static class ConfigHelper
{
	private static readonly Lock ConfigLock = new();
	private static Dictionary<string, string>? _cachedConfig;
	private static DateTime _lastModified;
	private static long _lastCheckTicks;

	internal static IReadOnlyDictionary<string, string> LoadConfig()
	{
		lock (ConfigLock)
		{
			// Skip filesystem check if cache exists and was verified within the last 5 seconds
			long now = Environment.TickCount64;
			if (_cachedConfig != null && now - _lastCheckTicks < 5000)
				return _cachedConfig;

			// Check if file exists
			if (!File.Exists(Program.Config))
			{
				_cachedConfig = CreateDefaultConfig();
				return _cachedConfig;
			}

			// Check cache validity via filesystem
			DateTime currentModified = File.GetLastWriteTimeUtc(Program.Config);
			_lastCheckTicks = now;

			if (_cachedConfig != null && _lastModified == currentModified)
				return _cachedConfig;

			// Reload from disk
			var settings = new Dictionary<string, string>();
			foreach (string line in File.ReadLines(Program.Config))
			{
				if (line.Split('=', 2) is [var key, var value])
					settings[key.Trim()] = value.Trim();
			}

			_cachedConfig = settings;

			_lastModified = currentModified;
			return _cachedConfig;
		}
	}

	private static void SaveConfig(Dictionary<string, string> settings)
	{
		lock (ConfigLock)
		{
			Directory.CreateDirectory(Program.AppData);
			string temporary = Program.Config + ".tmp";
			File.WriteAllLines(temporary, settings.Select(kvp => $"{kvp.Key}={kvp.Value}"));
			File.Move(temporary, Program.Config, true);

			// Update cache
			_cachedConfig = new Dictionary<string, string>(settings);
			_lastModified = File.GetLastWriteTimeUtc(Program.Config);
			_lastCheckTicks = Environment.TickCount64;
		}
	}

	internal static string GetSetting(string key, string defaultValue = "")
	{
		IReadOnlyDictionary<string, string> settings = LoadConfig();
		return settings.GetValueOrDefault(key, defaultValue);
	}

	internal static void SetSetting(string key, string value)
	{
		lock (ConfigLock)
		{
			var settings = LoadConfig().ToDictionary(kvp => kvp.Key, kvp => kvp.Value);
			settings[key] = value;
			SaveConfig(settings);
		}
	}

	private static Dictionary<string, string> CreateDefaultConfig()
	{
		var defaultSettings = new Dictionary<string, string>
		{
			{ "SessionType", "1" },
			{ "CompressedImages", "False" },
			{ "HideAI", "False" },
			{ "GradientBackground", "True" },
			{ "AutoLoadImage", "True" },
			{ "StartWithWindows", "False" },
			{ "DefaultCategory", "" },
			{ "ClearDataOnExit", "False" },
			{ "EnableDevTools", "False" },
			{ "RelaxNotifications", "False" },
			{ "NotificationMinMinutes", "25" },
			{ "NotificationMaxMinutes", "60" },
			{ "FirstRunCompleted", "False" }
		};

		SaveConfig(defaultSettings);
		return defaultSettings;
	}
}
