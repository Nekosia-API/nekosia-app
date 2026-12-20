using System.Net;
using System.Runtime.Versioning;
using System.Text.Json;
using AnimeImages.Core;
using AnimeImages.Helpers;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using Microsoft.Web.WebView2.Core;

namespace AnimeImages.Views.Controls;

[Flags]
public enum BrowserData
{
	None = 0,
	History = 1,
	Cache = 2,
	Cookies = 4,
	All = History | Cache | Cookies
}

public sealed record BrowserNavigationResult(bool IsSuccess, bool IsCanceled, string Status, int HttpStatusCode = 0)
{
	internal void EnsureImageNavigationSucceeded()
	{
		if (!IsSuccess && !IsCanceled) throw new ImageNavigationException(this);
	}
}

internal sealed class ImageNavigationException(BrowserNavigationResult result)
	: InvalidOperationException($"Image navigation failed: {result.Status}")
{
	internal BrowserNavigationResult Result { get; } = result;
}

public sealed class BrowserHost : Decorator
{
	private const int MaxRestarts = 3;
	private const string KeyMessagePrefix = "nekosia-key:";

	// The native browser control does not forward key presses to Avalonia
	private const string KeyForwardingScript = """
	                                           (() => {
	                                           	if (window.nekosiaKeys) return;
	                                           	window.nekosiaKeys = true;
	                                           	addEventListener('keydown', e => {
	                                           		const alt = e.altKey && (e.key === 'ArrowLeft' || e.key === 'ArrowRight');
	                                           		if (!alt && !['Escape', 'F5', 'F12'].includes(e.key)) return;
	                                           		e.preventDefault();
	                                           		e.stopImmediatePropagation();
	                                           		invokeCSharpAction('nekosia-key:' + e.key);
	                                           	}, true);
	                                           })()
	                                           """;
	private static readonly TimeSpan RestartWindow = TimeSpan.FromMinutes(1);

	private long _firstRestart;
	private TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
	private string? _requested;
	private int _restarts;
	private string? _restoreUrl;
	private bool? _shown;
	private TopLevel? _topLevel;
	private NativeWebView _view = null!;

	public BrowserHost()
	{
		CreateView();
	}

	public string UserAgentProduct { get; set; } = "NekosiaBrowser";
	public Task Ready => _ready.Task;
	public bool IsReady => _ready.Task.IsCompletedSuccessfully;
	public string Source { get; private set; } = "about:blank";
	public string UserAgent { get; private set; } = "Unavailable";
	public bool CanGoBack => IsReady && _view.CanGoBack;
	public bool CanGoForward => IsReady && _view.CanGoForward;
	[SupportedOSPlatformGuard("windows")] public bool HasWebView2 => OperatingSystem.IsWindows() && WebView2 != null;
	public CoreWebView2? WebView2 { [SupportedOSPlatform("windows")] get; private set; }

	public event EventHandler? BrowserReady;
	public event EventHandler<WebViewNavigationStartingEventArgs>? NavigationStarting;
	public event EventHandler<BrowserNavigationResult>? NavigationCompleted;
	public event EventHandler<Uri>? NewWindowRequested;
	public event EventHandler<KeyEventArgs>? BrowserKeyDown;

	public void Navigate(string url)
	{
		_view.Navigate(new Uri(url));
	}

	public void GoBack()
	{
		if (CanGoBack) _view.GoBack();
	}

	public void GoForward()
	{
		if (CanGoForward) _view.GoForward();
	}

	public void Reload()
	{
		if (IsReady) _view.Refresh();
	}

	public void Stop()
	{
		if (IsReady) _view.Stop();
	}

	public void OpenDevTools()
	{
		if (HasWebView2) WebView2!.OpenDevToolsWindow();
	}

	public async Task<string> ExecuteScriptAsync(string script)
	{
		if (!IsReady) return "";
		string result = await _view.InvokeScript(script) ?? "";
		// WebView2 returns JSON, WebKit returns the raw value
		return result.StartsWith('"') ? JsonSerializer.Deserialize<string>(result) ?? "" : result;
	}

