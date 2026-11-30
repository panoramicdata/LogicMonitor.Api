using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;

namespace LogicMonitor.Api.Test.Offline;

/// <summary>
/// Every <see cref="LogicMonitorClient"/> sends through one shared transport. These tests prove that sharing it
/// cannot carry one client's signature, cookies or lifetime over to another, using real sockets against a local
/// listener and made-up credentials.
/// </summary>
[Collection(nameof(SharedHttpTransportTests))]
public sealed class SharedHttpTransportTests : IDisposable
{
	private const string AccessIdA = "access-id-a";
	private const string AccessIdB = "access-id-b";
	private const string DeviceJson = """{"status":200,"errmsg":"OK","data":{"id":1,"displayName":"device"}}""";

	private readonly RecordingServer _server = new();
	private readonly SocketsHttpHandler _transport = SharedHttpTransport.Create();

	public void Dispose()
	{
		_transport.Dispose();
		_server.Dispose();
	}

	/// <summary>
	/// The chain a default client builds, with the portal address rewritten to the local listener just above the
	/// transport, so everything a client adds to a request is still added the way it is in production.
	/// </summary>
	private LogicMonitorClient CreateClient(string accessId)
	{
		var options = new LogicMonitorClientOptions
		{
			Account = "acme",
			AccessId = accessId,
			AccessKey = $"key-for-{accessId}"
		};
		var handler = new ClientCookieHandler(new RewriteToLocal(_server.BaseAddress, SharedHttpTransport.Lease(_transport)));
		return new LogicMonitorClient(options, handler)
		{
			AttemptCount = 1,
			WaitDuringLogicMonitorUpgrades = false
		};
	}

	private static Task<Resource> GetDeviceAsync(LogicMonitorClient client, int id)
		=> client.GetAsync<Resource>(id, TestContext.Current.CancellationToken);

	private static string? AccessIdOf(WireRequest request)
		=> request.Authorization?.Split(':')[0].Replace("LMv1 ", string.Empty, StringComparison.Ordinal);

	[Fact]
	public void TheProcessWideTransport_KeepsNoCookiesAndNoCredentials()
	{
		var transport = SharedHttpTransport.Instance;

		transport.UseCookies.Should().BeFalse();
		transport.Credentials.Should().BeNull();
		transport.PreAuthenticate.Should().BeFalse();
		transport.PooledConnectionLifetime.Should().Be(SharedHttpTransport.PooledConnectionLifetime);
	}

	[Fact]
	public void EveryDefaultClient_GetsItsOwnCookiesAndHandle_OnTheSameTransport()
	{
		using var first = (ClientCookieHandler)LogicMonitorClient.CreateDefaultHandler();
		using var second = (ClientCookieHandler)LogicMonitorClient.CreateDefaultHandler();

		first.Cookies.Should().NotBeSameAs(second.Cookies);
		first.InnerHandler.Should().NotBeSameAs(second.InnerHandler);
		((SharedHttpTransport.TransportLease)first.InnerHandler!).Transport.Should().BeSameAs(SharedHttpTransport.Instance);
		((SharedHttpTransport.TransportLease)second.InnerHandler!).Transport.Should().BeSameAs(SharedHttpTransport.Instance);
	}

	[Fact]
	public async Task TwoClientsWithDifferentCredentials_EachSignOnlyTheirOwnRequests_WhenInterleaved()
	{
		_server.Respond = _ => DeviceJson;
		using var clientA = CreateClient(AccessIdA);
		using var clientB = CreateClient(AccessIdB);

		// Client A asks for devices 1000+, client B for 2000+, so the listener can tell whose request it is
		await Task.WhenAll(Enumerable
			.Range(0, 100)
			.Select(index => index % 2 == 0
				? GetDeviceAsync(clientA, 1000 + index)
				: GetDeviceAsync(clientB, 2000 + index)));

		_server.Requests.Should().HaveCount(100);
		foreach (var request in _server.Requests)
		{
			var expected = request.Uri!.AbsolutePath.Contains("/devices/1", StringComparison.Ordinal) ? AccessIdA : AccessIdB;
			AccessIdOf(request).Should().Be(expected);
		}
	}

	[Fact]
	public async Task ACookieSetForOneClient_IsSentByThatClient_AndNeverByAnother()
	{
		_server.Respond = _ => DeviceJson;
		_server.SetCookieFor = request => AccessIdOf(request) == AccessIdA ? "JSESSIONID=session-a; Path=/" : null;
		using var clientA = CreateClient(AccessIdA);
		using var clientB = CreateClient(AccessIdB);

		await GetDeviceAsync(clientA, 1001);
		await GetDeviceAsync(clientB, 2001);
		await GetDeviceAsync(clientA, 1002);
		await GetDeviceAsync(clientB, 2002);

		var requests = _server.Requests.ToList();
		requests.Should().HaveCount(4);
		requests[0].Cookie.Should().BeNull("client A has not been given a cookie yet");
		requests[2].Cookie.Should().Be("JSESSIONID=session-a");
		requests.Where(request => AccessIdOf(request) == AccessIdB).Should().OnlyContain(request => request.Cookie == null);
	}

