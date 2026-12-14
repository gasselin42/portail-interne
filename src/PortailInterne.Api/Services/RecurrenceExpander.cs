using PortailInterne.Api.Models;

namespace PortailInterne.Api.Services;

/// <summary>
/// Une occurrence calculée d'une série (jamais stockée en base), exceptions appliquées.
/// OriginalStartLocal : sa place selon la règle, en heure locale de la série ; elle identifie l'occurrence (étape 4).
/// StartAt / EndAt : sa place réelle, en UTC (celle de l'exception si elle a été déplacée).
/// IsException : vrai si l'occurrence a été déplacée ou si son titre ou sa description ont changé.
/// </summary>
public record Occurrence(
	DateTime OriginalStartLocal,
	DateTime StartAt,
	DateTime EndAt,
	string Title,
	string? Description,
	string? Location,
	bool IsException);

/// <summary>
/// Calcule les occurrences d'une série à partir de sa règle (RFC 5545 simplifiée), sans base de données.
/// Appelé par le calendrier, le libre / occupé, les conflits et « Trouver un créneau ».
/// </summary>
public static class RecurrenceExpander
{
	/// <summary>
	/// Les débuts selon la règle seule (exceptions ignorées), en heure locale, dans l'ordre.
	/// S'arrête après Count dates (les annulées comptent) ou après Until (inclus) ; sans fin sinon.
	/// Ex. : hebdomadaire, Interval 2, lundi + mercredi, dès le lun. 7 déc. 10:00, Count 4 → 7, 9, 21 et 23 déc. à 10:00.
	/// </summary>
	public static IEnumerable<DateTime> LocalStarts(MeetingSeries series)
	{
		int produced = 0;

		foreach (var start in Candidates(series))
		{
			// 1. Fin par date : si la date de start dépasse Until → yield break
			if (series.Until is not null && DateOnly.FromDateTime(start) > series.Until)
				yield break;

			// 2. Fin par nombre : si produced a atteint Count → yield break
			if (series.Count is not null && produced >= series.Count)
				yield break;

			// 3. Sinon : on compte cette date et on la rend
			produced++;
			yield return start;
		}
	}

	/// <summary>
	/// Convertit une heure locale du fuseau en UTC ; une heure qui n'existe pas (passage à l'heure d'été) est avancée d'une heure.
	/// Ex. à Montréal : 2 nov. 10:00 → 15:00Z ; 8 mars 2:30 → 3:30 locale, soit 07:30Z.
	/// </summary>
	public static DateTime ToUtc(DateTime local, TimeZoneInfo zone)
	{
		return TimeZoneInfo.ConvertTimeToUtc(zone.IsInvalidTime(local) ? local.AddHours(1) : local, zone);
	}

	/// <summary>
	/// Les occurrences qui chevauchent [fromUtc, toUtc], triées par début : annulées, retirées, déplacées à leur nouvelle place,
	/// titres et descriptions des exceptions appliqués. La série doit avoir ses Exceptions chargées.
	/// Ex. : chaque lundi 10:00, le 7 déc. déplacé au mar. 15 ; fenêtre du 14 au 21 déc. → lun. 14 et mar. 15 (IsException).
	/// </summary>
	public static List<Occurrence> Expand(MeetingSeries series, DateTime fromUtc, DateTime toUtc)
	{
		TimeZoneInfo zone = TimeZoneInfo.FindSystemTimeZoneById(series.TimeZoneId);
		Dictionary<DateTime, MeetingOccurrenceException> exceptions = series.Exceptions.ToDictionary(e => e.OriginalStartLocal);
		List<Occurrence> occurrences = [];

		foreach (var local in LocalStarts(series))
		{
			if (ToUtc(local, zone) >= toUtc) break;

			// Déplacée : traitée plus bas, à sa nouvelle place
			if (exceptions.GetValueOrDefault(local)?.StartAt is not null) continue;

			var occurrence = Build(series, local, zone, exceptions);
			if (occurrence is not null && occurrence.EndAt > fromUtc)
				occurrences.Add(occurrence);
		}

		foreach (var exception in exceptions.Values.Where(e => !e.IsCancelled && e.StartAt is not null))
		{
			if (exception.StartAt < toUtc && exception.EndAt > fromUtc)
				occurrences.Add(Build(series, exception.OriginalStartLocal, zone, exceptions)!);
		}

		occurrences.Sort((a, b) => a.StartAt.CompareTo(b.StartAt));
		return occurrences;
	}

