using Microsoft.EntityFrameworkCore;
using PortailInterne.Api.Data;
using PortailInterne.Api.Models;

namespace PortailInterne.Api.Services;

public class SeriesOccurrences
{
	private readonly AppDbContext _db;

	public SeriesOccurrences(AppDbContext db)
	{
		_db = db;
	}

	/// <summary>
	/// Les occurrences des séries de ces personnes qui chevauchent [from, to], une entrée par participation (avec sa couleur et sa réponse).
	/// </summary>
	public async Task<List<ParticipantOccurrence>> LoadAsync(IReadOnlyCollection<int> employeeIds, DateTime fromUtc, DateTime toUtc)
	{
		var participants = await _db.MeetingSeriesParticipants
			.AsNoTracking()
			.Include(p => p.Series)
				.ThenInclude(s => s.Exceptions)
			.Where(p => employeeIds.Contains(p.EmployeeId)
				&& p.Series.FirstStartLocal < toUtc.AddDays(1)
				&& (p.Series.Until == null || p.Series.Until >= DateOnly.FromDateTime(fromUtc).AddDays(-1)))
			.ToListAsync();

		Dictionary<int, List<Occurrence>> occurrencesBySeries = [];
		List<ParticipantOccurrence> result = [];
		
		foreach (var participant in participants)
		{
			if (!occurrencesBySeries.TryGetValue(participant.SeriesId, out var occurrences))
			{
				occurrences = RecurrenceExpander.Expand(participant.Series, fromUtc, toUtc);
				occurrencesBySeries[participant.SeriesId] = occurrences;
			}

			result.AddRange(occurrences.Select(o => new ParticipantOccurrence(participant.EmployeeId, participant.Series, o, participant.Color, participant.Response)));
		}

		return result;
	}
}

/// <summary>Une occurrence vue par un participant : avec sa couleur et sa réponse pour la série.</summary>
public record ParticipantOccurrence(int EmployeeId, MeetingSeries Series, Occurrence Occurrence, string? Color, ParticipantResponse Response);