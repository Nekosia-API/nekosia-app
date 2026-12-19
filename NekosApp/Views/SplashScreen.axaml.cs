using AnimeImages.Core;
using AnimeImages.Helpers;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace AnimeImages.Views;

public partial class SplashScreen : Window
{
	private readonly Bitmap _background;

	public SplashScreen()
	{
		InitializeComponent();
		progressBar.Transitions = new Transitions { new DoubleTransition { Property = WidthProperty, Duration = TimeSpan.FromMilliseconds(250), Easing = new QuadraticEaseOut() } };
		btnClose.Transitions = new Transitions { new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(50) } };
		txtVersion.Text = $"Version {Program.VersionLabel}";
		string image = DateTime.Now.Hour is >= 6 and < 18 ? "day.jpg" : "night.jpg";
		_background = ImageHelper.LoadBitmapImage(new Uri($"avares://Nekosia API/Resources/Images/{image}"));
		splashImage.Source = _background;
		Closed += (_, _) => _background.Dispose();
	}

	public void UpdateProgress(double progress, string status)
	{
		if (!Dispatcher.UIThread.CheckAccess())
		{
			Dispatcher.UIThread.Post(() => UpdateProgress(progress, status));
			return;
		}

		txtStatus.Text = status;
		txtProgress.Text = $"{Math.Clamp(progress, 0, 100):0}%";
		if (progress >= 75)
		{
			btnClose.IsVisible = true;
			btnClose.Opacity = 1;
		}

		progressBar.Width = Math.Max(0, (Width - 80) * Math.Clamp(progress, 0, 100) / 100);
	}

	private void BtnClose_Click(object? sender, RoutedEventArgs e)
	{
		if (btnClose.IsVisible) Close();
	}
}
