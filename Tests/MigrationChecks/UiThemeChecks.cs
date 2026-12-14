using Avalonia;
using Avalonia.Animation;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Presenters;
using Avalonia.Styling;
using Avalonia.VisualTree;

namespace AnimeImages.MigrationChecks;

internal static class UiThemeChecks
{
	internal static void Run(Action<bool, string> check)
	{
		AppBuilder.Configure<App>().UsePlatformDetect().SetupWithoutStarting();
		CheckMainWindow(check);
		CheckButtons(check);
		CheckIcons(check);
		CheckAddressBar(check);
		CheckHistoryList(check);
		CheckBrowserButtons(check);
		CheckAccessibility(check);
		CheckPrivacyControls(check);
		CheckInlineSpacing(check);
		CheckErrorDialogs(check);
#if DEBUG
		CheckDevTools(check);
		CheckDialogPreviews(check);
#endif
		CheckNotificationStack(check);
	}

#if DEBUG
	private static void CheckDevTools(Action<bool, string> check)
	{
		var window = new Views.DevToolsWindow();
		var root = (Control)window.Content!;
		var tests = (ScrollViewer)window.FindControl<TabItem>("tabTesting")!.Content!;
		foreach (var size in new[] { new Size(window.Width, window.Height), new Size(window.MinWidth, window.MinHeight) })
		{
			Realize(root);
			root.Measure(size);
			root.Arrange(new Rect(size));
			var panel = (StackPanel)tests.Content!;
			Realize(panel);
			var available = new Size(tests.Bounds.Width - tests.Padding.Left - tests.Padding.Right, double.PositiveInfinity);
			panel.Measure(available);
			panel.Arrange(new Rect(0, 0, available.Width, panel.DesiredSize.Height));
			var buttons = panel.GetVisualDescendants().OfType<Button>().Where(b => b.Tag is string).ToArray();
			check(buttons.Count(b => b.Tag is "confirmation" or "information" or "error") == 3 &&
				buttons.All(b => b.Bounds.Width > 0 && b.GetVisualDescendants().OfType<TextBlock>().Any(t =>
					!t.TextLayout.TextLines.Any(line => line.HasCollapsed) && t.TextLayout.Width <= t.Bounds.Width + 1)),
				$"Developer test buttons fit at {size.Width} px");
			check(panel.GetVisualDescendants().OfType<TextBlock>().All(t => t.FontSize <= 16),
				$"Developer test labels stay within the body and section scale at {size.Width} px");
			if (size.Width == window.Width)
				check(panel.DesiredSize.Height <= tests.Bounds.Height, "Developer tests fit without scrolling at the default size");
		}
	}

	private static void CheckDialogPreviews(Action<bool, string> check)
	{
		var dialogs = Views.Dialogs.All;
		check(dialogs.Count > 0 && dialogs.Select(d => d.Title).Distinct(StringComparer.OrdinalIgnoreCase).Count() == dialogs.Count,
			"Dialog titles are unique");
		check(dialogs.Select(d => d.Message).Distinct(StringComparer.OrdinalIgnoreCase).Count() == dialogs.Count,
			"Dialog preview messages are unique");
		foreach (var dialog in dialogs)
		{
			var window = dialog.Create();
			var yes = window.FindControl<Button>("Affirmative")!;
			var no = window.FindControl<Button>("Negative")!;
			bool confirm = dialog.Kind == Views.DialogKind.Confirmation;
			check(window.Title == dialog.Title && window.FindControl<SelectableTextBlock>("Message")!.Text == dialog.Message &&
				yes.Content as string == (confirm ? "Yes" : "OK") && no.IsVisible == confirm &&
				no.IsDefault == confirm && yes.IsDefault != confirm && (confirm ? no : yes).Classes.Contains("accent"),
				$"Dialog preview matches its text and default action: {dialog.Title}");
		}
		var failure = Views.Dialogs.LoadHistoryFailed.Create(new InvalidOperationException("Test details"));
		check(failure.FindControl<SelectableTextBlock>("Message")!.Text == "Test details", "Error dialogs preserve exception details");
	}
#endif

