using AnimeImages.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using NLog;

namespace AnimeImages.Views;

public partial class ErrorWindow : Window
{
	private static bool _showing;
	private readonly bool _fatal;
	private readonly string _report;

	public ErrorWindow() : this("An unexpected error occurred.", null, false)
	{
	}

	internal ErrorWindow(string message, Exception? exception, bool fatal)
	{
		InitializeComponent();
		_fatal = fatal;
		Opened += (_, _) => Dialogs.PlaySound(DialogKind.Error);
		if (!fatal)
		{
			Title = "Error - Nekosia API";
			Headline.Text = "Something went wrong";
			Summary.Text = "The last action could not be completed. You can keep using the application.";
			CloseButton.Content = "Close";
			CloseButton.Classes.Remove("danger");
			ToolTip.SetTip(CloseButton, "Close this message");
		}

		Version.Text = $"Version {Program.VersionLabel}";
		Message.Text = message;
		txtExceptionType.Text = exception?.GetType().FullName ?? "No exception information available";
		Details.Text = exception == null ? "N/A" : exception.StackTrace ?? "Stack trace not available";
		_report = $"NEKOSIA API - ERROR REPORT\nVersion {Program.VersionLabel}\n{DateTimeOffset.Now:O}\n{Environment.OSVersion}\n.NET {Environment.Version}\n\n{message}\n\n{exception}";
		Closed += (_, _) =>
		{
			_showing = false;
			if (_fatal) (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown(1);
		};
	}

	public static void ShowError(string message, Exception? exception = null, bool fatal = true)
	{
		if (!Dispatcher.UIThread.CheckAccess())
		{
			Dispatcher.UIThread.Post(() => ShowError(message, exception, fatal));
			return;
		}

		Program.Logger?.Log(fatal ? LogLevel.Fatal : LogLevel.Error, exception, message);
		if (_showing) return;
		_showing = true;
		try
		{
			var window = new ErrorWindow(message, exception, fatal);
			if (App.Main is { IsVisible: true } main) window.Show(main);
			else window.Show();
		}
		catch (Exception ex)
		{
			_showing = false;
			Program.Logger?.Fatal(ex, "Error dialog failed");
			(Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown(1);
		}
	}

	private async void Copy_Click(object? sender, RoutedEventArgs e)
	{
		try
		{
			if (Clipboard is not { } clipboard) return;
			await clipboard.SetTextAsync(_report);
			if (sender is not Button button) return;
			Geometry? icon = CopyIcon.Data;
			string? label = CopyLabel.Text;
			CopyIcon.Data = FindIcon("IconCheck");
			CopyLabel.Text = "Copied!";
			button.IsEnabled = false;
			await Task.Delay(1000);
			CopyIcon.Data = icon;
			CopyLabel.Text = label;
			button.IsEnabled = true;
		}
		catch (Exception ex)
		{
			Program.Logger.Warn(ex, "Unable to copy error report");
		}
	}

	private Geometry FindIcon(string key)
	{
		return (Geometry)(this.FindResource(key) ?? throw new InvalidOperationException($"Missing resource: {key}"));
	}

	private void Close_Click(object? sender, RoutedEventArgs e)
	{
		Close();
	}
}
