using System.Net;
using System.Net.Http.Json;
using PortailInterne.Api.Dtos;
using PortailInterne.Api.Models;
using PortailInterne.Api.Services;

namespace PortailInterne.Api.Tests;

/// <summary>
/// Phase 3.5, étape 9 : qui peut faire quoi sur une série.
/// Modifier / annuler : l'organisateur, ou l'Admin du site de l'organisateur (Admin global compris) pour un meeting, jamais pour un bloc.
/// Lire (GET) : ceux-là et les participants. Répondre : les participants sauf l'organisateur. Sa couleur : chaque participant.
/// Les autres reçoivent 404 ; un participant qui tente de modifier reçoit 403.
/// Montréal : Sam (organisateur), Jane (participante), Alex (Admin), Mark (sans lien), Gaby (Admin global). Paris : Pierre (Admin).
/// </summary>
public class SeriesAuthorizationTests
{
	public static TheoryData<string, string, HttpStatusCode> MeetingMatrix => new()
	{
		// Lire
		{ "sam", "get", HttpStatusCode.OK }, { "jane", "get", HttpStatusCode.OK }, { "alex", "get", HttpStatusCode.OK },
		{ "gaby", "get", HttpStatusCode.OK }, { "pierre", "get", HttpStatusCode.NotFound }, { "mark", "get", HttpStatusCode.NotFound },
		// Modifier une occurrence
		{ "sam", "put-occurrence", HttpStatusCode.OK }, { "jane", "put-occurrence", HttpStatusCode.Forbidden }, { "alex", "put-occurrence", HttpStatusCode.OK },
		{ "gaby", "put-occurrence", HttpStatusCode.OK }, { "pierre", "put-occurrence", HttpStatusCode.NotFound }, { "mark", "put-occurrence", HttpStatusCode.NotFound },
		// Annuler une occurrence
		{ "sam", "delete-occurrence", HttpStatusCode.NoContent }, { "jane", "delete-occurrence", HttpStatusCode.Forbidden }, { "alex", "delete-occurrence", HttpStatusCode.NoContent },
		{ "pierre", "delete-occurrence", HttpStatusCode.NotFound }, { "mark", "delete-occurrence", HttpStatusCode.NotFound },
		// Modifier la série
		{ "sam", "put-series", HttpStatusCode.OK }, { "jane", "put-series", HttpStatusCode.Forbidden }, { "alex", "put-series", HttpStatusCode.OK },
		{ "pierre", "put-series", HttpStatusCode.NotFound }, { "mark", "put-series", HttpStatusCode.NotFound },
		// Annuler la série
		{ "sam", "delete-series", HttpStatusCode.NoContent }, { "jane", "delete-series", HttpStatusCode.Forbidden }, { "alex", "delete-series", HttpStatusCode.NoContent },
		{ "pierre", "delete-series", HttpStatusCode.NotFound }, { "mark", "delete-series", HttpStatusCode.NotFound },
		// Répondre
		{ "sam", "response", HttpStatusCode.BadRequest }, { "jane", "response", HttpStatusCode.NoContent }, { "alex", "response", HttpStatusCode.NotFound },
		{ "pierre", "response", HttpStatusCode.NotFound }, { "mark", "response", HttpStatusCode.NotFound },
		// Sa couleur
		{ "sam", "color", HttpStatusCode.NoContent }, { "jane", "color", HttpStatusCode.NoContent }, { "alex", "color", HttpStatusCode.NotFound },
		{ "pierre", "color", HttpStatusCode.NotFound }, { "mark", "color", HttpStatusCode.NotFound },
	};

	[Theory]
	[MemberData(nameof(MeetingMatrix))]
	public async Task Matrice_d_acces_d_un_meeting_recurrent(string caller, string action, HttpStatusCode expected)
	{
		using var api = new ApiFactory().Start();
		AddParisAdmin(api);
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, MeetingKind.Meeting, [api.Team.Jane.Id]);
		var client = await api.LoginAsync($"{caller}@test.local");

		var res = await SendAsync(client, action, id, api.Team.Jane.Id);

