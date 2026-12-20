using System.Globalization;
using AnimeImages.Core;
using AnimeImages.Helpers;
using AnimeImages.Models;

namespace AnimeImages.ViewModels;

public sealed class SettingOption : ObservableObject
{
	private readonly Action<bool>? _changed;
	private bool _value;

	public SettingOption(string key, bool defaultValue = false, Action<bool>? changed = null)
	{
		Key = key;
		_changed = changed;
		_value = bool.TryParse(ConfigHelper.GetSetting(key, defaultValue.ToString()), out bool value) && value;
	}

	public string Key { get; }
	public bool Value
	{
		get => _value;
		set
		{
			if (_value == value) return;
			try
			{
				_changed?.Invoke(value);
				ConfigHelper.SetSetting(Key, value.ToString());
				Set(ref _value, value);
			}
			catch (Exception ex)
			{
				Program.Logger.Error(ex, "Unable to save setting {Key}", Key);
				SaveFailed?.Invoke(ex);
				Raise();
			}
		}
	}
	public event Action<Exception>? SaveFailed;
}

public sealed class SettingsViewModel : ObservableObject
{
	private ImageCategory _defaultCategory, _notificationCategory;
	private decimal _minimum, _maximum;
	private int _session;

	public SettingsViewModel()
	{
		_session = int.TryParse(ConfigHelper.GetSetting("SessionType", "1"), out int session) ? Math.Clamp(session, 0, 2) : 1;
		_defaultCategory = Categories.FirstOrDefault(c => c.Tag == ConfigHelper.GetSetting("DefaultCategory")) ?? Categories[0];
		_notificationCategory = NotificationCategories.FirstOrDefault(c => c.Tag == ConfigHelper.GetSetting("NotificationCategory", "_startup")) ?? NotificationCategories[0];
		_minimum = int.TryParse(ConfigHelper.GetSetting("NotificationMinMinutes", "25"), out int min) ? Math.Clamp(min, 5, 360) : 25;
		_maximum = int.TryParse(ConfigHelper.GetSetting("NotificationMaxMinutes", "60"), out int max) ? Math.Clamp(max, (int)_minimum, 360) : Math.Max(_minimum, 60);
		SettingOption[] options =
		[
			new("GradientBackground", true),
			new("CompressedImages"),
			new("HideAI"),
			new("AutoLoadImage", true),
			new("StartWithWindows", changed: StartupHelper.Set),
			new("ClearDataOnExit"),
			new("ClearCacheOnExit"),
			new("EnableDevTools"),
			new("RelaxNotifications"),
			new(LogHelper.CrashReportsSetting, true, LogHelper.SetCrashReports)
		];
		Options = options.ToDictionary(option => option.Key);
		foreach (SettingOption option in options)
		{
			option.SaveFailed += ex => SaveFailed?.Invoke(ex);
			option.PropertyChanged += (_, e) =>
			{
				if (e.PropertyName != nameof(SettingOption.Value)) return;
				if (option.Key is "StartWithWindows" or "AutoLoadImage") Raise(nameof(CanChangeDefaultCategory));
				if (option.Key == "RelaxNotifications") RestartNotifications();
			};
		}
	}

	public IReadOnlyDictionary<string, SettingOption> Options { get; }
	public bool CanReportCrashes { get; } = LogHelper.CanReportCrashes;
	public IReadOnlyList<EnvironmentDetail> SystemDetails { get; } = EnvironmentInfo.Collect();
	public bool CanChangeDefaultCategory => Options["StartWithWindows"].Value || Options["AutoLoadImage"].Value;
	public IReadOnlyList<ImageCategory> Categories { get; } = [new("Random (default)", ""), .. ImageCategory.All.OrderBy(c => c.Name)];
	public IReadOnlyList<ImageCategory> NotificationCategories { get; } = [new("Same as startup", "_startup"), new("Random", ""), .. ImageCategory.All.OrderBy(c => c.Name)];
	public int SessionIndex
	{
		get => _session;
		set
		{
			if (value is < 0 or > 2 || value == _session) return;
			try
			{
				ConfigHelper.SetSetting("SessionType", value.ToString(CultureInfo.InvariantCulture));
				Set(ref _session, value);
				Raise(nameof(SessionDescription));
			}
			catch (Exception ex)
			{
				SaveFailed?.Invoke(ex);
				Raise();
			}
		}
	}
	public string SessionDescription => SessionIndex switch
	{
		1 => "The API uses a random ID saved on this device to reduce repeats per category. Reset the ID to start a new session.",
		2 => "The API uses your IP address to reduce repeats per category. Devices on the same public IP share a session. The saved ID is not sent.",
		_ => "The API does not keep a session history for these requests. Images may repeat. The saved ID is not sent."
	};

	public ImageCategory DefaultCategory
	{
		get => _defaultCategory;
		set
		{
			if (value != null && Set(ref _defaultCategory, value)) ConfigHelper.SetSetting("DefaultCategory", value.Tag);
		}
	}
	public ImageCategory NotificationCategory
	{
		get => _notificationCategory;
		set
		{
			if (value != null && Set(ref _notificationCategory, value)) ConfigHelper.SetSetting("NotificationCategory", value.Tag);
		}
	}
	public decimal MinimumMinutes
	{
		get => _minimum;
		set
		{
			if (Set(ref _minimum, Math.Clamp(decimal.Truncate(value), 5, _maximum))) SaveInterval();
		}
	}
	public decimal MaximumMinutes
	{
		get => _maximum;
		set
		{
			if (Set(ref _maximum, Math.Clamp(decimal.Truncate(value), _minimum, 360))) SaveInterval();
		}
	}
	public event Action<Exception>? SaveFailed;

	private void SaveInterval()
	{
		ConfigHelper.SetSetting("NotificationMinMinutes", _minimum.ToString(CultureInfo.InvariantCulture));
		ConfigHelper.SetSetting("NotificationMaxMinutes", _maximum.ToString(CultureInfo.InvariantCulture));
		RestartNotifications();
	}

	internal static void RestartNotifications()
	{
		if (App.Main is { } main) NotificationHelper.StartNotificationTimer(main.OnNotificationClicked);
	}
}
