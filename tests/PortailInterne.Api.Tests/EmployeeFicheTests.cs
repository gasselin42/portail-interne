using System.Net;
using System.Net.Http.Json;
using PortailInterne.Api.Dtos;
using PortailInterne.Api.Models;
using PortailInterne.Api.Services;

namespace PortailInterne.Api.Tests;

/// <summary>
/// Fiche d'employé centrale : ce que la fiche peut montrer et faire.
/// Détail : CanAdminister (Admin de son site ou Admin global, jamais un Admin global pour un simple Admin) et IsActive ;
/// un employé désactivé n'est lisible que par qui peut l'administrer.
/// Compte : l'id du compte (différent de celui de l'employé) et son état, pour PATCH et la réinitialisation.
/// Congés d'un autre employé (liste et solde) : son manager direct ou un Admin de son site ; 404 pour les autres.
/// Montréal : Alex (Admin), Mark (manager de Sam), Sam, Jane, Gaby (Admin global). Paris : Pierre (Admin).
/// </summary>
public class EmployeeFicheTests
{
	// ─── Détail : droits et état ───────────────────────────────────────────

	[Fact]
	public async Task Un_collegue_voit_la_fiche_sans_pouvoir_l_administrer()
	{
		using var api = new ApiFactory().Start();
		var jane = await api.LoginAsync("jane@test.local");

		var sam = (await jane.GetFromJsonAsync<EmployeeDetailResponse>($"/api/employees/{api.Team.Sam.Id}"))!;

		Assert.Equal((false, true), (sam.CanAdminister, sam.IsActive));
	}

	[Fact]
	public async Task L_admin_du_site_peut_administrer_un_employe_mais_pas_un_admin_global()
	{
		using var api = new ApiFactory().Start();
		var alex = await api.LoginAsync("alex@test.local");

		var sam = (await alex.GetFromJsonAsync<EmployeeDetailResponse>($"/api/employees/{api.Team.Sam.Id}"))!;
		var gaby = (await alex.GetFromJsonAsync<EmployeeDetailResponse>($"/api/employees/{api.Team.Gaby.Id}"))!;

		Assert.True(sam.CanAdminister);
		Assert.False(gaby.CanAdminister);
	}

	[Fact]
	public async Task L_admin_global_peut_administrer_tout_le_monde()
	{
		using var api = new ApiFactory().Start();
		var gaby = await api.LoginAsync("gaby@test.local");

		var alex = (await gaby.GetFromJsonAsync<EmployeeDetailResponse>($"/api/employees/{api.Team.Alex.Id}"))!;

		Assert.True(alex.CanAdminister);
	}

	[Fact]
	public async Task Le_manager_n_administre_pas_son_employe()
	{
		using var api = new ApiFactory().Start();
		var mark = await api.LoginAsync("mark@test.local");

		var sam = (await mark.GetFromJsonAsync<EmployeeDetailResponse>($"/api/employees/{api.Team.Sam.Id}"))!;

		Assert.Equal((true, false), (sam.CanManage, sam.CanAdminister));
	}

	/// <summary>
	/// Un employé désactivé reste lisible pour qui peut l'administrer (pour le réactiver), introuvable pour les autres.
	/// </summary>
	[Theory]
	[InlineData("alex@test.local", HttpStatusCode.OK)]
	[InlineData("gaby@test.local", HttpStatusCode.OK)]
	[InlineData("mark@test.local", HttpStatusCode.NotFound)]
	[InlineData("jane@test.local", HttpStatusCode.NotFound)]
	public async Task Un_employe_desactive_n_est_lisible_que_par_qui_peut_l_administrer(string email, HttpStatusCode expected)
	{
		using var api = new ApiFactory().Start();
		Deactivate(api, api.Team.Sam.Id);
		var client = await api.LoginAsync(email);

		var res = await client.GetAsync($"/api/employees/{api.Team.Sam.Id}");

		Assert.Equal(expected, res.StatusCode);
		if (expected == HttpStatusCode.OK)
			Assert.False((await res.Content.ReadFromJsonAsync<EmployeeDetailResponse>())!.IsActive);
	}

	[Fact]
	public async Task L_admin_d_un_autre_site_ne_voit_pas_un_employe_desactive()
	{
		using var api = new ApiFactory().Start();
		AddParisAdmin(api);
		Deactivate(api, api.Team.Sam.Id);
		var pierre = await api.LoginAsync("pierre@test.local");

		var res = await pierre.GetAsync($"/api/employees/{api.Team.Sam.Id}");

		Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
	}

