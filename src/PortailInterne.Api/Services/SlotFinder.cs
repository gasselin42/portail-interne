using PortailInterne.Api.Dtos;
using PortailInterne.Api.Models;

namespace PortailInterne.Api.Services;

public class SlotFinder
{
	private readonly AvailabilityService _availability;
	private readonly TimeProvider _time;

	public SlotFinder(AvailabilityService availability, TimeProvider time)
	{
		_availability = availability;
		_time = time;
	}

	/// <summary>
	/// R27 : jusqu'à 3 propositions, sur 3 jours différents (fuseau de l'organisateur), dans les 14 prochains jours ;
	/// sans résultat, le message nomme le participant qui bloque le plus.
	/// </summary>
	public async Task<FindSlotsResponse> FindAsync(PersonInfo organizer, List<PersonInfo> participants, FindSlotsRequest request, bool isTeamMeeting)
	{
		// 1. La fenêtre : maintenant arrondi à la tranche de 15 min suivante → + 14 jours (un peu plus loin pour une série)
		var now = _time.GetUtcNow().UtcDateTime;
		var rounded = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute - now.Minute % 15, 0, DateTimeKind.Utc);
		var from = rounded == now ? rounded : rounded.AddMinutes(15);
		var to = from.AddDays(14);
		
		var loadEnd = request.Recurrence is null ? to : request.Recurrence.Frequency switch
		{
			RecurrenceFrequency.Daily => to.AddDays(3 * request.Recurrence.Interval),
			RecurrenceFrequency.Weekly => to.AddDays(7 * 3 * request.Recurrence.Interval + 7),
			RecurrenceFrequency.Monthly => to.AddMonths(3 * request.Recurrence.Interval).AddDays(1),
			_ => to,
		};

		if (loadEnd > to.AddMonths(12))
			loadEnd = to.AddMonths(12);
	
		// 2. Le libre / occupé de tout le monde : _availability.LoadAsync(ids, début, fin chargée)
		List<int> ids = [organizer.Id, .. participants.Select(p => p.Id)];
		var availabilities = await _availability.LoadAsync(ids, from, loadEnd);
	
		// 3. var starts = Search(…) avec tout le monde ; si au moins un résultat → la réponse
		var search = Search(availabilities, from, to, loadEnd, request.DurationMinutes, request.Recurrence, organizer, [organizer, ..participants], isTeamMeeting, 3);
		
		if (search.Count > 0)
			return new() { Slots = search.Select(s => new SlotProposal { StartAt = s, EndAt = s.AddMinutes(request.DurationMinutes) }).ToList() };
		
		// 4. Sinon : Search sans chaque participant, garder celui qui libère le plus de jours → le message
		EmployeeAvailability? blocker = null;
		var bestDays = 0;

		foreach (var participant in participants)
		{
			var others = availabilities.Where(a => a.EmployeeId != participant.Id).ToList();
			var days = Search(others, from, to, loadEnd, request.DurationMinutes, request.Recurrence, organizer, [organizer, ..participants], isTeamMeeting, 14).Count;

			if (days > bestDays)
			{
				bestDays = days;
				blocker = availabilities.First(a => a.EmployeeId == participant.Id);
			}
		}

		string msg = "Aucun créneau commun sur 14 jours.";

