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
	private readonly SeriesNotifier _notifier;

	public MeetingSeriesController(AppDbContext db, AccessScope scope, TimeProvider time, MeetingChecks checks, SeriesNotifier notifier)
	{
		_db = db;
		_scope = scope;
		_checks = checks;
		_time = time;
		_notifier = notifier;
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

		var (location, locationError) = MeetingChecks.ValidateLocation(request.Location);
		if (locationError is not null)
			return BadRequest(new { message = locationError });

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
			Location = location,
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
			return Conflict(MeetingChecks.BuildSeriesConflictResponse(issues));

		_notifier.SeriesCreated(series, organizer, participants, issues);
		
		_db.MeetingSeries.Add(series);
		await _db.SaveChangesAsync();

		return Created($"api/meeting-series/{series.Id}", new MeetingSeriesResponse
		{
			Id = series.Id,
			Kind = series.Kind,
			Title = title,
			Location = location,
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
	/// Renvoyer tous les détails d'une série
	/// </summary>
	[HttpGet("{id:int}")]
	public async Task<ActionResult<MeetingSeriesDetailResponse>> Get(int id)
	{
		MeetingSeries? series = await LoadSeriesAsync(id);

		if (series is null)
			return NotFound();

		var participant = series.Participants.Where(p => p.EmployeeId == _scope.CallerEmployeeId).FirstOrDefault();
		var canEdit = await CanEditAsync(series);

		if (!canEdit && participant is null)
			return NotFound();

		DateOnly? lastDate = series.Count is null ? null : DateOnly.FromDateTime(RecurrenceExpander.LocalStarts(series).Last());
		var zone = (await _checks.LoadPersonAsync(_scope.CallerEmployeeId)).Zone;

		return Ok(new MeetingSeriesDetailResponse
		{
			Series = new MeetingSeriesResponse
			{
				Id = series.Id,
				OrganizerId = series.OrganizerId,
				Kind = series.Kind,
				Title = series.Title,
				Description = series.Description,
				Location = series.Location,
				IsTeamMeeting = series.IsTeamMeeting,
				IsFlexible = series.IsFlexible,
				Frequency = series.Frequency,
				Interval = series.Interval,
				DaysOfWeek = series.DaysOfWeek,
				Until = series.Until,
				Count = series.Count,
				FirstStartAt = RecurrenceExpander.ToUtc(series.FirstStartLocal, TimeZoneInfo.FindSystemTimeZoneById(series.TimeZoneId)),
				FirstEndAt = RecurrenceExpander.ToUtc(series.FirstStartLocal, TimeZoneInfo.FindSystemTimeZoneById(series.TimeZoneId)).AddMinutes(series.DurationMinutes),
				Issues = []
			},
			RuleText = SeriesTexts.Describe(series, zone),
			Organizer = new MeetingPerson { EmployeeId = series.OrganizerId, FirstName = series.Organizer.PreferredName ?? series.Organizer.FirstName, LastName = series.Organizer.LastName, Response = ParticipantResponse.Accepte },
			Participants = series.Participants
						.Where(p => p.EmployeeId != series.OrganizerId)
						.OrderBy(p => p.Employee.LastName)
						.ThenBy(p => p.Employee.DisplayFirstNameKey)
						.ThenBy(p => p.EmployeeId)
						.Select(p => new MeetingPerson { EmployeeId = p.EmployeeId, FirstName = p.Employee.PreferredName ?? p.Employee.FirstName, LastName = p.Employee.LastName, Response = p.Response })
						.ToList(),
			MyColor = participant is null ? null : participant.Color ?? MeetingColors.Default,
			MyResponse = participant is null ? null : participant.Response,
			LastDate = lastDate,
			CanEdit = canEdit
		});
	}

	/// <summary>
	/// Modifie une seule occurrence (titre, description, heures) en créant ou mettant à jour son exception.
	/// originalStart : sa place d'origine, en heure locale de la série (ex. 2026-10-26T10:00:00).
	/// Si les heures changent : vérifications d'un meeting simple (congé = refus, 409 si conflit ou hors horaire).
	/// Une occurrence remise exactement comme la règle perd son exception. 404 si ce n'est pas une occurrence ; 400 si elle a commencé.
	/// </summary>
	[HttpPut("{id:int}/occurrence")]
	public async Task<IActionResult> UpdateOccurrence(int id, UpdateOccurrenceRequest request, [FromQuery] DateTime originalStart)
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
		var participants = ParticipantsOf(series);
		
		var title = request.Title.Trim();
		var description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
		
		var (location, locationError) = MeetingChecks.ValidateLocation(request.Location);
		if (locationError is not null)
			return BadRequest(new { message = locationError });

		var start = request.StartAt!.Value;
		var end = request.EndAt!.Value;

		var zone = TimeZoneInfo.FindSystemTimeZoneById(series.TimeZoneId);

		List<MeetingConflict> conflicts = [];

		if (occurrence.StartAt != request.StartAt || occurrence.EndAt != request.EndAt)
		{
			var timesError = _checks.ValidateTimes(start, end, zone);
			if (timesError is not null)
				return BadRequest(new { message = timesError });

			var leaveError = await _checks.FindLeaveErrorAsync(start, end, organizer, participants);
			if (leaveError is not null)
				return BadRequest(new { message = leaveError });
			
			List<PersonInfo> everyone = [organizer, .. participants];
			
			var overlaps = await _checks.LoadOverlapsAsync(everyone, start, end, excludeOccurrence: (series.Id, originalStart));
			var outsideHours = await _checks.FindOutsideHoursAsync(participants, start, end);
			conflicts = MeetingChecks.FindConflicts(overlaps, everyone, series.IsTeamMeeting);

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
		var locationChanged = location != series.Location;

		exception.Title = titleChanged ? title : null;
		exception.Description = descriptionChanged ? (description ?? "") : null;
		exception.Location = locationChanged ? (location ?? "") : null;

		if (!moved && !titleChanged && !descriptionChanged && !locationChanged)
			series.Exceptions.Remove(exception);

		var updated = RecurrenceExpander.Find(series, originalStart)!;
		
		var actor = series.OrganizerId == _scope.CallerEmployeeId ? organizer : await _checks.LoadPersonAsync(_scope.CallerEmployeeId);
		_notifier.OccurrenceUpdated(series, actor, organizer, participants, occurrence, updated, conflicts);
		
		await _db.SaveChangesAsync();

		return Ok(new SeriesOccurrenceResponse
		{
			SeriesId = series.Id,
			OriginalStartLocal = updated.OriginalStartLocal,
			StartAt = updated.StartAt,
			EndAt = updated.EndAt,
			Location = updated.Location,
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
	public async Task<IActionResult> DeleteOccurrence(int id, [FromQuery] DateTime originalStart)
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
		exception.Location = null;

		var organizer = await _checks.LoadPersonAsync(series.OrganizerId);
		var actor = series.OrganizerId == _scope.CallerEmployeeId ? organizer : await _checks.LoadPersonAsync(_scope.CallerEmployeeId);
		_notifier.OccurrenceCancelled(series, actor, organizer, ParticipantsOf(series), occurrence);

		await _db.SaveChangesAsync();
		
		return NoContent();
	}

	/// <summary>
	/// Modifie une série. Avec from : « cette occurrence et les suivantes » → l'ancienne s'arrête la veille,
	/// une nouvelle série commence à from (201 avec la nouvelle). Sans from, ou si from est la 1re occurrence : toute la série (200).
	/// </summary>
	[HttpPut("{id:int}")]
	public async Task<IActionResult> UpdateSeries(int id, UpdateMeetingSeriesRequest request, [FromQuery] DateTime? from)
	{
		// 1. Partie commune : charger, droits, from valide et pas commencé (from = 1re occurrence → null)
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

		if (from is not null)
		{
			var occurrence = RecurrenceExpander.Find(series, from!.Value);

			if (occurrence is null)
				return NotFound();
			
			if (occurrence.StartAt <= _time.GetUtcNow().UtcDateTime)
				return BadRequest(new { message = "Cette occurrence a déjà commencé." });

			if (from == series.FirstStartLocal)
				from = null;
		}

		var (location, locationError) = MeetingChecks.ValidateLocation(request.Location);
		if (locationError is not null)
			return BadRequest(new { message = locationError });

		var now = _time.GetUtcNow().UtcDateTime;
		var zone = TimeZoneInfo.FindSystemTimeZoneById(series.TimeZoneId);
		var started =  RecurrenceExpander.ToUtc(series.FirstStartLocal, zone) <= now;

		// 2. Partie commune : titre, participants, organisateur, ValidateTimes
		var title = request.Title.Trim();
		var description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();

		var start = request.StartAt!.Value;
		var end = request.EndAt!.Value;

		if (from is not null || !started)
		{
			var timesError = _checks.ValidateTimes(start, end, zone);
			if (timesError is not null)
				return BadRequest(new { message = timesError });
		}

		var organizer = await _checks.LoadPersonAsync(series.OrganizerId);
		var (participants, error) = await _checks.LoadParticipantsAsync(series.Kind, request, series.OrganizerId);

		if (error is not null)
			return BadRequest(new { message = error });

		var organizerColor = series.Participants.First(p => p.EmployeeId == series.OrganizerId).Color;

		// La série telle que demandée : la suite (étape 5) ou le remplacement (étape 6)
		var draft = new MeetingSeries
		{
			Kind = series.Kind,
			Title = title,
			Description = description,
			Location = location,
			OrganizerId = series.OrganizerId,
			IsTeamMeeting = series.IsTeamMeeting,
			IsFlexible = request.IsFlexible,
			TimeZoneId = series.TimeZoneId,
			FirstStartLocal = TimeZoneInfo.ConvertTimeFromUtc(start, zone),
			DurationMinutes = (int)(end - start).TotalMinutes,
			Frequency = request.Frequency!.Value,
			Interval = request.Interval,
			DaysOfWeek = request.DaysOfWeek,
			Until = request.Until,
			Count = request.Count,
			Participants = [
				new MeetingSeriesParticipant { EmployeeId = series.OrganizerId, Color = organizerColor, Response = ParticipantResponse.Accepte },
				.. participants.Select(p => new MeetingSeriesParticipant { EmployeeId = p.Id }),
			],
		};

		// Cette occurrence et les suivantes
		if (from is not null)
			return await SplitAsync(series, draft, from.Value, request.ConfirmConflicts, organizer, participants);

		// Toute la série
		var textsOnly = SameSchedule(series, draft)
			&& series.Location == draft.Location
			&& series.FirstStartLocal == draft.FirstStartLocal
			&& series.Until == draft.Until
			&& series.Count == draft.Count
			&& series.IsFlexible == draft.IsFlexible
			&& SameParticipants(series, draft);

		if (!started || textsOnly)
			return await ReplaceAsync(series, draft, request.ConfirmConflicts, organizer, participants);

		// Commencée, et l'heure, la règle ou les participants changent : coupée à la prochaine occurrence
		var next = RecurrenceExpander.Next(series, now);
		if (next is null)
			return BadRequest(new { message = "Cette série est terminée." });

		if (!AnchorAt(draft, DateOnly.FromDateTime(next.OriginalStartLocal)))
			return BadRequest(new { message = "La nouvelle règle n'a plus d'occurrence à venir." });

		var anchoredStart = RecurrenceExpander.ToUtc(draft.FirstStartLocal, zone);
		var anchoredError = _checks.ValidateTimes(anchoredStart, anchoredStart.AddMinutes(draft.DurationMinutes), zone);
		if (anchoredError is not null)
			return BadRequest(new { message = anchoredError });

		return await SplitAsync(series, draft, next.OriginalStartLocal, request.ConfirmConflicts, organizer, participants);
	}

	/// <summary>
	/// Un participant accepte ou décline toute la série
	/// </summary>
	[HttpPut("{id:int}/response")]
	public async Task<IActionResult> UpdateResponse(int id, SaveMeetingResponseRequest request)
	{
		var series = await LoadSeriesAsync(id);

		if (series is null || !series.Participants.Any((p) => p.EmployeeId == _scope.CallerEmployeeId))
			return NotFound();

		if (series.OrganizerId == _scope.CallerEmployeeId)
			return BadRequest(new { message = "L'organisateur participe d'office."});

		if (!Enum.IsDefined(request.Response) || request.Response == ParticipantResponse.EnAttente)
			return BadRequest(new { message = "Réponse inconnue."});

		var next = RecurrenceExpander.Next(series, _time.GetUtcNow().UtcDateTime);
		if (next is null)
			return BadRequest(new { message = "Cette série est terminée." });
		
		var participant = series.Participants.First((p) => p.EmployeeId == _scope.CallerEmployeeId);

		if (request.Response != participant.Response)
		{
			var oldResponse = participant.Response;
			participant.Response = request.Response;

			var organizer = await _checks.LoadPersonAsync(series.OrganizerId);
			var pInfo = new PersonInfo(participant.EmployeeId, participant.Employee.PreferredName ?? participant.Employee.FirstName, participant.Employee.LastName, participant.Employee.Site.TimeZoneId);

			if (request.Response == ParticipantResponse.Decline)
				_notifier.SeriesDeclined(series, organizer, pInfo, next);

			if (request.Response == ParticipantResponse.Accepte && oldResponse == ParticipantResponse.Decline)
				_notifier.SeriesDeclinedWithdrawn(series, organizer, pInfo, next);
		
			await _db.SaveChangesAsync();
		}

		return NoContent();
	}

	/// <summary>
	/// Changer la couleur de la série dans le calendrier
	/// </summary>
	[HttpPut("{id:int}/color")]
	public async Task<IActionResult> ChangeColor(int id, SaveMeetingColorRequest request)
	{
		if (!MeetingChecks.IsValidColor(request.Color))
			return BadRequest(new { message = "Couleur inconnue." });
		
		var participant = await _db.MeetingSeriesParticipants
			.FirstOrDefaultAsync(p => p.SeriesId == id && p.EmployeeId == _scope.CallerEmployeeId);

		if (participant is null)
			return NotFound();

		participant.Color = request.Color;
		await _db.SaveChangesAsync();

		return NoContent();
	}

	/// <summary>
	/// Annule une série. Avec from : les occurrences à partir de from (l'ancienne s'arrête la veille).
	/// Sans from, ou si from est la 1re occurrence : toute la série — supprimée si elle n'a pas commencé,
	/// sinon coupée à la prochaine occurrence (le passé reste).
	/// </summary>
	[HttpDelete("{id:int}")]
	public async Task<IActionResult> DeleteSeries(int id, [FromQuery] DateTime? from)
	{
		// Même partie commune 1 ; puis couper (from) ou supprimer (sans from)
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

		if (from is not null)
		{
			var occurrence = RecurrenceExpander.Find(series, from!.Value);

			if (occurrence is null)
				return NotFound();
			
			if (occurrence.StartAt <= _time.GetUtcNow().UtcDateTime)
				return BadRequest(new { message = "Cette occurrence a déjà commencé." });

			if (from == series.FirstStartLocal)
				from = null;
		}

		// Toute la série, mais déjà commencée : le passé reste, on coupe à la prochaine occurrence
		if (from is null)
		{
			var now = _time.GetUtcNow().UtcDateTime;
			var zone = TimeZoneInfo.FindSystemTimeZoneById(series.TimeZoneId);

			if (RecurrenceExpander.ToUtc(series.FirstStartLocal, zone) <= now)
			{
				var next = RecurrenceExpander.Next(series, now);
				if (next is null)
					return BadRequest(new { message = "Cette série est terminée." });

				from = next.OriginalStartLocal;
			}
		}

		var organizer = await _checks.LoadPersonAsync(series.OrganizerId);
		var actor = series.OrganizerId == _scope.CallerEmployeeId ? organizer : await _checks.LoadPersonAsync(_scope.CallerEmployeeId);
		_notifier.SeriesCancelled(series, actor, organizer, ParticipantsOf(series), from);

		if (from is not null)
		{
			series.Until = DateOnly.FromDateTime(from!.Value).AddDays(-1);
			series.Count = null;
			series.Exceptions.RemoveAll(e => e.OriginalStartLocal >= from);
		}
		else
			_db.MeetingSeries.Remove(series);

		await _db.SaveChangesAsync();

		return NoContent();
	}

	/// <summary>
	/// « Cette occurrence et les suivantes » : newSeries (la suite, déjà construite) est vérifiée sur 12 mois (409 sauf confirmation),
	/// puis l'ancienne série s'arrête la veille de from et ses exceptions à partir de from passent à la suite ou disparaissent.
	/// 201 avec la nouvelle série.
	/// </summary>
	private async Task<IActionResult> SplitAsync(MeetingSeries series, MeetingSeries newSeries, DateTime from, bool confirmConflicts, PersonInfo organizer, List<PersonInfo> participants)
	{
		if (DateOnly.FromDateTime(newSeries.FirstStartLocal) < DateOnly.FromDateTime(from))
			return BadRequest(new { message = "La suite ne peut pas commencer avant l'occurrence choisie." });

		var rulesError = RecurrenceRules.Validate(newSeries);
		if (rulesError is not null)
			return BadRequest(new { message = rulesError });

		var start = RecurrenceExpander.ToUtc(newSeries.FirstStartLocal, TimeZoneInfo.FindSystemTimeZoneById(series.TimeZoneId));
		var occurrences = RecurrenceExpander.Expand(newSeries, start, start.AddMonths(12));
		var issues = await _checks.CheckOccurrencesAsync(occurrences, organizer, participants, newSeries.IsTeamMeeting, excludeSeriesId: series.Id);

		if (issues.Count > 0 && !confirmConflicts)
			return Conflict(MeetingChecks.BuildSeriesConflictResponse(issues));

		series.Until = DateOnly.FromDateTime(from).AddDays(-1);
		series.Count = null;

		TransferExceptions(series, newSeries, from);

		var actor = series.OrganizerId == _scope.CallerEmployeeId ? organizer : await _checks.LoadPersonAsync(_scope.CallerEmployeeId);
		
		var before = ParticipantsOf(series);
		var beforeIds = before.Select(p => p.Id).ToHashSet();
		var afterIds = participants.Select(p => p.Id).ToHashSet();

		var kept = participants.Where(p => beforeIds.Contains(p.Id)).ToList();
		var added = participants.Where(p => !beforeIds.Contains(p.Id)).ToList();
		var removed = before.Where(p => !afterIds.Contains(p.Id)).ToList();

		_notifier.SeriesUpdated(series, newSeries, actor, organizer, kept, added, removed, issues, !SameSchedule(series, newSeries));

		_db.MeetingSeries.Add(newSeries);
		await _db.SaveChangesAsync();

		return Created($"api/meeting-series/{newSeries.Id}", new MeetingSeriesResponse
		{
			Id = newSeries.Id,
			Kind = newSeries.Kind,
			Title = newSeries.Title,
			Location = newSeries.Location,
			Frequency = newSeries.Frequency,
			Interval = newSeries.Interval,
			DaysOfWeek = newSeries.DaysOfWeek,
			Until = newSeries.Until,
			Count = newSeries.Count,
			FirstStartAt = occurrences[0].StartAt,
			FirstEndAt = occurrences[0].EndAt,
			Issues = issues
		});
	}

	private async Task<IActionResult> ReplaceAsync(MeetingSeries series, MeetingSeries draft, bool confirmConflicts, PersonInfo organizer, List<PersonInfo> participants)
	{
		var validateError = RecurrenceRules.Validate(draft);
		if (validateError is not null)
			return BadRequest(new { message = validateError });

		var sameSchedule = SameSchedule(series, draft);
		var sameParticipants = SameParticipants(series, draft);
		
		foreach (var exception in series.Exceptions.ToList())
		{
			if (!KeepException(exception, draft, sameSchedule))
			{
				series.Exceptions.Remove(exception);
				continue;
			}
			
			if (exception.Title == draft.Title)
				exception.Title = null;

			if (exception.Description == draft.Description || (exception.Description == "" && draft.Description is null))
				exception.Description = null;

			if (exception.Location == draft.Location || (exception.Location == "" && draft.Location is null))
				exception.Location = null;
		}

		var seriesBefore = new MeetingSeries
		{
			Title = series.Title,
			Location = series.Location,
			TimeZoneId = series.TimeZoneId,
			FirstStartLocal = series.FirstStartLocal,
			DurationMinutes = series.DurationMinutes,
			Frequency = series.Frequency,
			Interval = series.Interval,
			DaysOfWeek = series.DaysOfWeek,
		};

		var before = ParticipantsOf(series);

		series.Title = draft.Title;
		series.Description = draft.Description;
		series.Location = draft.Location;
		series.IsFlexible = draft.IsFlexible;
		series.FirstStartLocal = draft.FirstStartLocal;
		series.DurationMinutes = draft.DurationMinutes;
		series.Count = draft.Count;
		series.Interval = draft.Interval;
		series.Frequency = draft.Frequency;
		series.Until = draft.Until;
		series.DaysOfWeek = draft.DaysOfWeek;

		var newIds = draft.Participants.Select(p => p.EmployeeId).ToHashSet();
		var removedParticipants = series.Participants.Where(p => p.EmployeeId != draft.OrganizerId && !newIds.Contains(p.EmployeeId)).ToList();
		series.Participants.RemoveAll(removedParticipants.Contains);

		foreach (var newId in newIds)
		{
			if (!series.Participants.Any(p => p.EmployeeId == newId))
				series.Participants.Add(new MeetingSeriesParticipant { EmployeeId = newId });
		}

		if (!sameSchedule)
		{
			foreach (var participant in series.Participants.Where((p) => p.EmployeeId != series.OrganizerId).ToList())
				participant.Response = ParticipantResponse.EnAttente;
		}

		var zone = TimeZoneInfo.FindSystemTimeZoneById(draft.TimeZoneId);
		List<SeriesOccurrenceIssue> issues = [];

		if (!sameSchedule || !sameParticipants)
		{
			var start = RecurrenceExpander.ToUtc(series.FirstStartLocal, zone);
			var occurrences = RecurrenceExpander.Expand(series, start, start.AddMonths(12));

			issues = await _checks.CheckOccurrencesAsync(occurrences, organizer, participants, draft.IsTeamMeeting, excludeSeriesId: series.Id);

			if (issues.Count > 0 && !confirmConflicts)
				return Conflict(MeetingChecks.BuildSeriesConflictResponse(issues));
		}

		var actor = series.OrganizerId == _scope.CallerEmployeeId ? organizer : await _checks.LoadPersonAsync(_scope.CallerEmployeeId);

		var beforeIds = before.Select(p => p.Id).ToHashSet();
		var afterIds = participants.Select(p => p.Id).ToHashSet();

		var kept = participants.Where(p => beforeIds.Contains(p.Id)).ToList();
		var added = participants.Where(p => !beforeIds.Contains(p.Id)).ToList();
		var removed = before.Where(p => !afterIds.Contains(p.Id)).ToList();

		_notifier.SeriesUpdated(seriesBefore, series, actor, organizer, kept, added, removed, issues, !sameSchedule);

		await _db.SaveChangesAsync();

		return Ok(new MeetingSeriesResponse
		{
			Id = series.Id,
			Kind = series.Kind,
			Title = series.Title,
			Location = series.Location,
			Frequency = series.Frequency,
			Interval = series.Interval,
			DaysOfWeek = series.DaysOfWeek,
			Until = series.Until,
			Count = series.Count,
			FirstStartAt = RecurrenceExpander.ToUtc(series.FirstStartLocal, zone),
			FirstEndAt = RecurrenceExpander.ToUtc(series.FirstStartLocal, zone).AddMinutes(series.DurationMinutes),
			Issues = issues
		});
	}

	/// <summary>
	/// La série avec ses exceptions, son organisateur et ses participants (employé et site), suivie pour être modifiée.
	/// </summary>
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

	/// <summary>
	/// Coupe d'une série : les exceptions de l'ancienne à partir de from passent à la nouvelle ou disparaissent.
	/// Une annulation passe si la nouvelle règle produit encore cette date ; une occurrence déplacée ou renommée
	/// passe seulement si la règle et l'heure n'ont pas changé. Une exception qui passe ne garde que ses différences.
	/// </summary>
	private static void TransferExceptions(MeetingSeries oldSeries, MeetingSeries newSeries, DateTime from)
	{
		var sameSchedule = SameSchedule(oldSeries, newSeries);

		foreach (var exception in oldSeries.Exceptions.Where(e => e.OriginalStartLocal >= from).ToList())
		{
			oldSeries.Exceptions.Remove(exception);

			var keep = KeepException(exception, newSeries, sameSchedule);

			if (!keep)
				continue;

			if (exception.Title == newSeries.Title)
				exception.Title = null;
			if (exception.Description == newSeries.Description || (exception.Description == "" && newSeries.Description is null))
				exception.Description = null;
			if (exception.Location == newSeries.Location || (exception.Location == "" && newSeries.Location is null))
				exception.Location = null;

			newSeries.Exceptions.Add(exception);
		}
	}

	/// <summary>
	/// Fait commencer le brouillon à sa première date ≥ from, en retirant de Count les dates sautées ;
	/// false si la règle n'a plus de date à partir de from.
	/// </summary>
	private static bool AnchorAt(MeetingSeries draft, DateOnly from)
	{
		int skippedDates = 0;
		foreach (var date in RecurrenceExpander.LocalStarts(draft))
		{
			if (DateOnly.FromDateTime(date) >= from)
			{
				draft.FirstStartLocal = date;
				draft.Count -= skippedDates;
				return true;
			}
			skippedDates++;
		}

		return false;
	}

	/// <summary>Vrai si les deux séries ont la même heure, durée, fréquence, intervalle et jours.</summary>
	private static bool SameSchedule(MeetingSeries a, MeetingSeries b) =>
		a.FirstStartLocal.TimeOfDay == b.FirstStartLocal.TimeOfDay
		&& a.DurationMinutes == b.DurationMinutes
		&& a.Frequency == b.Frequency
		&& a.Interval == b.Interval
		&& a.DaysOfWeek == b.DaysOfWeek;

	private static bool SameParticipants(MeetingSeries a, MeetingSeries b)
	{
		var participants = a.Participants.Select(p => p.EmployeeId).ToHashSet();
		return participants.SetEquals(b.Participants.Select(p => p.EmployeeId));
	}

	/// <summary>
	/// Transférer l'exception de l'ancienne à la nouvelle série
	/// -> Une exception passe seulement si la nouvelle série a encore cette occurrence ;
	/// -> Et, si c'est une occurrence déplacée ou renommée, seulement si l'horaire n'a pas changé.
	/// </summary>
	private static bool KeepException(MeetingOccurrenceException exception, MeetingSeries draft, bool sameSchedule) =>
		RecurrenceExpander.Find(draft, exception.OriginalStartLocal) is not null
		&& (exception.IsCancelled || sameSchedule);

	/// <summary>Les participants actifs de la série, sans l'organisateur, prêts pour les vérifications et les notifications.</summary>
	private static List<PersonInfo> ParticipantsOf(MeetingSeries series) =>
		series.Participants
			.Where(p => p.EmployeeId != series.OrganizerId && p.Employee.IsActive)
			.Select(p => new PersonInfo(p.EmployeeId, p.Employee.PreferredName ?? p.Employee.FirstName, p.Employee.LastName, p.Employee.Site.TimeZoneId))
			.ToList();
}