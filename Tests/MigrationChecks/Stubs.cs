using System.Net;
using System.Text;

namespace AnimeImages.MigrationChecks;

internal sealed class FakeHandler : HttpMessageHandler
{
	internal Uri? LastRequest;
	internal string? Report;
	internal string? ReportKey;
	internal bool WaitForCancellation;

	protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
	{
		LastRequest = request.RequestUri;
		if (request.Headers.TryGetValues("Bugsnag-Api-Key", out var keys))
		{
			ReportKey = keys.Single();
			Report = await request.Content!.ReadAsStringAsync(cancellationToken);
		}
		if (WaitForCancellation) await Task.Delay(Timeout.Infinite, cancellationToken);
		return new HttpResponseMessage(HttpStatusCode.OK)
		{
			Content = new StringContent("""{"id":"abc123","category":"catgirl","image":{"original":{"url":"https://cdn.nekosia.cat/image.jpg"}},"colors":{"main":"#aabbcc","palette":["#aabbcc"]}}""", Encoding.UTF8, "application/json")
		};
	}
}
