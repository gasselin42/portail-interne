using System.Net;
using System.Net.Http.Json;
using PortailInterne.Api.Dtos;
using PortailInterne.Api.Models;
using PortailInterne.Api.Services;

namespace PortailInterne.Api.Tests;

/// <summary>
/// Phase 3.5, étape 15 : le lieu d'un meeting, d'une série et d'une occurrence.
/// Texte libre (500 caractères max) ; un texte qui commence par un schéma (« mot: ») n'est accepté que pour http(s).
/// Une occurrence peut changer ou retirer son lieu ; un nouveau lieu sur une série commencée la coupe, comme l'heure.
/// Les participants sont prévenus d'un changement de lieu.
/// « Maintenant » : mercredi 14 octobre 2026, 12 h à Montréal.
/// </summary>
public class MeetingLocationTests
{
	// ─── Validation ────────────────────────────────────────────────────────

	/// <summary>
	/// Les textes acceptés, nettoyés des espaces autour ; les majuscules d'un lien sont gardées.
	/// </summary>
	[Theory]
	[InlineData("  Salle B-204  ", "Salle B-204")]
	[InlineData("Salle : B204", "Salle : B204")]
	[InlineData("1000 rue Sherbrooke O, Montréal", "1000 rue Sherbrooke O, Montréal")]
	[InlineData("https://teams.microsoft.com/l/meetup-join/19%3Aabc?context=x", "https://teams.microsoft.com/l/meetup-join/19%3Aabc?context=x")]
	[InlineData("HTTPS://Zoom.us/j/123AbC", "HTTPS://Zoom.us/j/123AbC")]
	[InlineData("http://intranet.local/salles", "http://intranet.local/salles")]
	public void Un_lieu_valide_est_garde(string input, string expected)
	{
		Assert.Equal((expected, (string?)null), MeetingChecks.ValidateLocation(input));
	}

