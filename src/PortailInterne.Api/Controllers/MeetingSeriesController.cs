using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PortailInterne.Api.Data;
using PortailInterne.Api.Dtos;
using PortailInterne.Api.Models;
using PortailInterne.Api.Services;

namespace PortailInterne.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/meeting-series")]
/// <summary>
/// Meetings et blocs récurrents (phase 3.5).
/// </summary>
public class MeetingSeriesController : ControllerBase
{
	private readonly AppDbContext _db;
	private readonly AccessScope _scope;
	private readonly MeetingChecks _checks;

	public MeetingSeriesController(AppDbContext db, AccessScope scope, MeetingChecks checks)
	{
		_db = db;
		_scope = scope;
		_checks = checks;
	}

	/// <summary>
	/// Crée une série. Chaque occurrence des 12 premiers mois est vérifiée : 409 avec la liste des occurrences
	/// à problème, sauf si ConfirmConflicts ; un congé approuvé est signalé, il ne bloque pas.
	/// </summary>
	[HttpPost]
	public async Task<ActionResult<MeetingSeriesResponse>> Create(CreateMeetingSeriesRequest request)
	{
		if (string.IsNullOrWhiteSpace(request.Title))
			return BadRequest(new { message = "Le titre est obligatoire." });

		var title = request.Title.Trim();
		var description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();

		var (participants, participantsError) = await _checks.LoadParticipantsAsync(request.Kind!.Value, request, _scope.CallerEmployeeId);
		if (participantsError is not null)
			return BadRequest(new { message = participantsError });

		if (!MeetingChecks.IsValidColor(request.Color))
			return BadRequest(new { message = "Couleur inconnue." });

		var organizer = await _checks.LoadPersonAsync(_scope.CallerEmployeeId);

		var start = request.StartAt!.Value;
		var end = request.EndAt!.Value;

		var timesError = _checks.ValidateTimes(start, end, organizer.Zone);
		if (timesError is not null)
			return BadRequest(new { message = timesError });

		var isTeamMeeting = request.Kind == MeetingKind.Meeting && (_scope.IsAdmin || await _scope.HasSubordinatesAsync());

		var series = new MeetingSeries
		{
			Kind = request.Kind!.Value,
			Title = title,
			Description = description,
			OrganizerId = _scope.CallerEmployeeId,
			IsTeamMeeting = isTeamMeeting,
			IsFlexible = request.IsFlexible,
			TimeZoneId = organizer.TimeZoneId,
			FirstStartLocal = TimeZoneInfo.ConvertTimeFromUtc(start, organizer.Zone),
			DurationMinutes = (int)(end - start).TotalMinutes,
			Frequency = request.Frequency!.Value,
			Interval = request.Interval,
			DaysOfWeek = request.DaysOfWeek,
			Until = request.Until,
			Count = request.Count,
			Participants = [
				new MeetingSeriesParticipant { EmployeeId = _scope.CallerEmployeeId, Color = request.Color, Response = ParticipantResponse.Accepte },
				.. participants.Select(p => new MeetingSeriesParticipant { EmployeeId = p.Id }),
			]	
		};

		var seriesError = RecurrenceRules.Validate(series);
		if (seriesError is not null)
			return BadRequest(new { message = seriesError });

		var occurrences = RecurrenceExpander.Expand(series, start, start.AddMonths(12));
		var issues = await _checks.CheckOccurrencesAsync(occurrences, organizer, participants, isTeamMeeting);
		
		if (issues.Count > 0 && !request.ConfirmConflicts)
			return Conflict(new SeriesConflictResponse { Message = $"{issues.Count} occurrence{(issues.Count > 1 ? "s" : "")} pose{(issues.Count > 1 ? "nt" : "")} problème.", Occurrences = issues});
		
		_db.MeetingSeries.Add(series);
		await _db.SaveChangesAsync();

		return Created($"api/meeting-series/{series.Id}", new MeetingSeriesResponse
		{
			Id = series.Id,
			Kind = series.Kind,
			Title = title,
			Frequency = series.Frequency,
			Interval = series.Interval,
			DaysOfWeek = series.DaysOfWeek,
			Until = series.Until,
			Count = series.Count,
			FirstStartAt = occurrences[0].StartAt,
			FirstEndAt = occurrences[0].EndAt,
			Issues = issues
		});
	}
}