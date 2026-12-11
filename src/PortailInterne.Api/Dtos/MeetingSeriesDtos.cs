using System.ComponentModel.DataAnnotations;
using PortailInterne.Api.Models;

namespace PortailInterne.Api.Dtos;

/// <summary>
/// Créer une série : les champs d'un meeting (StartAt / EndAt = la première occurrence, en UTC) et la règle.
/// </summary>
public class CreateMeetingSeriesRequest : CreateMeetingRequest
{
	[Required(ErrorMessage = "La fréquence est obligatoire.")]
	public RecurrenceFrequency? Frequency { get; set; }
	public int Interval { get; set; } = 1;
	public WeekDays? DaysOfWeek { get; set; }
	public DateOnly? Until { get; set; }
	public int? Count { get; set; }
}

public class SaveMeetingResponseRequest
{
	public ParticipantResponse Response { get; set; }
}

public class UpdateOccurrenceRequest
{
	[Required(ErrorMessage = "Le titre est obligatoire.")]
	[MaxLength(200, ErrorMessage = "Le titre doit avoir 200 caractères au maximum.")]
	public string Title { get; set; } = string.Empty;

	[MaxLength(2000, ErrorMessage = "La description doit avoir 2000 caractères au maximum.")]
	public string? Description { get; set; }

	[Required(ErrorMessage = "La date et l'heure du début sont obligatoires.")]
	public DateTime? StartAt { get; set; }

	[Required(ErrorMessage = "La date et l'heure de la fin sont obligatoires.")]
	public DateTime? EndAt { get; set; }

	[MaxLength(500, ErrorMessage = "Le lieu doit avoir 500 caractères au maximum.")]
	public string? Location { get; set; }

	public bool ConfirmConflicts { get; set; }
}

public class UpdateMeetingSeriesRequest : MeetingFormRequest
{
	[Required(ErrorMessage = "La fréquence est obligatoire.")]
	public RecurrenceFrequency? Frequency { get; set; }
	public int Interval { get; set; } = 1;
	public WeekDays? DaysOfWeek { get; set; }
	public DateOnly? Until { get; set; }
	public int? Count { get; set; }
}

public class MeetingSeriesResponse
{
	public int Id { get; set; }
	public int OrganizerId { get; set; }
	public MeetingKind Kind { get; set; }
	public string Title { get; set; } = string.Empty;
	public string? Description { get; set; }
	public string? Location { get; set; }
	public bool IsTeamMeeting { get; set; }
	public bool IsFlexible { get; set; }
	public RecurrenceFrequency Frequency { get; set; }
	public int Interval { get; set; }
	public WeekDays? DaysOfWeek { get; set; }
	public DateOnly? Until { get; set; }
	public int? Count { get; set; }
	public DateTime FirstStartAt { get; set; }
	public DateTime FirstEndAt { get; set; }
	public List<SeriesOccurrenceIssue> Issues { get; set; } = [];
}

public class MeetingSeriesDetailResponse
{
	public MeetingSeriesResponse Series { get; set; } = null!;
	public string RuleText { get; set; } = string.Empty;
	public MeetingPerson Organizer { get; set; } = null!;
	public List<MeetingPerson> Participants { get; set; } = [];
	public string? MyColor { get; set; } = string.Empty;
	public ParticipantResponse? MyResponse { get; set; }
	public bool CanEdit { get; set; }

	/// <summary>
	/// La date locale de la dernière occurrence d'une série « N fois »
	/// null pour une série sans fin ou qui finit à une date.
	/// </summary>
	public DateOnly? LastDate { get; set; }
}

public class SeriesOccurrenceResponse
{
	public int SeriesId { get; set; }
	public DateTime OriginalStartLocal { get; set; }
	public DateTime StartAt { get; set; }
	public DateTime EndAt { get; set; }
	public string Title { get; set; } = string.Empty;
	public string? Description { get; set; }
	public string? Location { get; set; }
	public bool IsException { get; set; }
}

public class SeriesConflictResponse
{
	public string Message { get; set; } = string.Empty;
	public List<SeriesOccurrenceIssue> Occurrences { get; set; } = [];
}

public class SeriesOccurrenceIssue
{
	public DateTime StartAt { get; set; }
	public DateTime EndAt { get; set; }
	public List<string> OnLeave { get; set; } = [];
	public List<MeetingConflict> Conflicts { get; set; } = [];
	public List<MeetingOutsideHours> OutsideHours { get; set; } = [];
}

public class FindSlotsRequest
{
	public List<int> ParticipantIds { get; set; } = [];

	[Range(15, 480, ErrorMessage = "La durée doit être entre 15 et 480 minutes.")]
	public int DurationMinutes { get; set; }

	[Required(ErrorMessage = "Le type est obligatoire.")]
	public MeetingKind? Kind { get; set; }

	public RecurrenceRequest? Recurrence { get; set; }
}

public class FindSlotsResponse
{
	public List<SlotProposal> Slots { get; set; } = [];
	public string? Message { get; set; }
	public BlockerResponse? Blocker { get; set; } 
}

public class RecurrenceRequest
{
	[Required(ErrorMessage = "La fréquence est obligatoire.")]
	public RecurrenceFrequency? Frequency { get; set; }
	public int Interval { get; set; } = 1;
	public WeekDays? DaysOfWeek { get; set; }
}

public class BlockerResponse
{
	public int EmployeeId { get; set; }
	public string FirstName { get; set; } = string.Empty;
	public string LastName { get; set; } = string.Empty;
	public int DaysWithout { get; set; }
}

public class SlotProposal
{
	public DateTime StartAt { get; set; }
	public DateTime EndAt { get; set; }
}
