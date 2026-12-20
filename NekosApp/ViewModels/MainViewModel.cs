using System.Windows.Input;
using AnimeImages.Core;
using AnimeImages.Models;
using AnimeImages.Services;
using Avalonia.Media;
using Microsoft.Data.Sqlite;

namespace AnimeImages.ViewModels;

public sealed class MainViewModel : ObservableObject, IDisposable
{
	private readonly CancellationTokenSource _lifetime = new();
	private readonly HashSet<Task> _operations = [];
	private IBrush _accent = new SolidColorBrush(Color.Parse("#1D3456"));
	private IBrush _accentForeground = Brushes.White;
	private string _anime = "Waiting...", _character = "Waiting...", _tags = "Waiting...", _copyright = "Waiting...";
	private bool _busy, _hasImage;
	private string _category = "Waiting...";
	private bool _disposed;
	private CancellationTokenSource? _request;
	private string _sourceDisplay = "Waiting...", _booruDisplay = "Waiting...";
	private string _status = "Choose a category to discover your next illustration.";

	public MainViewModel()
	{
		CategoryGroups = ImageCategory.Groups.Select(group => new CategoryGroupViewModel(group.Title,
			group.Rows.Select(row => new CategoryRowViewModel(row.Select(category => new CategoryButtonViewModel(category.Name,
				new AsyncCommand(_ => LoadAsync(category.Tag), ex => ReportError(ex, "Image command failed")))).ToArray())).ToArray())).ToArray();
	}

	internal NekosiaResponse? CurrentImage { get; private set; }
	internal CancellationToken Lifetime => _lifetime.Token;
	public Func<string, CancellationToken, Task>? DisplayPageAsync { get; set; }
	public IReadOnlyList<CategoryGroupViewModel> CategoryGroups { get; }
	public string Status
	{
		get => _status;
		private set => Set(ref _status, value);
	}
	public bool IsBusy
	{
		get => _busy;
		private set => Set(ref _busy, value);
	}
	public bool HasImage
	{
		get => _hasImage;
		private set => Set(ref _hasImage, value);
	}
	public string Category
	{
		get => _category;
		private set => Set(ref _category, value);
	}
	public string Anime
	{
		get => _anime;
		private set => Set(ref _anime, value);
	}
	public string Character
	{
		get => _character;
		private set => Set(ref _character, value);
	}
	public string Tags
	{
		get => _tags;
		private set => Set(ref _tags, value);
	}
	public string Copyright
	{
		get => _copyright;
		private set => Set(ref _copyright, value);
	}
	public IBrush Accent
	{
		get => _accent;
		private set => Set(ref _accent, value);
	}
	public IBrush AccentForeground
	{
		get => _accentForeground;
		private set => Set(ref _accentForeground, value);
	}
	public IBrush HeadingAccent => HasImage ? Accent : Brushes.White;
	public string SourceDisplay
	{
		get => _sourceDisplay;
		private set => Set(ref _sourceDisplay, value);
	}
	public string BooruDisplay
	{
		get => _booruDisplay;
		private set => Set(ref _booruDisplay, value);
	}
	public string? SourceUrl => CurrentImage?.Source?.Url;
	public string? ImageId => CurrentImage?.Id;
	public string? BooruTooltip => CurrentImage == null ? null : $"Create a Nekosia account to organize images into folders and leave comments. Image ID: {CurrentImage.Id}";

	public void Dispose()
	{
		if (_disposed) return;
		_disposed = true;
		_lifetime.Cancel();
		_request?.Cancel();
		_lifetime.Dispose();
	}

	public event Action<Exception>? OperationFailed;

	public Task LoadAsync(string category) => StartLoadAsync(category, null);

	internal Task DisplayAsync(NekosiaResponse response) => StartLoadAsync("", response);

	private Task StartLoadAsync(string category, NekosiaResponse? image)
	{
		if (_disposed || _lifetime.IsCancellationRequested) return Task.CompletedTask;
		Task operation = LoadCoreAsync(category, image);
		_operations.Add(operation);
		_ = RemoveWhenCompleteAsync(operation);
		return operation;
	}

	private async Task RemoveWhenCompleteAsync(Task operation)
	{
		try
		{
			await operation;
		}
		finally
		{
			_operations.Remove(operation);
		}
	}

	private async Task LoadCoreAsync(string category, NekosiaResponse? image)
	{
		_request?.Cancel();
		using var request = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
		_request = request;
		IsBusy = true;
		Status = "Finding a little inspiration...";
		string context = image == null ? "Image API request failed" : "Notification image validation failed";
		try
		{
			NekosiaResponse response = image == null
				? await NekosiaService.FetchAsync(category, request.Token)
				: NekosiaService.Validate(image);
			request.Token.ThrowIfCancellationRequested();
			context = "Image preview creation failed";
			string url = await NekosiaService.CreateImagePageAsync(response, request.Token);
			request.Token.ThrowIfCancellationRequested();
			context = "Image browser display failed";
			if (DisplayPageAsync != null) await DisplayPageAsync(url, request.Token);
			request.Token.ThrowIfCancellationRequested();
			context = "Image details update failed";
			UpdateImage(response);
		}
		catch (OperationCanceledException) when (request.IsCancellationRequested)
		{
		}
		catch (Exception ex)
		{
			ReportError(ex, ex is SqliteException ? "Image collection save failed" : context);
		}
		finally
		{
			if (ReferenceEquals(_request, request))
			{
				_request = null;
				IsBusy = false;
			}
		}
	}

	private void UpdateImage(NekosiaResponse response)
	{
		CurrentImage = response;
		Category = response.Category?.ToUpperInvariant() ?? "-";
		Anime = response.Anime?.Title ?? "-";
		Character = response.Anime?.Character ?? "-";
		Tags = response.Tags is { Length: > 0 } ? string.Join(", ", response.Tags) : "-";
		Copyright = response.Attribution?.Copyright ?? "Nekosia API does not claim copyright over the illustrations.";
		SourceDisplay = response.Source?.Url is { } source
			? source.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? source[8..]
			: source.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ? source[7..] : source
			: "N/A";
		BooruDisplay = "View in Nekosia Booru (recommended)";
		if (Color.TryParse(response.Colors?.Main, out Color color))
		{
			Accent = new SolidColorBrush(color);
			AccentForeground = 0.299 * color.R + 0.587 * color.G + 0.114 * color.B > 128 ? Brushes.Black : Brushes.White;
		}

		HasImage = true;
		Raise(nameof(HeadingAccent));
		Raise(nameof(SourceUrl));
		Raise(nameof(ImageId));
		Raise(nameof(BooruTooltip));
		Status = "Ready for another discovery.";
	}

	internal void ReportError(Exception ex, string context)
	{
		Program.Logger.Error(ex, context);
		if (_disposed || _lifetime.IsCancellationRequested) return;
		Status = ex is TaskCanceledException or TimeoutException ? "The request timed out. Try again." : $"Unable to load image: {ex.Message}";
		OperationFailed?.Invoke(ex);
	}

	public async Task StopAsync()
	{
		_lifetime.Cancel();
		_request?.Cancel();
		await Task.WhenAll(_operations.ToArray());
	}
}

public sealed record CategoryGroupViewModel(string Title, IReadOnlyList<CategoryRowViewModel> Rows);

public sealed record CategoryRowViewModel(IReadOnlyList<CategoryButtonViewModel> Buttons);

public sealed record CategoryButtonViewModel(string Name, ICommand Command);