	private static void CheckErrorDialogs(Action<bool, string> check)
	{
		var fatal = new Views.ErrorWindow("Failure", null, true);
		var recoverable = new Views.ErrorWindow("Failure", null, false);
		check(fatal.FindControl<Button>("CloseButton")!.Content as string == "Close Application" &&
			recoverable.FindControl<Button>("CloseButton")!.Content as string == "Close" &&
			recoverable.FindControl<TextBlock>("Headline")!.Text != fatal.FindControl<TextBlock>("Headline")!.Text,
			"Recoverable errors do not announce that the application closes");
	}

	private static void CheckNotificationStack(Action<bool, string> check)
	{
		double[] heights = [83, 139, 120];
		var tops = Views.NotificationWindow.StackOffsets(heights);
		check(tops[2] >= heights[2] && tops[1] - tops[2] >= heights[1] && tops[0] - tops[1] >= heights[0],
			"Notifications of different heights do not overlap");
	}

	private static void CheckInlineSpacing(Action<bool, string> check)
	{
		foreach (var window in new Window[] { new Views.WelcomeWindow(), new Views.UpdatedWindow("1.0.0.0"), new Views.ErrorWindow() })
		{
			var blocks = Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(window).OfType<TextBlock>()
				.Where(block => block.Inlines is { Count: > 0 }).ToArray();
			check(!blocks.SelectMany(block => block.Inlines!).OfType<Avalonia.Controls.Documents.InlineUIContainer>().Any(),
				$"{window.GetType().Name} keeps controls out of running text");
			var lines = blocks.SelectMany(block => string.Concat(block.Inlines!.Select(inline => inline switch
			{
				Avalonia.Controls.Documents.Run run => run.Text,
				Avalonia.Controls.Documents.LineBreak => "\n",
				_ => ""
			})).Split('\n')).ToArray();
			var broken = lines.Where(line => line.Contains("  ") || line.StartsWith(' ')).ToArray();
			foreach (var line in broken) Console.WriteLine($"SPACING [{line}]");
			check(broken.Length == 0, $"{window.GetType().Name} text has no doubled or leading spaces");
		}
	}

	private static void CheckPrivacyControls(Action<bool, string> check)
	{
		var settings = new Views.SettingsWindow();
		var buttons = Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(settings).OfType<Button>().ToList();
		foreach (string label in new[] { "Copy session ID", "Reset session ID", "Clear local data" })
			check(buttons.Any(button => button.Content as string == label && button.Focusable), $"{label} is keyboard accessible");
		check(buttons.OfType<HyperlinkButton>().Any(button => button.NavigateUri?.AbsoluteUri == "https://nekosia.cat/documentation?page=privacy-policy#anime-images"),
			"Privacy link opens the desktop app section");

		var model = (ViewModels.SettingsViewModel)settings.DataContext!;
		int updates = 0;
		model.PropertyChanged += (_, e) =>
		{
			if (e.PropertyName == nameof(model.SessionDescription)) updates++;
		};
		string byId = model.SessionDescription;
		model.SessionIndex = 2;
		string byIp = model.SessionDescription;
		model.SessionIndex = 0;
		check(updates == 2 && new[] { byId, byIp, model.SessionDescription }.Distinct().Count() == 3, "Session descriptions follow the selected mode");
		model.SessionIndex = 1;
	}

	private static void CheckAccessibility(Action<bool, string> check)
	{
		var browser = new Views.Controls.FullScreenBrowser();
		foreach (var name in new[] { "Back", "Forward", "Reload", "Security", "btnCopyUrl", "btnHome", "faviconButton", "btnClose" })
			check(browser.FindControl<Button>(name) is { } button &&
				!string.IsNullOrEmpty(Avalonia.Automation.AutomationProperties.GetName(button)), $"Browser {name} button has an accessible name");
		var welcome = new Views.WelcomeWindow();
		var card = welcome.FindControl<Button>("btnDeveloper")!;
		var window = new Window { Content = new UserControl() };
		check(card.Focusable && welcome.FindControl<Button>("btnUser")!.Focusable, "Role cards are keyboard focusable");
		var notification = new Views.NotificationWindow();
		check(notification.FindControl<Button>("CloseButton") is { Focusable: true }, "Notifications close with a button");
		var main = new Views.MainWindow();
		check(main.FindControl<HyperlinkButton>("txtSource") != null && main.FindControl<HyperlinkButton>("txtBooru") != null,
			"Image links are keyboard accessible");
	}