	// ─── Compte ────────────────────────────────────────────────────────────

	[Fact]
	public async Task La_reponse_admin_donne_l_id_et_l_etat_du_compte()
	{
		using var api = new ApiFactory().Start();
		var alex = await api.LoginAsync("alex@test.local");
		var accountId = 0;
		api.WithDb(db => accountId = db.UserAccounts.Single(u => u.EmployeeId == api.Team.Sam.Id).Id);

		var sam = (await alex.GetFromJsonAsync<AdminEmployeeResponse>($"/api/admin/employees/{api.Team.Sam.Id}"))!;

		Assert.Equal((accountId, true), (sam.UserAccountId, sam.AccountIsActive));
	}

	/// <summary>
	/// Le mot de passe temporaire : vrai juste après la réinitialisation, faux une fois que l'employé l'a changé.
	/// </summary>
	[Fact]
	public async Task La_fiche_signale_un_mot_de_passe_temporaire_jusqu_a_son_changement()
	{
		using var api = new ApiFactory().Start();
		var alex = await api.LoginAsync("alex@test.local");
		var url = $"/api/admin/employees/{api.Team.Sam.Id}";
		var before = (await alex.GetFromJsonAsync<AdminEmployeeResponse>(url))!;

		var reset = await alex.PostAsync($"/api/admin/accounts/{before.UserAccountId}/reset-password", null);
		var temporary = (await reset.Content.ReadFromJsonAsync<ResetPasswordResult>())!.TemporaryPassword;
		var afterReset = (await alex.GetFromJsonAsync<AdminEmployeeResponse>(url))!;

		var sam = api.CreateClient();
		var login = await sam.PostAsJsonAsync("/api/auth/login", new { email = api.Team.Sam.Email, password = temporary });
		var token = (await login.Content.ReadFromJsonAsync<LoginResponse>())!.Token;
		sam.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
		var change = await sam.PostAsJsonAsync("/api/auth/change-password", new { actualPassword = temporary, newPassword = "Nouveau-mdp-2026", confirmNewPassword = "Nouveau-mdp-2026" });
		var afterChange = (await alex.GetFromJsonAsync<AdminEmployeeResponse>(url))!;

		Assert.False(before.MustChangePassword);
		Assert.True(reset.IsSuccessStatusCode);
		Assert.True(afterReset.MustChangePassword);
		Assert.True(change.IsSuccessStatusCode);
		Assert.False(afterChange.MustChangePassword);
	}

	private record ResetPasswordResult(string TemporaryPassword);

	/// <summary>
	/// Le parcours de la fiche : désactiver par l'id du compte, relire la fiche (toujours visible pour l'Admin), réactiver.
	/// </summary>
	[Fact]
	public async Task L_admin_desactive_puis_reactive_depuis_la_fiche()
	{
		using var api = new ApiFactory().Start();
		var alex = await api.LoginAsync("alex@test.local");
		var sam = (await alex.GetFromJsonAsync<AdminEmployeeResponse>($"/api/admin/employees/{api.Team.Sam.Id}"))!;

		var off = await alex.PatchAsJsonAsync($"/api/admin/accounts/{sam.UserAccountId}", new { isActive = false });
		var afterOff = (await alex.GetFromJsonAsync<AdminEmployeeResponse>($"/api/admin/employees/{api.Team.Sam.Id}"))!;
		var detail = (await alex.GetFromJsonAsync<EmployeeDetailResponse>($"/api/employees/{api.Team.Sam.Id}"))!;
		var on = await alex.PatchAsJsonAsync($"/api/admin/accounts/{sam.UserAccountId}", new { isActive = true });
		var afterOn = (await alex.GetFromJsonAsync<AdminEmployeeResponse>($"/api/admin/employees/{api.Team.Sam.Id}"))!;

		Assert.True(off.IsSuccessStatusCode);
		Assert.Equal((false, false), (afterOff.AccountIsActive, detail.IsActive));
		Assert.True(on.IsSuccessStatusCode);
		Assert.True(afterOn.AccountIsActive);
	}

	// ─── Son propre rôle ───────────────────────────────────────────────────

