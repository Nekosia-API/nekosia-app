using System.Diagnostics.CodeAnalysis;
using AnimeImages.Core;
using AnimeImages.Data.Repositories;
using AnimeImages.Helpers;
using AnimeImages.Services;
using AnimeImages.ViewModels;
using AnimeImages.Views.Controls;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Colors = Avalonia.Media.Colors;

namespace AnimeImages.Views;

[SuppressMessage("Design", "CA1001", Justification = "The view model is disposed when the window closes.")]
public partial class MainWindow : Window
{
	private const string PendingClearKey = "PendingBrowserDataClear";
	private static readonly Cursor BusyCursor = new(StandardCursorType.Wait);
	private readonly MainViewModel _model = new();
	private bool _closePending;
	private bool _closing;
	private HistoryWindow? _history;
	private string? _lastHistoryUrl;
#if DEBUG
	private string _sequence = "";
#endif
	public MainWindow()
	{
		InitializeComponent();
		DataContext = _model;
		Title = $"Nekosia App v{Program.AppVersion}";
		_model.DisplayPageAsync = DisplayPageAsync;
		_model.OperationFailed += async ex => await Dialogs.ImageFailed.ShowAsync(this, ex);
		_model.PropertyChanged += (_, e) =>
		{
			if (e.PropertyName == nameof(MainViewModel.IsBusy)) Cursor = _model.IsBusy ? BusyCursor : Cursor.Default;
			else if (e.PropertyName is nameof(MainViewModel.Accent) or nameof(MainViewModel.AccentForeground)) ApplyAccent();
		};
		ApplyAccent();
		ExternalBrowser.CloseRequested += (_, _) => CloseBrowser();
		ImageBrowser.NavigationCompleted += ImageNavigationCompleted;
		ImageBrowser.NewWindowRequested += (_, uri) => NavigateToUrl(uri.AbsoluteUri);
		ImageBrowser.NavigationStarting += (_, e) =>
		{
			if (e.Request is { Scheme: "http" or "https" } uri && !NekosiaService.OpensInImageBrowser(uri))
			{
				e.Cancel = true;
				NavigateToUrl(uri.AbsoluteUri);
			}
		};
		ImageBrowser.BrowserKeyDown += (_, e) => HandleKey(e);
		KeyDown += (_, e) => HandleKey(e);
		Closing += OnClosing;
		Closed += (_, _) =>
		{
			NotificationHelper.StopNotificationTimer();
			_model.Dispose();
		};
	}

	private void ApplyAccent()
	{
		if (_model.Accent is not ISolidColorBrush { Color: var color }) return;
		Resources["AccentPrimary"] = _model.Accent;
		Resources["AccentHover"] = new SolidColorBrush(Blend(color, Colors.White, 0.18));
		Resources["AccentPressed"] = new SolidColorBrush(Blend(color, Colors.Black, 0.18));
		Resources["AccentForeground"] = _model.AccentForeground;
	}

	private static Color Blend(Color color, Color target, double amount)
	{
		return Color.FromRgb(
			(byte)(color.R + (target.R - color.R) * amount),
			(byte)(color.G + (target.G - color.G) * amount),
			(byte)(color.B + (target.B - color.B) * amount));
	}

	public async Task InitializeAsync()
	{
		ImageBrowser.IsVisible = true;
		await ImageBrowser.Ready.WaitAsync(TimeSpan.FromSeconds(30));
		if (ConfigHelper.GetSetting(PendingClearKey, "False") != "True") return;
		try
		{
			await ClearBrowserDataOnExitAsync();
			ConfigHelper.SetSetting(PendingClearKey, "False");
		}
		catch (Exception ex)
		{
			Program.Logger.Error(ex, "Deferred browser cleanup failed");
		}
	}