	public async Task<string> GetTitleAsync()
	{
		return HasWebView2 ? WebView2!.DocumentTitle : await ExecuteScriptAsync("document.title");
	}

	public async Task<bool> ClearDataAsync(BrowserData data)
	{
		if (data == BrowserData.None) return true;
		if (!IsReady) return false;
		if (HasWebView2)
		{
			if (data == BrowserData.All)
			{
				await WebView2!.Profile.ClearBrowsingDataAsync();
				return true;
			}

			CoreWebView2BrowsingDataKinds kinds = 0;
			if (data.HasFlag(BrowserData.History)) kinds |= CoreWebView2BrowsingDataKinds.BrowsingHistory;
			if (data.HasFlag(BrowserData.Cache)) kinds |= CoreWebView2BrowsingDataKinds.DiskCache | CoreWebView2BrowsingDataKinds.CacheStorage;
			if (data.HasFlag(BrowserData.Cookies)) kinds |= CoreWebView2BrowsingDataKinds.Cookies;
			await WebView2!.Profile.ClearBrowsingDataAsync(kinds);
			return true;
		}

		if (data.HasFlag(BrowserData.Cookies))
		{
			if (_view.TryGetCookieManager() is not { } manager) return false;
			foreach (Cookie cookie in await manager.GetCookiesAsync())
				manager.DeleteCookie(cookie);
		}

		return (data & (BrowserData.History | BrowserData.Cache)) == 0;
	}

	private void CreateView()
	{
		var view = new NativeWebView { Background = Brushes.Black };
		// WPE has no ephemeral mode
		if (OperatingSystem.IsLinux() && ClearsDataOnExit()) view.AdapterPreference = [WebViewAdapterType.WebKitGtk];
		view.EnvironmentRequested += OnEnvironmentRequested;
		view.AdapterCreated += OnAdapterCreated;
		view.AdapterDestroyed += OnAdapterDestroyed;
		view.NavigationStarted += OnNavigationStarted;
		view.NavigationCompleted += OnViewNavigationCompleted;
		view.NewWindowRequested += OnNewWindowRequested;
		view.WebMessageReceived += OnWebMessageReceived;
		view.ProcessTerminated += OnViewProcessTerminated;
		_view = view;
		Child = view;
	}

	private static bool ClearsDataOnExit()
	{
		return ConfigHelper.GetSetting("ClearDataOnExit", "False") == "True" ||
		       ConfigHelper.GetSetting("ClearCacheOnExit", "False") == "True";
	}

	private void OnEnvironmentRequested(object? sender, WebViewEnvironmentRequestedEventArgs e)
	{
		e.EnableDevTools = ConfigHelper.GetSetting("EnableDevTools", "False") == "True";
		// Only WebView2 can clear its cache, so other engines keep nothing on disk when cleanup on exit is enabled
		bool ephemeral = ClearsDataOnExit();
		string product = $"{UserAgentProduct}/{Program.AppVersion}";
		string data = Path.Combine(Program.AppData, "webview-data");
		string cache = Path.Combine(Program.AppData, "webview-cache");
		switch (e)
		{
			case WindowsWebView2EnvironmentRequestedEventArgs windows:
				windows.UserDataFolder = Program.AppData;
				break;
			case AppleWKWebViewEnvironmentRequestedEventArgs apple:
				apple.ApplicationNameForUserAgent = product;
				apple.NonPersistentDataStore = ephemeral;
				break;
			case GtkWebViewEnvironmentRequestedEventArgs gtk:
				gtk.ApplicationNameForUserAgent = product;
				gtk.EphemeralDataManager = ephemeral;
				gtk.BaseDataDirectory = data;
				gtk.BaseCacheDirectory = cache;
				break;
			case LinuxWpeWebViewEnvironmentRequestedEventArgs wpe:
				wpe.DataDirectory = data;
				wpe.CacheDirectory = cache;
				break;
		}
	}

