using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;

using PortailInterne.Api.Data;
using PortailInterne.Api.Dtos;
using PortailInterne.Api.Models;
using PortailInterne.Api.Services;
using System.ComponentModel.DataAnnotations;

namespace PortailInterne.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/employees")]
public class EmployeesController : ControllerBase
{
    private readonly AppDbContext _db;
	private readonly AccessScope _scope;
	private readonly SiteClock _clock;
	private readonly ProfileService _profile;

    public EmployeesController(AppDbContext db, AccessScope scope, SiteClock clock, ProfileService profile)
    {
        _db = db;
		_scope = scope;
		_clock = clock;
		_profile = profile;
    }

    [HttpGet]
    public async Task<ActionResult<List<EmployeeListItemResponse>>> List([FromQuery] string? search, [FromQuery] int? siteId, [FromQuery] string? language)
    {
        var query = _db.Employees
            .AsNoTracking()
            .Where(e => e.IsActive);

        query = EmployeeSearch.Apply(query, search);

		if (siteId != null)
			query = query.Where(e => e.SiteId == siteId);

		if (!string.IsNullOrWhiteSpace(language))
		{
			(List<string> codes, string? error) = LanguageLabels.Normalize([language]);
			if (error is not null)
				return BadRequest(new { message = error });
			query = query.Where(e => e.Languages.Any(l => l.LanguageCode == codes[0]));
		}

        var employees = await query
            .OrderBy(e => e.LastNameKey)
            .ThenBy(e => e.DisplayFirstNameKey)
			.ThenBy(e => e.Id)
            .Select(e => new EmployeeListItemResponse
            {
                Id = e.Id,
                FirstName = e.FirstName,
				PreferredName = e.PreferredName,
                LastName = e.LastName,
                Email = e.Email,
				SiteName = e.Site.Name,
                JobTitle = e.JobTitle,
                Departement = e.Departement,
				OfficeLocation = e.OfficeLocation,
                WorkPhone = e.WorkPhone,
				PhoneExtension = e.PhoneExtension,
				SiteMainPhoneNumber = e.Site.MainPhoneNumber,
				SiteCountryCode = e.Site.CountryCode,
                PhotoUrl = e.PhotoFileName == null ? null : PhotoStorage.UrlFor(e.PhotoFileName),
				HireDate = e.HireDate,
				Languages = e.Languages.Select(l => l.LanguageCode).Order().ToList()
            })
            .ToListAsync();

        return Ok(employees);
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<EmployeeDetailResponse>> GetEmployeeById(int id)
    {
        var employee = await _db.Employees
			.AsNoTracking()
			.Include(e => e.UserAccount)
			.Include(e => e.Site)
			.Include(e => e.Languages)
			.FirstOrDefaultAsync(e => e.Id == id);

        if (employee is null || employee.UserAccount is null || (!employee.IsActive && !await _scope.CanAdministerAsync(employee, employee.UserAccount.Role)))
			return NotFound();

        var employeeDetails = new EmployeeDetailResponse
        {
            Id = employee.Id,
            FirstName = employee.FirstName,
			PreferredName = employee.PreferredName,
            LastName = employee.LastName,
            Email = employee.Email,
			SiteName = employee.Site.Name,
            JobTitle = employee.JobTitle,
            Departement = employee.Departement,
			OfficeLocation = employee.OfficeLocation,
            WorkPhone = employee.WorkPhone,
			PhoneExtension = employee.PhoneExtension,
			SiteMainPhoneNumber = employee.Site.MainPhoneNumber,
			SiteCountryCode = employee.Site.CountryCode,
            ManagerId = employee.ManagerId,
			CanManage = await _scope.CanManageAsync(employee),
            PhotoUrl = employee.PhotoFileName == null
                ? null
                : PhotoStorage.UrlFor(employee.PhotoFileName),
			HireDate = employee.HireDate,
			Languages = employee.Languages.Select(l => l.LanguageCode).Order().ToList(),
			CanAdminister = await _scope.CanAdministerAsync(employee, employee.UserAccount.Role),
			IsActive = employee.IsActive
        };

        if (employee.ManagerId is not null)
        {
            var manager = await _db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == employee.ManagerId);

            if (manager is not null)
            {
                employeeDetails.ManagerFirstName = manager.PreferredName ?? manager.FirstName;
                employeeDetails.ManagerLastName = manager.LastName;
            }
        }

        return Ok(employeeDetails);
    }

    [HttpGet("lookup")]
    public async Task<ActionResult<EmployeeLookupResponse>> Lookup(
        [FromQuery] string? search,
        [FromQuery] int limit = 10,
        [FromQuery] int? excludeTeamOf = null,
		[FromQuery] int? siteId = null
		)
    {
        limit = Math.Clamp(limit, 1, 50);

        var query = _db.Employees
            .AsNoTracking()
            .Where(e => e.IsActive);

        query = EmployeeSearch.Apply(query, search);

		if (siteId != null)
			query = query.Where(e => e.SiteId == siteId);

        if (excludeTeamOf is > 0)
        {
            var team = await GetTeamIdsAsync(excludeTeamOf.Value);
            query = query.Where(e => !team.Contains(e.Id));
        }

        var items = await query
            .OrderBy(e => e.LastNameKey)
            .ThenBy(e => e.DisplayFirstNameKey)
            .ThenBy(e => e.Id)
            .Take(limit + 1)
            .Select(e => new EmployeeLookupItem
            {
                Id = e.Id,
                FirstName = e.FirstName,
				PreferredName = e.PreferredName,
                LastName = e.LastName,
                JobTitle = e.JobTitle,
                Departement = e.Departement,
            })
            .ToListAsync();

        var hasMore = items.Count > limit;
        if (hasMore) items.RemoveAt(items.Count - 1);

        return Ok(new EmployeeLookupResponse { Items = items, HasMore = hasMore });
    }

