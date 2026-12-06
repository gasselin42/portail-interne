using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using PortailInterne.Api.Dtos;
using PortailInterne.Api.Services;

namespace PortailInterne.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/availability")]
public class AvailabilityController : ControllerBase
{
	private readonly SiteClock _clock;
	private readonly AvailabilityService _availability;

	public AvailabilityController(SiteClock clock, AvailabilityService availability)
	{
		_clock = clock;
		_availability = availability;
	}

	[HttpGet]
	public async Task<ActionResult<List<EmployeeAvailability>>> Get(
		[FromQuery, BindRequired] DateOnly from,
		[FromQuery, BindRequired] DateOnly to,
		[FromQuery] List<int> employeeIds)
	{
		var employeeIdClaim = User.FindFirstValue("employeeId");

		if (employeeIdClaim is null || !int.TryParse(employeeIdClaim, out var employeeId))
			return Unauthorized();

		var ids = employeeIds.Distinct().ToList();

		if (ids.Count == 0)
			return BadRequest(new { message = "Choisis au moins un employé." });
		
		if (ids.Count > 20)
			return BadRequest(new { message = "Choisis 20 employés au maximum." });

		if (to < from)
			return BadRequest(new { message = "La date de fin doit être après la date de début." });
			
		if (to.DayNumber - from.DayNumber >= 62)
			return BadRequest(new { message = "Sélectionne une plage de 62 jours au maximum."});

		var zone = await _clock.TimeZoneForAsync(employeeId);

		var windowStart = MeetingTime.ToUtc(from, TimeOnly.MinValue, zone);
		var windowEnd = MeetingTime.ToUtc(to.AddDays(1), TimeOnly.MinValue, zone);

		var result = await _availability.LoadAsync(ids, windowStart, windowEnd);

		if (result.Count != ids.Count)
			return BadRequest(new { message = "Un des employés est introuvable ou inactif."});

		return Ok(result);
	}
}