		Assert.Equal(expected, res.StatusCode);
	}

	public static TheoryData<string, string, HttpStatusCode> BlockMatrix => new()
	{
		{ "sam", "get", HttpStatusCode.OK }, { "alex", "get", HttpStatusCode.NotFound }, { "gaby", "get", HttpStatusCode.NotFound },
		{ "sam", "put-occurrence", HttpStatusCode.OK }, { "alex", "put-occurrence", HttpStatusCode.NotFound },
		{ "sam", "delete-series", HttpStatusCode.NoContent }, { "alex", "delete-series", HttpStatusCode.NotFound }, { "gaby", "delete-series", HttpStatusCode.NotFound },
		{ "sam", "color", HttpStatusCode.NoContent }, { "alex", "color", HttpStatusCode.NotFound },
	};

	[Theory]
	[MemberData(nameof(BlockMatrix))]
	public async Task Un_bloc_recurrent_n_appartient_qu_a_son_proprietaire(string caller, string action, HttpStatusCode expected)
	{
		using var api = new ApiFactory().Start();
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, MeetingKind.PersonalBlock, []);
		var client = await api.LoginAsync($"{caller}@test.local");

		var res = await SendAsync(client, action, id, null);

		Assert.Equal(expected, res.StatusCode);
	}

	// ─── Détail ────────────────────────────────────────────────────────────

	[Fact]
	public async Task Le_detail_vu_par_une_participante()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, MeetingKind.Meeting, [team.Jane.Id, team.Mark.Id]);
		var jane = await api.LoginAsync("jane@test.local");

		var detail = (await jane.GetFromJsonAsync<MeetingSeriesDetailResponse>($"/api/meeting-series/{id}"))!;

		Assert.Equal((id, "Revue", team.Sam.Id), (detail.Series.Id, detail.Series.Title, detail.Series.OrganizerId));
		Assert.Equal((Utc(2026, 10, 19, 14), Utc(2026, 10, 19, 15)), (detail.Series.FirstStartAt, detail.Series.FirstEndAt));
		Assert.Equal((RecurrenceFrequency.Weekly, WeekDays.Monday, 10), (detail.Series.Frequency, detail.Series.DaysOfWeek!.Value, detail.Series.Count ?? 0));
		Assert.Empty(detail.Series.Issues);
		Assert.Equal("chaque semaine le lundi à 10 h", detail.RuleText);
		Assert.Equal(("Sam", "Test", ParticipantResponse.Accepte), (detail.Organizer.FirstName, detail.Organizer.LastName, detail.Organizer.Response));
		Assert.Equal(new[] { team.Jane.Id, team.Mark.Id }.Order(), detail.Participants.Select(p => p.EmployeeId).Order());
		Assert.DoesNotContain(detail.Participants, p => p.EmployeeId == team.Sam.Id);
		Assert.Equal((MeetingColors.Default, (ParticipantResponse?)ParticipantResponse.EnAttente, false), (detail.MyColor, detail.MyResponse, detail.CanEdit));
	}

	[Fact]
	public async Task Le_detail_vu_par_l_admin_du_site_qui_ne_participe_pas()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, MeetingKind.Meeting, [team.Jane.Id]);
		var alex = await api.LoginAsync("alex@test.local");

		var detail = (await alex.GetFromJsonAsync<MeetingSeriesDetailResponse>($"/api/meeting-series/{id}"))!;

		Assert.Equal(((string?)null, (ParticipantResponse?)null, true), (detail.MyColor, detail.MyResponse, detail.CanEdit));
	}

	[Fact]
	public async Task La_regle_du_detail_est_dans_le_fuseau_de_celui_qui_regarde()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var paris = AddParisAdmin(api);
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, MeetingKind.Meeting, [team.Jane.Id]);
		api.WithDb(db => db.Employees.Find(team.Jane.Id)!.SiteId = paris); // Jane passe à Paris
		var jane = await api.LoginAsync("jane@test.local");

		var detail = (await jane.GetFromJsonAsync<MeetingSeriesDetailResponse>($"/api/meeting-series/{id}"))!;

		Assert.Equal("chaque semaine le lundi à 16 h", detail.RuleText);
		Assert.Equal(Utc(2026, 10, 19, 14), detail.Series.FirstStartAt); // l'instant ne dépend pas de qui regarde
	}

	/// <summary>
	/// « Après 10 occurrences » : le détail donne la date de la 10e (sert à « cette occurrence et les suivantes »).
	/// Une occurrence annulée compte quand même : la fin ne bouge pas.
	/// </summary>
	[Fact]
	public async Task Le_detail_donne_la_date_de_la_derniere_occurrence_d_une_serie_N_fois()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, MeetingKind.Meeting, [team.Jane.Id]);

		var detail = (await sam.GetFromJsonAsync<MeetingSeriesDetailResponse>($"/api/meeting-series/{id}"))!;
		Assert.Equal(new DateOnly(2026, 12, 21), detail.LastDate); // 10e lundi depuis le 19 octobre

		var cancel = await sam.DeleteAsync($"/api/meeting-series/{id}/occurrence?originalStart=2026-10-26T10:00:00");
		Assert.Equal(HttpStatusCode.NoContent, cancel.StatusCode);

		detail = (await sam.GetFromJsonAsync<MeetingSeriesDetailResponse>($"/api/meeting-series/{id}"))!;
		Assert.Equal(new DateOnly(2026, 12, 21), detail.LastDate);
	}

	/// <summary>
	/// Sans « N fois » (fin à une date ou sans fin), LastDate est null : la date de fin est déjà dans la règle, ou il n'y en a pas.
	/// </summary>
	[Theory]
	[InlineData("2026-12-14")]
	[InlineData(null)]
	public async Task Le_detail_n_a_pas_de_derniere_date_sans_nombre_d_occurrences(string? until)
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var res = await sam.PostAsJsonAsync("/api/meeting-series", new
		{
			kind = MeetingKind.Meeting,
			title = "Revue",
			startAt = "2026-10-19T14:00:00Z",
			endAt = "2026-10-19T15:00:00Z",
			participantIds = new[] { team.Jane.Id },
			frequency = RecurrenceFrequency.Weekly,
			interval = 1,
			daysOfWeek = (int)WeekDays.Monday,
			until,
			confirmConflicts = true, // sans fin, les 12 mois vérifiés croisent des fériés
		});
		Assert.Equal(HttpStatusCode.Created, res.StatusCode);
		var id = (await res.Content.ReadFromJsonAsync<MeetingSeriesResponse>())!.Id;

		var detail = (await sam.GetFromJsonAsync<MeetingSeriesDetailResponse>($"/api/meeting-series/{id}"))!;

		Assert.Null(detail.LastDate);
	}

	// ─── Couleur ───────────────────────────────────────────────────────────

	[Fact]
	public async Task La_couleur_d_un_participant_vaut_pour_toutes_ses_occurrences()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, MeetingKind.Meeting, [team.Jane.Id]);
		var jane = await api.LoginAsync("jane@test.local");

		await jane.PutAsJsonAsync($"/api/meeting-series/{id}/color", new { color = "teal" });
		var calendar = (await jane.GetFromJsonAsync<CalendarResponse>("/api/calendar?from=2026-10-19&to=2026-11-01"))!;
		var samCalendar = (await sam.GetFromJsonAsync<CalendarResponse>("/api/calendar?from=2026-10-19&to=2026-10-25"))!;

		Assert.Equal(2, calendar.Meetings.Count);
		Assert.All(calendar.Meetings, m => Assert.Equal("teal", m.Color));
		Assert.Equal(MeetingColors.Default, Assert.Single(samCalendar.Meetings).Color); // celle de Sam ne change pas
	}

	[Fact]
	public async Task Une_couleur_inconnue_est_refusee()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, MeetingKind.Meeting, [team.Jane.Id]);
		var jane = await api.LoginAsync("jane@test.local");

		var res = await jane.PutAsJsonAsync($"/api/meeting-series/{id}/color", new { color = "fluo" });

		Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
	}

	// ─── Outils ────────────────────────────────────────────────────────────

	private static Task<HttpResponseMessage> SendAsync(HttpClient client, string action, int id, int? participantId) => action switch
	{
		"get" => client.GetAsync($"/api/meeting-series/{id}"),
		"put-occurrence" => client.PutAsJsonAsync($"/api/meeting-series/{id}/occurrence?originalStart=2026-10-26T10:00:00",
			new { title = "Autre", startAt = "2026-10-26T14:00:00Z", endAt = "2026-10-26T15:00:00Z" }),
		"delete-occurrence" => client.DeleteAsync($"/api/meeting-series/{id}/occurrence?originalStart=2026-10-26T10:00:00"),
		"put-series" => client.PutAsJsonAsync($"/api/meeting-series/{id}", Body(participantId is null ? [] : [participantId.Value], title: "Autre")),
		"delete-series" => client.DeleteAsync($"/api/meeting-series/{id}"),
		"response" => client.PutAsJsonAsync($"/api/meeting-series/{id}/response", new { response = ParticipantResponse.Decline }),
		"color" => client.PutAsJsonAsync($"/api/meeting-series/{id}/color", new { color = "teal" }),
		_ => throw new ArgumentOutOfRangeException(nameof(action)),
	};

	private static async Task<int> CreateSeriesAsync(HttpClient client, MeetingKind kind, int[] participantIds)
	{
		var res = await client.PostAsJsonAsync("/api/meeting-series", Body(participantIds, kind));
		Assert.Equal(HttpStatusCode.Created, res.StatusCode);
		return (await res.Content.ReadFromJsonAsync<MeetingSeriesResponse>())!.Id;
	}

	/// <summary>Chaque lundi 10 h → 11 h à Montréal dès le 19 octobre, 10 occurrences.</summary>
	private static object Body(int[] participantIds, MeetingKind kind = MeetingKind.Meeting, string title = "Revue") => new
	{
		kind,
		title,
		startAt = "2026-10-19T14:00:00Z",
		endAt = "2026-10-19T15:00:00Z",
		participantIds,
		frequency = RecurrenceFrequency.Weekly,
		interval = 1,
		daysOfWeek = (int)WeekDays.Monday,
		count = 10,
	};

	/// <summary>Le site Paris avec Pierre, son Admin ; rend l'id du site.</summary>
	private static int AddParisAdmin(ApiFactory api)
	{
		var siteId = 0;
		api.WithDb(db =>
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
			db.SaveChanges();
			siteId = site.Id;
		});
		return siteId;
	}

	private static DateTime Utc(int year, int month, int day, int hour) => new(year, month, day, hour, 0, 0, DateTimeKind.Utc);
}