	private static void CheckBrowserButtons(Action<bool, string> check)
	{
		foreach (var name in new[] { "Security", "btnClose" })
		{
			var icon = new PathIcon { Foreground = Brushes.Orange };
			icon.Classes.Add("icon");
			var button = new Button { Name = name, Content = icon };
			var host = new UserControl { Content = button };
			host.Classes.Add("FullScreenBrowser");
			var window = new Window { Content = host };
			window.ApplyStyling();
			Realize(host);
			var presenter = Presenter(button);
			var rest = ((ISolidColorBrush)presenter.Background!).Color;
			((IPseudoClasses)button.Classes).Set(":pointerover", true);
			var hover = ((ISolidColorBrush)presenter.Background!).Color;
			check(rest.A == 0 && hover.A == 255 && (rest.R, rest.G, rest.B) == (hover.R, hover.G, hover.B),
				$"{name} fades in without flashing another color");
			check(ReferenceEquals(icon.Foreground, Brushes.Orange), $"{name} icon keeps its own color on hover");
		}
	}

	private static void CheckHistoryList(Action<bool, string> check)
	{
		var item = new ListBoxItem { Content = new TextBlock { Text = "https://nekosia.cat" } };
		var list = new ListBox { Items = { item } };
		list.Classes.Add("history");
		var window = new Window { Content = list };
		window.ApplyStyling();
		Realize(item);
		((IPseudoClasses)item.Classes).Set(":pointerover", true);
		((IPseudoClasses)item.Classes).Set(":selected", true);
		var parts = item.GetVisualDescendants().ToArray();
		check(item.Padding == default && parts.OfType<ContentPresenter>().First().Background == null &&
			!parts.OfType<Avalonia.Controls.Shapes.Rectangle>().Any(), "History rows have no list highlight behind the card");

		var card = new Button { Content = "https://nekosia.cat" };
		card.Classes.Add("historyEntry");
		window.Content = card;
		window.ApplyStyling();
		Realize(card);
		var presenter = Presenter(card);
		var idle = Describe(presenter.Background);
		((IPseudoClasses)card.Classes).Set(":pointerover", true);
		var hover = Describe(presenter.Background);
		((IPseudoClasses)card.Classes).Set(":pressed", true);
		check(idle != hover && hover == Describe(presenter.Background) && card.RenderTransform?.Value.M11 is null or 1,
			"History cards highlight on hover without shrinking");
	}

