using Newtonsoft.Json;

namespace LogicMonitor.Api.Test.LogicModules;

/// <summary>
/// Offline deserialization of DataPoint.statusDisplayNames (issue #17). The datapoint is as read from
/// /setting/datasources on a live portal on 2026-12-06, trimmed to two entries.
/// </summary>
public class DataPointStatusDisplayNameTests
{
	private const string DataSourcePageJson = """
		{
			"total": 1,
			"searchId": null,
			"items": [
				{
					"id": 114345720,
					"name": "Dell_PowerVaultME4_VDisks",
					"dataPoints": [
						{
							"id": 27636,
							"name": "Health",
							"statusDisplayNames": [
								{ "id": 11, "datapointId": 27636, "statusDisplayName": "OK", "operator": "EQ", "metricValue": "0" },
								{ "id": 12, "datapointId": 27636, "statusDisplayName": "Degraded", "operator": "EQ", "metricValue": "1" }
							]
						},
						{
							"id": 27637,
							"name": "IOPS",
							"statusDisplayNames": []
						}
					]
				}
			]
		}
		""";

	private static readonly JsonSerializerSettings _strictSettings = new() { MissingMemberHandling = MissingMemberHandling.Error };

	[Fact]
	public void Deserialize_DataSourcePageWithObjectStatusDisplayNames_ReadsEveryField()
	{
		var page = JsonConvert.DeserializeObject<Page<DataSource>>(DataSourcePageJson, _strictSettings);

		var dataPoints = page!.Items.Should().ContainSingle().Subject.DataSourceDataPoints;
		var statusDisplayNames = dataPoints[0].StatusDisplayNames;
		statusDisplayNames.Should().HaveCount(2);
		statusDisplayNames[1].Id.Should().Be(12);
		statusDisplayNames[1].DataPointId.Should().Be(27636);
		statusDisplayNames[1].DisplayName.Should().Be("Degraded");
		statusDisplayNames[1].Operator.Should().Be("EQ");
		statusDisplayNames[1].MetricValue.Should().Be("1");
		dataPoints[1].StatusDisplayNames.Should().BeEmpty();
	}

	[Fact]
	public void Deserialize_NullStatusDisplayNames_DoesNotThrow()
	{
		var dataPoint = JsonConvert.DeserializeObject<DataPoint>("""{ "id": 1, "name": "Status", "statusDisplayNames": null }""", _strictSettings);

		dataPoint!.StatusDisplayNames.Should().BeNull();
	}
}
