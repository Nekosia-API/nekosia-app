using System.Diagnostics;
using System.Globalization;
using AnimeImages.Core;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AnimeImages.Views;

public partial class UpdatedWindow : Window
{
	public UpdatedWindow() : this(null)
	{
	}

	public UpdatedWindow(string? oldVersion)
	{
		InitializeComponent();
		if (!Program.IsStorePackage)
		{
			ReleaseNotes.Text = "Visit the GitHub releases page to see what changed in this release.";
			StoreButton.Content = "View releases";
		}

		Header.Text = string.Format(CultureInfo.CurrentCulture, Header.Text!, $"v{oldVersion ?? "Unknown"} → v{Program.AppVersion}");
	}

	private void Continue_Click(object? sender, RoutedEventArgs e)
	{
		Close();
	}

	private void Booru_Click(object? sender, RoutedEventArgs e)
	{
		Close();
		App.Main?.NavigateToUrl("https://nekosia.cat/booru");
	}

	private async void Store_Click(object? sender, RoutedEventArgs e)
	{
		try
		{
			string url = Program.IsStorePackage ? "ms-windows-store://pdp/?ProductId=9NZ8KH3V9VGB" : "https://github.com/Nekosia-API/nekosia-app/releases";
			Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
		}
		catch (Exception ex)
		{
			await Dialogs.ReleasePageFailed.ShowAsync(this, ex);
		}
	}
}
