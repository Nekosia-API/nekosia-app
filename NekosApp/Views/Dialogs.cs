using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Threading;

namespace AnimeImages.Views;

internal enum DialogKind
{
	Confirmation,
	Information,
	Error
}

internal sealed record DialogSpec(DialogKind Kind, string Title, string Message)
{
	internal MessageDialog Create(Exception? error = null)
	{
		Dispatcher.UIThread.VerifyAccess();
		string text = string.IsNullOrWhiteSpace(error?.Message) ? Message : error.Message;
		return new MessageDialog(Title, text, Kind);
	}

	internal Task<bool> ShowAsync(Window owner, Exception? error = null) => Create(error).ShowDialog<bool>(owner);
}

internal static partial class Dialogs
{

	private static readonly List<DialogSpec> Entries = [];
	internal static readonly DialogSpec ResetSession = Define(DialogKind.Confirmation, "Reset session ID?",
		"The next request in ID mode will use a new ID. Your session mode and local collection will stay the same. Previous server records will not be erased.");
	internal static readonly DialogSpec ClearLocalData = Define(DialogKind.Confirmation, "Clear local data?",
		"This permanently removes your illustration collection, history, favicons, and generated previews. It also resets your session ID and clears supported browser data, including cookies and cache. You may be signed out. Settings, logs, downloads, and server records are kept.");
	internal static readonly DialogSpec ClearCache = Define(DialogKind.Confirmation, "Clear browser cache?",
		"Cached web content and generated image previews will be removed.");
	internal static readonly DialogSpec ClearCookies = Define(DialogKind.Confirmation, "Clear favicons and cookies?",
		"Clearing cookies may sign you out of sites you opened in Nekosia.");
	internal static readonly DialogSpec ClearHistory = Define(DialogKind.Confirmation, "Clear browsing history?",
		"This permanently removes your browsing history. Your illustration collection is preserved.");

	internal static readonly DialogSpec EmptyCollection = Define(DialogKind.Information, "Your collection is empty",
		"Choose a category and load an image to start your collection.");

	internal static readonly DialogSpec CopySessionFailed = Define(DialogKind.Error, "Unable to copy session ID",
		"The clipboard or session ID is unavailable.");
	internal static readonly DialogSpec ResetSessionFailed = Define(DialogKind.Error, "Unable to reset session ID",
		"The new session ID could not be saved. Your previous ID is still in use.");
	internal static readonly DialogSpec ImageFailed = Define(DialogKind.Error, "Image operation failed",
		"The image request timed out. Please try again.");
	internal static readonly DialogSpec LoadHistoryFailed = Define(DialogKind.Error, "Unable to load history",
		"The browsing history database could not be opened.");
	internal static readonly DialogSpec ClearHistoryFailed = Define(DialogKind.Error, "Unable to clear history",
		"The browsing history database is busy. Please try again.");
	internal static readonly DialogSpec ReleasePageFailed = Define(DialogKind.Error, "Unable to open the release page",
		"The system could not open the release link.");

	internal static void PlaySound(DialogKind kind)
	{
		if (OperatingSystem.IsWindows())
		{
			MessageBeep(kind switch
			{
				DialogKind.Confirmation => 0x30,
				DialogKind.Information => 0x40,
				DialogKind.Error => 0x10,
				_ => 0
			});
		}
		else if (OperatingSystem.IsMacOS())
			NSBeep();
	}

	[LibraryImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static partial bool MessageBeep(uint type);

	[LibraryImport("/System/Library/Frameworks/AppKit.framework/AppKit")]
	private static partial void NSBeep();

	private static DialogSpec Define(DialogKind kind, string title, string message)
	{
		var dialog = new DialogSpec(kind, title, message);
#if DEBUG
		Entries.Add(dialog);
#endif
		return dialog;
	}

#if DEBUG

	internal static IReadOnlyList<DialogSpec> All => Entries;
#endif

#if DEBUG
	internal static readonly DialogSpec SimulateException = Define(DialogKind.Confirmation, "Simulate a UI exception?",
		"This tests the global exception handler.");
	internal static readonly DialogSpec ClearHistoryAndFavicons = Define(DialogKind.Confirmation, "Clear history and favicons?",
		"This permanently removes browsing history and cached favicon data.");
	internal static readonly DialogSpec PreviewFailed = Define(DialogKind.Error, "Window preview failed",
		"The selected window could not be opened.");
	internal static readonly DialogSpec NotificationFailed = Define(DialogKind.Error, "Notification test failed",
		"The system could not display the test notification.");
	internal static readonly DialogSpec StatisticsFailed = Define(DialogKind.Error, "Unable to load database statistics",
		"The database statistics could not be read.");
	internal static readonly DialogSpec ExportFailed = Define(DialogKind.Error, "History export failed",
		"The selected file could not be written.");
	internal static readonly DialogSpec DatabaseClearFailed = Define(DialogKind.Error, "Unable to clear history and favicons",
		"The database could not remove all selected records.");
	internal static readonly DialogSpec LogFolderFailed = Define(DialogKind.Error, "Unable to open the log folder",
		"The system could not open the log directory.");
#endif
}
