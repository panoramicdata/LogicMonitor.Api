namespace LogicMonitor.Api;

/// <summary>
///     ConfigSource portal interaction
/// </summary>
public partial class LogicMonitorClient
{
	/// <summary>
	///     Get all collectors in a given collector group
	/// </summary>
	/// <param name="collectorGroupId">The collector group id</param>
	/// <param name="cancellationToken">The cancellation token</param>
	public Task<Page<Collector>> GetAllCollectorsByCollectorGroupIdAsync(
		int collectorGroupId,
		CancellationToken cancellationToken)
		=> GetBySubUrlAsync<Page<Collector>>(
			$"setting/collector/groups/{collectorGroupId}/collectors",
			cancellationToken
		);

	/// <summary>
	///     Download a collector
	/// </summary>
	/// <param name="collectorId">The collector ID</param>
	/// <param name="fileInfo">The fileInfo to download the Collector to</param>
	/// <param name="collectorPlatformAndArchitecture">The Collector platform and architecture</param>
	/// <param name="collectorDownloadType">The collector download type</param>
	/// <param name="collectorSize">The Collector size</param>
	/// <param name="collectorVersion">The collector version (e.g. 26001 for 26.001)</param>
	public Task DownloadCollectorAsync(
		int collectorId,
		FileInfo fileInfo,
		CollectorPlatformAndArchitecture collectorPlatformAndArchitecture,
		[Optional, DefaultParameterValue(CollectorDownloadType.FullPackage)] CollectorDownloadType collectorDownloadType,
		[Optional, DefaultParameterValue(CollectorSize.Small)] CollectorSize collectorSize,
		[Optional] int? collectorVersion)
		=> DownloadCollectorAsync(collectorId, fileInfo, collectorPlatformAndArchitecture,
			collectorDownloadType, collectorSize, collectorVersion, CancellationToken.None);

	/// <summary>
	///     Download a collector using the default download type, size and version
	/// </summary>
	/// <param name="collectorId">The collector ID</param>
	/// <param name="fileInfo">The fileInfo to download the Collector to</param>
	/// <param name="collectorPlatformAndArchitecture">The Collector platform and architecture</param>
	/// <param name="cancellationToken">The cancellation token</param>
	public Task DownloadCollectorAsync(
		int collectorId,
		FileInfo fileInfo,
		CollectorPlatformAndArchitecture collectorPlatformAndArchitecture,
		CancellationToken cancellationToken)
		=> DownloadCollectorAsync(
			collectorId,
			fileInfo,
			collectorPlatformAndArchitecture,
			CollectorDownloadType.FullPackage,
			CollectorSize.Small,
			null,
			cancellationToken);

	/// <summary>
	///     Download a collector
	/// </summary>
	/// <param name="collectorId">The collector ID</param>
	/// <param name="fileInfo">The fileInfo to download the Collector to</param>
	/// <param name="collectorPlatformAndArchitecture">The Collector platform and architecture</param>
	/// <param name="collectorDownloadType">The collector download type</param>
	/// <param name="collectorSize">The Collector size</param>
	/// <param name="collectorVersion">The collector version (e.g. 26001 for 26.001)</param>
	/// <param name="cancellationToken"></param>
	public async Task DownloadCollectorAsync(
		int collectorId,
		FileInfo fileInfo,
		CollectorPlatformAndArchitecture collectorPlatformAndArchitecture,
		CollectorDownloadType collectorDownloadType,
		CollectorSize collectorSize,
		int? collectorVersion,
		CancellationToken cancellationToken)
	{
		// Get the download token
		var downloadToken = await GetBySubUrlAsync<DownloadToken>($"setting/collector/collectors/{collectorId}/downloadToken", cancellationToken).ConfigureAwait(false);

		var suburl = $"setting/collector/collectors/{collectorId}/{(collectorDownloadType == CollectorDownloadType.Bootstrap ? "bootstraps" : "installers")}/{collectorPlatformAndArchitecture.ToString().ToLowerInvariant()}?";
		if (collectorVersion is not null)
		{
			suburl += $"collectorVersion={collectorVersion}&";
		}

		suburl += $"token={downloadToken.Token}&";
		suburl += "monitorOthers=true&";
		suburl += $"collectorSize={collectorSize.ToString().ToLowerInvariant()}&";
		suburl += "v=2";

		// URL should be like:
		// setting/collector/collectors/202/bootstraps/win64?collectorVersion=26001&token=88137D69D9A48FDFF60AFE0AC5EF4EAB450C9F05&monitorOthers=true&collectorSize=small&v=2

		// Download the collector
		await DownloadFile(suburl, fileInfo, cancellationToken).ConfigureAwait(false);
	}

	/// <summary>
	/// Gets the list of available Collector Versions
	/// </summary>
	/// <param name="cancellationToken">An optional CancellationToken</param>
	public Task<List<CollectorVersion>> GetAllCollectorVersionsAsync(
		CancellationToken cancellationToken
	)
		=> GetAllCollectorVersionsAsync(new(), cancellationToken);

	/// <summary>
	/// Gets the list of available Collector Versions
	/// </summary>
	/// <param name="filter">An optional filter</param>
	/// <param name="cancellationToken">An optional CancellationToken</param>
	public async Task<List<CollectorVersion>> GetAllCollectorVersionsAsync(
		Filter<CollectorVersion> filter,
		CancellationToken cancellationToken
	)
		=> [.. (await GetBySubUrlAsync<Page<CollectorVersion>>($"setting/collector/collectors/versions?{filter}", cancellationToken).ConfigureAwait(false))
		.Items
		.OrderByDescending(cv => cv.MajorVersion)
		.ThenByDescending(cv => cv.MinorVersion)];

	/// <summary>
	/// update collector
	/// </summary>
	/// <param name="id">The collector id</param>
	/// <param name="body">The body</param>
	/// <param name="cancellationToken">The cancellation token</param>
	public Task UpdateCollectorByIdAsync(
		int id,
		Collector body,
		CancellationToken cancellationToken)
		=> PutAsync(
			$"setting/collector/collectors/{id}",
			body,
			cancellationToken);

	/// <summary>
	/// update collector group
	/// </summary>
	/// <param name="id">The collector id</param>
	/// <param name="body">The body</param>
	/// <param name="cancellationToken">The cancellation token</param>
	public Task UpdateCollectorGroupByIdAsync(
		int id,
		CollectorGroup body,
		CancellationToken cancellationToken)
		=> PutAsync(
			$"setting/collector/groups/{id}",
			body,
			cancellationToken);

	/// <summary>
	/// Acknowledge that a collector is down
	/// </summary>
	/// <param name="id">The collector id</param>
	/// <param name="body">The body</param>
	/// <param name="cancellationToken">The cancellation token</param>
	public Task AcknowledgeCollectorDownAsync(
		int id,
		CollectorDownAcknowledgement body,
		CancellationToken cancellationToken)
		=> PostAsync<CollectorDownAcknowledgement, object>(
			body,
			$"setting/collector/collectors/{id}/ackdown",
			cancellationToken);
}
