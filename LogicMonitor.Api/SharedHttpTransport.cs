namespace LogicMonitor.Api;

/// <summary>
/// The one network transport that every <see cref="LogicMonitorClient"/> in the process sends through.
/// </summary>
/// <remarks>
/// It owns connections and nothing else: cookies are off and it has no credentials, so it cannot carry anything
/// from one client to another. Each request is signed by the client that sends it, and each client keeps its own
/// cookies in a <see cref="ClientCookieHandler"/> above the transport. One transport rather than one per client
/// because .NET 11 keeps metric instruments for every transport that has sent a request (dotnet/runtime#136418).
/// </remarks>
internal static class SharedHttpTransport
{
	/// <summary>
	/// How long a pooled connection is reused, so that DNS changes are still picked up.
	/// </summary>
	internal static readonly TimeSpan PooledConnectionLifetime = TimeSpan.FromMinutes(5);

	private static readonly Lazy<SocketsHttpHandler> _instance = new(Create);

	/// <summary>
	/// The process-wide transport, created on first use.
	/// </summary>
	internal static SocketsHttpHandler Instance => _instance.Value;

	/// <summary>
	/// Creates a transport with the settings every shared transport must have.
	/// </summary>
	internal static SocketsHttpHandler Create() => new()
	{
		// A cookie container here would replay one client's cookies on another client's requests
		UseCookies = false,
		// Redirects are followed by ClientCookieHandler, so each hop gets only the cookies for its own host
		AllowAutoRedirect = false,
		PooledConnectionLifetime = PooledConnectionLifetime
	};

	/// <summary>
	/// Gives one client its own handle on the shared transport; disposing the handle leaves the transport open.
	/// Where the runtime has no socket transport (a browser), the client gets the platform handler instead.
	/// </summary>
	internal static HttpMessageHandler Lease()
		=> SocketsHttpHandler.IsSupported ? Lease(Instance) : new HttpClientHandler();

	/// <summary>
	/// Gives one client its own handle on the given transport, which the handle never disposes.
	/// </summary>
	internal static HttpMessageHandler Lease(HttpMessageHandler transport) => new TransportLease(transport);

	/// <summary>
	/// One client's handle on a transport. It forwards every request and owns nothing.
	/// </summary>
	internal sealed class TransportLease(HttpMessageHandler transport) : HttpMessageHandler
	{
		private readonly HttpMessageInvoker _invoker = new(transport, disposeHandler: false);

		/// <summary>
		/// The transport this handle sends through.
		/// </summary>
		internal HttpMessageHandler Transport { get; } = transport;

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
			=> _invoker.SendAsync(request, cancellationToken);
	}
}
