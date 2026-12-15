using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using System.Text.RegularExpressions;

using PortailInterne.Api.Dtos;
using PortailInterne.Api.Data;
using PortailInterne.Api.Models;
using PortailInterne.Api.Services;
using System.Security.Claims;

namespace PortailInterne.Api.Controllers;

[ApiController]
[Authorize(Roles = Roles.Admins)]
[Route("api/admin")]
public class AdminController(AppDbContext db, PasswordService passwords, PhotoStorage photos, AccessScope scope, SiteClock clock, ProfileService profile) : ControllerBase
{
	private readonly AppDbContext _db = db;
	private readonly PasswordService _passwords = passwords;
	private readonly PhotoStorage _photos = photos;
	private readonly AccessScope _scope = scope;
	private readonly SiteClock _clock = clock;
	private readonly ProfileService _profile = profile;

	[HttpGet("ping")]
	public ActionResult Ping()
	{
		return Ok(new { message = "pong-admin" });
	}

	[HttpPost("employees")]
	public async Task<ActionResult<CreateEmployeeResponse>> CreateEmployee(
		[FromForm] CreateEmployeeRequest request,
		IFormFile? photo)
	{
		var siteId = _scope.IsGlobalAdmin ? request.SiteId!.Value : await _scope.CallerSiteIdAsync();

		var site = await _db.Sites.FirstOrDefaultAsync(s => s.Id == siteId);
		if (site is null)
			return BadRequest(new { message = "Le site choisi n'existe pas." });
	
		var managerError = await ValidateManagerAsync(request.ManagerId, null, siteId);
		if (managerError is not null)
			return BadRequest(new { message = managerError });

		if (request.Role == Role.GlobalAdmin && !_scope.IsGlobalAdmin)
			return BadRequest(new { message = "Seul un Admin global peut attribuer ce rôle." });

		if (await _db.Sites.AnyAsync(s => s.Id == request.SiteId) == false)
			return BadRequest(new { message = "Le site choisi n'existe pas." });

		if (photo is not null && photo.Length > 0)
		{
			var photoError = _photos.Validate(photo);
			if (photoError is not null)
				return BadRequest(new { message = photoError});
		}

		var phoneNumber = PhoneNumberRules.Normalize(request.WorkPhone, site.CountryCode);

		if (phoneNumber.Error is not null)
			return BadRequest(new { message = phoneNumber.Error });

		if (!string.IsNullOrWhiteSpace(request.PhoneExtension) && !Regex.IsMatch(request.PhoneExtension.Trim(), "^[0-9]{1,6}$"))
			return BadRequest(new { message = "Le poste doit contenir de 1 à 6 chiffres."});

		var today = await _clock.TodayForSiteAsync(siteId);
		if (request.HireDate is not null && (request.HireDate.Value.Year < 1950 || today.AddYears(1) <= request.HireDate))
			return BadRequest(new { message = "Date d'embauche invalide." });

		string email = request.Email.Trim().ToLowerInvariant();

        if (await _db.UserAccounts.AnyAsync(u => u.Email == email)
			|| await _db.Employees.AnyAsync(e => e.Email == email))
            return Conflict(new { message = "Ce email est déjà utilisé." });

		var temporaryPassword = PasswordService.GenerateTemporaryPassword();
		var passwordHash = _passwords.Hash(temporaryPassword);

		var employee = new Employee
		{
			FirstName = request.FirstName.Trim(),
			LastName = request.LastName.Trim(),
			Email = email,
			Departement = request.Departement!.Value,
			OfficeLocation = string.IsNullOrWhiteSpace(request.OfficeLocation) ? null : request.OfficeLocation.Trim(),
			JobTitle = request.JobTitle?.Trim() ?? string.Empty,
            WorkPhone = phoneNumber.Number,
			PhoneExtension = string.IsNullOrWhiteSpace(request.PhoneExtension) ? null : request.PhoneExtension.Trim(),
			ManagerId = request.ManagerId,
			AnnualLeaveDays = request.AnnualLeaveDays!.Value,
			SiteId = siteId,
			Site = site,
			IsActive = true,
			CreatedAt = DateTime.UtcNow,
			HireDate = request.HireDate!.Value,
			UserAccount = new UserAccount
			{
				Email = email,
				PasswordHash = passwordHash,
				Role = request.Role,
				MustChangePassword = true,
				IsActive = true,
				CreatedAt = DateTime.UtcNow
			}
		};

		if (request.Profile is not null)
		{
			var applyError = await _profile.ApplyAsync(employee, request.Profile);
			if (applyError is not null)
				return BadRequest(new { message = applyError });
		}

		if (photo is not null && photo.Length > 0)
			employee.PhotoFileName = await _photos.SaveAsync(photo);

		_db.Employees.Add(employee);

		try
		{
			await _db.SaveChangesAsync();
		}
		catch
		{
			// L'employé n'a pas été créé : sa photo, déjà sur le disque, ne doit pas rester orpheline.
			_photos.Delete(employee.PhotoFileName);
			throw;
		}

		return Created($"/api/admin/employees/{employee.Id}", new CreateEmployeeResponse
		{
			EmployeeId = employee.Id,
			UserAccountId = employee.UserAccount.Id,
			Email = email,
			FirstName = employee.FirstName,
			LastName = employee.LastName,
			Role = employee.UserAccount!.Role!.Value,
			MustChangePassword = true,
			TemporaryPassword = temporaryPassword
		});
    }

