using System.Net.Http.Json;
using PortailInterne.Api.Dtos;
using PortailInterne.Api.Models;

namespace PortailInterne.Api.Tests;

/// <summary>
/// Phase 3.5, étape 7a : les occurrences des séries apparaissent dans GET /api/calendar (mélangées aux meetings simples,
/// avec SeriesId et OriginalStartLocal) et dans GET /api/availability (créneaux occupés), exceptions appliquées.
/// « Maintenant » = mercredi 14 octobre 2026, 16 h UTC. Série de test : chaque lundi 10 h → 11 h à Montréal dès le 19 octobre.
/// </summary>
public class SeriesCalendarTests
{
	private const string WeekOf19 = "/api/calendar?from=2026-10-19&to=2026-10-25";

	// ─── Calendrier ────────────────────────────────────────────────────────

	[Fact]
	public async Task Une_occurrence_apparait_dans_le_calendrier_d_un_participant()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var seriesId = await CreateSeriesAsync(sam, [team.Jane.Id]);
		var jane = await api.LoginAsync("jane@test.local");

		var calendar = (await jane.GetFromJsonAsync<CalendarResponse>(WeekOf19))!;

		var occurrence = Assert.Single(calendar.Meetings);
		Assert.Equal((0, (int?)seriesId), (occurrence.Id, occurrence.SeriesId));
		Assert.Equal(new DateTime(2026, 10, 19, 10, 0, 0), occurrence.OriginalStartLocal);
		Assert.Equal((Utc(2026, 10, 19, 14), Utc(2026, 10, 19, 15)), (occurrence.StartAt, occurrence.EndAt));
		Assert.Equal(("Revue", team.Sam.Id), (occurrence.Title, occurrence.OrganizerId));
		Assert.Equal((MeetingColors.Default, (ParticipantResponse?)ParticipantResponse.EnAttente), (occurrence.Color, occurrence.MyResponse));
	}

	[Fact]
	public async Task Les_occurrences_sont_melangees_aux_meetings_simples_dans_l_ordre()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		await CreateSeriesAsync(sam, [team.Jane.Id], color: "teal");
		api.WithDb(db => db.Meetings.AddRange(
			Meeting(team.Mark, [team.Sam], "Mardi", Utc(2026, 10, 20, 14), Utc(2026, 10, 20, 15)),
			Meeting(team.Mark, [team.Sam], "Lundi tôt", Utc(2026, 10, 19, 13), Utc(2026, 10, 19, 14))));

		var calendar = (await sam.GetFromJsonAsync<CalendarResponse>(WeekOf19))!;

		Assert.Equal(["Lundi tôt", "Revue", "Mardi"], calendar.Meetings.Select(m => m.Title));
		Assert.Equal([null, (int?)calendar.Meetings[1].SeriesId, null], calendar.Meetings.Select(m => m.SeriesId));
		Assert.Equal("teal", calendar.Meetings[1].Color); // la couleur de l'organisateur pour la série
	}

	[Fact]
	public async Task Le_calendrier_applique_les_exceptions()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var seriesId = await CreateSeriesAsync(sam, [team.Jane.Id]);
		await sam.DeleteAsync($"/api/meeting-series/{seriesId}/occurrence?originalStart=2026-10-19T10:00:00");
		await sam.PutAsJsonAsync($"/api/meeting-series/{seriesId}/occurrence?originalStart=2026-10-26T10:00:00",
			new { title = "Spéciale", startAt = "2026-10-22T14:00:00Z", endAt = "2026-10-22T15:00:00Z" });

		// Semaine du 19 : le lundi 19 est annulé ; l'occurrence du 26 a été déplacée au jeudi 22.
		var calendar = (await sam.GetFromJsonAsync<CalendarResponse>(WeekOf19))!;

		var moved = Assert.Single(calendar.Meetings);
		Assert.Equal(("Spéciale", Utc(2026, 10, 22, 14)), (moved.Title, moved.StartAt));
		Assert.Equal(new DateTime(2026, 10, 26, 10, 0, 0), moved.OriginalStartLocal);

		var weekOf26 = (await sam.GetFromJsonAsync<CalendarResponse>("/api/calendar?from=2026-10-26&to=2026-11-01"))!;
		Assert.Empty(weekOf26.Meetings);
	}

	[Fact]
	public async Task Une_occurrence_apres_le_changement_d_heure_reste_a_10_h()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		await CreateSeriesAsync(sam, [team.Jane.Id]);

		var calendar = (await sam.GetFromJsonAsync<CalendarResponse>("/api/calendar?from=2026-11-02&to=2026-11-08"))!;

		Assert.Equal(Utc(2026, 11, 2, 15), Assert.Single(calendar.Meetings).StartAt); // 10 h, heure normale (UTC−5)
	}

	[Fact]
	public async Task Apres_la_derniere_occurrence_le_calendrier_est_vide()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		await CreateSeriesAsync(sam, [team.Jane.Id], count: 2); // 19 et 26 octobre

		var calendar = (await sam.GetFromJsonAsync<CalendarResponse>("/api/calendar?from=2026-11-02&to=2026-11-08"))!;

		Assert.Empty(calendar.Meetings);
	}

	[Fact]
	public async Task Une_personne_qui_ne_participe_pas_ne_voit_pas_la_serie()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		await CreateSeriesAsync(sam, [team.Jane.Id]);
		var mark = await api.LoginAsync("mark@test.local");

		var calendar = (await mark.GetFromJsonAsync<CalendarResponse>(WeekOf19))!;

		Assert.Empty(calendar.Meetings);
	}

	// ─── Libre / occupé ────────────────────────────────────────────────────

	[Fact]
	public async Task Une_occurrence_occupe_le_participant_dans_les_disponibilites()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		await CreateSeriesAsync(sam, [team.Jane.Id]);
		var mark = await api.LoginAsync("mark@test.local");

		var availability = (await mark.GetFromJsonAsync<List<EmployeeAvailability>>(AvailabilityUrl(team.Jane.Id)))!;

		var busy = Assert.Single(Assert.Single(availability).Busy);
		Assert.Equal((Utc(2026, 10, 19, 14), Utc(2026, 10, 19, 15), BusyKind.Busy), (busy.StartAt, busy.EndAt, busy.Kind));
	}

	[Fact]
	public async Task Une_serie_declinee_ne_rend_pas_occupe()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var seriesId = await CreateSeriesAsync(sam, [team.Jane.Id]);
		api.WithDb(db => db.MeetingSeriesParticipants.Single(p => p.SeriesId == seriesId && p.EmployeeId == team.Jane.Id).Response = ParticipantResponse.Decline);
		var mark = await api.LoginAsync("mark@test.local");

		var availability = (await mark.GetFromJsonAsync<List<EmployeeAvailability>>(AvailabilityUrl(team.Jane.Id)))!;

		Assert.Empty(Assert.Single(availability).Busy);
	}

	[Fact]
	public async Task Un_bloc_souple_recurrent_est_occupe_souple()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		await sam.PostAsJsonAsync("/api/meeting-series", new
		{
			kind = MeetingKind.PersonalBlock,
			title = "Focus",
			startAt = "2026-10-19T14:00:00Z",
			endAt = "2026-10-19T15:00:00Z",
			isFlexible = true,
			participantIds = Array.Empty<int>(),
			frequency = RecurrenceFrequency.Weekly,
			interval = 1,
			daysOfWeek = (int)WeekDays.Monday,
		});
		var mark = await api.LoginAsync("mark@test.local");

		var availability = (await mark.GetFromJsonAsync<List<EmployeeAvailability>>(AvailabilityUrl(team.Sam.Id)))!;

		Assert.Equal(BusyKind.FlexibleBusy, Assert.Single(Assert.Single(availability).Busy).Kind);
	}

	// ─── Outils ────────────────────────────────────────────────────────────

	private static string AvailabilityUrl(int employeeId) =>
		$"/api/availability?from=2026-10-19&to=2026-10-25&employeeIds={employeeId}";

	/// <summary>Crée une série « chaque lundi 10 h → 11 h » dès le 19 octobre (10 occurrences par défaut) et rend son id.</summary>
	private static async Task<int> CreateSeriesAsync(HttpClient client, int[] participantIds, int count = 10, string? color = null)
	{
		var res = await client.PostAsJsonAsync("/api/meeting-series", new
		{
			kind = MeetingKind.Meeting,
			title = "Revue",
			startAt = "2026-10-19T14:00:00Z",
			endAt = "2026-10-19T15:00:00Z",
			participantIds,
			color,
			frequency = RecurrenceFrequency.Weekly,
			interval = 1,
			daysOfWeek = (int)WeekDays.Monday,
			count,
		});
		Assert.Equal(System.Net.HttpStatusCode.Created, res.StatusCode);
		return (await res.Content.ReadFromJsonAsync<MeetingSeriesResponse>())!.Id;
	}

	private static Meeting Meeting(Employee organizer, Employee[] participants, string title, DateTime start, DateTime end) => new()
	{
		Kind = MeetingKind.Meeting,
		Title = title,
		StartAt = start,
		EndAt = end,
		OrganizerId = organizer.Id,
		Participants =
		[
			new MeetingParticipant { EmployeeId = organizer.Id, Response = ParticipantResponse.Accepte },
			.. participants.Select(p => new MeetingParticipant { EmployeeId = p.Id }),
		],
	};

	private static DateTime Utc(int year, int month, int day, int hour) => new(year, month, day, hour, 0, 0, DateTimeKind.Utc);
}
