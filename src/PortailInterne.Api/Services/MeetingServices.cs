using System.Globalization;
using PortailInterne.Api.Dtos;
using PortailInterne.Api.Models;

namespace PortailInterne.Api.Services;

public static class MeetingTexts
{
	public static string FormatWhen(DateTime start, TimeZoneInfo timeZone)
	{
		var fr = new CultureInfo("fr-CA");
		var local = TimeZoneInfo.ConvertTimeFromUtc(start, timeZone);
		return local.ToString("dddd d MMMM", fr) + " à " + (local.Minute == 0 ? $"{local.Hour} h" : $"{local.Hour} h {local.Minute:00}");
	}

	public static Notification Notification(int recipientId, NotificationType type, DateTime start, TimeZoneInfo zone, string message)
	{
		var localStart = TimeZoneInfo.ConvertTimeFromUtc(start, zone);
		return new Notification
		{
			RecipientId = recipientId,
			Type = type,
			Message = message,
			Link = $"/calendar?vue=jour&date={localStart:yyyy-MM-dd}"
		};
	}

	public static string MissedPart(DateTime absenceStart, DateTime absenceEnd, DateTime meetingStart, DateTime meetingEnd, string title)
	{
		var coversStart = absenceStart <= meetingStart;
		var coversEnd = absenceEnd >= meetingEnd;

		if (coversStart && coversEnd) return $"« {title} »";
		if (coversStart) return $"le début de « {title} »";
		if (coversEnd) return $"la fin de « {title} »";
		return $"une partie de « {title} »";
	}

	public static string DescribeChanges(string actor, string subject, string? newTitle, string? newTime, bool locationChanged, string? newLocation)
	{
		var parts = new List<string>();

		if (newTitle is not null)
			parts.Add($"a renommé {subject} en « {newTitle} »");

		if (newTime is not null)
			parts.Add(parts.Count == 0 ? $"a modifié l'horaire de {subject} : {newTime}" : $"modifié son horaire : {newTime}");

		if (locationChanged)
		{
			var first = parts.Count == 0;
			parts.Add(newLocation is null
				? (first ? $"a retiré le lieu de {subject}" : "retiré son lieu")
				: (first ? $"a changé le lieu de {subject} : {newLocation}" : $"changé son lieu : {newLocation}"));
		}

		var joined = parts.Count == 1
			? parts[0]
			: string.Join(", ", parts.Take(parts.Count - 1)) + " et " + parts[^1];

		return $"{actor} {joined}.";
	}
}

public static class SeriesTexts
{
	/// <summary>
	/// La règle d'une série en français, dans le fuseau de la personne : « chaque lundi à 10 h »,
	/// « toutes les 2 semaines le lundi et le jeudi à 16 h », « chaque mois le 31 à 10 h ».
	/// Si le fuseau fait changer de date, les jours sont décalés d'autant.
	/// </summary>
	public static string Describe(MeetingSeries series, TimeZoneInfo zone)
	{
		var fr = new CultureInfo("fr-CA");
		var seriesZone = TimeZoneInfo.FindSystemTimeZoneById(series.TimeZoneId);
		var local = TimeZoneInfo.ConvertTimeFromUtc(RecurrenceExpander.ToUtc(series.FirstStartLocal, seriesZone), zone);
		var shift = (local.Date - series.FirstStartLocal.Date).Days; // −1, 0 ou +1

		var time = local.Minute == 0 ? $"{local.Hour} h" : $"{local.Hour} h {local.Minute:00}";
		var n = series.Interval;

		var rule = series.Frequency switch
		{
			RecurrenceFrequency.Daily => n == 1 ? "chaque jour" : $"tous les {n} jours",
			RecurrenceFrequency.Weekly => (n == 1 ? "chaque semaine" : $"toutes les {n} semaines") + " " + WeekDaysText(series.DaysOfWeek!.Value, shift, fr),
			RecurrenceFrequency.Monthly => (n == 1 ? "chaque mois" : $"tous les {n} mois") + $" le {(local.Day == 1 ? "1er" : local.Day)}",
			_ => "",
		};

		return $"{rule} à {time}";
	}

