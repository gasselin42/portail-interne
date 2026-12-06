using System.Net;
using System.Net.Http.Json;
using PortailInterne.Api.Dtos;
using PortailInterne.Api.Models;

namespace PortailInterne.Api.Tests;

/// <summary>
/// Phase 3.5, étape 9b : POST /api/meetings/find-slots, « Trouver un créneau » (R27).
/// Jusqu'à 3 propositions sur 3 jours différents (fuseau de l'organisateur), dans les 14 jours, par tranches de 15 min, jamais dans le passé,
/// dans l'horaire effectif de chacun (8 h → 17 h en semaine sans horaire défini), sans congé, absence, meeting ni bloc ferme ;
/// bloc souple ignoré seulement pour un meeting d'équipe ; série : ses 4 premières occurrences libres ; sans résultat, qui bloque le plus.
/// « Maintenant » = mercredi 14 octobre 2026, 16 h UTC (midi à Montréal). Horaire type de test : lundi → vendredi, 8 h → 17 h.
/// </summary>
public class FindSlotsTests
{
	private const string Url = "/api/meetings/find-slots";

	// ─── Propositions ──────────────────────────────────────────────────────

	[Fact]
	public async Task Trois_propositions_sur_trois_jours_differents_a_partir_de_maintenant()
	{
		using var api = Start(withSchedules: true);
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");

		var result = await FindAsync(sam, Request([team.Jane.Id]));

		// Mercredi midi (maintenant), jeudi 8 h, vendredi 8 h — heure de Montréal.
		Assert.Equal([Utc(2026, 10, 14, 16), Utc(2026, 10, 15, 12), Utc(2026, 10, 16, 12)], result.Slots.Select(s => s.StartAt));
		Assert.All(result.Slots, s => Assert.Equal(TimeSpan.FromMinutes(60), s.EndAt - s.StartAt));
		Assert.Null(result.Message);
		Assert.Null(result.Blocker);
	}

	[Fact]
	public async Task Un_meeting_d_un_participant_decale_la_proposition_du_jour()
	{
		using var api = Start(withSchedules: true);
		var team = api.Team;
		api.WithDb(db => db.Meetings.Add(Meeting(team.Mark, [team.Jane], Utc(2026, 10, 15, 12), Utc(2026, 10, 15, 14)))); // jeudi 8 h → 10 h
		var sam = await api.LoginAsync("sam@test.local");

		var result = await FindAsync(sam, Request([team.Jane.Id]));

		Assert.Equal(Utc(2026, 10, 15, 14), result.Slots[1].StartAt); // jeudi 10 h
	}

	[Fact]
	public async Task Un_jour_de_conge_est_saute()
	{
		using var api = Start(withSchedules: true);
		var team = api.Team;
		api.WithDb(db => db.LeaveRequests.Add(Leave(team.Jane, new DateTime(2026, 10, 15))));
		var sam = await api.LoginAsync("sam@test.local");

		var result = await FindAsync(sam, Request([team.Jane.Id]));

		Assert.Equal([new DateTime(2026, 10, 14), new DateTime(2026, 10, 16), new DateTime(2026, 10, 19)], result.Slots.Select(s => s.StartAt.Date));
	}

	[Fact]
	public async Task Une_duree_trop_longue_pour_l_apres_midi_passe_au_lendemain()
	{
		using var api = Start(withSchedules: true);
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");

		// 6 h : de midi à 18 h dépasse 17 h ; le mercredi ne convient plus.
		var result = await FindAsync(sam, Request([team.Jane.Id], duration: 360));

		Assert.Equal(Utc(2026, 10, 15, 12), result.Slots[0].StartAt);
	}

	[Fact]
	public async Task Sans_horaire_defini_on_propose_8_h_a_17_h_en_semaine_seulement()
	{
		using var api = Start(withSchedules: false);
		var team = api.Team;
		api.WithDb(db => db.LeaveRequests.AddRange(Leave(team.Jane, new DateTime(2026, 10, 15)), Leave(team.Jane, new DateTime(2026, 10, 16))));
		var sam = await api.LoginAsync("sam@test.local");

		var result = await FindAsync(sam, Request([team.Jane.Id], duration: 300));

		// Mercredi : midi → 17 h tient tout juste. Jeudi et vendredi : congé de Jane. Samedi et dimanche : jamais. Lundi 8 h.
		Assert.Equal([Utc(2026, 10, 14, 16), Utc(2026, 10, 19, 12), Utc(2026, 10, 20, 12)], result.Slots.Select(s => s.StartAt));
	}

