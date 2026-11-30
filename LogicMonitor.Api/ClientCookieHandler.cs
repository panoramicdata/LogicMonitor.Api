namespace LogicMonitor.Api;

/// <summary>
/// Keeps one client's cookies, which the shared transport below it does not hold.
/// </summary>
internal sealed class ClientCookieHandler(HttpMessageHandler innerHandler) : DelegatingHandler(innerHandler)
{
	private const string CookieHeader = "Cookie";

	/// <summary>
	/// This client's cookies.
	/// </summary>
	internal CookieContainer Cookies { get; } = new();

	protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
	{
		// Captured before sending: the transport moves RequestUri to the target of any redirect it follows
		var requestUri = request.RequestUri;
		if (requestUri is not null && !request.Headers.Contains(CookieHeader))
		{
			var cookies = Cookies.GetCookieHeader(requestUri);
			if (cookies.Length > 0)
			{
				request.Headers.TryAddWithoutValidation(CookieHeader, cookies);
			}
		}

		var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
		if (requestUri is not null && response.Headers.TryGetValues("Set-Cookie", out var setCookies))
		{
			StoreCookies(requestUri, setCookies);
		}

		return response;
	}

	private void StoreCookies(Uri requestUri, IEnumerable<string> setCookies)
	{
		foreach (var setCookie in setCookies)
		{
			try
			{
				Cookies.SetCookies(requestUri, setCookie);
			}
			catch (CookieException)
			{
				// As HttpClientHandler does, a cookie the jar cannot accept is dropped rather than failing the request
			}
		}
	}
}
