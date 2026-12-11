using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PortailInterne.Api.Data;
using PortailInterne.Api.Dtos;
using PortailInterne.Api.Services;
using PortailInterne.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace PortailInterne.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/meetings")]
public class MeetingsController : ControllerBase
{
	private readonly AppDbContext _db;
	private readonly AccessScope _scope;
	private readonly TimeProvider _time;
	private readonly SlotFinder _slot;
	private readonly MeetingChecks _checks;

	public MeetingsController(AppDbContext db, AccessScope scope, TimeProvider time, SlotFinder slot, MeetingChecks checks)
	{
		_db = db;
		_scope = scope;
		_time = time;
		_slot = slot;
		_checks = checks;
	}

	[HttpPost]
	public async Task<ActionResult<MeetingResponse>> Create(CreateMeetingRequest request)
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

		var leaveError = await _checks.FindLeaveErrorAsync(start, end, organizer, participants);
		if (leaveError is not null)
			return BadRequest(new { message = leaveError });
		
		var isTeamMeeting = request.Kind == MeetingKind.Meeting && (_scope.IsAdmin || await _scope.HasSubordinatesAsync());

		List<PersonInfo> everyone = [organizer, .. participants];

		var overlaps = await _checks.LoadOverlapsAsync(everyone, start, end);
		var conflicts = MeetingChecks.FindConflicts(overlaps, everyone, isTeamMeeting);
		var outsideHours = await _checks.FindOutsideHoursAsync(participants, start, end);

		if ((conflicts.Count > 0 || outsideHours.Count > 0) && !request.ConfirmConflicts)
			return Conflict(MeetingChecks.BuildConflictResponse(conflicts, outsideHours));

		var meeting = new Meeting
		{
			Kind = request.Kind!.Value,
			Title = title,
			Description = description,
			StartAt = start,
			EndAt = end,
			Location = location,
			OrganizerId = _scope.CallerEmployeeId,
			IsTeamMeeting = isTeamMeeting,
			IsFlexible = request.IsFlexible,
			Participants = [
				new MeetingParticipant { EmployeeId = _scope.CallerEmployeeId, Color = request.Color, Response = ParticipantResponse.Accepte },
				.. participants.Select(p => new MeetingParticipant { EmployeeId = p.Id }),
			]
		};

		_db.Meetings.Add(meeting);

		AddInvitations(meeting, organizer, participants, conflicts, overlaps);
		AddPriorityNotices(meeting, overlaps, everyone);

		await _db.SaveChangesAsync();