	/// <summary>Un Admin (ou un Admin global) ne change pas son propre rôle : 400, et le rôle reste le même.</summary>
	[Theory]
	[InlineData("alex@test.local", Role.Admin, Role.Employee)]
	[InlineData("gaby@test.local", Role.GlobalAdmin, Role.Admin)]
	public async Task On_ne_change_pas_son_propre_role(string email, Role current, Role requested)
	{
		using var api = new ApiFactory().Start();
		var caller = await api.LoginAsync(email);
		var self = email.StartsWith("alex") ? api.Team.Alex : api.Team.Gaby;

		var res = await caller.PatchAsync($"/api/admin/employees/{self.Id}", EmployeeForm(self.FirstName, self.SiteId, requested));
		var after = (await caller.GetFromJsonAsync<AdminEmployeeResponse>($"/api/admin/employees/{self.Id}"))!;

		Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
		Assert.Equal(current, after.Role);
	}

	/// <summary>Garder son rôle reste permis : on peut modifier le reste de sa propre fiche.</summary>
	[Fact]
	public async Task On_modifie_sa_propre_fiche_en_gardant_son_role()
	{
		using var api = new ApiFactory().Start();
		var alex = await api.LoginAsync("alex@test.local");

		var res = await alex.PatchAsync($"/api/admin/employees/{api.Team.Alex.Id}", EmployeeForm("Alexandre", api.Team.Alex.SiteId, Role.Admin));
		var after = (await alex.GetFromJsonAsync<AdminEmployeeResponse>($"/api/admin/employees/{api.Team.Alex.Id}"))!;

		Assert.True(res.IsSuccessStatusCode);
		Assert.Equal(("Alexandre", Role.Admin), (after.FirstName, after.Role));
	}

	/// <summary>Changer le rôle d'un autre employé reste permis.</summary>
	[Fact]
	public async Task L_admin_change_le_role_d_un_autre_employe()
	{
		using var api = new ApiFactory().Start();
		var alex = await api.LoginAsync("alex@test.local");

		var res = await alex.PatchAsync($"/api/admin/employees/{api.Team.Jane.Id}", EmployeeForm("Jane", api.Team.Jane.SiteId, Role.Admin));
		var after = (await alex.GetFromJsonAsync<AdminEmployeeResponse>($"/api/admin/employees/{api.Team.Jane.Id}"))!;

		Assert.True(res.IsSuccessStatusCode);
		Assert.Equal(Role.Admin, after.Role);
	}

	// ─── Congés d'un autre employé ─────────────────────────────────────────

	[Theory]
	[InlineData("alex@test.local", HttpStatusCode.OK)]
	[InlineData("gaby@test.local", HttpStatusCode.OK)]
	[InlineData("mark@test.local", HttpStatusCode.OK)]
	[InlineData("jane@test.local", HttpStatusCode.NotFound)]
	public async Task Les_conges_d_un_employe_sont_lus_par_son_manager_ou_un_admin(string email, HttpStatusCode expected)
	{
		using var api = new ApiFactory().Start();
		var sam = await api.LoginAsync("sam@test.local");
		await CreateLeaveAsync(sam, "2026-11-16", "2026-11-20");
		var client = await api.LoginAsync(email);

		var list = await client.GetAsync($"/api/employees/{api.Team.Sam.Id}/leaves");
		var balance = await client.GetAsync($"/api/employees/{api.Team.Sam.Id}/leaves/balance?year=2026");

		Assert.Equal((expected, expected), (list.StatusCode, balance.StatusCode));
	}