	internal async Task SmokeTestAsync()
	{
		var completed = new TaskCompletionSource<BrowserNavigationResult>();
		ImageBrowser.NavigationCompleted += (_, result) =>
		{
			if (ImageBrowser.Source != "about:blank") completed.TrySetResult(result);
		};
		ImageBrowser.Navigate(new Uri(Program.WelcomePage).AbsoluteUri);
		BrowserNavigationResult page = await completed.Task.WaitAsync(TimeSpan.FromSeconds(30));
		if (!page.IsSuccess) throw new InvalidOperationException($"Unable to load a local page: {page.Status}");
	}

	public Task LoadInitialImageAsync(string? category = null)
	{
		return _model.LoadAsync(category ?? ConfigHelper.GetSetting("DefaultCategory"));
	}

	private async Task DisplayPageAsync(string url, CancellationToken cancellationToken)
	{
		cancellationToken.ThrowIfCancellationRequested();
		ImageBrowser.IsVisible = true;
		await ImageBrowser.Ready.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
		cancellationToken.ThrowIfCancellationRequested();
		CloseBrowser();
		ImageBrowser.Navigate(url);
	}

	private async void OnClosing(object? sender, WindowClosingEventArgs e)
	{
		if (_closing) return;
		if (e.CloseReason == WindowCloseReason.OSShutdown)
		{
			_closing = true;
			_model.Dispose();
			if (ExitClearData() != BrowserData.None) ConfigHelper.SetSetting(PendingClearKey, "True");
			return;
		}

		e.Cancel = true;
		if (_closePending) return;
		_closePending = true;
		IsEnabled = false;
		NotificationHelper.StopNotificationTimer();
		try
		{
			await _model.StopAsync();
			await ClearBrowserDataOnExitAsync();
		}
		catch (Exception ex)
		{
			Program.Logger.Error(ex, "Browser cleanup on exit failed");
		}
		finally
		{
			_closing = true;
			Dispatcher.UIThread.Post(Close);
		}
	}

	private static BrowserData ExitClearData()
	{
		BrowserData data = BrowserData.None;
		if (ConfigHelper.GetSetting("ClearDataOnExit", "False") == "True") data |= BrowserData.History;
		if (ConfigHelper.GetSetting("ClearCacheOnExit", "False") == "True") data |= BrowserData.Cache;
		return data;
	}

	private async Task ClearBrowserDataOnExitAsync()
	{
		BrowserData data = ExitClearData();
		await ImageBrowser.ClearDataAsync(data);
		await ExternalBrowser.Host.ClearDataAsync(data);
	}

	private async void ImageNavigationCompleted(object? sender, BrowserNavigationResult e)
	{
		if (_closePending || _closing) return;
		try
		{
			BackButton.IsEnabled = ImageBrowser.CanGoBack;
			ForwardButton.IsEnabled = ImageBrowser.CanGoForward;
			e.EnsureImageNavigationSucceeded();
			if (e.IsCanceled) return;
		}
		catch (Exception ex)
		{
			_model.ReportError(ex, "Image navigation failed");
			return;
		}

		try
		{
			string url = ImageBrowser.Source;
			if (url == "about:blank" || url.Equals(_lastHistoryUrl, StringComparison.OrdinalIgnoreCase)) return;
			_lastHistoryUrl = url;
			string title = await ImageBrowser.GetTitleAsync();
			if (_closePending || _closing) return;
			long id = await Task.Run(() => BrowserHistoryRepository.AddVisit(url, title));
			if (id > 0 && !_closePending && !_closing) await FaviconService.GetAsync(url, id);
		}
		catch (Exception ex)
		{
			Program.Logger.Error(ex, "Image browser history update failed");
		}
	}

	public async void NavigateToUrl(string url)
	{
		if (_closePending || _closing) return;
		CancellationToken lifetime = _model.Lifetime;
		try
		{
			string? resolved = NekosiaService.ResolveHistoryUrl(url);
			if (resolved == null || !Uri.TryCreate(resolved, UriKind.Absolute, out Uri? uri) ||
			    (uri.Scheme is not ("https" or "http" or "file")))
				throw new InvalidOperationException("This address cannot be opened in Nekosia.");
			if (NekosiaService.OpensInImageBrowser(uri))
			{
				await DisplayPageAsync(uri.AbsoluteUri, lifetime);
				return;
			}

			ExternalBrowser.IsVisible = true;
			Workspace.IsVisible = false;
			ExternalBrowser.Navigate(uri.AbsoluteUri);
		}
		catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
		{
			return;
		}
		catch (Exception ex)
		{
			_model.ReportError(ex, "Opening address failed");
		}
	}