	[Fact]
	public async Task Avec_un_collegue_de_paris_les_propositions_tombent_dans_les_heures_des_deux_sites()
	{
		using var api = Start(withSchedules: true);
		var team = api.Team;
		api.WithDb(db =>
		{
			var paris = new Site { Name = "Paris", TimeZoneId = "Europe/Paris", CountryCode = "FR" };
			db.Sites.Add(paris);
			db.SaveChanges();
			db.Employees.Find(team.Jane.Id)!.SiteId = paris.Id; // Jane : 8 h → 17 h à Paris = 2 h → 11 h à Montréal
		});
		var sam = await api.LoginAsync("sam@test.local");

		var result = await FindAsync(sam, Request([team.Jane.Id]));

		// Mercredi : il est déjà midi à Montréal, 18 h à Paris. Puis jeudi, vendredi, lundi à 8 h à Montréal (14 h à Paris).
		Assert.Equal([Utc(2026, 10, 15, 12), Utc(2026, 10, 16, 12), Utc(2026, 10, 19, 12)], result.Slots.Select(s => s.StartAt));
	}

	[Fact]
	public async Task Un_bloc_souple_bloque_un_meeting_ordinaire_mais_pas_un_meeting_d_equipe()
	{
		using var api = Start(withSchedules: true);
		var team = api.Team;
		api.WithDb(db =>
		{
			db.WorkSchedules.Add(WeekdaySchedule(team.Mark));
			db.Meetings.Add(new Meeting
			{
				Kind = MeetingKind.PersonalBlock,
				Title = "Focus",
				StartAt = Utc(2026, 10, 15, 12),
				EndAt = Utc(2026, 10, 15, 21),   // tout le jeudi
				OrganizerId = team.Sam.Id,
				IsFlexible = true,
				Participants = [new MeetingParticipant { EmployeeId = team.Sam.Id }],
			});
		});
		var jane = await api.LoginAsync("jane@test.local");  // aucune équipe : meeting ordinaire
		var mark = await api.LoginAsync("mark@test.local");  // manager de Sam : meeting d'équipe

		var ordinary = await FindAsync(jane, Request([team.Sam.Id]));
		var teamMeeting = await FindAsync(mark, Request([team.Sam.Id]));

		Assert.DoesNotContain(ordinary.Slots, s => s.StartAt.Date == new DateTime(2026, 10, 15));
		Assert.Equal(Utc(2026, 10, 15, 12), teamMeeting.Slots[1].StartAt);
	}

	// ─── Séries ────────────────────────────────────────────────────────────

	[Fact]
	public async Task Pour_une_hebdomadaire_on_ne_propose_que_les_jours_choisis()
	{
		using var api = Start(withSchedules: true);
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");

		var result = await FindAsync(sam, Request([team.Jane.Id], recurrence: new { frequency = RecurrenceFrequency.Weekly, interval = 1, daysOfWeek = (int)WeekDays.Monday }));

		// Seulement deux lundis dans les 14 jours : 19 et 26 octobre, 8 h.
		Assert.Equal([Utc(2026, 10, 19, 12), Utc(2026, 10, 26, 12)], result.Slots.Select(s => s.StartAt));
	}

