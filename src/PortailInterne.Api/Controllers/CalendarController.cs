using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.EntityFrameworkCore;
using PortailInterne.Api.Data;
using PortailInterne.Api.Dtos;
using PortailInterne.Api.Services;
using PortailInterne.Api.Models;

namespace PortailInterne.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/calendar")]
public class CalendarController : ControllerBase
{
	private readonly AppDbContext _db;
	private readonly EffectiveScheduleService _scheduleService;
	private readonly LeaveUsageService _leaveUsage;
	private readonly SiteClock _clock;
	private readonly SeriesOccurrences _series;

	public CalendarController(AppDbContext db, EffectiveScheduleService scheduleService, LeaveUsageService leaveUsage, SiteClock clock, SeriesOccurrences series)
	{
		_db = db;
		_scheduleService = scheduleService;
		_leaveUsage = leaveUsage;
		_clock = clock;
		_series = series;
	}

	[HttpGet]
	public async Task<ActionResult<CalendarResponse>> Get(
		[FromQuery, BindRequired] DateOnly from,
		[FromQuery, BindRequired] DateOnly to)
	{
		var employeeIdClaim = User.FindFirstValue("employeeId");

		if (employeeIdClaim is null || !int.TryParse(employeeIdClaim, out var employeeId))
			return Unauthorized();

		if (to < from)
			return BadRequest(new { message = "La date de fin doit être après la date de début." });
			
		if (to.DayNumber - from.DayNumber >= 62)
			return BadRequest(new { message = "Sélectionne une plage de 62 jours au maximum."});

		var (today, now) = await _clock.NowForAsync(employeeId);

		List<EffectiveDay> days = await _scheduleService.ForAsync(employeeId, from, to);

		List<EffectiveDayResponse> daysResponse = days
			.Select(d => CalendarMapping.ToDayResponse(d, today, now, details: true))
			.ToList();

		List<LeaveRequestResponse> leaves = await _db.LeaveRequests
			.AsNoTracking()
			.Where(l => l.EmployeeId == employeeId)
			.Where(l => DateOnly.FromDateTime(l.StartDate) <= to && DateOnly.FromDateTime(l.EndDate) >= from)
			.Where(l => l.Status == LeaveStatus.EnAttente || l.Status == LeaveStatus.Approuve)
			.OrderBy(l => l.StartDate)
			.ThenBy(l => l.EndDate)
			.Select(l => new LeaveRequestResponse
			{
				Id = l.Id,
				EmployeeId = l.EmployeeId,
				StartDate = l.StartDate,
				EndDate = l.EndDate,
				Type = l.Type,
				Status = l.Status,
				Reason = l.Reason,
				CreatedAt = l.CreatedAt
			})
			.ToListAsync();

		await _leaveUsage.AddUsageAsync(leaves);

		var zone = await _clock.TimeZoneForAsync(employeeId);
		var fromMidnight = TimeZoneInfo.ConvertTimeToUtc(from.ToDateTime(TimeOnly.MinValue), zone);
		var toMidnight = TimeZoneInfo.ConvertTimeToUtc(to.AddDays(1).ToDateTime(TimeOnly.MinValue), zone);

		List<MeetingResponse> meetings = (await _db.MeetingParticipants
				.AsNoTracking()
				.Where(p => p.EmployeeId == employeeId
					&& p.Meeting.StartAt < toMidnight && p.Meeting.EndAt > fromMidnight)
				.OrderBy(p => p.Meeting.StartAt)
				.Select(p => new { p.Meeting, p.Color, p.Response })
				.ToListAsync())
			.Select(m => MeetingMapping.ToResponse(m.Meeting, m.Color, m.Response))
			.ToList();

		var occurrences = await _series.LoadAsync([employeeId], fromMidnight, toMidnight);
		foreach (var occurrence in occurrences)
			meetings.Add(MeetingMapping.FromOccurrence(occurrence));

		meetings = meetings.OrderBy(m => m.StartAt).ToList();

		return Ok(new CalendarResponse { Days = daysResponse, Leaves = leaves, Meetings = meetings });
	}
}