	private void CloseBrowser()
	{
		ExternalBrowser.IsVisible = false;
		Workspace.IsVisible = true;
		Title = $"Nekosia App v{Program.AppVersion}";
	}

	private void Back_Click(object? sender, RoutedEventArgs e)
	{
		ImageBrowser.GoBack();
	}

	private void Forward_Click(object? sender, RoutedEventArgs e)
	{
		ImageBrowser.GoForward();
	}

	private void Reload_Click(object? sender, RoutedEventArgs e)
	{
		ImageBrowser.Reload();
	}

	internal SettingsWindow CreateSettingsWindow()
	{
		return new SettingsWindow(ImageBrowser, ExternalBrowser.Host);
	}

	private async void Settings_Click(object? sender, RoutedEventArgs e)
	{
		await CreateSettingsWindow().ShowDialog(this);
	}

	private void History_Click(object? sender, RoutedEventArgs e)
	{
		if (_history == null)
		{
			_history = new HistoryWindow();
			_history.Closed += (_, _) => _history = null;
			_history.Show(this);
		}

		if (_history.WindowState == WindowState.Minimized) _history.WindowState = WindowState.Normal;
		_history.Activate();
	}

	private async void Collection_Click(object? sender, RoutedEventArgs e)
	{
		try
		{
			string? url = await NekosiaService.CreateCollectionPageAsync();
			if (_closePending || _closing) return;
			if (url == null) await Dialogs.EmptyCollection.ShowAsync(this);
			else NavigateToUrl(url);
		}
		catch (Exception ex)
		{
			_model.ReportError(ex, "Opening image collection failed");
		}
	}

	private void Source_Click(object? sender, RoutedEventArgs e)
	{
		if (_model.CurrentImage?.Source?.Url is { } url) NavigateToUrl(url);
	}

	private void Booru_Click(object? sender, RoutedEventArgs e)
	{
		if (_model.CurrentImage is { } image) NavigateToUrl(NekosiaService.BooruUrl(image));
	}

	internal async void OnNotificationClicked()
	{
		if (_closePending || _closing) return;
		try
		{
			if (NotificationHelper.LastImage is { } image) await _model.DisplayAsync(image);
			else await LoadInitialImageAsync();
		}
		catch (Exception ex)
		{
			_model.ReportError(ex, "Opening notification image failed");
		}
	}

	private void HandleKey(KeyEventArgs e)
	{
		if (e.Key == Key.Escape && ExternalBrowser.IsVisible)
		{
			CloseBrowser();
			e.Handled = true;
		}
		else if (e.Key == Key.F5)
		{
			ImageBrowser.Reload();
			e.Handled = true;
		}
		else if (e.Key == Key.Left && e.KeyModifiers.HasFlag(KeyModifiers.Alt))
		{
			Back_Click(this, new RoutedEventArgs());
			e.Handled = true;
		}
		else if (e.Key == Key.Right && e.KeyModifiers.HasFlag(KeyModifiers.Alt))
		{
			Forward_Click(this, new RoutedEventArgs());
			e.Handled = true;
		}
		else if (e.Key == Key.F12 && ConfigHelper.GetSetting("EnableDevTools", "False") == "True")
		{
			ImageBrowser.OpenDevTools();
			e.Handled = true;
		}
#if DEBUG
		_sequence += e.Key.ToString();
		if (_sequence.Length > 30) _sequence = _sequence[^30..];
		if (_sequence.EndsWith("DEVNEKOSIA", StringComparison.OrdinalIgnoreCase))
		{
			_sequence = "";
			new DevToolsWindow().Show(this);
		}
#endif
	}
}