	[HttpGet("birthdays")]
	public async Task<ActionResult<List<BirthdayResponse>>> GetBirthdays()
	{
		DateOnly today = await _clock.TodayForAsync(_scope.CallerEmployeeId);
		DateOnly monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
		int siteId = await _scope.CallerSiteIdAsync();

		var birthdays = await _db.EmployeePrivateInfos
			.AsNoTracking()
			.Include(e => e.Employee)
			.Where(e => e.ShowBirthday && e.BirthMonth != null && e.BirthDay != null
				&& e.Employee.IsActive && e.Employee.SiteId == siteId)
			.ToListAsync();

		var week = Enumerable.Range(0, 7).Select(i => monday.AddDays(i)).ToList();
		
		return birthdays
			.Select(b => new
			{
				Info = b,
				Date = week.FirstOrDefault(d => BirthdayRules.OccursOn(b.BirthMonth!.Value, b.BirthDay!.Value, d)),
			})
			.Where(x => x.Date != default)
			.OrderBy(x => x.Date)
			.ThenBy(x => x.Info.Employee.LastNameKey)
			.ThenBy(x => x.Info.Employee.DisplayFirstNameKey)
			.Select(x => new BirthdayResponse
			{
				EmployeeId = x.Info.EmployeeId,
				FirstName = x.Info.Employee.PreferredName ?? x.Info.Employee.FirstName,
				LastName = x.Info.Employee.LastName,
				PhotoUrl = x.Info.Employee.PhotoFileName == null ? null : PhotoStorage.UrlFor(x.Info.Employee.PhotoFileName),
				Date = x.Date,
			})
			.ToList();
	}

	[HttpGet("{id:int}/private")]
	public async Task<ActionResult<PrivateInfoResponse>> GetPrivateInfos(int id)
	{
		var employee = await _db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id);

        if (employee is null)
            return NotFound();

		bool canSeeAll = employee.Id == _scope.CallerEmployeeId || await _scope.CanAdministerSiteAsync(employee.SiteId);
		bool isDirectManager = employee.ManagerId == _scope.CallerEmployeeId;

		if (!canSeeAll && (!employee.IsActive || !isDirectManager))
			return NotFound();
	
		PrivateDetailsResponse? details = null;
		if (canSeeAll)
		{
			details = await _db.EmployeePrivateInfos
				.Where(p => p.EmployeeId == id)
				.Select(p => new PrivateDetailsResponse
				{
					PersonalMobilePhone = p.PersonalMobilePhone,
					PersonalEmail = p.PersonalEmail,
					AddressLine1 = p.AddressLine1,
					AddressLine2 = p.AddressLine2,
					City = p.City,
					Region = p.Region,
					PostalCode = p.PostalCode,
					Country = p.Country,
					BirthMonth = p.BirthMonth,
					BirthDay = p.BirthDay,
					ShowBirthday = p.ShowBirthday
				})
				.FirstOrDefaultAsync()
				?? new PrivateDetailsResponse();
		}

		var contacts = await _db.EmergencyContacts
			.Where(c => c.EmployeeId == id)
			.Select(c => new EmergencyContactResponse
			{
				Name = c.Name,
				Relationship = c.Relationship,
				PhoneNumber = c.PhoneNumber,
				SortOrder = c.SortOrder
			})
			.OrderBy(c => c.SortOrder)
			.ToListAsync();

		return Ok(new PrivateInfoResponse { Details = details, EmergencyContacts = contacts });
	}

	[HttpPut("{id:int}/profile")]
	public async Task<IActionResult> ModifyProfile(int id, [FromBody] UpdateProfileRequest request)
	{
		var employee = await _db.Employees.Include(e => e.Site).Include(e => e.Languages).FirstOrDefaultAsync(e => e.Id == id);

		if (employee is null || !employee.IsActive)
			return NotFound();

		if (id != _scope.CallerEmployeeId && !await _scope.CanAdministerSiteAsync(employee.SiteId))
			return NotFound();

		var applyError = await _profile.ApplyAsync(employee, request);
		if (applyError is not null)
			return BadRequest(new { message = applyError });

		await _db.SaveChangesAsync();

		return NoContent();
	}

    private async Task<HashSet<int>> GetTeamIdsAsync(int rootId)
    {
        // Toutes les paires (Id, ManagerId), y compris les employés INACTIFS :
        // un inactif peut avoir des subordonnés actifs, la chaîne doit passer par lui.
        var links = await _db.Employees
            .AsNoTracking()
            .Select(e => new { e.Id, e.ManagerId })
            .ToListAsync();

        // Pour chaque manager, la liste de ses subordonnés directs.
        var reportsByManager = links
            .Where(l => l.ManagerId is not null)
            .ToLookup(l => l.ManagerId!.Value, l => l.Id);

        // Parcours en largeur; le HashSet évite de tourner en rond si la base contenait une boucle.
        var team = new HashSet<int> { rootId };

        var queue = new Queue<int>();
        queue.Enqueue(rootId);

        while (queue.Count > 0)
        {
            var id = queue.Dequeue();
            var subordinates = reportsByManager[id];
            foreach (var sub in subordinates)
            {
                if (team.Add(sub))
                    queue.Enqueue(sub);
            }
        }

        return team;
    }
}