	private void OnAdapterCreated(object? sender, WebViewAdapterEventArgs e)
	{
		if (!ReferenceEquals(sender, _view)) return;
		try
		{
			if (OperatingSystem.IsWindows() && e.TryGetPlatformHandle() is IWindowsWebView2PlatformHandle handle)
				ConfigureWebView2(handle.CoreWebView2);
			_ready.TrySetResult();
			_shown = null;
			SyncVisibility();
			BrowserReady?.Invoke(this, EventArgs.Empty);
			if (_restoreUrl is { } url) Navigate(url);
			_restoreUrl = null;
		}
		catch (Exception ex)
		{
			Program.Logger.Error(ex, "Unable to initialize the browser");
			_ready.TrySetException(ex);
		}
	}

	[SupportedOSPlatform("windows")]
	private void ConfigureWebView2(nint handle)
	{
		var core = CoreWebView2.CreateFromComICoreWebView2(handle);
		core.Settings.UserAgent += $" {UserAgentProduct}/{Program.AppVersion}";
		core.Settings.AreDevToolsEnabled = false;
		core.Settings.IsStatusBarEnabled = false;
		core.Settings.AreHostObjectsAllowed = false;
		core.Settings.IsPasswordAutosaveEnabled = false;
		core.Settings.IsGeneralAutofillEnabled = false;
		core.NavigationCompleted += OnCoreNavigationCompleted;
		core.ProcessFailed += OnCoreProcessFailed;
		core.SourceChanged += (_, _) => Source = core.Source;
		UserAgent = core.Settings.UserAgent;
		WebView2 = core;
	}

	private void OnAdapterDestroyed(object? sender, WebViewAdapterEventArgs e)
	{
		if (ReferenceEquals(sender, _view)) ResetState();
	}

	private void ResetState()
	{
		WebView2 = null;
		_shown = null;
		_ready.TrySetCanceled();
		_ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
	}

	private void OnNavigationStarted(object? sender, WebViewNavigationStartingEventArgs e)
	{
		NavigationStarting?.Invoke(this, e);
		if (!e.Cancel) _requested = e.Request?.AbsoluteUri;
	}

	// WebView2 reports completion through its own event, which includes the error status
	private void OnViewNavigationCompleted(object? sender, WebViewNavigationCompletedEventArgs e)
	{
		if (HasWebView2 || !ReferenceEquals(sender, _view)) return;
		string? url = (e.Request ?? _view.Source)?.AbsoluteUri;
		if (url != null && e.IsSuccess) Source = url;
		bool canceled = !e.IsSuccess && url != _requested;
		Complete(new BrowserNavigationResult(e.IsSuccess, canceled, e.IsSuccess ? "Success" : "Navigation failed"));
	}

	[SupportedOSPlatform("windows")]
	private void OnCoreNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
	{
		if (WebView2 == null) return;
		Source = WebView2.Source;
		Complete(new BrowserNavigationResult(e.IsSuccess,
			e.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled, e.WebErrorStatus.ToString(), e.HttpStatusCode));
	}

	private async void Complete(BrowserNavigationResult result)
	{
		try
		{
			if (result.IsSuccess)
			{
				await ExecuteScriptAsync(KeyForwardingScript);
				if (!HasWebView2) UserAgent = await ExecuteScriptAsync("navigator.userAgent");
			}
		}
		catch (Exception ex)
		{
			Program.Logger.Warn(ex, "Unable to prepare the loaded page");
		}

		NavigationCompleted?.Invoke(this, result);
	}

	private void OnNewWindowRequested(object? sender, WebViewNewWindowRequestedEventArgs e)
	{
		e.Handled = true;
		// The host navigation is not restricted like a page is, so a website must not be able to open local or network files
		if (e.Request is { } uri && (!uri.IsFile || Source.StartsWith("file:", StringComparison.OrdinalIgnoreCase)))
			NewWindowRequested?.Invoke(this, uri);
	}

