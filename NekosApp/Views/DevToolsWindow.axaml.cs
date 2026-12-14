using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using AnimeImages.Core;
using AnimeImages.Data.Repositories;
using AnimeImages.Helpers;
using AnimeImages.Services;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Microsoft.Data.Sqlite;

namespace AnimeImages.Views;

public partial class DevToolsWindow : Window
{
	private static readonly JsonSerializerOptions ExportOptions = new() { WriteIndented = true };
	private readonly bool _initialized;
	private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };

	public DevToolsWindow()
	{
		InitializeComponent();
		_initialized = true;
		txtAppVersion.Text = $"Version {Program.AppVersion}";
		txtAppName.Text = Program.AppName;
		txtVersion.Text = Program.AppVersion;
		txtDotNetVersion.Text = Environment.Version.ToString();
		txtOS.Text = Environment.OSVersion.ToString();
		txtArchitecture.Text = RuntimeInformation.ProcessArchitecture.ToString();
		txtWorkingDir.Text = AppContext.BaseDirectory;
		txtAppDataDir.Text = Program.AppData;
		_timer.Tick += (_, _) => UpdateStatus();
		Opened += (_, _) =>
		{
			UpdateStatus();
			_timer.Start();
		};
		Closed += (_, _) => _timer.Stop();
	}

	private void UpdateStatus()
	{
		using var process = Process.GetCurrentProcess();
		txtMemoryUsage.Text = $"Memory  {process.WorkingSet64 / 1048576.0:F1} MB";
		TimeSpan uptime = DateTime.UtcNow - process.StartTime.ToUniversalTime();
		txtUptime.Text = $"Uptime  {(int)uptime.TotalHours:00}:{uptime.Minutes:00}:{uptime.Seconds:00}";
		txtSessionId.Text = SessionHelper.SessionId ?? "Not initialized";
	}

	private async void Error_Click(object? sender, RoutedEventArgs e)
	{
		string? tag = (sender as Button)?.Tag as string;
		if (tag == "ui")
		{
			if (await Dialogs.SimulateException.ShowAsync(this))
				Dispatcher.UIThread.Post(() => throw new InvalidOperationException("Simulated UI exception."));
			return;
		}

		Exception exception = tag switch
		{
			"nested" => new InvalidOperationException("Unable to load configuration.", new FileNotFoundException("Test configuration not found.")),
			"database" => new SqliteException("Simulated database error.", 1),
			"network" => new HttpRequestException("Simulated network error."),
			"browser" => new Win32Exception("Simulated WebView2 error."),
			_ => new InvalidOperationException("Simulated application error.")
		};
		ErrorWindow.ShowError("Developer test exception", exception, fatal: false);
	}

	private async void Window_Click(object? sender, RoutedEventArgs e)
	{
		try
		{
			Window window = ((sender as Button)?.Tag as string) switch
			{
				"welcome" => new WelcomeWindow(), "updated" => new UpdatedWindow("1.0.0.0"),
				"history" => new HistoryWindow(), "settings" => App.Main?.CreateSettingsWindow() ?? new SettingsWindow(),
				_ => new SplashScreen()
			};
			window.Show(this);
			if (window is SplashScreen splash)
			{
				for (int progress = 0; progress <= 100 && splash.IsVisible; progress += 10)
				{
					splash.UpdateProgress(progress, "Preview loading...");
					await Task.Delay(100);
				}

				splash.Close();
			}
		}
		catch (Exception ex)
		{
			await Dialogs.PreviewFailed.ShowAsync(this, ex);
		}
	}

	private async void Dialog_Click(object? sender, RoutedEventArgs e)
	{
		DialogSpec dialog = (sender as Button)?.Tag switch
		{
			"confirmation" => Dialogs.ResetSession,
			"information" => Dialogs.EmptyCollection,
			"error" => Dialogs.ImageFailed,
			_ => throw new InvalidOperationException("Unknown dialog preview.")
		};
		await dialog.ShowAsync(this);
	}

	private async void Toast_Click(object? sender, RoutedEventArgs e)
	{
		try
		{
			string? tag = (sender as Button)?.Tag as string;
			if (tag == "relax")
			{
				await NotificationHelper.ShowNotification();
				return;
			}

			ToastBuilder toast = new ToastBuilder().AddText("Nekosia developer test").AddText("A moment of inspiration.");
			if (tag == "image") toast.AddInlineImage(new Uri(Path.Combine(AppContext.BaseDirectory, "Resources", "Images", "catgirl.ico")));
			if (tag == "generated")
			{
				var visual = new Border
				{
					Width = 400, Height = 200,
					Background = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative), GradientStops = [new GradientStop(Colors.MediumPurple, 0), new GradientStop(Colors.LightPink, 1)] },
					Child = new TextBlock { Text = DateTime.Now.ToString("T", CultureInfo.CurrentCulture), FontSize = 32, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
				};
				visual.Measure(new Size(400, 200));
				visual.Arrange(new Rect(0, 0, 400, 200));
				using var bitmap = new RenderTargetBitmap(new PixelSize(400, 200));
				bitmap.Render(visual);
				string path = Path.Combine(Path.GetTempPath(), "nekosia_test_generated.png");
				bitmap.Save(path, PngBitmapEncoderOptions.Default);
				toast.AddInlineImage(new Uri(path));
			}

			toast.Show();
		}
		catch (Exception ex)
		{
			await Dialogs.NotificationFailed.ShowAsync(this, ex);
		}
	}

	private void Notification_Click(object? sender, RoutedEventArgs e)
	{
		if (Enum.TryParse((sender as Button)?.Tag as string, out NotificationWindow.NotificationType type)) NotificationWindow.Show(type.ToString(), "A test notification from developer tools.", type);
	}

	private async Task RefreshStatsAsync()
	{
		try
		{
			(int urlCount, int totalVisits, int faviconCount) = await Task.Run(BrowserHistoryRepository.GetHistoryStats);
			int count = await Task.Run(ImageIdsRepository.GetImageCount);

			static long Size(string name)
			{
				var file = new FileInfo(Path.Combine(Program.AppData, name));
				return file.Exists ? file.Length : 0;
			}

			txtTotalUrls.Text = urlCount.ToString(CultureInfo.CurrentCulture);
			txtTotalVisits.Text = totalVisits.ToString(CultureInfo.CurrentCulture);
			txtTotalFavicons.Text = faviconCount.ToString(CultureInfo.CurrentCulture);
			txtTotalImages.Text = count.ToString(CultureInfo.CurrentCulture);
			txtHistoryDbSize.Text = $"{Size("browser_history.db") / 1048576.0:F2} MB";
			txtImageDbSize.Text = $"{Size("ids.db") / 1048576.0:F2} MB";
		}
		catch (Exception ex)
		{
			Program.Logger.Error(ex, "Database statistics failed");
			await Dialogs.StatisticsFailed.ShowAsync(this, ex);
		}
	}

	private async void Stats_Click(object? sender, RoutedEventArgs e)
	{
		await RefreshStatsAsync();
	}

	private async void Export_Click(object? sender, RoutedEventArgs e)
	{
		try
		{
			IStorageFile? file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = "Export browsing history", SuggestedFileName = $"nekosia_history_{DateTime.Now:yyyyMMdd_HHmmss}.json", DefaultExtension = "json", FileTypeChoices = [new FilePickerFileType("JSON") { Patterns = ["*.json"] }] });
			if (file == null) return;
			List<HistoryEntry> history = await Task.Run(() => BrowserHistoryRepository.GetHistory(int.MaxValue));
			await using Stream stream = await file.OpenWriteAsync();
			stream.SetLength(0);
			await JsonSerializer.SerializeAsync(stream, history, ExportOptions);
			NotificationWindow.Show("History exported", $"{history.Count} entries saved.");
		}
		catch (Exception ex)
		{
			await Dialogs.ExportFailed.ShowAsync(this, ex);
		}
	}

	private async void Clear_Click(object? sender, RoutedEventArgs e)
	{
		if (!await Dialogs.ClearHistoryAndFavicons.ShowAsync(this)) return;
		try
		{
			await Task.Run(() =>
			{
				BrowserHistoryRepository.ClearHistory();
				BrowserHistoryRepository.ClearFavicons();
			});
			await RefreshStatsAsync();
		}
		catch (Exception ex)
		{
			await Dialogs.DatabaseClearFailed.ShowAsync(this, ex);
		}
	}

	private async Task LoadLogsAsync()
	{
		if (!_initialized) return;
		LogInfo.Text = "";
		try
		{
			string folder = Path.Combine(Program.AppData, "logs");
			string? path = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.log").OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault() : null;
			if (path == null)
			{
				Logs.Text = "No log files found.";
				return;
			}

			using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
			using var reader = new StreamReader(stream);
			string content = await reader.ReadToEndAsync();
			string? level = (Level.SelectedItem as ComboBoxItem)?.Tag as string;
			string[] lines = content.Split('\n', StringSplitOptions.RemoveEmptyEntries).Where(l => level == null || l.Contains($" {level} |", StringComparison.OrdinalIgnoreCase)).TakeLast(5000).ToArray();
			Logs.Text = lines.Length == 0 ? "No matching log entries." : string.Join('\n', lines);
			LogInfo.Text = $"{lines.Length:N0} lines · {Path.GetFileName(path)}";
			LogScroll.ScrollToEnd();
		}
		catch (Exception ex)
		{
			Logs.Text = ex.Message;
			Program.Logger.Error(ex, "Log loading failed");
		}
	}

	private async void Logs_Click(object? sender, RoutedEventArgs e)
	{
		await LoadLogsAsync();
	}

	private async void Level_Changed(object? sender, SelectionChangedEventArgs e)
	{
		await LoadLogsAsync();
	}

	private async void Tabs_Changed(object? sender, SelectionChangedEventArgs e)
	{
		if (!_initialized || e.Source != sender) return;
		if (tabLogs.IsSelected) await LoadLogsAsync();
		else if (tabDatabase.IsSelected) await RefreshStatsAsync();
		else if (tabSystemInfo.IsSelected) UpdateStatus();
	}

	private void Close_Click(object? sender, RoutedEventArgs e)
	{
		Close();
	}

	private async void Folder_Click(object? sender, RoutedEventArgs e)
	{
		try
		{
			string folder = Path.Combine(Program.AppData, "logs");
			Directory.CreateDirectory(folder);
			Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
		}
		catch (Exception ex)
		{
			await Dialogs.LogFolderFailed.ShowAsync(this, ex);
		}
	}

	private async void Copy_Click(object? sender, RoutedEventArgs e)
	{
		try
		{
			if (Clipboard is not { } clipboard) return;
			UpdateStatus();
			await clipboard.SetTextAsync($"{txtAppName.Text} {txtVersion.Text}\n.NET {txtDotNetVersion.Text}\n{txtOS.Text}\n{txtArchitecture.Text}\nApp: {txtWorkingDir.Text}\nData: {txtAppDataDir.Text}\nSession: {txtSessionId.Text}");
		}
		catch (Exception ex)
		{
			Program.Logger.Warn(ex, "Unable to copy system information");
		}
	}
}