	[Fact]
	public async Task Une_serie_doit_etre_libre_sur_ses_4_premieres_occurrences()
	{
		using var api = Start(withSchedules: true);
		var team = api.Team;
		// Jane en congé le lundi 9 novembre : 4e occurrence d'un départ le 19 octobre, 3e d'un départ le 26.
		api.WithDb(db => db.LeaveRequests.Add(Leave(team.Jane, new DateTime(2026, 11, 9))));
		var sam = await api.LoginAsync("sam@test.local");

		var result = await FindAsync(sam, Request([team.Jane.Id], recurrence: new { frequency = RecurrenceFrequency.Weekly, interval = 1, daysOfWeek = (int)WeekDays.Monday }));

		Assert.Empty(result.Slots);
		Assert.Equal("Aucun créneau commun sur 14 jours. Sans Jane Test : 2 jours possibles.", result.Message);
		Assert.Equal((team.Jane.Id, 2), (result.Blocker!.EmployeeId, result.Blocker.DaysWithout));
	}

	[Fact]
	public async Task Une_serie_a_tres_grand_intervalle_ne_verifie_qu_un_an()
	{
		using var api = Start(withSchedules: true);
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");

		var result = await FindAsync(sam, Request([team.Jane.Id], recurrence: new { frequency = RecurrenceFrequency.Monthly, interval = 99 }));

		Assert.Equal(3, result.Slots.Count);
	}

	// ─── Sans résultat ─────────────────────────────────────────────────────

	[Fact]
	public async Task Sans_resultat_le_message_nomme_celui_qui_bloque_le_plus()
	{
		using var api = Start(withSchedules: true);
		var team = api.Team;
		api.WithDb(db =>
		{
			db.WorkSchedules.Add(WeekdaySchedule(team.Mark));
			db.LeaveRequests.Add(Leave(team.Jane, new DateTime(2026, 10, 14), new DateTime(2026, 10, 30))); // Jane absente toute la fenêtre
		});
		var sam = await api.LoginAsync("sam@test.local");

		var result = await FindAsync(sam, Request([team.Jane.Id, team.Mark.Id]));

		// Sans Jane : les 11 jours ouvrés du mercredi 14 au mercredi 28 octobre. Sans Mark : rien (Jane reste en congé).
		Assert.Empty(result.Slots);
		Assert.Equal("Aucun créneau commun sur 14 jours. Sans Jane Test : 11 jours possibles.", result.Message);
		Assert.Equal(("Jane", "Test", 11), (result.Blocker!.FirstName, result.Blocker.LastName, result.Blocker.DaysWithout));
	}

	[Fact]
	public async Task Sans_resultat_et_personne_a_retirer_le_message_reste_simple()
	{
		using var api = Start(withSchedules: true);
		var team = api.Team;
		api.WithDb(db => db.LeaveRequests.Add(Leave(team.Sam, new DateTime(2026, 10, 14), new DateTime(2026, 10, 30)))); // l'organisateur absent
		var sam = await api.LoginAsync("sam@test.local");

		var result = await FindAsync(sam, Request([team.Jane.Id]));

		Assert.Empty(result.Slots);
		Assert.Equal("Aucun créneau commun sur 14 jours.", result.Message);
		Assert.Null(result.Blocker);
	}

	[Fact]
	public async Task Un_bloc_cherche_seulement_dans_l_horaire_de_son_proprietaire()
	{
		using var api = Start(withSchedules: true);
		var sam = await api.LoginAsync("sam@test.local");

		var result = await FindAsync(sam, Request([], kind: MeetingKind.PersonalBlock));

		Assert.Equal(Utc(2026, 10, 14, 16), result.Slots[0].StartAt);
	}

	// ─── Refus ─────────────────────────────────────────────────────────────

	public static TheoryData<object, string> Refused => new()
	{
		{ new { participantIds = new[] { 4 }, durationMinutes = 50, kind = MeetingKind.Meeting }, "La durée va par tranche de 15 minutes." },
		{ new { participantIds = Array.Empty<int>(), durationMinutes = 60, kind = MeetingKind.Meeting }, "Ajoute au moins un participant." },
		{ new { participantIds = new[] { 999 }, durationMinutes = 60, kind = MeetingKind.Meeting }, "Un des participants est introuvable ou inactif." },
		{ new { participantIds = new[] { 4 }, durationMinutes = 60, kind = MeetingKind.PersonalBlock }, "Un bloc personnel n'a pas de participants." },
		{ new { participantIds = new[] { 4 }, durationMinutes = 60, kind = MeetingKind.Meeting, recurrence = new { frequency = RecurrenceFrequency.Weekly, interval = 1 } }, "Choisis au moins un jour de la semaine." },
		{ new { participantIds = new[] { 4 }, durationMinutes = 60, kind = MeetingKind.Meeting, recurrence = new { frequency = RecurrenceFrequency.Daily, interval = 0 } }, "L'intervalle doit être entre 1 et 99." },
		{ new { participantIds = new[] { 4 }, durationMinutes = 60, kind = MeetingKind.Meeting, recurrence = new { frequency = RecurrenceFrequency.Daily, interval = 1, daysOfWeek = 1 } }, "Les jours de la semaine ne s'appliquent qu'à une répétition hebdomadaire." },
	};