		return Created($"api/meetings/{meeting.Id}", MeetingMapping.ToResponse(meeting, request.Color, ParticipantResponse.Accepte));
	}

	[HttpGet("{id:int}")]
	public async Task<ActionResult<MeetingDetailResponse>> Get(int id)
	{
		var meeting = await _db.Meetings
			.AsNoTracking()
			.Include(m => m.Organizer)
			.Include(m => m.Participants)
				.ThenInclude(p => p.Employee)
			.FirstOrDefaultAsync(m => m.Id == id);

		if (meeting is null)
			return NotFound();

		var canEdit = await CanEditAsync(meeting);
		var isParticipant = meeting.Participants.Any(p => p.EmployeeId == _scope.CallerEmployeeId);
		if (!(canEdit || isParticipant))
			return NotFound();

		var caller = meeting.Participants.FirstOrDefault(p => p.EmployeeId == _scope.CallerEmployeeId);
		var response = new MeetingDetailResponse
		{
			Meeting = MeetingMapping.ToResponse(meeting, caller?.Color, caller?.Response),
			Organizer = new MeetingPerson { EmployeeId = meeting.OrganizerId, FirstName = meeting.Organizer.PreferredName ?? meeting.Organizer.FirstName, LastName = meeting.Organizer.LastName, Response = ParticipantResponse.Accepte },
			Participants = meeting.Participants
						.Where(p => p.EmployeeId != meeting.OrganizerId)
						.OrderBy(p => p.Employee.LastName)
						.ThenBy(p => p.Employee.DisplayFirstNameKey)
						.ThenBy(p => p.EmployeeId)
						.Select(p => new MeetingPerson { EmployeeId = p.EmployeeId, FirstName = p.Employee.PreferredName ?? p.Employee.FirstName, LastName = p.Employee.LastName, Response = p.Response })
						.ToList(),
			CanEdit = canEdit
		};

		return Ok(response);
	}

	[HttpPut("{id:int}")]
	public async Task<ActionResult<MeetingResponse>> Update(int id, UpdateMeetingRequest request)
	{
		var meeting = await _db.Meetings
			.Include(m => m.Organizer)
			.Include(m => m.Participants)
				.ThenInclude(p => p.Employee)
					.ThenInclude(e => e.Site)
			.FirstOrDefaultAsync(m => m.Id == id);

		if (meeting is null)
			return NotFound();
		
		if (!await CanEditAsync(meeting))
		{
			if (meeting.Participants.Any(p => p.EmployeeId == _scope.CallerEmployeeId))
				return Forbid();
			else
				return NotFound();
		}
		
		if (meeting.StartAt <= _time.GetUtcNow().UtcDateTime)
			return BadRequest(new { message = "Ce meeting a déjà commencé." });

		if (string.IsNullOrWhiteSpace(request.Title))
			return BadRequest(new { message = "Le titre est obligatoire." });

		var title = request.Title.Trim();
		var description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();

		var (location, locationError) = MeetingChecks.ValidateLocation(request.Location);
		if (locationError is not null)
			return BadRequest(new { message = locationError });

		var organizer = await _checks.LoadPersonAsync(meeting.OrganizerId);
		var (participants, error) = await _checks.LoadParticipantsAsync(meeting.Kind, request, meeting.OrganizerId);

		if (error is not null)
			return BadRequest(new { message = error });
		
		var start = request.StartAt!.Value;
		var end = request.EndAt!.Value;

		var timesError = _checks.ValidateTimes(start, end, organizer.Zone);
		if (timesError is not null)
			return BadRequest(new { message = timesError });

		var timeChanged = start != meeting.StartAt || end != meeting.EndAt;
		var newcomers = participants.Where(p => !meeting.Participants.Any(m => m.EmployeeId == p.Id)).ToList();

		var leaveError = await _checks.FindLeaveErrorAsync(start, end, timeChanged ? organizer : null, timeChanged ? participants : newcomers);
		if (leaveError is not null)
			return BadRequest(new { message = leaveError });

		List<PersonInfo> everyone = [organizer, .. participants];

		var overlaps = await _checks.LoadOverlapsAsync(everyone, start, end, meeting.Id);
		var conflicts = MeetingChecks.FindConflicts(overlaps, everyone, meeting.IsTeamMeeting);
		var outsideHours = await _checks.FindOutsideHoursAsync(timeChanged ? participants : newcomers, start, end);

		if ((conflicts.Count > 0 || outsideHours.Count > 0) && !request.ConfirmConflicts)
			return Conflict(MeetingChecks.BuildConflictResponse(conflicts, outsideHours));

		var actor = (organizer.Id == _scope.CallerEmployeeId) ? organizer : await _checks.LoadPersonAsync(_scope.CallerEmployeeId);

		var newIds = participants.Select(p => p.Id).ToHashSet();
		var before = new MeetingBefore(
			meeting.Title,
			meeting.StartAt,
			meeting.EndAt,
			meeting.Location,
			meeting.Participants.Where(p => p.EmployeeId != meeting.OrganizerId).Select(p => p.EmployeeId).ToHashSet(),
			meeting.Participants.Where(p => p.EmployeeId != meeting.OrganizerId && !newIds.Contains(p.EmployeeId)).ToList());

		meeting.Title = title;
		meeting.Description = description;
		meeting.StartAt = start;
		meeting.EndAt = end;
		meeting.Location = location;
		meeting.IsFlexible = request.IsFlexible;

		meeting.Participants.RemoveAll(before.Removed.Contains);

		foreach (var newId in newIds)
		{
			if (!meeting.Participants.Any(p => p.EmployeeId == newId))
				meeting.Participants.Add(new MeetingParticipant { EmployeeId = newId });
		}

		if (timeChanged)
		{
			foreach (var participant in meeting.Participants.Where((p) => p.EmployeeId != meeting.OrganizerId).ToList())
				participant.Response = ParticipantResponse.EnAttente;
		}

		AddUpdateNotices(meeting, before, actor, organizer, participants, conflicts, overlaps, everyone);
		
		await _db.SaveChangesAsync();

		var caller = meeting.Participants.FirstOrDefault(p => p.EmployeeId == _scope.CallerEmployeeId);
		return Ok(MeetingMapping.ToResponse(meeting, caller?.Color, caller?.Response));
	}

	[HttpPut("{id:int}/response")]
	public async Task<IActionResult> UpdateResponse(int id, SaveMeetingResponseRequest request)
	{
		var meeting = await _db.Meetings
			.Include(m => m.Organizer)
			.Include(m => m.Participants)
				.ThenInclude(p => p.Employee)
					.ThenInclude(e => e.Site)
			.FirstOrDefaultAsync(m => m.Id == id);

		if (meeting is null || !meeting.Participants.Any((p) => p.EmployeeId == _scope.CallerEmployeeId))
			return NotFound();

		if (meeting.OrganizerId == _scope.CallerEmployeeId)
			return BadRequest(new { message = "L'organisateur participe d'office."});

		if (!Enum.IsDefined(request.Response) || request.Response == ParticipantResponse.EnAttente)
			return BadRequest(new { message = "Réponse inconnue."});

		if (meeting.StartAt <= _time.GetUtcNow().UtcDateTime)
			return BadRequest(new { message = "Ce meeting a déjà commencé." });
		
		var participant = meeting.Participants.First((p) => p.EmployeeId == _scope.CallerEmployeeId);

		if (request.Response != participant.Response)
		{
			var oldResponse = participant.Response;
			participant.Response = request.Response;

			var organizer = await _checks.LoadPersonAsync(meeting.OrganizerId);

			if (request.Response == ParticipantResponse.Decline)
			{
				AddNotification(meeting.OrganizerId, NotificationType.MeetingDeclined, meeting.StartAt, organizer.Zone,
					$"{participant.Employee.PreferredName ?? participant.Employee.FirstName} {participant.Employee.LastName} a décliné « {meeting.Title} », " + MeetingTexts.FormatWhen(meeting.StartAt, organizer.Zone) + ".");
			}

			if (request.Response == ParticipantResponse.Accepte && oldResponse == ParticipantResponse.Decline)
			{
				AddNotification(meeting.OrganizerId, NotificationType.MeetingDeclinedWithdrawn, meeting.StartAt, organizer.Zone,
					$"{participant.Employee.PreferredName ?? participant.Employee.FirstName} {participant.Employee.LastName} participera finalement à « {meeting.Title} », " + MeetingTexts.FormatWhen(meeting.StartAt, organizer.Zone) + ".");
			}
		
			await _db.SaveChangesAsync();
		}

		return NoContent();
	}

	[HttpDelete("{id:int}")]
	public async Task<IActionResult> Delete(int id)
	{
		var meeting = await _db.Meetings
			.Include(m => m.Organizer)
			.Include(m => m.Participants)
				.ThenInclude(p => p.Employee)
					.ThenInclude(e => e.Site)
			.FirstOrDefaultAsync(m => m.Id == id);

		if (meeting is null)
			return NotFound();
		
		if (!await CanEditAsync(meeting))
		{
			if (meeting.Participants.Any(p => p.EmployeeId == _scope.CallerEmployeeId))
				return Forbid();
			else
				return NotFound();
		}
		
		if (meeting.StartAt <= _time.GetUtcNow().UtcDateTime)
			return BadRequest(new { message = "Ce meeting a déjà commencé." });
		
		var actor = await _checks.LoadPersonAsync(_scope.CallerEmployeeId);
		var participants = meeting.Participants.Where(p => p.EmployeeId != _scope.CallerEmployeeId);

		foreach (var participant in participants)
		{
			var participantZone = TimeZoneInfo.FindSystemTimeZoneById(participant.Employee.Site.TimeZoneId);
			AddNotification(participant.EmployeeId, NotificationType.MeetingCancelled, meeting.StartAt, participantZone, $"{actor.FullName} a annulé « {meeting.Title} », {MeetingTexts.FormatWhen(meeting.StartAt, participantZone)}.");
		}

		_db.Meetings.Remove(meeting);
		await _db.SaveChangesAsync();

		return NoContent();
	}

	[HttpPut("{id:int}/color")]
	public async Task<IActionResult> ChangeColor(int id, SaveMeetingColorRequest request)
	{
		if (!MeetingChecks.IsValidColor(request.Color))
			return BadRequest(new { message = "Couleur inconnue." });
		
		var participant = await _db.MeetingParticipants
			.FirstOrDefaultAsync(p => p.MeetingId == id && p.EmployeeId == _scope.CallerEmployeeId);

		if (participant is null)
			return NotFound();

		participant.Color = request.Color;
		await _db.SaveChangesAsync();

		return NoContent();
	}

	[HttpPost("find-slots")]
	public async Task<ActionResult<FindSlotsResponse>> FindSlots(FindSlotsRequest request)
	{
		if (request.DurationMinutes % 15 != 0)
			return BadRequest(new { message = "La durée va par tranche de 15 minutes." });

		var (participants, error) = await _checks.LoadParticipantsAsync(request.Kind!.Value, new MeetingFormRequest { ParticipantIds = request.ParticipantIds }, _scope.CallerEmployeeId);
		if (error is not null)
			return BadRequest(new { message = error });

		if (request.Recurrence is not null)
		{
			if (request.Recurrence.Interval < 1 || request.Recurrence.Interval > 99)
				return BadRequest(new { message = "L'intervalle doit être entre 1 et 99." });

			if (!Enum.IsDefined(request.Recurrence.Frequency!.Value))
				return BadRequest(new { message = "Fréquence inconnue." });

			if (request.Recurrence.Frequency == RecurrenceFrequency.Weekly)
			{
				if (request.Recurrence.DaysOfWeek is null || request.Recurrence.DaysOfWeek == 0)
					return BadRequest(new { message = "Choisis au moins un jour de la semaine." });
				
				if (((int)request.Recurrence.DaysOfWeek & ~127) != 0)
					return BadRequest(new { message = "Jours de la semaine inconnus." });
			}
			else if (request.Recurrence.DaysOfWeek is not null)
				return BadRequest(new { message = "Les jours de la semaine ne s'appliquent qu'à une répétition hebdomadaire." });
		}

		var organizer = await _checks.LoadPersonAsync(_scope.CallerEmployeeId);
		var isTeamMeeting = request.Kind == MeetingKind.Meeting && (_scope.IsAdmin || await _scope.HasSubordinatesAsync());

		return Ok(await _slot.FindAsync(organizer, participants, request, isTeamMeeting));
	}

	private async Task<bool> CanEditAsync(Meeting meeting)
	{
		return meeting.OrganizerId == _scope.CallerEmployeeId || (meeting.Kind == MeetingKind.Meeting && await _scope.CanAdministerSiteAsync(meeting.Organizer.SiteId));
	}

	private void AddInvitations(Meeting meeting, PersonInfo actor, List<PersonInfo> participants, List<MeetingConflict> conflicts, List<Overlap> overlaps)
	{
		foreach (var p in participants)
		{
			var participantZone = p.Zone;
			NotificationType type;
			string note;

			if (conflicts.Any(c => c.EmployeeId == p.Id))
			{
				type = NotificationType.MeetingConflict;
				note = " Ça chevauche un autre de tes événements." + (meeting.IsTeamMeeting ? " Meeting d'équipe : il a priorité." : "");
			}
			else if (meeting.IsTeamMeeting && overlaps.Any(o => o.EmployeeId == p.Id && o.IsFlexible))
			{
				type = NotificationType.FlexibleBlockOverlapped;
				note = " Il chevauche ton bloc souple, qui reste en place.";
			}
			else
			{
				type = NotificationType.MeetingInvitation;
				note = "";
			}

			AddNotification(p.Id, type, meeting.StartAt, participantZone, $"{actor.FullName} t'invite à « {meeting.Title} », {MeetingTexts.FormatWhen(meeting.StartAt, participantZone)}.{note}");
		}
	}

	private void AddPriorityNotices(Meeting meeting, List<Overlap> overlaps, List<PersonInfo> everyone)
	{
		if (!meeting.IsTeamMeeting) return;

		var groups = overlaps
			.Where(o => o.Kind == MeetingKind.Meeting
					&& !o.IsTeamMeeting
					&& o.OrganizerId != meeting.OrganizerId
					&& o.OrganizerId != o.EmployeeId)
			.GroupBy(o => (o.MeetingId, o.SeriesId, o.StartAt))
			.ToList();
		
		foreach (var g in groups)
		{
			var names = g
				.Select(o => everyone.First(e => e.Id == o.EmployeeId).FullName)
				.Order()
				.ToList();

			var first = g.First(); // Le 1er meeting du groupe, ils sont tous identiques de toute façon
			var zone = TimeZoneInfo.FindSystemTimeZoneById(first.OrganizerTimeZoneId);

			AddNotification(first.OrganizerId, NotificationType.MeetingConflict, first.StartAt, zone, $"{string.Join(" et ", names)} {(names.Count == 1 ? "a" : "ont")} un meeting d'équipe prioritaire pendant « {first.Title} », {MeetingTexts.FormatWhen(first.StartAt, zone)}.");
		}
	}

	private void AddUpdateNotices(Meeting meeting, MeetingBefore before, PersonInfo actor, PersonInfo organizer,
		List<PersonInfo> participants, List<MeetingConflict> conflicts, List<Overlap> overlaps, List<PersonInfo> everyone)
	{
		var timeChanged = meeting.StartAt != before.Start || meeting.EndAt != before.End;
		var titleChanged = meeting.Title != before.Title;
		var locationChanged = meeting.Location != before.Location;

		// 1. Retirés : l'ancien titre et l'ancienne heure, ceux qu'ils connaissaient
		foreach (var p in before.Removed)
		{
			var zone = TimeZoneInfo.FindSystemTimeZoneById(p.Employee.Site.TimeZoneId);
			AddNotification(p.EmployeeId, NotificationType.MeetingCancelled, before.Start, zone,
				$"{actor.FullName} t'a retiré de « {before.Title} », {MeetingTexts.FormatWhen(before.Start, zone)}.");
		}

		// 2. Ajoutés : une invitation, comme à la création
		var added = participants.Where(p => !before.Ids.Contains(p.Id)).ToList();
		AddInvitations(meeting, actor, added, conflicts, overlaps);

		// 3. Conservés : seulement si l'heure, le titre ou le lieu change
		if (timeChanged || titleChanged || locationChanged)
		{
			foreach (var p in participants.Where(p => before.Ids.Contains(p.Id)))
			{
				NotificationType type = NotificationType.MeetingUpdated;
				var when = MeetingTexts.FormatWhen(meeting.StartAt, p.Zone);
				
				string text = MeetingTexts.DescribeChanges(actor.FullName, $"« {before.Title} »", titleChanged ? meeting.Title : null, timeChanged ? when : null, locationChanged, meeting.Location);

				if (timeChanged && conflicts.Any(c => c.EmployeeId == p.Id))
					text += " Ça chevauche un autre de tes événements." + (meeting.IsTeamMeeting ? " Meeting d'équipe : il a priorité." : "");

				if (timeChanged && !conflicts.Any(c => c.EmployeeId == p.Id) && meeting.IsTeamMeeting && overlaps.Any(o => o.EmployeeId == p.Id && o.IsFlexible))
				{
					text += " Il chevauche ton bloc souple, qui reste en place.";
					type = NotificationType.FlexibleBlockOverlapped;
				}

				AddNotification(p.Id, type, meeting.StartAt, p.Zone, text);
			}
		}

		// 4. Organisateur : prévenu quand un Admin agit à sa place
		if (actor.Id != organizer.Id)
			AddNotification(organizer.Id, NotificationType.MeetingUpdated, meeting.StartAt, organizer.Zone,
				$"{actor.FullName} a modifié ton meeting « {meeting.Title} », {MeetingTexts.FormatWhen(meeting.StartAt, organizer.Zone)}.");

		// 5. Priorité : seulement les chevauchements nouveaux
		var newOverlaps = timeChanged
			? overlaps
			: overlaps.Where(o => !before.Ids.Contains(o.EmployeeId) && o.EmployeeId != meeting.OrganizerId).ToList();
		AddPriorityNotices(meeting, newOverlaps, everyone);
	}

	private void AddNotification(int recipientId, NotificationType type, DateTime start, TimeZoneInfo zone, string message)
	{
		_db.Notifications.Add(MeetingTexts.Notification(recipientId, type, start, zone, message));
	}

	private record MeetingBefore(string Title, DateTime Start, DateTime End, string? Location, HashSet<int> Ids, List<MeetingParticipant> Removed);

}
