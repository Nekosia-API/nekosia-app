using System.Diagnostics.CodeAnalysis;
using AnimeImages.Data.Repositories;
using AnimeImages.ViewModels;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace AnimeImages.Views;

[SuppressMessage("Design", "CA1001", Justification = "The view model is disposed when the window closes.")]
public partial class HistoryWindow : Window
{
	private readonly HistoryViewModel _model = new();

	public HistoryWindow()
	{
		InitializeComponent();
		DataContext = _model;
		Opened += async (_, _) => await ReloadAsync();
		Closed += (_, _) => _model.Dispose();
	}

	private async Task ReloadAsync()
	{
		try
		{
			await _model.LoadAsync();
		}
		catch (Exception ex)
		{
			await Dialogs.LoadHistoryFailed.ShowAsync(this, ex);
		}
	}

	private static void Open(string url)
	{
		App.Main?.NavigateToUrl(url);
		App.Main?.Activate();
	}

	private void Entry_Click(object? sender, RoutedEventArgs e)
	{
		if (sender is Control { DataContext: HistoryItem item }) Open(item.Url);
	}

	private void List_KeyDown(object? sender, KeyEventArgs e)
	{
		if (e.Key == Key.Enter && HistoryList.SelectedItem is HistoryItem item)
		{
			Open(item.Url);
			e.Handled = true;
		}
	}

	private async void Refresh_Click(object? sender, RoutedEventArgs e)
	{
		await ReloadAsync();
	}

	private async void Clear_Click(object? sender, RoutedEventArgs e)
	{
		if (!await Dialogs.ClearHistory.ShowAsync(this)) return;
		try
		{
			await Task.Run(BrowserHistoryRepository.ClearHistory);
			await ReloadAsync();
		}
		catch (Exception ex)
		{
			await Dialogs.ClearHistoryFailed.ShowAsync(this, ex);
		}
	}
}