	[Theory]
	[MemberData(nameof(Refused))]
	public async Task Une_demande_invalide_est_refusee(object body, string message)
	{
		using var api = Start(withSchedules: true);
		var sam = await api.LoginAsync("sam@test.local");

		var res = await sam.PostAsJsonAsync(Url, body);

		Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
		Assert.Equal(message, (await res.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("message").GetString());
	}

	[Fact]
	public async Task Une_duree_hors_bornes_est_refusee()
	{
		using var api = Start(withSchedules: true);
		var sam = await api.LoginAsync("sam@test.local");

		var tooLong = await sam.PostAsJsonAsync(Url, new { participantIds = new[] { api.Team.Jane.Id }, durationMinutes = 495, kind = MeetingKind.Meeting });
		var missing = await sam.PostAsJsonAsync(Url, new { participantIds = new[] { api.Team.Jane.Id }, kind = MeetingKind.Meeting });

		Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
		Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
	}

	// ─── Outils ────────────────────────────────────────────────────────────

	/// <summary>L'équipe de test ; avec horaires : Sam et Jane du lundi au vendredi, 8 h → 17 h.</summary>
	private static ApiFactory Start(bool withSchedules)
	{
		var api = new ApiFactory().Start();
		if (withSchedules)
			api.WithDb(db => db.WorkSchedules.AddRange(WeekdaySchedule(api.Team.Sam), WeekdaySchedule(api.Team.Jane)));
		return api;
	}

	private static async Task<FindSlotsResponse> FindAsync(HttpClient client, object body)
	{
		var res = await client.PostAsJsonAsync(Url, body);
		Assert.Equal(HttpStatusCode.OK, res.StatusCode);
		return (await res.Content.ReadFromJsonAsync<FindSlotsResponse>())!;
	}

	private static object Request(int[] participantIds, int duration = 60, MeetingKind kind = MeetingKind.Meeting, object? recurrence = null) => new
	{
		participantIds,
		durationMinutes = duration,
		kind,
		recurrence,
	};

	private static LeaveRequest Leave(Employee employee, DateTime start, DateTime? end = null) => new()
	{
		EmployeeId = employee.Id,
		StartDate = start,
		EndDate = end ?? start,
		Type = LeaveType.Conge,
		Status = LeaveStatus.Approuve,
	};

	private static Meeting Meeting(Employee organizer, Employee[] participants, DateTime start, DateTime end) => new()
	{
		Kind = MeetingKind.Meeting,
		Title = "Déjà prévu",
		StartAt = start,
		EndAt = end,
		OrganizerId = organizer.Id,
		Participants =
		[
			new MeetingParticipant { EmployeeId = organizer.Id, Response = ParticipantResponse.Accepte },
			.. participants.Select(p => new MeetingParticipant { EmployeeId = p.Id }),
		],
	};

	private static WorkSchedule WeekdaySchedule(Employee employee) => new()
	{
		EmployeeId = employee.Id,
		EffectiveFrom = new DateOnly(2026, 10, 1),
		CreatedById = employee.Id,
		Days =
		[
			.. new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday }
				.Select(d => new WorkScheduleDay { DayOfWeek = d, StartTime = new(8, 0), EndTime = new(17, 0), BreakMinutes = 30 }),
		],
	};

	private static DateTime Utc(int year, int month, int day, int hour) => new(year, month, day, hour, 0, 0, DateTimeKind.Utc);
}
