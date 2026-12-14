namespace PortailInterne.Api.Models;

/// <summary>
/// Un participant d'une série (l'organisateur compris), avec sa réponse et sa couleur pour toute la série.
/// </summary>
public class MeetingSeriesParticipant
{
	public int SeriesId { get; set; }
	public MeetingSeries Series { get; set; } = null!;
	public int EmployeeId { get; set; }
	public Employee Employee { get; set; } = null!;
	public ParticipantResponse Response { get; set; }
	public string? Color { get; set; }
}