using System.Net;
using System.Net.Http.Json;
using PortailInterne.Api.Dtos;
using PortailInterne.Api.Models;

namespace PortailInterne.Api.Tests;

/// <summary>
/// Phase 3.5, étape 7b : la détection des conflits (MeetingChecks.LoadOverlapsAsync) voit aussi les occurrences des séries,
/// pour un meeting simple comme pour une série ; la série ou l'occurrence en cours de modification est exclue.
/// « Maintenant » = mercredi 14 octobre 2026, 16 h UTC. Série de test : chaque lundi 10 h → 11 h à Montréal (14 h → 15 h UTC
/// jusqu'au 26 octobre), organisée par Sam avec Jane.
/// </summary>
public class SeriesConflictTests
{
	[Fact]
	public async Task Un_meeting_simple_sur_une_occurrence_est_un_conflit()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		await CreateSeriesAsync(sam, [team.Jane.Id]);
		var alex = await api.LoginAsync("alex@test.local");

		var res = await alex.PostAsJsonAsync("/api/meetings", Meeting([team.Jane.Id], "2026-10-26T14:00:00Z", "2026-10-26T15:00:00Z"));
		var conflict = (await res.Content.ReadFromJsonAsync<MeetingConflictResponse>())!;

		Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
		Assert.Equal(team.Jane.Id, Assert.Single(conflict.Conflicts).EmployeeId);
	}

	[Fact]
	public async Task Une_serie_sur_une_autre_serie_liste_chaque_occurrence_en_conflit()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		await CreateSeriesAsync(sam, [team.Jane.Id]);
		var alex = await api.LoginAsync("alex@test.local");

		var res = await alex.PostAsJsonAsync("/api/meeting-series", Series([team.Jane.Id], count: 3));
		var conflict = (await res.Content.ReadFromJsonAsync<SeriesConflictResponse>())!;

		Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
		Assert.Equal([Utc(2026, 10, 19, 14), Utc(2026, 10, 26, 14), Utc(2026, 11, 2, 15)], conflict.Occurrences.Select(o => o.StartAt));
		Assert.All(conflict.Occurrences, o => Assert.Equal(team.Jane.Id, Assert.Single(o.Conflicts).EmployeeId));
	}

	[Fact]
	public async Task Une_serie_declinee_ne_cree_pas_de_conflit()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var seriesId = await CreateSeriesAsync(sam, [team.Jane.Id]);
		api.WithDb(db => db.MeetingSeriesParticipants.Single(p => p.SeriesId == seriesId && p.EmployeeId == team.Jane.Id).Response = ParticipantResponse.Decline);
		var alex = await api.LoginAsync("alex@test.local");

		var res = await alex.PostAsJsonAsync("/api/meetings", Meeting([team.Jane.Id], "2026-10-26T14:00:00Z", "2026-10-26T15:00:00Z"));

		Assert.Equal(HttpStatusCode.Created, res.StatusCode);
	}

	[Fact]
	public async Task Un_bloc_souple_recurrent_cede_a_un_meeting_d_equipe_mais_pas_a_un_meeting_ordinaire()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var block = await sam.PostAsJsonAsync("/api/meeting-series", Series([], kind: MeetingKind.PersonalBlock, isFlexible: true));
		Assert.Equal(HttpStatusCode.Created, block.StatusCode);
		var mark = await api.LoginAsync("mark@test.local");   // manager de Sam : meeting d'équipe
		var jane = await api.LoginAsync("jane@test.local");   // aucune équipe : meeting ordinaire

		var teamMeeting = await mark.PostAsJsonAsync("/api/meetings", Meeting([team.Sam.Id], "2026-10-26T14:00:00Z", "2026-10-26T15:00:00Z"));
		var ordinary = await jane.PostAsJsonAsync("/api/meetings", Meeting([team.Sam.Id], "2026-11-02T15:00:00Z", "2026-11-02T16:00:00Z"));

		Assert.Equal(HttpStatusCode.Created, teamMeeting.StatusCode);
		Assert.Equal(HttpStatusCode.Conflict, ordinary.StatusCode);
	}

	[Fact]
	public async Task Un_meeting_d_equipe_sur_une_occurrence_ordinaire_se_cree_apres_confirmation()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var jane = await api.LoginAsync("jane@test.local");
		await CreateSeriesAsync(jane, [team.Sam.Id]); // série ordinaire de Jane avec Sam
		var mark = await api.LoginAsync("mark@test.local");

		var refused = await mark.PostAsJsonAsync("/api/meetings", Meeting([team.Sam.Id], "2026-10-26T14:00:00Z", "2026-10-26T15:00:00Z"));
		var confirmed = await mark.PostAsJsonAsync("/api/meetings", Meeting([team.Sam.Id], "2026-10-26T14:00:00Z", "2026-10-26T15:00:00Z", confirmConflicts: true));

		Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
		Assert.Equal(HttpStatusCode.Created, confirmed.StatusCode);
	}

	// ─── Exclusions ────────────────────────────────────────────────────────

	[Fact]
	public async Task Une_occurrence_decalee_d_une_demi_heure_n_est_pas_en_conflit_avec_sa_place_d_origine()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var seriesId = await CreateSeriesAsync(sam, [team.Jane.Id]);

		var res = await sam.PutAsJsonAsync($"/api/meeting-series/{seriesId}/occurrence?originalStart=2026-10-26T10:00:00",
			new { title = "Revue", startAt = "2026-10-26T14:30:00Z", endAt = "2026-10-26T15:30:00Z" });

		Assert.Equal(HttpStatusCode.OK, res.StatusCode);
	}

	[Fact]
	public async Task Une_occurrence_deplacee_sur_une_autre_occurrence_de_la_serie_est_un_conflit()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var seriesId = await CreateSeriesAsync(sam, [team.Jane.Id]);

		// Le lundi 26 déplacé au lundi 2 novembre 10 h, où se trouve déjà l'occurrence du 2.
		var res = await sam.PutAsJsonAsync($"/api/meeting-series/{seriesId}/occurrence?originalStart=2026-10-26T10:00:00",
			new { title = "Revue", startAt = "2026-11-02T15:00:00Z", endAt = "2026-11-02T16:00:00Z" });

		Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
	}

	[Fact]
	public async Task Une_occurrence_deplacee_sur_une_autre_serie_au_meme_moment_local_est_un_conflit()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var seriesId = await CreateSeriesAsync(sam, [team.Jane.Id]);
		// Une autre série de Jane, le mardi à 10 h.
		var jane = await api.LoginAsync("jane@test.local");
		var other = await jane.PostAsJsonAsync("/api/meeting-series",
			Series([team.Mark.Id], start: "2026-10-20T14:00:00Z", end: "2026-10-20T15:00:00Z", days: WeekDays.Tuesday, count: 3));
		Assert.Equal(HttpStatusCode.Created, other.StatusCode);

		var res = await sam.PutAsJsonAsync($"/api/meeting-series/{seriesId}/occurrence?originalStart=2026-10-26T10:00:00",
			new { title = "Revue", startAt = "2026-10-27T14:00:00Z", endAt = "2026-10-27T15:00:00Z" });

		Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
	}

	[Fact]
	public async Task Allonger_une_serie_pas_encore_commencee_ne_la_met_pas_en_conflit_avec_elle_meme()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var seriesId = await CreateSeriesAsync(sam, [team.Jane.Id]);

		var res = await sam.PutAsJsonAsync($"/api/meeting-series/{seriesId}", Series([team.Jane.Id], end: "2026-10-19T15:30:00Z"));

		Assert.Equal(HttpStatusCode.OK, res.StatusCode);
	}

	[Fact]
	public async Task Couper_une_serie_ne_la_met_pas_en_conflit_avec_ses_anciennes_occurrences()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var seriesId = await CreateSeriesAsync(sam, [team.Jane.Id]);

		// À partir du 2 novembre : 10 h 30 au lieu de 10 h (chevaucherait les anciennes occurrences).
		var res = await sam.PutAsJsonAsync($"/api/meeting-series/{seriesId}?from=2026-11-02T10:00:00",
			Series([team.Jane.Id], start: "2026-11-02T15:30:00Z", end: "2026-11-02T16:30:00Z"));

		Assert.Equal(HttpStatusCode.Created, res.StatusCode);
	}

	// ─── Outils ────────────────────────────────────────────────────────────

	/// <summary>Crée une série « chaque lundi 10 h → 11 h » dès le 19 octobre (10 occurrences : aucun lundi férié) et rend son id.</summary>
	private static async Task<int> CreateSeriesAsync(HttpClient client, int[] participantIds)
	{
		var res = await client.PostAsJsonAsync("/api/meeting-series", Series(participantIds));
		Assert.Equal(HttpStatusCode.Created, res.StatusCode);
		return (await res.Content.ReadFromJsonAsync<MeetingSeriesResponse>())!.Id;
	}

	/// <summary>Le corps d'une série (POST ou PUT) : hebdomadaire, par défaut le lundi 10 h → 11 h dès le 19 octobre, 10 occurrences.</summary>
	private static object Series(
		int[] participantIds,
		MeetingKind kind = MeetingKind.Meeting,
		string start = "2026-10-19T14:00:00Z",
		string end = "2026-10-19T15:00:00Z",
		WeekDays days = WeekDays.Monday,
		int? count = 10,
		bool isFlexible = false) => new
	{
		kind,
		title = "Revue",
		startAt = start,
		endAt = end,
		isFlexible,
		participantIds,
		frequency = RecurrenceFrequency.Weekly,
		interval = 1,
		daysOfWeek = (int)days,
		count,
	};

	private static object Meeting(int[] participantIds, string start, string end, bool confirmConflicts = false) => new
	{
		kind = MeetingKind.Meeting,
		title = "Point",
		startAt = start,
		endAt = end,
		participantIds,
		confirmConflicts,
	};

	private static DateTime Utc(int year, int month, int day, int hour) => new(year, month, day, hour, 0, 0, DateTimeKind.Utc);
}