	[Fact]
	public async Task L_admin_d_un_autre_site_ne_lit_pas_les_conges()
	{
		using var api = new ApiFactory().Start();
		AddParisAdmin(api);
		var pierre = await api.LoginAsync("pierre@test.local");

		var list = await pierre.GetAsync($"/api/employees/{api.Team.Sam.Id}/leaves");
		var balance = await pierre.GetAsync($"/api/employees/{api.Team.Sam.Id}/leaves/balance");

		Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.NotFound), (list.StatusCode, balance.StatusCode));
	}

	[Fact]
	public async Task Un_employe_inconnu_donne_404()
	{
		using var api = new ApiFactory().Start();
		var alex = await api.LoginAsync("alex@test.local");

		var list = await alex.GetAsync("/api/employees/9999/leaves");
		var balance = await alex.GetAsync("/api/employees/9999/leaves/balance");

		Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.NotFound), (list.StatusCode, balance.StatusCode));
	}

	/// <summary>
	/// Les mêmes données que celles que l'employé voit pour lui-même (même calcul partagé).
	/// </summary>
	[Fact]
	public async Task Le_manager_voit_la_liste_et_le_solde_comme_l_employe()
	{
		using var api = new ApiFactory().Start();
		var sam = await api.LoginAsync("sam@test.local");
		await CreateLeaveAsync(sam, "2026-11-16", "2026-11-20");
		var mark = await api.LoginAsync("mark@test.local");

		var own = (await sam.GetFromJsonAsync<LeaveBalanceResponse>("/api/leaves/balance?year=2026"))!;
		var balance = (await mark.GetFromJsonAsync<LeaveBalanceResponse>($"/api/employees/{api.Team.Sam.Id}/leaves/balance?year=2026"))!;
		var leaves = (await mark.GetFromJsonAsync<List<LeaveRequestResponse>>($"/api/employees/{api.Team.Sam.Id}/leaves"))!;

		Assert.Equal((2026, 20, 5, 15), (balance.Year, balance.AnnualDays, balance.PendingDays, balance.RemainingDays));
		Assert.Equal((own.AnnualDays, own.ApprovedDays, own.PendingDays, own.RemainingDays), (balance.AnnualDays, balance.ApprovedDays, balance.PendingDays, balance.RemainingDays));
		var leave = Assert.Single(leaves);
		Assert.Equal((api.Team.Sam.Id, new DateTime(2026, 11, 16)), (leave.EmployeeId, leave.StartDate));
	}

	[Fact]
	public async Task Une_annee_invalide_est_refusee()
	{
		using var api = new ApiFactory().Start();
		var alex = await api.LoginAsync("alex@test.local");

		var res = await alex.GetAsync($"/api/employees/{api.Team.Sam.Id}/leaves/balance?year=1999");

		Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
	}

	[Fact]
	public async Task L_admin_lit_les_conges_d_un_employe_desactive()
	{
		using var api = new ApiFactory().Start();
		Deactivate(api, api.Team.Sam.Id);
		var alex = await api.LoginAsync("alex@test.local");

		var list = await alex.GetAsync($"/api/employees/{api.Team.Sam.Id}/leaves");

		Assert.Equal(HttpStatusCode.OK, list.StatusCode);
	}

	// ─── Outils ────────────────────────────────────────────────────────────

	/// <summary>Formulaire multipart de modification d'un employé.</summary>
	private static MultipartFormDataContent EmployeeForm(string firstName, int siteId, Role role) => new()
	{
		{ new StringContent(firstName), "firstName" },
		{ new StringContent("Test"), "lastName" },
		{ new StringContent($"{firstName.ToLowerInvariant()}.form@test.local"), "email" },
		{ new StringContent(((int)Departement.TI).ToString()), "departement" },
		{ new StringContent(((int)role).ToString()), "role" },
		{ new StringContent("20"), "annualLeaveDays" },
		{ new StringContent(siteId.ToString()), "siteId" },
		{ new StringContent("2024-03-03"), "hireDate" },
	};

	private static void Deactivate(ApiFactory api, int employeeId) => api.WithDb(db =>
	{
		var employee = db.Employees.Single(e => e.Id == employeeId);
		employee.IsActive = false;
		db.UserAccounts.Single(u => u.EmployeeId == employeeId).IsActive = false;
	});

	private static async Task CreateLeaveAsync(HttpClient client, string start, string end)
	{
		var res = await client.PostAsJsonAsync("/api/leaves", new { startDate = start, endDate = end, type = LeaveType.Conge });
		res.EnsureSuccessStatusCode();
	}

	/// <summary>Le site Paris avec Pierre, son Admin.</summary>
	private static void AddParisAdmin(ApiFactory api) => api.WithDb(db =>
	{
		var site = new Site { Name = "Paris", TimeZoneId = "Europe/Paris", CountryCode = "FR" };
		db.Sites.Add(site);
		db.SaveChanges();
		db.Employees.Add(new Employee
		{
			FirstName = "Pierre",
			LastName = "Test",
			Email = "pierre@test.local",
			Departement = Departement.Ventes,
			SiteId = site.Id,
			AnnualLeaveDays = 20,
			IsActive = true,
			CreatedAt = DateTime.UtcNow,
			UserAccount = new UserAccount
			{
				Email = "pierre@test.local",
				PasswordHash = new PasswordService().Hash(ApiFactory.Password),
				Role = Role.Admin,
				MustChangePassword = false,
				IsActive = true,
				CreatedAt = DateTime.UtcNow,
			},
		});
	});
}
