namespace LogicMonitor.Api;

/// <summary>
/// Keeps one client's cookies, which the shared transport below it does not hold, and follows redirects itself so
/// that every hop sends and stores cookies for its own URI, as <see cref="HttpClientHandler"/> does.
/// </summary>
/// <remarks>
/// After a redirect, <see cref="HttpResponseMessage.RequestMessage"/> is the last hop's request, not the caller's.
/// </remarks>
internal sealed class ClientCookieHandler(HttpMessageHandler innerHandler) : DelegatingHandler(innerHandler)
{
	private const string CookieHeader = "Cookie";

	/// <summary>
	/// The most redirects followed for one request, as <see cref="HttpClientHandler.MaxAutomaticRedirections"/>.
	/// </summary>
	internal static readonly int MaxAutomaticRedirections = 50;

	/// <summary>
	/// This client's cookies.
	/// </summary>
	internal CookieContainer Cookies { get; } = new();

	protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
	{
		var current = request;
		var currentUri = current.RequestUri;
		var response = await SendHopAsync(current, currentUri, cancellationToken).ConfigureAwait(false);
		for (var redirects = 0; redirects < MaxAutomaticRedirections; redirects++)
		{
			var next = CreateRedirectRequest(current, currentUri, response);
			if (next is null)
			{
				break;
			}

			response.Dispose();
			current = next;
			currentUri = next.RequestUri;
			response = await SendHopAsync(current, currentUri, cancellationToken).ConfigureAwait(false);
		}

		return response;
	}

	// requestUri is captured by the caller before sending: a handler below may change the request's own RequestUri
	private async Task<HttpResponseMessage> SendHopAsync(HttpRequestMessage request, Uri? requestUri, CancellationToken cancellationToken)
	{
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

	/// <summary>
	/// The request for the next hop of a redirect, or null when the response is not one to follow. The rules are
	/// those of the runtime's own redirect handling: no downgrade from https, POST becomes GET on 300 to 302,
	/// anything but HEAD becomes GET on 303, and Authorization and cookies are never carried to the next hop.
	/// </summary>
	internal static HttpRequestMessage? CreateRedirectRequest(HttpRequestMessage request, Uri? requestUri, HttpResponseMessage response)
	{
		var target = GetRedirectTarget(requestUri, response);
		if (target is null)
		{
			return null;
		}

		var changeToGet = RedirectChangesToGet(request.Method, response.StatusCode);
		var next = new HttpRequestMessage(changeToGet ? HttpMethod.Get : request.Method, target)
		{
			Version = request.Version,
			VersionPolicy = request.VersionPolicy,
			Content = changeToGet ? null : request.Content
		};
		foreach (var header in request.Headers.Where(header => !IsDroppedOnRedirect(header.Key, changeToGet)))
		{
			next.Headers.TryAddWithoutValidation(header.Key, header.Value);
		}

		return next;
	}

	private static Uri? GetRedirectTarget(Uri? requestUri, HttpResponseMessage response)
	{
		var location = response.Headers.Location;
		if (requestUri is null || location is null || !IsRedirect(response.StatusCode))
		{
			return null;
		}

		var target = location.IsAbsoluteUri ? location : new Uri(requestUri, location);
		return IsFollowable(requestUri, target) ? target : null;
	}

	private static bool IsFollowable(Uri requestUri, Uri target)
	{
		var isHttp = target.Scheme == Uri.UriSchemeHttp || target.Scheme == Uri.UriSchemeHttps;
		var isDowngrade = requestUri.Scheme == Uri.UriSchemeHttps && target.Scheme == Uri.UriSchemeHttp;
		return isHttp && !isDowngrade;
	}

	private static bool IsRedirect(HttpStatusCode statusCode)
		=> statusCode is HttpStatusCode.MultipleChoices or HttpStatusCode.MovedPermanently or HttpStatusCode.Found
			or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;

	private static bool RedirectChangesToGet(HttpMethod method, HttpStatusCode statusCode) => statusCode switch
	{
		HttpStatusCode.SeeOther => method != HttpMethod.Head,
		HttpStatusCode.MultipleChoices or HttpStatusCode.MovedPermanently or HttpStatusCode.Found => method == HttpMethod.Post,
		_ => false
	};

	private static bool IsDroppedOnRedirect(string headerName, bool changeToGet)
		=> headerName.Equals("Authorization", StringComparison.OrdinalIgnoreCase)
			|| headerName.Equals(CookieHeader, StringComparison.OrdinalIgnoreCase)
			|| (changeToGet && headerName.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase));
}