	/// <summary>
	/// Une occurrence par sa place d'origine (heure locale), exceptions appliquées :
	/// null si cette date n'est pas une occurrence ou si elle est annulée.
	/// </summary>
	public static Occurrence? Find(MeetingSeries series, DateTime originalStartLocal)
	{
		foreach (var date in LocalStarts(series))
		{
			if (date > originalStartLocal)
				break;

			if (date == originalStartLocal)
				return Build(series, date, TimeZoneInfo.FindSystemTimeZoneById(series.TimeZoneId), series.Exceptions.ToDictionary(e => e.OriginalStartLocal));
		}
		return null;
	}

	public static Occurrence? Next(MeetingSeries series, DateTime afterUtc)
	{
		TimeZoneInfo zone = TimeZoneInfo.FindSystemTimeZoneById(series.TimeZoneId);
		Dictionary<DateTime, MeetingOccurrenceException> exceptions = series.Exceptions.ToDictionary(e => e.OriginalStartLocal);

		foreach (var date in LocalStarts(series))
		{
			var occurrence = Build(series, date, zone, exceptions);

			if (occurrence is not null && occurrence.StartAt > afterUtc)
				return occurrence;
		}

		return null;
	}

	/// <summary>
	/// L'occurrence d'un début local de la règle, exception appliquée :
	/// null si elle est annulée, à sa nouvelle place si elle est déplacée, avec les textes de l'exception s'il y en a.
	/// </summary>
	private static Occurrence? Build(MeetingSeries series, DateTime local, TimeZoneInfo zone, Dictionary<DateTime, MeetingOccurrenceException> exceptions)
	{
		exceptions.TryGetValue(local, out var exception);

		if (exception?.IsCancelled == true)
			return null;

		var start = exception?.StartAt ?? ToUtc(local, zone);
		var end = exception?.EndAt ?? start + TimeSpan.FromMinutes(series.DurationMinutes);

		var description = exception?.Description ?? series.Description;
		var location = exception?.Location ?? series.Location;

		return new Occurrence(
			local,
			start,
			end,
			exception?.Title ?? series.Title,
			description == "" ? null : description,
			location == "" ? null : location,
			exception is not null);
	}

	/// <summary>
	/// Les dates de la règle, à l'infini, selon la fréquence ; vide si la série est mal formée. Les fins sont gérées par LocalStarts.
	/// </summary>
	private static IEnumerable<DateTime> Candidates(MeetingSeries series)
	{
		if (series.Interval < 1)
			return [];

		return series.Frequency switch
		{
			RecurrenceFrequency.Daily => Daily(series),
			RecurrenceFrequency.Weekly => Weekly(series),
			RecurrenceFrequency.Monthly => Monthly(series),
			_ => [],
		};
	}

	/// <summary>
	/// Quotidienne : FirstStartLocal, puis tous les Interval jours (l'heure locale ne bouge pas).
	/// </summary>
	private static IEnumerable<DateTime> Daily(MeetingSeries series)
	{
		for (var start = series.FirstStartLocal; ; start = start.AddDays(series.Interval))
			yield return start;
	}

	/// <summary>
	/// Hebdomadaire : les jours choisis de chaque semaine, une semaine sur Interval, à partir du lundi de la première semaine ;
	/// les jours avant FirstStartLocal sont ignorés.
	/// </summary>
	private static IEnumerable<DateTime> Weekly(MeetingSeries series)
	{
		if (series.DaysOfWeek is null || series.DaysOfWeek == 0)
			yield break;

		DateOnly monday = DateOnly.FromDateTime(series.FirstStartLocal.AddDays(-(((int)series.FirstStartLocal.DayOfWeek + 6) % 7)));
		TimeOnly time = TimeOnly.FromDateTime(series.FirstStartLocal);
		for (var start = monday; ; start = start.AddDays(7 * series.Interval))
		{
			for (int i = 0; i <= 6; i++)
			{
				DateTime date = start.AddDays(i).ToDateTime(time);
				if (series.DaysOfWeek.Value.HasFlag((WeekDays)(1 << i)) && date >= series.FirstStartLocal)
					yield return date;
			}
		}
	}

	/// <summary>
	/// Mensuelle : le même jour que FirstStartLocal, tous les Interval mois, comptés depuis le mois de départ ;
	/// un mois trop court donne son dernier jour (le 31 → 28 févr., 30 avr.).
	/// </summary>
	private static IEnumerable<DateTime> Monthly(MeetingSeries series)
	{
		DateOnly month1st = new (series.FirstStartLocal.Year, series.FirstStartLocal.Month, 1);
		TimeOnly time = TimeOnly.FromDateTime(series.FirstStartLocal);
		for (var start = month1st; ; start = start.AddMonths(series.Interval))
		{
			DateTime date = start.AddDays(Math.Min(series.FirstStartLocal.Day, DateTime.DaysInMonth(start.Year, start.Month)) - 1).ToDateTime(time);
			yield return date;
		}
	}
}