	private void OnWebMessageReceived(object? sender, WebMessageReceivedEventArgs e)
	{
		if (e.Body is not { } body || !body.StartsWith(KeyMessagePrefix, StringComparison.Ordinal)) return;
		(Key key, KeyModifiers modifiers) = body[KeyMessagePrefix.Length..] switch
		{
			"Escape" => (Key.Escape, KeyModifiers.None),
			"F5" => (Key.F5, KeyModifiers.None),
			"F12" => (Key.F12, KeyModifiers.None),
			"ArrowLeft" => (Key.Left, KeyModifiers.Alt),
			"ArrowRight" => (Key.Right, KeyModifiers.Alt),
			_ => (Key.None, KeyModifiers.None)
		};
		if (key == Key.None) return;
		Dispatcher.UIThread.Post(() => BrowserKeyDown?.Invoke(this, new KeyEventArgs { Key = key, KeyModifiers = modifiers }));
	}

	private void OnViewProcessTerminated(object? sender, WebViewProcessTerminatedEventArgs e)
	{
		if (HasWebView2 || sender is not NativeWebView view) return;
		Program.Logger.Warn("Browser process terminated: {Reason}", e.Reason);
		Dispatcher.UIThread.Post(() => Recover(view, false));
	}

	[SupportedOSPlatform("windows")]
	private void OnCoreProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
	{
		CoreWebView2ProcessFailedKind kind = e.ProcessFailedKind;
		Program.Logger.Warn("WebView2 process failed: {Kind}, {Reason}", kind, e.Reason);
		if (kind is not (CoreWebView2ProcessFailedKind.BrowserProcessExited or CoreWebView2ProcessFailedKind.RenderProcessExited)) return;
		NativeWebView view = _view;
		Dispatcher.UIThread.Post(() => Recover(view, kind == CoreWebView2ProcessFailedKind.RenderProcessExited));
	}

	private void Recover(NativeWebView view, bool reloadOnly)
	{
		if (!ReferenceEquals(view, _view)) return;
		if (_restarts == 0 || Environment.TickCount64 - _firstRestart > RestartWindow.TotalMilliseconds)
		{
			_restarts = 0;
			_firstRestart = Environment.TickCount64;
		}

		if (++_restarts > MaxRestarts)
		{
			Program.Logger.Error("The browser keeps failing, automatic recovery stopped");
			return;
		}

		if (reloadOnly)
		{
			Reload();
			return;
		}

		_restoreUrl = Source == "about:blank" ? null : Source;
		ResetState();
		CreateView();
	}

	protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
	{
		base.OnAttachedToVisualTree(e);
		_topLevel = TopLevel.GetTopLevel(this);
		LayoutUpdated += OnLayoutUpdated;
		if (_topLevel is Window window) window.PropertyChanged += OnWindowPropertyChanged;
	}

	protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
	{
		LayoutUpdated -= OnLayoutUpdated;
		if (_topLevel is Window window) window.PropertyChanged -= OnWindowPropertyChanged;
		_topLevel = null;
		base.OnDetachedFromVisualTree(e);
	}

	private void OnLayoutUpdated(object? sender, EventArgs e)
	{
		SyncVisibility();
	}

	private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
	{
		if (e.Property == Window.WindowStateProperty) SyncVisibility();
	}

	private async void SyncVisibility()
	{
		if (!IsReady) return;
		bool shown = IsEffectivelyVisible && _topLevel is not Window { WindowState: WindowState.Minimized };
		if (_shown == shown) return;
		_shown = shown;
		try
		{
			if (HasWebView2) WebView2!.IsMuted = !shown;
			else if (!shown) await ExecuteScriptAsync("document.querySelectorAll('video, audio').forEach(media => media.pause())");
		}
		catch (Exception ex)
		{
			Program.Logger.Debug(ex, "Unable to sync browser visibility");
		}
	}
}
