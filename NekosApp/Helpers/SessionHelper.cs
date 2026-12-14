using AnimeImages.Core;
using Microsoft.Win32;

namespace AnimeImages.Helpers;

internal static class SessionHelper
{
	private const string SessionKeyPath = @"HKEY_CURRENT_USER\SOFTWARE\NekosiaAPI";
	private const string SessionIdValueName = "SessionId";
	private static string SessionFile => Path.Combine(Program.AppData, "session-id");

	internal static string? SessionId { get; private set; }

	internal static void Initialize()
	{
		SessionId ??= Read();
		if (string.IsNullOrWhiteSpace(SessionId)) Reset();
	}

	internal static void Reset()
	{
		string id = Guid.NewGuid().ToString();
		if (OperatingSystem.IsWindows() && !Program.UseFileSession) Registry.SetValue(SessionKeyPath, SessionIdValueName, id);
		else
		{
			Directory.CreateDirectory(Program.AppData);
			string temporary = SessionFile + ".tmp";
			File.WriteAllText(temporary, id);
			File.Move(temporary, SessionFile, true);
		}

		SessionId = id;
	}

	private static string? Read()
	{
		if (OperatingSystem.IsWindows() && !Program.UseFileSession) return Registry.GetValue(SessionKeyPath, SessionIdValueName, null) as string;
		return File.Exists(SessionFile) && File.ReadAllText(SessionFile).Trim() is { Length: > 0 } id ? id : null;
	}
}