	private static void CheckAddressBar(Action<bool, string> check)
	{
		var box = new TextBox { Text = "https://nekosia.cat" };
		box.Classes.Add("bare");
		var window = new Window { Content = box };
		window.ApplyStyling();
		Realize(box);
		check(box.VerticalContentAlignment == Avalonia.Layout.VerticalAlignment.Center && box.Padding.Top == box.Padding.Bottom,
			"Bare field centers its text vertically");
		var border = box.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "PART_BorderElement");
		foreach (var state in new[] { "", ":pointerover", ":focus" })
		{
			if (state.Length > 0) ((IPseudoClasses)box.Classes).Set(state, true);
			check(border.Background is ISolidColorBrush { Color.A: 0 } && border.BorderThickness == default,
				$"Bare field draws no box of its own {state}");
		}
	}

	private static void CheckIcons(Action<bool, string> check)
	{
		var icons = (ResourceDictionary)AvaloniaXamlLoader.Load(new Uri("avares://Nekosia API/Resources/Icons.axaml"));
		var bounds = new Rect(0, 0, 24, 24);
		var shapes = icons.Keys.Select(key => icons[key] as Geometry).ToArray();
		check(shapes.Length > 0 && shapes.All(shape => shape != null && bounds.Contains(shape.Bounds)),
			"Icons parse and fit their 24 pixel canvas");
		var icon = new PathIcon { Data = (Geometry)icons["IconSettings"]! };
		icon.Classes.Add("icon");
		var button = new Button { Content = icon };
		button.Classes.Add("accent");
		var window = new Window { Content = button };
		window.ApplyStyling();
		Realize(button);
		var path = icon.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Single();
		check(icon.Width == 16 && path.Data == icon.Data && ReferenceEquals(path.Stroke, Presenter(button).Foreground),
			"Line icons follow the button foreground");
		check(path.Fill == null, "Line icons are not filled by default");
		icon.Classes.Add("filled");
		check(ReferenceEquals(path.Fill, icon.Foreground) && path.Fill != null, "Filled icons use the foreground as fill");
		foreach (var control in new Control[] { new TabItem(), new CheckBox(), new ComboBox(), new HyperlinkButton() })
		{
			window.Content = control;
			control.ApplyStyling();
			check(control.Cursor?.ToString() == nameof(Avalonia.Input.StandardCursorType.Hand), $"{control.GetType().Name} shows the pointer cursor");
		}
	}

	private static void CheckMainWindow(Action<bool, string> check)
	{
		var window = new Views.MainWindow();
		var panel = window.FindControl<Border>("rightPanel")!;
		var grid = (Grid)panel.Child!;
		var scroll = grid.Children.OfType<ScrollViewer>().Single();
		var categories = (ItemsControl)scroll.Content!;
		scroll.Content = null;
		grid.Children.Add(categories);
		Realize(panel);
		var buttons = categories.GetVisualDescendants().OfType<Button>().ToArray();
		check(buttons.Length == Models.ImageCategory.All.Count &&
			buttons.All(button => button is { Content: string, Command: not null } && button.Classes.Contains("accent")),
			"Main window creates one bound accent button per category");
		check(buttons.All(button => button.DesiredSize.Height is > 26 and <= 32), "Category buttons are compact");
		check(buttons.All(button => button.TranslatePoint(new Point(button.Bounds.Width, 0), categories) is { } right && right.X <= categories.Bounds.Width + 0.5),
			"Category buttons are not clipped on the right");
		var headers = categories.GetVisualDescendants().OfType<TextBlock>().Where(text => text.Classes.Contains("categoryHeader")).ToArray();
		check(headers.Length == Models.ImageCategory.Groups.Count && headers.All(header => ReferenceEquals(header.Foreground, Brushes.White)),
			"Category headers resolve the window accent");
		var accent = ((ViewModels.MainViewModel)window.DataContext!).Accent;
		check(ReferenceEquals(window.Resources["AccentPrimary"], accent) && buttons.All(button => ReferenceEquals(Presenter(button).Background, accent)),
			"Category buttons follow the image accent");
	}

	private static void CheckButtons(Action<bool, string> check)
	{
		check(Application.Current!.Styles.OfType<Avalonia.Themes.Fluent2.Fluent2Theme>().Any(), "Fluent 2 theme is active");
		foreach (var kind in new[] { "", "accent", "danger" })
		{
			var button = new Button { Content = "Catgirl" };
			if (kind.Length > 0) button.Classes.Add(kind);
			var window = new Window { Content = button };
			window.ApplyStyling();
			Realize(button);
			var presenter = Presenter(button);
			var name = kind.Length > 0 ? kind : "standard";
			check(button.Transitions!.OfType<TransformOperationsTransition>().Any() &&
				presenter.Transitions!.OfType<BrushTransition>().Any(transition => transition.Property == ContentPresenter.BackgroundProperty),
				$"The {name} button animates hover and press");
			check(button.FontSize == 14, $"The {name} button keeps the app font size");
			var idle = Describe(presenter.Background);
			((IPseudoClasses)button.Classes).Set(":pointerover", true);
			var hover = Describe(presenter.Background);
			((IPseudoClasses)button.Classes).Set(":pressed", true);
			var pressed = Describe(presenter.Background);
			check(idle != hover && hover != pressed && button.RenderTransform?.Value.M11 < 1,
				$"The {name} button has distinct hover and pressed states");
		}
	}

	private static string Describe(IBrush? brush) =>
		brush is ISolidColorBrush solid ? $"{solid.Color} {solid.Opacity}" : brush?.ToString() ?? "";

	private static ContentPresenter Presenter(Button button) =>
		button.GetVisualDescendants().OfType<ContentPresenter>().First(presenter => presenter.Name == "PART_ContentPresenter");

	private static void Realize(Control root)
	{
		for (var pass = 0; pass < 4; pass++)
		{
			RealizeTemplate(root);
			root.Measure(new Size(600, 2000));
		}
	}

	private static void RealizeTemplate(Control control)
	{
		control.ApplyStyling();
		if (control is TemplatedControl templated) templated.ApplyTemplate();
		if (control is ContentPresenter presenter) presenter.UpdateChild();
		foreach (var child in control.GetVisualChildren().OfType<Control>().ToArray())
			RealizeTemplate(child);
	}
}
