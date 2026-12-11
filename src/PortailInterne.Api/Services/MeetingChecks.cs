using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PortailInterne.Api.Data;
using PortailInterne.Api.Dtos;
using PortailInterne.Api.Models;

namespace PortailInterne.Api.Services;

/// <summary>
/// Vérifications communes à un meeting simple et à une série : participants, heures, congés (R6),
/// chevauchements et conflits (R7, R21), horaire effectif de chacun.
/// </summary>
public class MeetingChecks
{
	private readonly AppDbContext _db;
	private readonly AccessScope _scope;
	private readonly TimeProvider _time;
	private readonly EffectiveScheduleService _schedule;
	private readonly SeriesOccurrences _series;

	public MeetingChecks(AppDbContext db, AccessScope scope, TimeProvider time, EffectiveScheduleService schedule, SeriesOccurrences series)
	{
		_db = db;
		_scope = scope;
		_time = time;
		_schedule = schedule;
		_series = series;
	}

	/// <summary>
	/// Un employé avec son prénom d'usage et le fuseau de son site.
	/// </summary>
	public Task<PersonInfo> LoadPersonAsync(int employeeId) =>
		_db.Employees
			.Where(e => e.Id == employeeId)
			.Select(e => new PersonInfo(e.Id, e.PreferredName ?? e.FirstName, e.LastName, e.Site.TimeZoneId))
			.FirstAsync();

	/// <summary>
	/// Les participants actifs, sans l'organisateur ni doublon ; ou un message d'erreur
	/// (bloc avec participants, meeting sans participant, meeting souple, participant introuvable ou inactif).
	/// </summary>
	public async Task<(List<PersonInfo> Participants, string? Error)> LoadParticipantsAsync(MeetingKind kind, MeetingFormRequest request, int organizerId)
	{	
		if (kind == MeetingKind.PersonalBlock)
		{
			if (request.ParticipantIds.Count > 0)
				return ([], "Un bloc personnel n'a pas de participants.");
			return ([], null);
		}
		
		var participantsIds = request.ParticipantIds.Where(p => p != organizerId).Distinct().ToList();
		if (participantsIds.Count == 0)
			return ([], "Ajoute au moins un participant.");

		if (request.IsFlexible)
			return ([], "Seul un bloc personnel peut être souple.");

		var participants = await _db.Employees
			.Where(e => participantsIds.Contains(e.Id) && e.IsActive)
			.Select(e => new PersonInfo(e.Id, e.PreferredName ?? e.FirstName, e.LastName, e.Site.TimeZoneId))
			.ToListAsync();

		if (participants.Count != participantsIds.Count)
			return ([], "Un des participants est introuvable ou inactif.");

		return (participants, null);
	}

	/// <summary>
	/// Vérifie un créneau en UTC : fin après début, tranches de 15 min, même jour dans le fuseau de l'organisateur, pas dans le passé.
	/// </summary>
	public string? ValidateTimes(DateTime start, DateTime end, TimeZoneInfo zone)
	{
		if (start.Kind != DateTimeKind.Utc || end.Kind != DateTimeKind.Utc)
			return "Les heures doivent inclure leur fuseau (UTC).";
		
		if (end <= start)
			return "La fin doit être après le début.";

		if (!IsOnSlot(start) || !IsOnSlot(end))
			return "Les heures vont par tranche de 15 minutes.";
		
		var localStart = TimeZoneInfo.ConvertTimeFromUtc(start, zone);
		var localEnd = TimeZoneInfo.ConvertTimeFromUtc(end, zone);

		var sameDay = localStart.Date == localEnd.Date
			|| (localEnd.TimeOfDay == TimeSpan.Zero && localEnd.Date == localStart.Date.AddDays(1));

		if (!sameDay)
			return "Un événement doit commencer et finir le même jour.";
		
		var now = _time.GetUtcNow().UtcDateTime;
		var currentSlot = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute - now.Minute % 15, 0, DateTimeKind.Utc);

		if (start < currentSlot)
			return "Cet horaire est déjà passé.";

