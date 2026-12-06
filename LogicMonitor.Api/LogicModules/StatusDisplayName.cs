namespace LogicMonitor.Api.LogicModules;

/// <summary>
/// A display name shown for a status DataPoint when its value matches a condition
/// </summary>
[DataContract]
public class StatusDisplayName
{
	/// <summary>
	/// The id
	/// </summary>
	[DataMember(Name = "id")]
	public int Id { get; set; }

	/// <summary>
	/// The id of the DataPoint this display name belongs to
	/// </summary>
	[DataMember(Name = "datapointId")]
	public int DataPointId { get; set; }

	/// <summary>
	/// The text displayed when the condition matches, for example "Connected"
	/// </summary>
	[DataMember(Name = "statusDisplayName")]
	public string DisplayName { get; set; } = string.Empty;

	/// <summary>
	/// The comparison operator, for example "EQ"
	/// </summary>
	[DataMember(Name = "operator")]
	public string Operator { get; set; } = string.Empty;

	/// <summary>
	/// The value the DataPoint is compared with, as sent by the portal
	/// </summary>
	[DataMember(Name = "metricValue")]
	public string MetricValue { get; set; } = string.Empty;
}