		if (blocker is null || bestDays == 0)
			return new() { Message = msg };
		else
			return new() {
				Blocker = new() { DaysWithout = bestDays, EmployeeId = blocker.EmployeeId, FirstName = blocker.FirstName, LastName = blocker.LastName },
				Message = msg + $" Sans {blocker.FirstName} {blocker.LastName} : {bestDays} " + (bestDays > 1 ? "jours possibles." : "jour possible.")
			};
	}

	/// <summary>
	/// Les premiers départs (au plus maxDays, un par jour de l'organisateur) où toutes ces personnes sont libres,
	/// en avançant de 15 min en 15 min sur [from, to] ; pour une série, ses 4 premières occurrences doivent l'être aussi.
	/// </summary>
	private static List<DateTime> Search(List<EmployeeAvailability> people, DateTime from, DateTime to, DateTime loadEnd, int durationMinutes,
		RecurrenceRequest? recurrence, PersonInfo organizer, List<PersonInfo> everyone, bool isTeamMeeting, int maxDays)
	{
		List<DateTime> slots = [];
		var interval = from;

		while (interval.AddMinutes(durationMinutes) <= to && slots.Count < maxDays)
		{
			var localStart = TimeZoneInfo.ConvertTimeFromUtc(interval, organizer.Zone);

			if (recurrence?.Frequency == RecurrenceFrequency.Weekly
				&& !recurrence.DaysOfWeek!.Value.HasFlag((WeekDays)(1 << (((int)localStart.DayOfWeek + 6) % 7))))
			{
				interval = interval.AddMinutes(15);
				continue;
			}

			var end = interval.AddMinutes(durationMinutes);

			// Les créneaux à vérifier : celui-ci pour un meeting simple, les 4 premières occurrences pour une série
			List<(DateTime Start, DateTime End)> toCheck = [(interval, end)];

			if (recurrence is not null)
			{
				var series = new MeetingSeries
				{
					FirstStartLocal = localStart,
					DurationMinutes = durationMinutes,
					Interval = recurrence.Interval,
					Frequency = recurrence.Frequency!.Value,
					DaysOfWeek = recurrence.DaysOfWeek,
					TimeZoneId = organizer.TimeZoneId,
					Count = 4
				};

				toCheck = RecurrenceExpander.Expand(series, interval, interval.AddYears(1))
					.Where(o => o.StartAt < loadEnd)
					.Select(o => (o.StartAt, o.EndAt))
					.ToList();
			}

			// Tout le monde doit être libre sur chacun de ces créneaux
			var allFree = toCheck.All(slot => people.All(p =>
				IsFree(p, everyone.Find(e => e.Id == p.EmployeeId)!.Zone, slot.Start, slot.End, isTeamMeeting)));

			if (!allFree)
			{
				interval = interval.AddMinutes(15);
				continue;
			}

			slots.Add(interval);
			interval = MeetingTime.ToUtc(DateOnly.FromDateTime(localStart).AddDays(1), TimeOnly.MinValue, organizer.Zone);
		}

		return slots;
	}

	/// <summary>
	/// Vrai si la personne est libre sur [start, end] : dans un jour travaillé (8 h → 17 h en semaine si son horaire n'est pas défini)
	/// et sans chevauchement avec un créneau occupé (un bloc souple ne compte pas pour un meeting d'équipe).
	/// </summary>
	private static bool IsFree(EmployeeAvailability person, TimeZoneInfo zone, DateTime start, DateTime end, bool isTeamMeeting)
	{
		var localStart = TimeZoneInfo.ConvertTimeFromUtc(start, zone);
		var localEnd = TimeZoneInfo.ConvertTimeFromUtc(end, zone);
		var day = person.Days.Where(d => d.Day == DateOnly.FromDateTime(localStart)).FirstOrDefault();
		
		if (day is null || day.Status == DayStatus.NotWorking)
			return false;
		
		if (day.Status == DayStatus.Working && !(start >= day.StartAt && end <= day.EndAt))
			return false;
		
		if (day.Status == DayStatus.Undefined && !(day.Day.DayOfWeek != DayOfWeek.Sunday && day.Day.DayOfWeek != DayOfWeek.Saturday && localStart >= localStart.Date.AddHours(8) && localEnd <= localStart.Date.AddHours(17)))
			return false;

		if (person.Busy.Any(b => b.StartAt < end && b.EndAt > start && !(isTeamMeeting && b.Kind == BusyKind.FlexibleBusy)))
			return false;

		return true;
	}
}
