using Microsoft.EntityFrameworkCore;
using PortailInterne.Api.Data;
using PortailInterne.Api.Dtos;
using PortailInterne.Api.Models;

namespace PortailInterne.Api.Services;

/// <summary>
/// Le libre / occupé de plusieurs employés sur une fenêtre UTC : jours (travaillé, non travaillé, non défini, avec leurs heures en UTC)
/// et créneaux occupés (meetings, occurrences de séries, congés, absences ; blocs souples à part).
/// Utilisé par GET /api/availability et par « Trouver un créneau ».
/// </summary>
public class AvailabilityService
{
	private readonly AppDbContext _db;
	private readonly EffectiveScheduleService _schedule;
	private readonly SeriesOccurrences _series;

	public AvailabilityService(AppDbContext db, EffectiveScheduleService schedule, SeriesOccurrences series)
	{
		_db = db;
		_schedule = schedule;
		_series = series;
	}

	/// <summary>
	/// Une entrée par employé actif demandé, triée par nom ; un employé introuvable ou inactif est absent du résultat
	/// (l'appelant compare les nombres pour le refuser).
	/// </summary>
	public async Task<List<EmployeeAvailability>> LoadAsync(IReadOnlyCollection<int> ids, DateTime windowStart, DateTime windowEnd)
	{
		var employees = await _db.Employees
			.AsNoTracking()
			.Where(e => ids.Contains(e.Id) && e.IsActive)
			.OrderBy(e => e.LastName)
			.ThenBy(e => e.DisplayFirstNameKey)
			.ThenBy(e => e.Id)
			.Select(e => new { e.Id, FirstName = e.PreferredName ?? e.FirstName, e.LastName, e.Site.TimeZoneId })
			.ToListAsync();

		var events = await _db.MeetingParticipants
			.Where(p => ids.Contains(p.EmployeeId)
				&& p.Meeting.StartAt < windowEnd
				&& p.Meeting.EndAt > windowStart
				&& p.Response != ParticipantResponse.Decline)
			.Select(p => new { p.EmployeeId, p.Meeting.StartAt, p.Meeting.EndAt, p.Meeting.IsFlexible })
			.ToListAsync();

		var occurrences = await _series.LoadAsync(ids, windowStart, windowEnd);

		var result = new List<EmployeeAvailability>();

		foreach (var employee in employees)
		{
			var employeeZone = TimeZoneInfo.FindSystemTimeZoneById(employee.TimeZoneId);
			var (first, last) = MeetingTime.LocalDates(windowStart, windowEnd, employeeZone);
			var days = await _schedule.ForAsync(employee.Id, first, last);

			var availability = new EmployeeAvailability
			{
				EmployeeId = employee.Id,
				FirstName = employee.FirstName,
				LastName = employee.LastName,
				Days = days.Select(d => ToAvailabilityDay(d, employeeZone)).ToList(),
			};

			availability.Busy.AddRange(days.SelectMany(d => AbsenceSlots(d, employeeZone)));
			availability.Busy.AddRange(days.SelectMany(d => LeaveSlots(d, employeeZone)));
			availability.Busy.AddRange(events.Where(e => e.EmployeeId == employee.Id).Select(e => new BusySlot { StartAt = e.StartAt, EndAt = e.EndAt, Kind = e.IsFlexible ? BusyKind.FlexibleBusy : BusyKind.Busy } ));
			availability.Busy.AddRange(occurrences.Where(o => o.EmployeeId == employee.Id && o.Response != ParticipantResponse.Decline)
				.Select(o => new BusySlot { StartAt = o.Occurrence.StartAt, EndAt = o.Occurrence.EndAt, Kind = o.Series.IsFlexible ? BusyKind.FlexibleBusy : BusyKind.Busy } ));

			availability.Busy = availability.Busy.OrderBy(b => b.StartAt).ToList();

			result.Add(availability);
		}

		return result;
	}

	/// <summary>Un jour de l'horaire effectif, avec ses heures converties en UTC.</summary>
	private static AvailabilityDay ToAvailabilityDay(EffectiveDay day, TimeZoneInfo zone)
	{
		DayStatus status = DayStatus.Working;
	
		if (day.Source == DaySource.NonDefini)
			status = DayStatus.Undefined;
		else if (day.StartTime is null || day.EndTime is null)
			status = DayStatus.NotWorking;

		return new AvailabilityDay
		{
			Day = day.Date,
			Status = status,
			StartAt = day.StartTime is null ? null : MeetingTime.ToUtc(day.Date, day.StartTime.Value, zone),
			EndAt = day.EndTime is null ? null : MeetingTime.ToUtc(day.Date, day.EndTime.Value, zone),
		};
	}

	/// <summary>Les absences du jour (réelles ou prévues), occupées « absent ».</summary>
	private static List<BusySlot> AbsenceSlots(EffectiveDay day, TimeZoneInfo zone)
	{
		var slots = new List<BusySlot>();

		foreach (var absence in day.Absences)
		{
			var start = absence.StartedAt ?? absence.PlannedStart;
			var end = absence.EndedAt ?? absence.PlannedEnd ?? day.EndTime;

			if (start is null || end is null)
				continue;

			slots.Add(new BusySlot
			{
				StartAt = MeetingTime.ToUtc(day.Date, start.Value, zone),
				EndAt = MeetingTime.ToUtc(day.Date, end.Value, zone),
				Kind = BusyKind.Absent
			});
		}

		return slots;
	}

	/// <summary>Un jour de congé : occupé « absent » de minuit à minuit.</summary>
	private static List<BusySlot> LeaveSlots(EffectiveDay day, TimeZoneInfo zone)
	{
		var slots = new List<BusySlot>();

		if (day.Source != DaySource.Conge)
			return slots;

		slots.Add(new BusySlot
		{
			StartAt = MeetingTime.ToUtc(day.Date, TimeOnly.MinValue, zone),
			EndAt = MeetingTime.ToUtc(day.Date.AddDays(1), TimeOnly.MinValue, zone),
			Kind = BusyKind.Absent
		});

		return slots;
	}
}