	[Fact]
	public async Task DisposingOneClient_LeavesTheTransportOpenForTheOthers()
	{
		_server.Respond = _ => DeviceJson;
		var clientA = CreateClient(AccessIdA);
		using var clientB = CreateClient(AccessIdB);
		await GetDeviceAsync(clientA, 1001);

		clientA.Dispose();

		var device = await GetDeviceAsync(clientB, 2001);
		device.DisplayName.Should().Be("device");
	}

	[Fact]
	public async Task DisposingADefaultClient_LeavesTheProcessWideTransportUsable()
	{
		new LogicMonitorClient(new LogicMonitorClientOptions { Account = "acme", AccessId = "id", AccessKey = "key" }).Dispose();

		// A disposed transport throws ObjectDisposedException on its next send
		using var probe = new HttpClient(SharedHttpTransport.Lease());
		using var response = await probe.GetAsync(new Uri(_server.BaseAddress, "probe"), TestContext.Current.CancellationToken);

		response.StatusCode.Should().Be(HttpStatusCode.OK);
	}

	[Fact]
	public async Task ManyClients_PublishNoMoreConnectionInstruments_ThanOneTransport()
	{
		_server.Respond = _ => DeviceJson;
		var published = 0;
		using var listener = new MeterListener
		{
			InstrumentPublished = (instrument, _) =>
			{
				if (instrument.Meter.Name == "System.Net.Http" && instrument.Name == "http.client.open_connections")
				{
					Interlocked.Increment(ref published);
				}
			}
		};
		listener.Start();
		using (var warmUp = CreateClient(AccessIdA))
		{
			await GetDeviceAsync(warmUp, 1000);
		}

		var publishedByOneClient = Volatile.Read(ref published);
		publishedByOneClient.Should().BeGreaterThan(0, "the first transport to send publishes the instrument");

		for (var index = 0; index < 50; index++)
		{
			using var client = CreateClient(index % 2 == 0 ? AccessIdA : AccessIdB);
			await GetDeviceAsync(client, 1000 + index);
		}

		Volatile.Read(ref published).Should().Be(publishedByOneClient);
	}

	/// <summary>
	/// Sends a request meant for the portal to the local listener instead, keeping its path and query.
	/// </summary>
	private sealed class RewriteToLocal(Uri local, HttpMessageHandler inner) : DelegatingHandler(inner)
	{
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			request.RequestUri = new Uri(local, request.RequestUri!.PathAndQuery);
			return base.SendAsync(request, cancellationToken);
		}
	}

	/// <summary>
	/// A request as it arrived on the wire.
	/// </summary>
	private sealed record WireRequest(Uri? Uri, string? Authorization, string? Cookie);

	/// <summary>
	/// A local HTTP listener that records what actually arrived on the wire.
	/// </summary>
	private sealed class RecordingServer : IDisposable
	{
		private readonly HttpListener _listener = new();
		private readonly CancellationTokenSource _stopping = new();

		public RecordingServer()
		{
			// HttpListener cannot bind to port 0, so find a free port first
			using (var probe = new TcpListener(IPAddress.Loopback, 0))
			{
				probe.Start();
				BaseAddress = new Uri($"http://127.0.0.1:{((IPEndPoint)probe.LocalEndpoint).Port}/");
			}

			_listener.Prefixes.Add(BaseAddress.AbsoluteUri);
			_listener.Start();
			_ = Task.Run(ServeAsync);
		}

		public Uri BaseAddress { get; }

		public ConcurrentQueue<WireRequest> Requests { get; } = new();

		public Func<WireRequest, string> Respond { get; set; } = _ => string.Empty;

		public Func<WireRequest, string?> SetCookieFor { get; set; } = _ => null;

		private async Task ServeAsync()
		{
			while (!_stopping.IsCancellationRequested)
			{
				HttpListenerContext context;
				try
				{
					context = await _listener.GetContextAsync().ConfigureAwait(false);
				}
				catch (Exception exception) when (exception is HttpListenerException or ObjectDisposedException or InvalidOperationException)
				{
					return;
				}

				var recorded = new WireRequest(
					context.Request.Url,
					context.Request.Headers["Authorization"],
					context.Request.Headers["Cookie"]);
				Requests.Enqueue(recorded);
				context.Response.ContentType = "application/json";
				if (SetCookieFor(recorded) is { } setCookie)
				{
					context.Response.Headers.Add("Set-Cookie", setCookie);
				}

				await context.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(Respond(recorded))).ConfigureAwait(false);
				context.Response.Close();
			}
		}

		public void Dispose()
		{
			_stopping.Cancel();
			_listener.Close();
			_stopping.Dispose();
		}
	}
}

/// <summary>
/// The instrument count is process-wide, so these tests must not run alongside others that send over HTTP.
/// </summary>
[CollectionDefinition(nameof(SharedHttpTransportTests), DisableParallelization = true)]
public sealed class SharedHttpTransportTestsSerial;
