namespace PortailInterne.Api.Models;

/// <summary>
/// Un meeting ou bloc récurrent : on stocke la règle, jamais les occurrences (calculées par RecurrenceExpander).
/// </summary>
public class MeetingSeries
{
	public int Id { get; set; }
	public MeetingKind Kind { get; set; }
	public int OrganizerId { get; set; }
	public Employee Organizer { get; set; } = null!;
	public string Title { get; set; } = string.Empty;
	public string? Description { get; set; }
	public bool IsTeamMeeting { get; set; }
	public bool IsFlexible { get; set; }
	/// <summary>
	/// Le fuseau de l'organisateur à la création : la série suit son heure locale (10h reste 10h).
	/// </summary>
	public string TimeZoneId { get; set; } = string.Empty;
	/// <summary>
	/// Le début de la première occurrence, en heure locale de TimeZoneId (Kind Unspecified).
	/// </summary>
	public DateTime FirstStartLocal { get; set; }
	public int DurationMinutes { get; set; }
	public RecurrenceFrequency Frequency { get; set; }
	/// <summary>
	/// 1 = chaque jour / semaine / mois ; 2 = un sur deux, etc.
	/// </summary>
	public int Interval { get; set; }
	/// <summary>
	/// Hebdomadaire seulement : les jours choisis, combinés (lundi + jeudi = 9).
	/// </summary>
	public WeekDays? DaysOfWeek { get; set; }
	/// <summary>
	/// Dernier jour possible, inclus. Au plus un de Until et Count ; aucun des deux = série sans fin.
	/// </summary>
	public DateOnly? Until { get; set; }
	/// <summary>
	/// Nombre d'occurrences (pas de semaines) ; une occurrence annulée compte quand même.
	/// </summary>
	public int? Count { get; set; }
	public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
	public List<MeetingSeriesParticipant> Participants { get; set; } = [];
	public List<MeetingOccurrenceException> Exceptions { get; set; } = [];
}

/// <summary>
/// La fréquence d'une série.
/// </summary>
public enum RecurrenceFrequency
{
	Daily = 0,
	Weekly = 1,
	Monthly = 2
}

/// <summary>
/// Jours de la semaine combinables : une puissance de 2 par jour, lundi en premier.
/// </summary>
[Flags]
public enum WeekDays
{
	Monday = 1,
	Tuesday = 2,
	Wednesday = 4,
	Thursday = 8,
	Friday = 16,
	Saturday = 32,
	Sunday = 64
}

/** [Flags]
var days = WeekDays.Monday | WeekDays.Wednesday;   // combiner (« ou » bit à bit) → 5

days.HasFlag(WeekDays.Wednesday);                   // tester → true
days.HasFlag(WeekDays.Friday);                      // → false

days &= ~WeekDays.Monday;                           // retirer un jour → Wednesday (4)
*/