	/// <summary>« le lundi », « le lundi et le jeudi », « le lundi, le mercredi et le vendredi » (jours décalés de shift).</summary>
	private static string WeekDaysText(WeekDays days, int shift, CultureInfo fr)
	{
		var names = Enumerable.Range(0, 7)
			.Where(i => days.HasFlag((WeekDays)(1 << i)))
			.Select(i => (i + shift + 7) % 7) // 0 = lundi, décalé selon le fuseau
			.Order()
			.Select(i => "le " + fr.DateTimeFormat.GetDayName((DayOfWeek)((i + 1) % 7)))  // DayOfWeek : dimanche = 0
			.ToList();

		return names.Count == 1 ? names[0] : string.Join(", ", names[..^1]) + " et " + names[^1];
	}
}

public static class MeetingTime
{
	public static (DateOnly First, DateOnly Last) LocalDates(DateTime start, DateTime end, TimeZoneInfo zone)
	{
		var localStart = TimeZoneInfo.ConvertTimeFromUtc(start, zone);
		var localEnd = TimeZoneInfo.ConvertTimeFromUtc(end, zone);

		if (localEnd.Hour == 0 && localEnd.Minute == 0)
			localEnd = localEnd.AddDays(-1);

		return (
			new DateOnly(localStart.Year, localStart.Month, localStart.Day),
			new DateOnly(localEnd.Year, localEnd.Month, localEnd.Day)
		);
	}

	public static OutsideHoursReason? FindOutsideHoursReason(EffectiveDay day, TimeOnly start, TimeOnly end)
	{
		if (day.Source == DaySource.NonDefini)
			return null;
		
		if (day.Source == DaySource.Ferie)
			return OutsideHoursReason.Holiday;
		
		if (day.StartTime is null || day.EndTime is null)
			return OutsideHoursReason.NotWorking;
		
		if (start < day.StartTime.Value || end > day.EndTime.Value || end == TimeOnly.MinValue)
			return OutsideHoursReason.OutsideHours;
		
		foreach (var absence in day.Absences)
		{
			var absenceStart = absence.StartedAt ?? absence.PlannedStart;
			var absenceEnd = absence.EndedAt ?? absence.PlannedEnd ?? day.EndTime;

			if (absenceStart is null) continue;

			if (absenceStart < end && absenceEnd > start)
				return OutsideHoursReason.Absence;
		}

		return null;
	}

	public static DateTime ToUtc(DateOnly date, TimeOnly time, TimeZoneInfo zone)
	{
		var local = date.ToDateTime(time);
		if (zone.IsInvalidTime(local))
			local = local.AddHours(1);
		return TimeZoneInfo.ConvertTimeToUtc(local, zone);
	}
}

public static class MeetingMapping
{
	public static MeetingResponse ToResponse(Meeting meeting, string? color, ParticipantResponse? response)
	{
		return new MeetingResponse
		{
			Id = meeting.Id,
			Kind = meeting.Kind,
			Title = meeting.Title,
			Description = meeting.Description,
			StartAt = meeting.StartAt,
			EndAt = meeting.EndAt,
			Location = meeting.Location,
			OrganizerId = meeting.OrganizerId,
			IsTeamMeeting = meeting.IsTeamMeeting,
			IsFlexible = meeting.IsFlexible,
			Color = color ?? MeetingColors.Default,
			MyResponse = response
		};
	}

	public static MeetingResponse FromOccurrence(ParticipantOccurrence o)
	{
		return new MeetingResponse
		{
			Id = 0,
			SeriesId = o.Series.Id,
			Kind = o.Series.Kind,
			Title = o.Occurrence.Title,
			Description = o.Occurrence.Description,
			Location = o.Occurrence.Location,
			StartAt = o.Occurrence.StartAt,
			EndAt = o.Occurrence.EndAt,
			OriginalStartLocal = o.Occurrence.OriginalStartLocal,
			OrganizerId = o.Series.OrganizerId,
			IsTeamMeeting = o.Series.IsTeamMeeting,
			IsFlexible = o.Series.IsFlexible,
			Color = o.Color ?? MeetingColors.Default,
			MyResponse = o.Response	
		};
	}
}