    [HttpGet("employees/{id:int}")]
	public async Task<ActionResult<AdminEmployeeResponse>> ListAccountFields(int id)
	{
        var employee = await _db.Employees
			.AsNoTracking()
			.Include(e => e.UserAccount)
			.Include(e => e.Site)
			.Include(e => e.Languages)
			.FirstOrDefaultAsync(e => e.Id == id);

        if (employee is null || employee.UserAccount is null || employee.UserAccount.Role is null)
            return NotFound();

		if (!await _scope.CanAdministerAsync(employee, employee.UserAccount.Role))
			return NotFound();

		Employee? manager = null;

		if (employee.ManagerId is not null)
			manager = await _db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == employee.ManagerId);

        var employeeDetails = new AdminEmployeeResponse
        {
            Id = employee.Id,
			UserAccountId = employee.UserAccount.Id,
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
			ManagerFirstName = manager?.PreferredName ?? manager?.FirstName,
			ManagerLastName = manager?.LastName,
            Role = employee.UserAccount.Role.Value,
            PhotoUrl = employee.PhotoFileName == null
                ? null
                : PhotoStorage.UrlFor(employee.PhotoFileName),
			AnnualLeaveDays = employee.AnnualLeaveDays,
			SiteId = employee.SiteId,
			HireDate = employee.HireDate,
			Languages = employee.Languages.Select(l => l.LanguageCode).Order().ToList(),
			AccountIsActive = employee.UserAccount.IsActive,
			MustChangePassword = employee.UserAccount.MustChangePassword
        };

