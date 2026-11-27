using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using PortailInterne.Api.Data;
using PortailInterne.Api.Models;

namespace PortailInterne.Api.Tests;

/// <summary>
/// Phase 3.1, étape 14 : partout où l'API renvoie un prénom sans PreferredName à côté
/// (approbations, congés, horaires, équipe, réunions, disponibilités, comptes, manager de la fiche, notifications),
/// c'est le prénom d'usage qui sort. Sam devient « Sammy », Mark devient « Marky ».
/// Horloge des tests : 2026-10-14 16:00 UTC.
/// </summary>
public class PreferredNameEverywhereTests
{
	[Fact]
	public async Task La_file_d_approbation_donne_le_prenom_d_usage()
	{
		using var api = Start();
		var team = api.Team;
		api.WithDb(db =>
		{
			db.ScheduleAdjustments.Add(new ScheduleAdjustment
			{
				EmployeeId = team.Sam.Id, Date = new DateOnly(2026, 10, 20), StartTime = new(8, 0), EndTime = new(16, 0),
				Status = LeaveStatus.EnAttente, CreatedById = team.Sam.Id,
			});
			db.Absences.Add(new Absence
			{
				EmployeeId = team.Sam.Id, Date = new DateOnly(2026, 10, 21), PlannedStart = new(9, 0), PlannedEnd = new(10, 0),
				Status = LeaveStatus.EnAttente, CreatedById = team.Sam.Id,
			});
		});
		var mark = await api.LoginAsync("mark@test.local");

		var queue = await mark.GetFromJsonAsync<JsonElement>("/api/approvals");

		Assert.Equal("Sammy", queue.GetProperty("adjustments")[0].GetProperty("employeeFirstName").GetString());
		Assert.Equal("Sammy", queue.GetProperty("absences")[0].GetProperty("employeeFirstName").GetString());
	}

	[Fact]
	public async Task Les_conges_en_attente_donnent_le_prenom_d_usage()
	{
		using var api = Start();
		var team = api.Team;
		api.WithDb(db => db.LeaveRequests.Add(new LeaveRequest
		{
			EmployeeId = team.Sam.Id, StartDate = new DateTime(2026, 10, 20), EndDate = new DateTime(2026, 10, 20),
			Type = LeaveType.Conge, Status = LeaveStatus.EnAttente,
		}));
		var mark = await api.LoginAsync("mark@test.local");

		var pending = await mark.GetFromJsonAsync<JsonElement>("/api/leaves/pending");

		Assert.Equal("Sammy", pending[0].GetProperty("employeeFirstName").GetString());
	}

	[Fact]
	public async Task L_auteur_d_un_horaire_est_affiche_par_son_prenom_d_usage()
	{
		using var api = Start();
		var team = api.Team;
		api.WithDb(db => db.WorkSchedules.Add(new WorkSchedule
		{
			EmployeeId = team.Sam.Id,
			EffectiveFrom = new DateOnly(2026, 10, 1),
			CreatedById = team.Mark.Id,
			Days = [new WorkScheduleDay { DayOfWeek = DayOfWeek.Monday, StartTime = new(8, 0), EndTime = new(17, 0), BreakMinutes = 30 }],
		}));
		var mark = await api.LoginAsync("mark@test.local");

		var schedules = await mark.GetFromJsonAsync<JsonElement>($"/api/employees/{team.Sam.Id}/schedules");

		Assert.Equal("Marky", schedules[0].GetProperty("createdByFirstName").GetString());
	}

	[Fact]
	public async Task La_semaine_d_equipe_donne_le_prenom_d_usage()
	{
		using var api = Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");

		var members = await sam.GetFromJsonAsync<JsonElement>("/api/team/week?from=2026-10-19&to=2026-10-25");

		var markRow = members.EnumerateArray().Single(m => m.GetProperty("employeeId").GetInt32() == team.Mark.Id);
		Assert.Equal("Marky", markRow.GetProperty("firstName").GetString());
	}

	[Fact]
	public async Task Une_reunion_donne_le_prenom_d_usage_de_l_organisateur_et_des_participants()
	{
		using var api = Start();
		var team = api.Team;
		var meetingId = SeedMeeting(api);
		var sam = await api.LoginAsync("sam@test.local");

		var detail = await sam.GetFromJsonAsync<JsonElement>($"/api/meetings/{meetingId}");

		Assert.Equal("Marky", detail.GetProperty("organizer").GetProperty("firstName").GetString());
		var samRow = detail.GetProperty("participants").EnumerateArray().Single(p => p.GetProperty("employeeId").GetInt32() == team.Sam.Id);
		Assert.Equal("Sammy", samRow.GetProperty("firstName").GetString());
	}

