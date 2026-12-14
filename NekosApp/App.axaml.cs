using AnimeImages.Core;
using AnimeImages.Data.Repositories;
using AnimeImages.Helpers;
using AnimeImages.Services;
using AnimeImages.Views;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using NLog;

namespace AnimeImages;

public class App : Application
{
	private static bool _exiting;
	internal static MainWindow? Main => (Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow as MainWindow;

	public override void Initialize()
	{
		AvaloniaXamlLoader.Load(this);
	}

	public override void OnFrameworkInitializationCompleted()
	{
		if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
		{
			Dispatcher.UIThread.UnhandledException += (_, e) =>
			{
				e.Handled = true;
				ErrorWindow.ShowError("A user interface error occurred.", e.Exception, false);
			};
			TaskScheduler.UnobservedTaskException += (_, e) =>
			{
				Program.Logger.Error(e.Exception, "Unobserved background task exception");
				e.SetObserved();
			};
			var splash = new SplashScreen();
			desktop.MainWindow = splash;
			desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
			splash.Opened += async (_, _) => await StartAsync(desktop, splash);
			desktop.Exit += (_, _) =>
			{
				_exiting = true;
				Shutdown();
			};
			Desktop.Instance?.OnActivationRequested(() => Dispatcher.UIThread.Post(ActivateWindow));
		}

		base.OnFrameworkInitializationCompleted();
	}

	internal static void ActivateWindow()
	{
		if (Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime { MainWindow: { } window }) return;
		if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
		window.Activate();
	}

	private static async Task StartAsync(IClassicDesktopStyleApplicationLifetime desktop, SplashScreen splash)
	{
		try
		{
			splash.UpdateProgress(15, "Loading your session...");
			await Task.Run(SessionHelper.Initialize);
			splash.UpdateProgress(35, "Opening your library...");
			await Task.WhenAll(Task.Run(ImageIdsRepository.Initialize), Task.Run(BrowserHistoryRepository.Initialize));
			splash.UpdateProgress(60, "Restoring preferences...");
			await Task.Run(ConfigHelper.LoadConfig);
			splash.UpdateProgress(80, "Preparing your workspace...");
			var main = new MainWindow { Opacity = 0 };
			desktop.MainWindow = main;
			desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
			main.Show();
			await main.InitializeAsync();
			if (_exiting) return;
			if (Desktop.IsSmokeTest)
			{
				await main.SmokeTestAsync();
				Program.Logger.Info("Smoke test passed");
				desktop.Shutdown();
				return;
			}

			splash.UpdateProgress(100, "Ready!");
			await Task.Delay(200);
			splash.Close();
			main.Opacity = 1;
			if (ConfigHelper.GetSetting("AutoLoadImage", "True") == "True")
				await main.LoadInitialImageAsync();
			if (_exiting) return;
			if (Program.ShouldShowWelcomeWindow()) await new WelcomeWindow().ShowDialog(main);
			if (_exiting) return;
			string? oldVersion = Program.ShouldShowUpdateWindow();
			if (oldVersion != null) await new UpdatedWindow(oldVersion).ShowDialog(main);
			if (_exiting) return;
			NotificationHelper.StartNotificationTimer(main.OnNotificationClicked);
		}
		catch (Exception ex)
		{
			if (_exiting) return;
			if (Desktop.IsSmokeTest)
			{
				Program.Logger.Error(ex, "Smoke test failed");
				desktop.Shutdown(1);
				return;
			}

			splash.Close();
			desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
			Main?.Hide();
			string requirement = OperatingSystem.IsWindows() ? "the WebView2 Runtime is" : OperatingSystem.IsMacOS() ? "the system WebKit components are" : "WebKitGTK 4.1 or WPE WebKit is";
			ErrorWindow.ShowError($"Unable to start Nekosia. Check that {requirement} installed.", ex);
		}
	}

	private static void Shutdown()
	{
		NotificationHelper.StopNotificationTimer();
		try
		{
			if (ConfigHelper.GetSetting("ClearDataOnExit", "False") == "True")
			{
				BrowserHistoryRepository.ClearHistory();
				FaviconService.ClearCache();
			}

			if (ConfigHelper.GetSetting("ClearCacheOnExit", "False") == "True")
			{
				FaviconService.ClearCache();
				NekosiaService.ClearGradientCache();
			}
		}
		catch (Exception ex)
		{
			Program.Logger.Error(ex, "Exit cleanup failed");
		}
		finally
		{
			BrowserHistoryRepository.Shutdown();
			ImageIdsRepository.Shutdown();
			LogManager.Shutdown();
			Program.NekoHttpClient.Dispose();
		}
	}
}
