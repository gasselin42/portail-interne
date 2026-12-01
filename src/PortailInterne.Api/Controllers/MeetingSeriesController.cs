using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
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
	private readonly TimeProvider _time;
	private readonly MeetingChecks _checks;

	public MeetingSeriesController(AppDbContext db, AccessScope scope, TimeProvider time, MeetingChecks checks)
	{
		_db = db;
		_scope = scope;
		_checks = checks;
		_time = time;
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

	/// <summary>
	/// Modifie une seule occurrence (titre, description, heures) en créant ou mettant à jour son exception.
	/// originalStart : sa place d'origine, en heure locale de la série (ex. 2026-10-26T10:00:00).
	/// Si les heures changent : vérifications d'un meeting simple (congé = refus, 409 si conflit ou hors horaire).
	/// Une occurrence remise exactement comme la règle perd son exception. 404 si ce n'est pas une occurrence ; 400 si elle a commencé.
	/// </summary>
	[HttpPut("{id:int}/occurrence")]
	public async Task<IActionResult> Update(int id, UpdateOccurrenceRequest request, [FromQuery] DateTime originalStart)
	{
		MeetingSeries? series = await LoadSeriesAsync(id);

		if (series is null)
			return NotFound();

		if (!await CanEditAsync(series))
		{
			if (series.Participants.Any(p => p.EmployeeId == _scope.CallerEmployeeId))
				return Forbid();
			else
				return NotFound();
		}

		Occurrence? occurrence = RecurrenceExpander.Find(series, originalStart);

		if (occurrence is null)
			return NotFound();

		if (occurrence.StartAt <= _time.GetUtcNow().UtcDateTime)
			return BadRequest(new { message = "Cette occurrence a déjà commencé." });

		var organizer = await _checks.LoadPersonAsync(series.OrganizerId);
		var participants = series.Participants
			.Where(p => p.EmployeeId != series.OrganizerId && p.Employee.IsActive)
			.Select(p => new PersonInfo(p.EmployeeId, p.Employee.PreferredName ?? p.Employee.FirstName, p.Employee.LastName, p.Employee.Site.TimeZoneId))
			.ToList();
		
		var title = request.Title.Trim();
		var description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();

		var start = request.StartAt!.Value;
		var end = request.EndAt!.Value;

		var zone = TimeZoneInfo.FindSystemTimeZoneById(series.TimeZoneId);

		if (occurrence.StartAt != request.StartAt || occurrence.EndAt != request.EndAt)
		{
			var timesError = _checks.ValidateTimes(start, end, zone);
			if (timesError is not null)
				return BadRequest(new { message = timesError });

			var leaveError = await _checks.FindLeaveErrorAsync(start, end, organizer, participants);
			if (leaveError is not null)
				return BadRequest(new { message = leaveError });
			
			List<PersonInfo> everyone = [organizer, .. participants];
			
			var overlaps = await _checks.LoadOverlapsAsync(everyone, start, end);
			var conflicts = MeetingChecks.FindConflicts(overlaps, everyone, series.IsTeamMeeting);
			var outsideHours = await _checks.FindOutsideHoursAsync(participants, start, end);

			if ((conflicts.Count > 0 || outsideHours.Count > 0) && !request.ConfirmConflicts)
				return Conflict(MeetingChecks.BuildConflictResponse(conflicts, outsideHours));
		}

		var exception = series.Exceptions.Where(e => e.OriginalStartLocal == originalStart).FirstOrDefault();
		if (exception is null)
		{
			exception = new MeetingOccurrenceException { OriginalStartLocal = originalStart };
			series.Exceptions.Add(exception);
		}

		var originalStartUtc = RecurrenceExpander.ToUtc(originalStart, zone);
		var originalEndUtc = originalStartUtc.AddMinutes(series.DurationMinutes);
		var moved = start != originalStartUtc || end != originalEndUtc;

		exception.StartAt = moved ? start : null;
		exception.EndAt = moved ? end : null;

		var titleChanged = title != series.Title;
		var descriptionChanged = description != series.Description;

		exception.Title = titleChanged ? title : null;
		exception.Description = descriptionChanged ? description : null;

		if (!moved && !titleChanged && !descriptionChanged)
			series.Exceptions.Remove(exception);

		await _db.SaveChangesAsync();

		var updated = RecurrenceExpander.Find(series, originalStart)!;

		return Ok(new SeriesOccurrenceResponse
		{
			SeriesId = series.Id,
			OriginalStartLocal = updated.OriginalStartLocal,
			StartAt = updated.StartAt,
			EndAt = updated.EndAt,
			Title = updated.Title,
			Description = updated.Description,
			IsException = updated.IsException
		});
	}

	/// <summary>
	/// Annule une seule occurrence (son exception devient IsCancelled). 404 si ce n'est pas une occurrence ou si elle est déjà annulée ;
	/// 400 si elle a commencé.
	/// </summary>
	[HttpDelete("{id:int}/occurrence")]
	public async Task<IActionResult> Delete(int id, [FromQuery] DateTime originalStart)
	{
		MeetingSeries? series = await LoadSeriesAsync(id);

		if (series is null)
			return NotFound();

		if (!await CanEditAsync(series))
		{
			if (series.Participants.Any(p => p.EmployeeId == _scope.CallerEmployeeId))
				return Forbid();
			else
				return NotFound();
		}

		Occurrence? occurrence = RecurrenceExpander.Find(series, originalStart);

		if (occurrence is null)
			return NotFound();

		if (occurrence.StartAt <= _time.GetUtcNow().UtcDateTime)
			return BadRequest(new { message = "Cette occurrence a déjà commencé." });

		var exception = series.Exceptions.Where(e => e.OriginalStartLocal == originalStart).FirstOrDefault();
		if (exception is null)
		{
			exception = new MeetingOccurrenceException { OriginalStartLocal = originalStart };
			series.Exceptions.Add(exception);
		}

		exception.IsCancelled = true;
		exception.StartAt = null;
		exception.EndAt = null;
		exception.Title = null;
		exception.Description = null;

		await _db.SaveChangesAsync();
		
		return NoContent();
	}

	/// <summary>La série avec ses exceptions, son organisateur et ses participants (employé et site), suivie pour être modifiée.</summary>
	private async Task<MeetingSeries?> LoadSeriesAsync(int id)
	{
		return await _db.MeetingSeries
			.Include(s => s.Exceptions)
			.Include(s => s.Organizer)
			.Include(s => s.Participants)
				.ThenInclude(p => p.Employee)
					.ThenInclude(e => e.Site)
			.FirstOrDefaultAsync(s => s.Id == id);
	}

	/// <summary>L'organisateur ; pour un meeting (pas un bloc), aussi l'Admin du site de l'organisateur.</summary>
	private async Task<bool> CanEditAsync(MeetingSeries series)
	{
		return series.OrganizerId == _scope.CallerEmployeeId || (series.Kind == MeetingKind.Meeting && await _scope.CanAdministerSiteAsync(series.Organizer.SiteId));
	}
}