	[Fact]
	public async Task Decliner_une_reunion_notifie_avec_le_prenom_d_usage()
	{
		using var api = Start();
		var meetingId = SeedMeeting(api);
		var sam = await api.LoginAsync("sam@test.local");
		var mark = await api.LoginAsync("mark@test.local");

		var res = await sam.PutAsJsonAsync($"/api/meetings/{meetingId}/response", new { response = (int)ParticipantResponse.Decline });
		var notifications = await mark.GetFromJsonAsync<JsonElement>("/api/notifications");

		Assert.Equal(HttpStatusCode.NoContent, res.StatusCode);
		var message = notifications.GetProperty("items")[0].GetProperty("message").GetString();
		Assert.StartsWith("Sammy Test a décliné", message);
	}

	[Fact]
	public async Task Les_disponibilites_donnent_le_prenom_d_usage()
	{
		using var api = Start();
		var team = api.Team;
		var mark = await api.LoginAsync("mark@test.local");

		var availability = await mark.GetFromJsonAsync<JsonElement>($"/api/availability?from=2026-10-15&to=2026-10-15&employeeIds={team.Sam.Id}");

		Assert.Equal("Sammy", availability[0].GetProperty("firstName").GetString());
	}

	[Fact]
	public async Task La_liste_des_comptes_donne_le_prenom_d_usage()
	{
		using var api = Start();
		var team = api.Team;
		var alex = await api.LoginAsync("alex@test.local");

		var accounts = await alex.GetFromJsonAsync<JsonElement>("/api/admin/accounts");

		var samRow = accounts.EnumerateArray().Single(a => a.GetProperty("employeeId").GetInt32() == team.Sam.Id);
		Assert.Equal("Sammy", samRow.GetProperty("firstName").GetString());
	}

	[Fact]
	public async Task Le_manager_de_la_fiche_est_affiche_par_son_prenom_d_usage()
	{
		using var api = Start();
		var team = api.Team;
		var jane = await api.LoginAsync("jane@test.local");
		var alex = await api.LoginAsync("alex@test.local");

		var card = await jane.GetFromJsonAsync<JsonElement>($"/api/employees/{team.Sam.Id}");
		var adminCard = await alex.GetFromJsonAsync<JsonElement>($"/api/admin/employees/{team.Sam.Id}");

		Assert.Equal("Marky", card.GetProperty("managerFirstName").GetString());
		Assert.Equal("Marky", adminCard.GetProperty("managerFirstName").GetString());
	}

	[Fact]
	public async Task La_fiche_admin_et_me_gardent_le_vrai_prenom_a_cote()
	{
		using var api = Start();
		var team = api.Team;
		var alex = await api.LoginAsync("alex@test.local");
		var sam = await api.LoginAsync("sam@test.local");

		var adminCard = await alex.GetFromJsonAsync<JsonElement>($"/api/admin/employees/{team.Sam.Id}");
		var me = await sam.GetFromJsonAsync<JsonElement>("/api/auth/me");

		foreach (var json in new[] { adminCard, me })
		{
			Assert.Equal("Sam", json.GetProperty("firstName").GetString());
			Assert.Equal("Sammy", json.GetProperty("preferredName").GetString());
		}
	}

	[Fact]
	public async Task Sans_prenom_d_usage_le_vrai_prenom_sort()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");

		var members = await sam.GetFromJsonAsync<JsonElement>("/api/team/week?from=2026-10-19&to=2026-10-25");

		var markRow = members.EnumerateArray().Single(m => m.GetProperty("employeeId").GetInt32() == team.Mark.Id);
		Assert.Equal("Mark", markRow.GetProperty("firstName").GetString());
	}

	// ─── Outils ────────────────────────────────────────────────────────────

	/// <summary>L'équipe de test, avec un prénom d'usage pour Sam et pour Mark.</summary>
	private static ApiFactory Start()
	{
		var api = new ApiFactory().Start();
		var team = api.Team;
		api.WithDb(db =>
		{
			db.Employees.Find(team.Sam.Id)!.PreferredName = "Sammy";
			db.Employees.Find(team.Mark.Id)!.PreferredName = "Marky";
		});
		return api;
	}

	/// <summary>Une réunion le 20 octobre, organisée par Mark, avec Sam comme participant.</summary>
	private static int SeedMeeting(ApiFactory api)
	{
		var team = api.Team;
		var id = 0;
		api.WithDb(db =>
		{
			var meeting = new Meeting
			{
				Kind = MeetingKind.Meeting,
				Title = "Revue",
				StartAt = new DateTime(2026, 10, 20, 14, 0, 0, DateTimeKind.Utc),
				EndAt = new DateTime(2026, 10, 20, 15, 0, 0, DateTimeKind.Utc),
				OrganizerId = team.Mark.Id,
				Participants =
				[
					new MeetingParticipant { EmployeeId = team.Mark.Id, Response = ParticipantResponse.Accepte },
					new MeetingParticipant { EmployeeId = team.Sam.Id },
				],
			};
			db.Meetings.Add(meeting);
			db.SaveChanges();
			id = meeting.Id;
		});
		return id;
	}
}
