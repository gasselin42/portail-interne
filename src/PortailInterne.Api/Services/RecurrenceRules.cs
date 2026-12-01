using PortailInterne.Api.Models;

namespace PortailInterne.Api.Services;

/// <summary>
/// Règles de validité d'une série (sa règle de récurrence), communes à la création et aux modifications.
/// </summary>
public static class RecurrenceRules
{
	/// <summary>
	/// Le message d'erreur si la règle est incohérente, sinon null.
	/// Garantit notamment que FirstStartLocal est bien une occurrence (pour une hebdomadaire, un des jours choisis).
	/// </summary>
	public static string? Validate(MeetingSeries series)
	{
		if (series.Interval < 1 || series.Interval > 99)
			return "L'intervalle doit être entre 1 et 99.";

		if (series.Until is not null && series.Count is not null)
			return "Choisis une date de fin ou un nombre d'occurrences, pas les deux.";
		
		if (series.Count < 1 || series.Count > 365)
			return "Le nombre d'occurrences doit être entre 1 et 365.";

		if (series.Until < DateOnly.FromDateTime(series.FirstStartLocal))
			return "La date de fin ne peut pas être avant la première occurrence.";

		if (!Enum.IsDefined(series.Frequency))
			return "Fréquence inconnue.";
		
		if (series.Frequency == RecurrenceFrequency.Weekly)
		{
			if (series.DaysOfWeek is null || series.DaysOfWeek == 0)
				return "Choisis au moins un jour de la semaine.";
			
			if (((int)series.DaysOfWeek & ~127) != 0)
				return "Jours de la semaine inconnus.";
			
			if (!series.DaysOfWeek.Value.HasFlag((WeekDays)(1 << (((int)series.FirstStartLocal.DayOfWeek + 6) % 7))))
				return "La première occurrence doit tomber un des jours choisis.";
		}
		else if (series.DaysOfWeek is not null)
			return "Les jours de la semaine ne s'appliquent qu'à une répétition hebdomadaire.";

		return null;
	}
}