		return null;
	}

	/// <summary>
	/// Nettoyer le lieu, et refuser un lien qui n'est pas http(s).
	/// </summary>
	public static (string? Value, string? Error) ValidateLocation(string? location)
	{
		if (String.IsNullOrWhiteSpace(location))
			return (null, null);
		
		var value = location.Trim();
		var hasScheme = Regex.IsMatch(value, @"^[A-Za-z][A-Za-z0-9+.\-]*:\S");

		if (hasScheme && !value.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !value.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
			return (null, "Seuls les liens http:// ou https:// sont acceptés.");

		if (hasScheme && !Uri.TryCreate(value, UriKind.Absolute, out _))
			return (null, "Seuls les liens http:// ou https:// sont acceptés.");
		
		return (value, null);
	}

	/// <summary>
	/// R6, meeting simple : le message si l'organisateur ou un participant est en congé approuvé ce jour-là (dans son fuseau), sinon null.
	/// </summary>
	public async Task<string?> FindLeaveErrorAsync(DateTime start, DateTime end, PersonInfo? organizer, List<PersonInfo> participants)
	{
		var everyoneIds = participants.Select(p => p.Id).ToList();
		if (organizer is not null)
			everyoneIds.Add(organizer.Id);

		var leaves = await _db.LeaveRequests
			.Where(l => l.Status == LeaveStatus.Approuve
				&& l.StartDate <= end.Date.AddDays(1) && l.EndDate >= start.Date.AddDays(-1)
				&& everyoneIds.Contains(l.EmployeeId))
			.ToListAsync();

		if (organizer is not null)
		{
			var organizerDates = MeetingTime.LocalDates(start, end, organizer.Zone);
			if (leaves.Any(l => l.EmployeeId == organizer.Id && Overlaps(l, organizerDates)))
				return $"{(organizer.Id == _scope.CallerEmployeeId ? "Tu es" : $"{organizer.FullName} est")} en congé ce jour-là.";
		}

		var onLeave = participants
			.Where(p =>
			{
				var dates = MeetingTime.LocalDates(start, end, p.Zone);
				return leaves.Any(l => l.EmployeeId == p.Id && Overlaps(l, dates));
			})
			.Select(p => p.FullName)
			.Order()
			.ToList();

		if (onLeave.Count > 0)
			return $"{string.Join(" et ", onLeave)} {(onLeave.Count == 1 ? "est" : "sont")} en congé ce jour-là.";

		return null;
	}

	/// <summary>
	/// Les meetings et blocs de ces personnes qui chevauchent [start, end[ (participations déclinées exclues).
	/// excludeMeetingId : le meeting en cours de modification, pour qu'il ne se chevauche pas lui-même.
	/// </summary>
	public async Task<List<Overlap>> LoadOverlapsAsync(List<PersonInfo> everyone, DateTime start, DateTime end, int? excludeMeetingId = null, int? excludeSeriesId = null, (int SeriesId, DateTime OriginalStartLocal)? excludeOccurrence = null)
	{
		var everyoneIds = everyone.Select(e => e.Id).ToList();

		var participants = await _db.MeetingParticipants
			.Where(p => everyoneIds.Contains(p.EmployeeId)
				&& p.Meeting.StartAt < end
				&& p.Meeting.EndAt > start
				&& p.MeetingId != excludeMeetingId
				&& p.Response != ParticipantResponse.Decline)
			.Select(p => new Overlap(
				p.EmployeeId,
				p.MeetingId,
				null,
				p.Meeting.Title,
				p.Meeting.Kind,
				p.Meeting.StartAt,
				p.Meeting.EndAt,
				p.Meeting.OrganizerId,
				p.Meeting.Organizer.Site.TimeZoneId,
				p.Meeting.IsTeamMeeting,
				p.Meeting.IsFlexible
			))
			.ToListAsync();

		var occurrences = (await _series.LoadAsync(everyoneIds, start, end))
			.Where(o => o.Response != ParticipantResponse.Decline
				&& excludeSeriesId != o.Series.Id 
				&& (excludeOccurrence is null
					|| excludeOccurrence.Value.SeriesId != o.Series.Id
					|| excludeOccurrence.Value.OriginalStartLocal != o.Occurrence.OriginalStartLocal))
			.Select(o => new Overlap(
				o.EmployeeId,
				0,
				o.Series.Id,
				o.Occurrence.Title,
				o.Series.Kind,
				o.Occurrence.StartAt,
				o.Occurrence.EndAt,
				o.Series.OrganizerId,
				o.Series.TimeZoneId,
				o.Series.IsTeamMeeting,
				o.Series.IsFlexible
			))
			.ToList();

		return [..participants, ..occurrences];
	}

	/// <summary>
	/// Un conflit par personne qui a un chevauchement ; un bloc souple n'en est pas un pour un meeting d'équipe (R21).
	/// </summary>
	public static List<MeetingConflict> FindConflicts(List<Overlap> overlaps, List<PersonInfo> everyone, bool isTeamMeeting)
	{
		return overlaps
			.Where(o => !(isTeamMeeting && o.IsFlexible))
			.GroupBy(o => o.EmployeeId)
			.Select(g =>
			{
				var person = everyone.First(e => e.Id == g.Key);
				return new MeetingConflict
				{
					EmployeeId = g.Key,
					FirstName = person.FirstName,
					LastName = person.LastName,
					WithTeamMeeting = g.Any(o => o.IsTeamMeeting)
				};
			})
			.ToList();
	}

	/// <summary>
	/// Les participants hors de leur horaire effectif (jour non travaillé, férié, hors heures, absence), dans leur fuseau.
	/// </summary>
	public async Task<List<MeetingOutsideHours>> FindOutsideHoursAsync(List<PersonInfo> participants, DateTime start, DateTime end)
	{
		List<MeetingOutsideHours> outsideHours = [];
		foreach (var participant in participants)
		{
			var (first, last) = MeetingTime.LocalDates(start, end, participant.Zone);

			OutsideHoursReason? reason;
			if (first != last)
				reason = OutsideHoursReason.OutsideHours;
			else
			{
				var day = (await _schedule.ForAsync(participant.Id, first, last))[0];
				var localStart = TimeOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(start, participant.Zone));
				var localEnd = TimeOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(end, participant.Zone));
				reason = MeetingTime.FindOutsideHoursReason(day, localStart, localEnd);
			}

			if (reason is not null)
			{
				outsideHours.Add(new MeetingOutsideHours
				{
					EmployeeId = participant.Id,
					FirstName = participant.FirstName,
					LastName = participant.LastName,
					Reason = reason.Value
				});
			}
		}

		return outsideHours;
	}

	/// <summary>
	/// La réponse 409 d'un meeting simple : message résumé, conflits et personnes hors horaire.
	/// </summary>
	public static MeetingConflictResponse BuildConflictResponse(List<MeetingConflict> conflicts, List<MeetingOutsideHours> outsideHours)
	{
		List<string> messages = [];

		if (conflicts.Count > 0)
			messages.Add($"Conflit d'horaire pour {conflicts.Count} {(conflicts.Count == 1 ? "personne" : "personnes")}.");

		if (outsideHours.Count > 0)
			messages.Add($"{outsideHours.Count} {(outsideHours.Count == 1 ? "personne est hors de son" : "personnes sont hors de leur")} horaire.");

		return new MeetingConflictResponse
		{
			Message = string.Join(" ", messages),
			Conflicts = conflicts,
			OutsideHours = outsideHours
		};
	}

	/// <summary>La réponse 409 d'une série : « 1 occurrence pose problème. » / « 3 occurrences posent problème. » et la liste.</summary>
	public static SeriesConflictResponse BuildSeriesConflictResponse(List<SeriesOccurrenceIssue> issues) => new()
	{
		Message = issues.Count == 1 ? "1 occurrence pose problème." : $"{issues.Count} occurrences posent problème.",
		Occurrences = issues
	};

	/// <summary>
	/// Série : pour chaque occurrence, qui est en congé approuvé (signalé, pas refusé), en conflit ou hors de son horaire.
	/// Charge congés, chevauchements et horaires une seule fois sur tout l'horizon, puis compare en mémoire.
	/// Rend seulement les occurrences qui posent problème. La liste d'occurrences ne doit pas être vide.
	/// </summary>
	public async Task<List<SeriesOccurrenceIssue>> CheckOccurrencesAsync(List<Occurrence> occurrences, PersonInfo organizer, List<PersonInfo> participants, bool isTeamMeeting, int? excludeSeriesId = null)
	{
		List<PersonInfo> everyone = [organizer, .. participants];
		var ids = everyone.Select(p => p.Id).ToList();
		var from = occurrences[0].StartAt.Date.AddDays(-1);
		var to = occurrences[^1].EndAt.Date.AddDays(1);

		var leaves = await _db.LeaveRequests
			.Where(l => l.Status == LeaveStatus.Approuve
				&& ids.Contains(l.EmployeeId)
				&& l.StartDate <= to && l.EndDate >= from)
			.ToListAsync();

		var overlaps = await LoadOverlapsAsync(everyone, occurrences[0].StartAt, occurrences[^1].EndAt, excludeSeriesId: excludeSeriesId);

		var schedules = new Dictionary<int, Dictionary<DateOnly, EffectiveDay>>();

		foreach (var participant in participants)
		{
			var first = MeetingTime.LocalDates(occurrences[0].StartAt, occurrences[0].EndAt, participant.Zone).First;
			var last = MeetingTime.LocalDates(occurrences[^1].StartAt, occurrences[^1].EndAt, participant.Zone).Last;

			var days = await _schedule.ForAsync(participant.Id, first, last);
			schedules[participant.Id] = days.ToDictionary(d => d.Date);
		}

		List<SeriesOccurrenceIssue> issues = [];

		foreach (var occurrence in occurrences)
		{
			var start = occurrence.StartAt;
			var end = occurrence.EndAt;

			// 1. Congés approuvés : organisateur compris, signalés au lieu de refuser
			var onLeave = everyone
				.Where(p => leaves.Any(l => l.EmployeeId == p.Id && Overlaps(l, MeetingTime.LocalDates(start, end, p.Zone))))
				.Select(p => p.FullName)
				.Order()
				.ToList();

			// 2. Conflits : seulement les chevauchements de cette occurrence
			var occurrenceOverlaps = overlaps.Where(o => o.StartAt < end && o.EndAt > start).ToList();
			var conflicts = FindConflicts(occurrenceOverlaps, everyone, isTeamMeeting);

			// 3. Hors horaire : le corps de FindOutsideHoursAsync, l'horaire lu dans le dictionnaire
			List<MeetingOutsideHours> outsideHours = [];
			foreach (var participant in participants)
			{
				var (first, last) = MeetingTime.LocalDates(start, end, participant.Zone);

				OutsideHoursReason? reason;
				if (first != last)
					reason = OutsideHoursReason.OutsideHours;
				else
				{
					var day = schedules[participant.Id][first];
					var localStart = TimeOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(start, participant.Zone));
					var localEnd = TimeOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(end, participant.Zone));
					reason = MeetingTime.FindOutsideHoursReason(day, localStart, localEnd);
				}

				if (reason is not null)
					outsideHours.Add(new MeetingOutsideHours
					{
						EmployeeId = participant.Id,
						FirstName = participant.FirstName,
						LastName = participant.LastName,
						Reason = reason.Value
					});
			}

			// 4. On ne garde que les occurrences qui posent problème
			if (onLeave.Count > 0 || conflicts.Count > 0 || outsideHours.Count > 0)
				issues.Add(new SeriesOccurrenceIssue
				{
					StartAt = start,
					EndAt = end,
					OnLeave = onLeave,
					Conflicts = conflicts,
					OutsideHours = outsideHours
				});
		}

		return issues;
	}

	/// <summary>
	/// Vrai si l'heure tombe sur une tranche de 15 minutes.
	/// </summary>
	private static bool IsOnSlot(DateTime t)
	{
		return t.Minute % 15 == 0 && t.Second == 0 && t.Millisecond == 0;
	}

	/// <summary>
	/// Vrai si la couleur est absente ou fait partie de la palette (R22).
	/// </summary>
	public static bool IsValidColor(string? color) => color is null || MeetingColors.All.Contains(color);

	/// <summary>
	/// Vrai si le congé couvre au moins une des dates locales (première, dernière).
	/// </summary>
	private static bool Overlaps(LeaveRequest leave, (DateOnly First, DateOnly Last) dates) =>
		DateOnly.FromDateTime(leave.StartDate) <= dates.Last && DateOnly.FromDateTime(leave.EndDate) >= dates.First;
}

/// <summary>
/// Une personne d'un meeting : prénom d'usage, nom et fuseau de son site.
/// </summary>
public record PersonInfo(int Id, string FirstName, string LastName, string TimeZoneId)
{
	public string FullName => $"{FirstName} {LastName}";
	public TimeZoneInfo Zone => TimeZoneInfo.FindSystemTimeZoneById(TimeZoneId);
}

/// <summary>
/// Un meeting ou bloc existant d'une personne qui chevauche le créneau étudié.
/// </summary>
public record Overlap(
	int EmployeeId,
	int MeetingId,
	int? SeriesId,
	string Title,
	MeetingKind Kind,
	DateTime StartAt,
	DateTime EndAt,
	int OrganizerId,
	string OrganizerTimeZoneId,
	bool IsTeamMeeting,
	bool IsFlexible);