	/// <summary>
	/// Vide ou seulement des espaces : pas de lieu, sans erreur.
	/// </summary>
	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("   ")]
	public void Un_lieu_vide_devient_null(string? input)
	{
		Assert.Equal(((string?)null, (string?)null), MeetingChecks.ValidateLocation(input));
	}

	/// <summary>
	/// Tout schéma autre que http(s), et un lien http(s) incomplet, sont refusés.
	/// </summary>
	[Theory]
	[InlineData("javascript:alert(1)")]
	[InlineData("JavaScript:alert(1)")]
	[InlineData("data:text/html,<script>alert(1)</script>")]
	[InlineData("file:///etc/passwd")]
	[InlineData("ftp://serveur/fichier")]
	[InlineData("http:/salle")]
	[InlineData("https://")]
	public void Un_lien_qui_n_est_pas_http_est_refuse(string input)
	{
		var (value, error) = MeetingChecks.ValidateLocation(input);

		Assert.Null(value);
		Assert.Equal("Seuls les liens http:// ou https:// sont acceptés.", error);
	}

	// ─── Meeting simple ────────────────────────────────────────────────────

	[Fact]
	public async Task Le_lieu_d_un_meeting_est_enregistre_et_rendu()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");

		var res = await sam.PostAsJsonAsync("/api/meetings", MeetingBody([team.Jane.Id], location: "  Salle B-204 "));
		var created = (await res.Content.ReadFromJsonAsync<MeetingResponse>())!;

		Assert.Equal(HttpStatusCode.Created, res.StatusCode);
		Assert.Equal("Salle B-204", created.Location);
		var detail = (await sam.GetFromJsonAsync<MeetingDetailResponse>($"/api/meetings/{created.Id}"))!;
		Assert.Equal("Salle B-204", detail.Meeting.Location);
	}

	[Fact]
	public async Task Un_lien_javascript_est_refuse_a_la_creation_et_a_la_modification()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");

		var post = await sam.PostAsJsonAsync("/api/meetings", MeetingBody([team.Jane.Id], location: "javascript:alert(1)"));
		Assert.Equal(HttpStatusCode.BadRequest, post.StatusCode);
		Assert.Equal("Seuls les liens http:// ou https:// sont acceptés.", await Message(post));

		var id = await CreateMeetingAsync(sam, [team.Jane.Id], "Salle B");
		var put = await sam.PutAsJsonAsync($"/api/meetings/{id}", MeetingBody([team.Jane.Id], location: "javascript:alert(1)"));
		Assert.Equal(HttpStatusCode.BadRequest, put.StatusCode);
		api.WithDb(db => Assert.Equal("Salle B", db.Meetings.Single().Location));
	}

	[Fact]
	public async Task Un_lieu_de_plus_de_500_caracteres_est_refuse()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");

		var res = await sam.PostAsJsonAsync("/api/meetings", MeetingBody([team.Jane.Id], location: "https://teams.microsoft.com/" + new string('a', 474)));

		Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
		Assert.Contains("Le lieu doit avoir 500 caractères au maximum.", await res.Content.ReadAsStringAsync());
	}

	[Fact]
	public async Task Changer_le_lieu_d_un_meeting_previent_les_participants()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateMeetingAsync(sam, [team.Jane.Id], "Salle B");
		ClearNotifications(api);

		await sam.PutAsJsonAsync($"/api/meetings/{id}", MeetingBody([team.Jane.Id], location: "Salle C-110"));

		api.WithDb(db => Assert.Equal("Sam Test a changé le lieu de « Revue » : Salle C-110.", Assert.Single(db.Notifications).Message));
	}

	[Fact]
	public async Task Renommer_et_retirer_le_lieu_tient_en_une_phrase()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateMeetingAsync(sam, [team.Jane.Id], "Salle B");
		ClearNotifications(api);

		await sam.PutAsJsonAsync($"/api/meetings/{id}", MeetingBody([team.Jane.Id], title: "Bilan", location: null));

		api.WithDb(db => Assert.Equal("Sam Test a renommé « Revue » en « Bilan » et retiré son lieu.", Assert.Single(db.Notifications).Message));
	}

	[Fact]
	public async Task Garder_le_meme_lieu_ne_previent_personne()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateMeetingAsync(sam, [team.Jane.Id], "Salle B");
		ClearNotifications(api);

		await sam.PutAsJsonAsync($"/api/meetings/{id}", MeetingBody([team.Jane.Id], description: "Ordre du jour", location: " Salle B "));

		api.WithDb(db => Assert.Empty(db.Notifications));
	}

	// ─── Série et occurrences ──────────────────────────────────────────────

	[Fact]
	public async Task Les_occurrences_prennent_le_lieu_de_la_serie()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id], "Salle B");

		var detail = (await sam.GetFromJsonAsync<MeetingSeriesDetailResponse>($"/api/meeting-series/{id}"))!;
		var week = (await sam.GetFromJsonAsync<CalendarResponse>("/api/calendar?from=2026-10-19&to=2026-10-25"))!;

		Assert.Equal("Salle B", detail.Series.Location);
		Assert.Equal("Salle B", Assert.Single(week.Meetings).Location);
	}

	[Fact]
	public async Task Une_occurrence_peut_changer_de_lieu_sans_toucher_les_autres()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id], "Salle B");
		ClearNotifications(api);

		var res = await sam.PutAsJsonAsync(OccurrenceUrl(id, "2026-10-26T10:00:00"), OccurrenceBody("https://teams.microsoft.com/l/abc"));
		var updated = (await res.Content.ReadFromJsonAsync<SeriesOccurrenceResponse>())!;

		Assert.Equal(HttpStatusCode.OK, res.StatusCode);
		Assert.Equal("https://teams.microsoft.com/l/abc", updated.Location);
		Assert.Equal("https://teams.microsoft.com/l/abc", Assert.Single(await WeekAsync(sam, "2026-10-26")).Location);
		Assert.Equal("Salle B", Assert.Single(await WeekAsync(sam, "2026-11-02")).Location);
		api.WithDb(db => Assert.Equal("Sam Test a changé le lieu de « Revue » du lundi 26 octobre à 10 h : https://teams.microsoft.com/l/abc.",
			Assert.Single(db.Notifications).Message));
	}

	/// <summary>
	/// null dans l'exception = comme la série ; "" = retiré exprès. L'occurrence rendue n'a jamais "", seulement null.
	/// </summary>
	[Fact]
	public async Task Une_occurrence_peut_retirer_son_lieu_meme_si_la_serie_en_a_un()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id], "Salle B");

		var res = await sam.PutAsJsonAsync(OccurrenceUrl(id, "2026-10-26T10:00:00"), OccurrenceBody(location: "  "));
		var updated = (await res.Content.ReadFromJsonAsync<SeriesOccurrenceResponse>())!;

		Assert.Null(updated.Location);
		Assert.Null(Assert.Single(await WeekAsync(sam, "2026-10-26")).Location);
		Assert.Equal("Salle B", Assert.Single(await WeekAsync(sam, "2026-11-02")).Location);
		api.WithDb(db => Assert.Equal("", db.MeetingOccurrenceExceptions.Single().Location));
	}

	/// <summary>
	/// Une description vidée sur une seule occurrence ne revient pas non plus à celle de la série.
	/// </summary>
	[Fact]
	public async Task Une_occurrence_peut_retirer_sa_description_meme_si_la_serie_en_a_une()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id], "Salle B", description: "Ordre du jour");

		await sam.PutAsJsonAsync(OccurrenceUrl(id, "2026-10-26T10:00:00"), OccurrenceBody(location: "Salle B", description: null));

		Assert.Null(Assert.Single(await WeekAsync(sam, "2026-10-26")).Description);
		Assert.Equal("Ordre du jour", Assert.Single(await WeekAsync(sam, "2026-11-02")).Description);
	}

	/// <summary>
	/// Remettre le lieu de la série sur une occurrence : l'exception, devenue inutile, disparaît.
	/// </summary>
	[Fact]
	public async Task Remettre_le_lieu_de_la_serie_supprime_l_exception()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id], "Salle B");

		await sam.PutAsJsonAsync(OccurrenceUrl(id, "2026-10-26T10:00:00"), OccurrenceBody("Salle C"));
		await sam.PutAsJsonAsync(OccurrenceUrl(id, "2026-10-26T10:00:00"), OccurrenceBody("Salle B"));

		api.WithDb(db => Assert.Empty(db.MeetingOccurrenceExceptions));
	}

	[Fact]
	public async Task Un_lien_javascript_est_refuse_sur_une_serie_et_une_occurrence()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");

		var post = await sam.PostAsJsonAsync("/api/meeting-series", SeriesBody([team.Jane.Id], "javascript:alert(1)"));
		Assert.Equal(HttpStatusCode.BadRequest, post.StatusCode);

		var id = await CreateSeriesAsync(sam, [team.Jane.Id], "Salle B");
		var putSeries = await sam.PutAsJsonAsync($"/api/meeting-series/{id}", SeriesBody([team.Jane.Id], "data:text/html,x"));
		var putOccurrence = await sam.PutAsJsonAsync(OccurrenceUrl(id, "2026-10-26T10:00:00"), OccurrenceBody("javascript:alert(1)"));

		Assert.Equal((HttpStatusCode.BadRequest, HttpStatusCode.BadRequest), (putSeries.StatusCode, putOccurrence.StatusCode));
		Assert.Equal("Seuls les liens http:// ou https:// sont acceptés.", await Message(putOccurrence));
		api.WithDb(db =>
		{
			Assert.Equal("Salle B", db.MeetingSeries.Single().Location);
			Assert.Empty(db.MeetingOccurrenceExceptions);
		});
	}

	[Fact]
	public async Task Changer_le_lieu_d_une_serie_pas_commencee_la_modifie_sur_place_et_previent()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id], "Salle B");
		ClearNotifications(api);

		var res = await sam.PutAsJsonAsync($"/api/meeting-series/{id}", SeriesBody([team.Jane.Id], "Salle C-110"));

		Assert.Equal(HttpStatusCode.OK, res.StatusCode);
		api.WithDb(db =>
		{
			Assert.Equal("Salle C-110", db.MeetingSeries.Single().Location);
			Assert.Equal("Sam Test a changé le lieu de « Revue » : Salle C-110.", Assert.Single(db.Notifications).Message);
		});
	}

	/// <summary>
	/// Décision « coupée » : un nouveau lieu sur une série commencée la coupe à la prochaine occurrence ; le passé garde l'ancien lieu.
	/// </summary>
	[Fact]
	public async Task Changer_le_lieu_d_une_serie_commencee_la_coupe_a_la_prochaine_occurrence()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var id = SeedStartedSeries(api, "Salle B");
		var sam = await api.LoginAsync("sam@test.local");

		var res = await sam.PutAsJsonAsync($"/api/meeting-series/{id}",
			SeriesBody([team.Jane.Id], "Salle C-110", start: "2026-10-12T14:00:00Z", end: "2026-10-12T15:00:00Z"));
		var created = (await res.Content.ReadFromJsonAsync<MeetingSeriesResponse>())!;

		Assert.Equal(HttpStatusCode.Created, res.StatusCode);
		Assert.Equal("Salle C-110", created.Location);
		api.WithDb(db =>
		{
			var old = db.MeetingSeries.Single(s => s.Id == id);
			Assert.Equal(("Salle B", new DateOnly(2026, 10, 18)), (old.Location, old.Until!.Value));
			Assert.Equal(new DateTime(2026, 10, 19, 10, 0, 0), db.MeetingSeries.Single(s => s.Id == created.Id).FirstStartLocal);
		});
	}

	/// <summary>
	/// Une occurrence déplacée garde son lieu propre à la coupe, sauf s'il est devenu celui de la nouvelle série.
	/// </summary>
	[Fact]
	public async Task A_la_coupe_une_exception_ne_garde_son_lieu_que_s_il_differe_de_la_suite()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id], "Salle B");
		await sam.PutAsJsonAsync(OccurrenceUrl(id, "2026-11-09T10:00:00"), OccurrenceBody("Salle C", start: "2026-11-09T14:00:00Z", end: "2026-11-09T15:00:00Z"));
		await sam.PutAsJsonAsync(OccurrenceUrl(id, "2026-11-16T10:00:00"), OccurrenceBody("Salle D", start: "2026-11-16T14:00:00Z", end: "2026-11-16T15:00:00Z"));

		// La suite dès le 9 novembre a pour lieu « Salle C » : l'exception du 9 n'a plus de raison de garder le sien.
		var res = await sam.PutAsJsonAsync($"/api/meeting-series/{id}?from=2026-11-09T10:00:00",
			SeriesBody([team.Jane.Id], "Salle C", start: "2026-11-09T15:00:00Z", end: "2026-11-09T16:00:00Z", count: 5));

		Assert.Equal(HttpStatusCode.Created, res.StatusCode);
		api.WithDb(db =>
		{
			var exceptions = db.MeetingOccurrenceExceptions.OrderBy(e => e.OriginalStartLocal).ToList();
			Assert.Equal([null, "Salle D"], exceptions.Select(e => e.Location));
		});
	}

	// ─── Outils ────────────────────────────────────────────────────────────

	private static void ClearNotifications(ApiFactory api) => api.WithDb(db => db.Notifications.RemoveRange(db.Notifications));

	private static async Task<string?> Message(HttpResponseMessage res) =>
		(await res.Content.ReadFromJsonAsync<Dictionary<string, string>>())?["message"];

	private static string OccurrenceUrl(int seriesId, string originalStart) =>
		$"/api/meeting-series/{seriesId}/occurrence?originalStart={originalStart}";

	private static async Task<List<MeetingResponse>> WeekAsync(HttpClient client, string monday)
	{
		var sunday = DateOnly.Parse(monday).AddDays(6).ToString("yyyy-MM-dd");
		return (await client.GetFromJsonAsync<CalendarResponse>($"/api/calendar?from={monday}&to={sunday}"))!.Meetings;
	}

	private static async Task<int> CreateMeetingAsync(HttpClient client, int[] participantIds, string? location)
	{
		var res = await client.PostAsJsonAsync("/api/meetings", MeetingBody(participantIds, location: location));
		Assert.Equal(HttpStatusCode.Created, res.StatusCode);
		return (await res.Content.ReadFromJsonAsync<MeetingResponse>())!.Id;
	}

	private static async Task<int> CreateSeriesAsync(HttpClient client, int[] participantIds, string? location, string? description = null)
	{
		var res = await client.PostAsJsonAsync("/api/meeting-series", SeriesBody(participantIds, location, description: description));
		Assert.Equal(HttpStatusCode.Created, res.StatusCode);
		return (await res.Content.ReadFromJsonAsync<MeetingSeriesResponse>())!.Id;
	}

	/// <summary>Un meeting (POST ou PUT) : lundi 19 octobre 10 h → 11 h à Montréal.</summary>
	private static object MeetingBody(int[] participantIds, string title = "Revue", string? description = null, string? location = null) => new
	{
		kind = MeetingKind.Meeting,
		title,
		description,
		location,
		startAt = "2026-10-19T14:00:00Z",
		endAt = "2026-10-19T15:00:00Z",
		participantIds,
	};

	/// <summary>Une série (POST ou PUT) : chaque lundi 10 h → 11 h à Montréal dès le 19 octobre, 10 occurrences.</summary>
	private static object SeriesBody(
		int[] participantIds,
		string? location,
		string? description = null,
		string start = "2026-10-19T14:00:00Z",
		string end = "2026-10-19T15:00:00Z",
		int count = 10) => new
	{
		kind = MeetingKind.Meeting,
		title = "Revue",
		description,
		location,
		startAt = start,
		endAt = end,
		participantIds,
		frequency = RecurrenceFrequency.Weekly,
		interval = 1,
		daysOfWeek = (int)WeekDays.Monday,
		count,
	};

	/// <summary>Une seule occurrence (PUT) : par défaut, celle du lundi 26 octobre à sa place d'origine.</summary>
	private static object OccurrenceBody(
		string? location,
		string? description = null,
		string start = "2026-10-26T14:00:00Z",
		string end = "2026-10-26T15:00:00Z") => new
	{
		title = "Revue",
		description,
		location,
		startAt = start,
		endAt = end,
	};

	/// <summary>Série commencée le lundi 12 octobre (avant « maintenant ») : insérée directement.</summary>
	private static int SeedStartedSeries(ApiFactory api, string location)
	{
		var team = api.Team;
		var id = 0;
		api.WithDb(db =>
		{
			var series = new MeetingSeries
			{
				Kind = MeetingKind.Meeting,
				Title = "Revue",
				Location = location,
				OrganizerId = team.Sam.Id,
				TimeZoneId = "America/Toronto",
				FirstStartLocal = new DateTime(2026, 10, 12, 10, 0, 0),
				DurationMinutes = 60,
				Frequency = RecurrenceFrequency.Weekly,
				Interval = 1,
				DaysOfWeek = WeekDays.Monday,
				Count = 10,
				Participants =
				[
					new MeetingSeriesParticipant { EmployeeId = team.Sam.Id, Response = ParticipantResponse.Accepte },
					new MeetingSeriesParticipant { EmployeeId = team.Jane.Id },
				],
			};
			db.MeetingSeries.Add(series);
			db.SaveChanges();
			id = series.Id;
		});
		return id;
	}
}
