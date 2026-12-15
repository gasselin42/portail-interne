using PortailInterne.Api.Models;

namespace PortailInterne.Api.Dtos;

public class EmployeeListItemResponse
{
    public int Id { get; set; }
    public string FirstName { get; set; } = string.Empty;
    public string? PreferredName { get; set; }
    public string LastName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
	public string SiteName { get; set; } = string.Empty;
    public string JobTitle { get; set; } = string.Empty;
    public Departement Departement { get; set; }
	public string? OfficeLocation { get; set; }
    public string? WorkPhone { get; set; }
	public string? PhoneExtension { get; set; }
	public string? SiteMainPhoneNumber { get; set; }
	public string SiteCountryCode { get; set; } = string.Empty;
    public string? PhotoUrl { get; set; }
	public DateOnly HireDate { get; set; }
	public List<string> Languages { get; set; } = [];
}

public class EmployeeDetailResponse : EmployeeListItemResponse
{
    public int? ManagerId { get; set; }
    public string? ManagerFirstName { get; set; }
    public string? ManagerLastName { get; set; }
	public bool CanAdminister { get; set; }
	public bool CanManage { get; set; }
	public bool IsActive { get; set; }
}

public class AdminEmployeeResponse : EmployeeDetailResponse
{
    public Role Role { get; set; }
	public int AnnualLeaveDays { get; set; }
	public int SiteId { get; set; }
	public int UserAccountId { get; set; }
	public bool AccountIsActive { get; set; }
	public bool MustChangePassword { get; set; }
}

public class EmployeeLookupItem
{
    public int Id { get; set; }
    public string FirstName { get; set; } = string.Empty;
    public string? PreferredName { get; set; }
    public string LastName { get; set; } = string.Empty;
    public string JobTitle { get; set; } = string.Empty;
    public Departement Departement { get; set; }
}

public class EmployeeLookupResponse
{
    public List<EmployeeLookupItem> Items { get; set; } = new();
    public bool HasMore { get; set; }
}