        return Ok(employeeDetails);
    }

	[HttpPatch("employees/{id:int}")]
	public async Task<IActionResult> UpdateEmployee(
		int id,
		[FromForm] UpdateEmployeeRequest request,
		IFormFile? photo)
	{
		var employee = await _db.Employees
			.Include(e => e.UserAccount)
			.FirstOrDefaultAsync(e => e.Id == id);

		if (employee is null || employee.UserAccount is null)
			return NotFound();

		if (!await _scope.CanAdministerAsync(employee, employee.UserAccount.Role))
			return NotFound();

		if (request.Role == Role.GlobalAdmin && !_scope.IsGlobalAdmin)
			return BadRequest(new { message = "Seul un Admin global peut attribuer ce rôle." });

		if (request.SiteId != employee.SiteId)
		{
			if (!_scope.IsGlobalAdmin)
				return BadRequest(new { message = "Seul un Admin global peut changer le site d'un employé." });
			
			if (request.ManagerId is not null)
				return BadRequest(new { message = "Retire d'abord le manager de cet employé, puis change son site." });
			
			var hasSubordinates = await _db.Employees.AnyAsync(e => e.ManagerId == employee.Id);
			if (hasSubordinates)
				return BadRequest(new { message = "Cet employé est le manager d'autres employés : réassigne-les avant de changer son site." });
		}

		var siteId = _scope.IsGlobalAdmin ? request.SiteId!.Value : await _scope.CallerSiteIdAsync();

		var site = await _db.Sites.FirstOrDefaultAsync(s => s.Id == siteId);
		if (site is null)
			return BadRequest(new { message = "Le site choisi n'existe pas." });
		
        var managerError = await ValidateManagerAsync(request.ManagerId, id, siteId);

        if (managerError is not null)
            return BadRequest(new { message = managerError });

        if (employee.UserAccount is null || request.Role is null)
			return BadRequest(new { message = "Rôle manquant." });

		if (employee.Id == _scope.CallerEmployeeId && request.Role != employee.UserAccount.Role)
			return BadRequest(new { message = "Tu ne peux pas changer ton propre rôle." });

		var phoneNumber = PhoneNumberRules.Normalize(request.WorkPhone, site.CountryCode);

		if (phoneNumber.Error is not null)
			return BadRequest(new { message = phoneNumber.Error });

		if (!string.IsNullOrWhiteSpace(request.PhoneExtension) && !Regex.IsMatch(request.PhoneExtension.Trim(), "^[0-9]{1,6}$"))
			return BadRequest(new { message = "Le poste doit contenir de 1 à 6 chiffres."});

		var today = await _clock.TodayForSiteAsync(siteId);
		if (request.HireDate is not null && (request.HireDate.Value.Year < 1950 || today.AddYears(1) <= request.HireDate))
			return BadRequest(new { message = "Date d'embauche invalide." });

		var ancienNom = employee.PhotoFileName;
		if (photo is not null && photo.Length > 0)
		{
			var photoError = _photos.Validate(photo);
			if (photoError is not null)
				return BadRequest(new { message = photoError});
			employee.PhotoFileName = await _photos.SaveAsync(photo);
		}

		employee.FirstName = request.FirstName.Trim();
		employee.LastName = request.LastName.Trim();
		employee.JobTitle = request.JobTitle?.Trim() ?? string.Empty;
		employee.Departement = request.Departement!.Value;
		employee.OfficeLocation = string.IsNullOrWhiteSpace(request.OfficeLocation) ? null : request.OfficeLocation.Trim();
		employee.WorkPhone = phoneNumber.Number;
		employee.PhoneExtension = string.IsNullOrWhiteSpace(request.PhoneExtension) ? null : request.PhoneExtension.Trim();
		employee.ManagerId = request.ManagerId;
		employee.UserAccount.Role = request.Role;
		employee.AnnualLeaveDays = request.AnnualLeaveDays!.Value;
		employee.SiteId = siteId;
		employee.HireDate = request.HireDate!.Value;

		var photoChanged = ancienNom != employee.PhotoFileName;

		try
		{
			await _db.SaveChangesAsync();
		}
		catch
		{
			// La modification n'a pas été enregistrée : on retire la nouvelle photo et on garde l'ancienne.
			if (photoChanged)
				_photos.Delete(employee.PhotoFileName);
			throw;
		}

		if (photoChanged)
			_photos.Delete(ancienNom);

		return NoContent();
	}

    [HttpGet("accounts")]
	public async Task<ActionResult<List<AccountListItemResponse>>> ListAccounts([FromQuery] string? search)
	{
		var query = _db.UserAccounts.AsNoTracking();

		if (!_scope.IsGlobalAdmin)
		{
			var callerSiteId = await _scope.CallerSiteIdAsync();
			query = query.Where(u => u.Employee.SiteId == callerSiteId);
		}

		if (!string.IsNullOrWhiteSpace(search))
		{
			string key = TextKey.From(search);
			var matching = EmployeeSearch.Apply(_db.Employees, search);
			var roles = RoleLabels.All
				.Where(r => TextKey.From(r.Value).Contains(key) || TextKey.From(r.Key.ToString()) == key)
				.Select(r => r.Key)
				.ToList();

			query = query.Where(u => 
				matching.Any(e => e.Id == u.EmployeeId)
				|| (u.Role != null && roles.Contains(u.Role.Value)));
		}

		var accounts = await query
			.OrderBy(u => u.Employee.LastNameKey)
			.ThenBy(u => u.Employee.DisplayFirstNameKey)
			.ThenBy(u => u.Id)
			.Select(u => new AccountListItemResponse
			{
				UserAccountId = u.Id,
				EmployeeId = u.EmployeeId,
				Email = u.Email,
				FirstName = u.Employee.PreferredName ?? u.Employee.FirstName,
				LastName = u.Employee.LastName,
				Role = u.Role!.Value,
				Departement = u.Employee.Departement,
				AccountIsActive = u.IsActive,
				EmployeeIsActive = u.Employee.IsActive,
				MustChangePassword = u.MustChangePassword,
				CreatedAt = u.CreatedAt
			})
			.ToListAsync();

		return Ok(accounts);
	}

	[HttpPatch("accounts/{id:int}")]
	public async Task<IActionResult> PatchAccount(int id, UpdateAccountStatusRequest request)
	{
		var account = await _db.UserAccounts.Include(u => u.Employee).FirstOrDefaultAsync(u => u.Id == id);

		if (account is null || account.Employee is null)
			return NotFound();

		if (!await _scope.CanAdministerAsync(account.Employee, account.Role))
			return NotFound();

        var userAccountIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);

        if (userAccountIdClaim is null || !int.TryParse(userAccountIdClaim, out var userAccountId))
            return Unauthorized();

		if (!request.IsActive && id == userAccountId)
			return BadRequest();

		account.IsActive = request.IsActive;
		account.Employee!.IsActive = request.IsActive;

		await _db.SaveChangesAsync();

		return Ok();
    }

	[HttpPost("accounts/{id:int}/reset-password")]
	public async Task<ActionResult<object>> ResetPassword(int id)
	{
		var account = await _db.UserAccounts.Include(u => u.Employee).FirstOrDefaultAsync(u => u.Id == id);

		if (account is null || account.Employee is null)
			return NotFound();

		if (!await _scope.CanAdministerAsync(account.Employee, account.Role))
			return NotFound();

        var userAccountIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);

        if (userAccountIdClaim is null || !int.TryParse(userAccountIdClaim, out var userAccountId))
            return Unauthorized();

		if (id == userAccountId)
			return BadRequest(new { message = "Vous ne pouvez pas réinitialiser votre propre mot de passe" });

        var temp = PasswordService.GenerateTemporaryPassword();
		account.PasswordHash = _passwords.Hash(temp);
		account.MustChangePassword = true;

		await _db.SaveChangesAsync();

		return Ok(new { temporaryPassword = temp });
    }

	private async Task<string?> ValidateManagerAsync(int? managerId, int? employeeId, int siteId)
	{
		if (managerId is null)
			return null;

		if (managerId == employeeId)
			return "Un employé ne peut pas être son propre manager.";

        var manager = await _db.Employees
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == managerId);

		if (manager is null)
			return "Le manager choisi n'existe pas.";

		if (!manager.IsActive)
			return "Le manager choisi est désactivé.";

		if (manager.SiteId != siteId)
			return "Le manager choisi doit être du même site que l'employé.";

		if (employeeId is not null)
		{
			var current = manager.ManagerId;
			var i = 0;
			while (current is not null && i++ < 100)
			{
				if (current == employeeId)
					return "Ce choix créerait une boucle dans la hiérarchie.";

				current = await _db.Employees
							.Where(e => e.Id == current)
							.Select(e => e.ManagerId)
							.FirstOrDefaultAsync();
			}

			if (current is not null)
				return "La hiérarchie actuelle est invalide : contactez le support.";

        }

		return null;
    }
}

