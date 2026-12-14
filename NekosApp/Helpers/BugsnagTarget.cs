using System.Globalization;
using System.Net.Http.Headers;
using System.Reflection;
using System.Runtime.InteropServices;
using AnimeImages.Core;
using Bugsnag;
using Bugsnag.Payload;
using NLog;
using NLog.Targets;
using Exception = System.Exception;

namespace AnimeImages.Helpers;

internal sealed class BugsnagTarget : AsyncTaskTarget
{
	private readonly Configuration _configuration;

	internal BugsnagTarget(string key)
	{
		Name = "bugsnag";
		QueueLimit = 32;
		RetryCount = 0;
		_configuration = new Configuration(key)
		{
			AutoNotify = false,
			AutoCaptureSessions = false,
			AppVersion = Program.AppVersion,
			AppType = "desktop",
#if DEBUG
			ReleaseStage = "development"
#else
			ReleaseStage = "production"
#endif
		};
	}

	internal static BugsnagTarget? Create()
	{
		const string variable = "NEKOSIA_ANIME_IMAGES_BUGSNAG_API_KEY";
		string? key = Environment.GetEnvironmentVariable(variable)
		              ?? (OperatingSystem.IsWindows() ? Environment.GetEnvironmentVariable(variable, EnvironmentVariableTarget.User) : null)
		              ?? typeof(Desktop).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
			              .FirstOrDefault(attribute => attribute.Key == "BugsnagApiKey")?.Value;
		return Guid.TryParseExact(key, "N", out _) ? new BugsnagTarget(key!.Trim()) : null;
	}

	protected override async Task WriteAsyncTask(LogEventInfo logEvent, CancellationToken cancellationToken)
	{
		if (logEvent.Exception is OperationCanceledException) return;
		HandledState state = logEvent.Level == LogLevel.Fatal
			? HandledState.ForUnhandledException()
			: HandledState.ForUserSpecifiedSeverity(Severity.Error);
		Exception exception = logEvent.Exception ?? new InvalidOperationException(logEvent.Message);
		var report = new Report(_configuration, exception, state, [], null);
		Event item = report.Event;
		item.Context = logEvent.Message;
		foreach (Bugsnag.Payload.Exception error in item.Exceptions)
		{
			error["message"] = $"{logEvent.Message} (0x{error.OriginalException.HResult:X8})";
			foreach (StackTraceLine frame in error.StackTrace)
			{
				frame.FileName = Path.GetFileName(frame.FileName?.Replace('\\', '/')) ?? "unknown";
				frame.InProject = frame.MethodName?.StartsWith("AnimeImages.", StringComparison.Ordinal) == true;
			}
		}

		DateTimeOffset time = new DateTimeOffset(logEvent.TimeStamp).ToLocalTime();
		item.Device.Remove("hostname");
		item.Device["time"] = time.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
		item.Device["osName"] = RuntimeInformation.OSDescription;
		item.Device["osVersion"] = Environment.OSVersion.Version.ToString();
		item.Metadata["runtime"] = new Dictionary<string, string>
		{
			["localTime"] = time.ToString("O", CultureInfo.InvariantCulture),
			["timeZone"] = TimeZoneInfo.Local.Id,
			["dotnet"] = RuntimeInformation.FrameworkDescription,
			["osArchitecture"] = RuntimeInformation.OSArchitecture.ToString(),
			["processArchitecture"] = RuntimeInformation.ProcessArchitecture.ToString()
		};

		// Keep delivery in NLog's queue so a fatal flush waits for the HTTP request.
		if (report.Serialize() is not { } payload) return;
		using var request = new HttpRequestMessage(HttpMethod.Post, report.Endpoint);
		request.Content = new ByteArrayContent(payload);
		request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
		foreach (KeyValuePair<string, string> header in report.Headers) request.Headers.Add(header.Key, header.Value);
		request.Headers.Add("Bugsnag-Sent-At", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
		using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		timeout.CancelAfter(TimeSpan.FromSeconds(3));
		using HttpResponseMessage response = await Program.NekoHttpClient.SendAsync(request, timeout.Token).ConfigureAwait(false);
		response.EnsureSuccessStatusCode();
	}
}
