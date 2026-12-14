namespace PortailInterne.Api.Models;

/// <summary>
/// Une occurrence d'une série annulée, déplacée ou modifiée ; au plus une par occurrence.
/// </summary>
public class MeetingOccurrenceException
{
	public int Id { get; set; }
	public int SeriesId { get; set; }
	public MeetingSeries Series { get; set; } = null!;
	/// <summary>
	/// La place que l'occurrence aurait selon la règle, en heure locale : c'est elle qui l'identifie.
	/// </summary>
	public DateTime OriginalStartLocal { get; set; }
	public bool IsCancelled { get; set; }
	/// <summary>
	/// Nouvelle place, en UTC ; remplie seulement si l'occurrence est déplacée (avec EndAt).
	/// </summary>
	public DateTime? StartAt { get; set; }
	public DateTime? EndAt { get; set; }
	/// <summary>
	/// Remplis seulement s'ils diffèrent de ceux de la série (l'exception ne garde que les différences avec la règle).
	/// </summary>
	public string? Title { get; set; }
	public string? Description { get; set; }
	public string? Location { get; set; }
}