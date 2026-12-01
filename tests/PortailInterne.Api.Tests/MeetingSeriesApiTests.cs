using System.Net;
using System.Net.Http.Json;
using PortailInterne.Api.Dtos;
using PortailInterne.Api.Models;
using PortailInterne.Api.Services;

namespace PortailInterne.Api.Tests;

/// <summary>
/// Phase 3.5, étape 3 : POST /api/meeting-series crée une série (meeting ou bloc récurrent).
/// Chaque occurrence des 12 premiers mois est vérifiée (R6–R8, horaire effectif) : 409 avec la liste des occurrences
/// à problème, puis création si ConfirmConflicts ; un congé approuvé est signalé, il ne bloque pas (décision 2026-11-30).
/// Validation de la règle : RecurrenceRules.Validate.
/// Étape 4 : PUT et DELETE /api/meeting-series/{id}/occurrence?originalStart=… modifient ou annulent une seule occurrence (exception).
/// « Maintenant » = mercredi 14 octobre 2026, 16 h UTC (midi à Montréal, UTC−4 ; heure normale, UTC−5, dès le 1er novembre).
/// </summary>
public class MeetingSeriesApiTests
{
	// ─── Création ──────────────────────────────────────────────────────────

	[Fact]
	public async Task Une_serie_est_enregistree_avec_sa_regle_et_ses_participants()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");

		var res = await sam.PostAsJsonAsync("/api/meeting-series", Weekly([team.Jane.Id], count: 10, color: "teal"));
		var created = (await res.Content.ReadFromJsonAsync<MeetingSeriesResponse>())!;

		Assert.Equal(HttpStatusCode.Created, res.StatusCode);
		Assert.True(created.Id > 0);
		Assert.Equal("Revue", created.Title);
		Assert.Equal(RecurrenceFrequency.Weekly, created.Frequency);
		Assert.Equal(WeekDays.Monday, created.DaysOfWeek);
		Assert.Equal(10, created.Count);
		Assert.Equal(Utc(2026, 10, 19, 14), created.FirstStartAt);
		Assert.Equal(Utc(2026, 10, 19, 15), created.FirstEndAt);
		Assert.Empty(created.Issues);

		api.WithDb(db =>
		{
			var series = db.MeetingSeries.Single(s => s.Id == created.Id);
			Assert.Equal(team.Sam.Id, series.OrganizerId);
			Assert.Equal("America/Toronto", series.TimeZoneId);
			Assert.Equal(new DateTime(2026, 10, 19, 10, 0, 0), series.FirstStartLocal); // heure locale
			Assert.Equal(60, series.DurationMinutes);
			Assert.False(series.IsTeamMeeting);
			Assert.False(db.MeetingOccurrenceExceptions.Any());
			Assert.False(db.Meetings.Any()); // aucune copie des occurrences

			var participants = db.MeetingSeriesParticipants.Where(p => p.SeriesId == created.Id).OrderBy(p => p.EmployeeId).ToList();
			Assert.Equal([team.Sam.Id, team.Jane.Id], participants.Select(p => p.EmployeeId));
			var organizer = participants.Single(p => p.EmployeeId == team.Sam.Id);
			Assert.Equal((ParticipantResponse.Accepte, "teal"), (organizer.Response, organizer.Color));
			Assert.Equal(ParticipantResponse.EnAttente, participants.Single(p => p.EmployeeId == team.Jane.Id).Response);
		});
	}

	[Fact]
	public async Task Un_bloc_recurrent_n_a_que_son_proprietaire()
	{
		using var api = new ApiFactory().Start();
		var sam = await api.LoginAsync("sam@test.local");

		var res = await sam.PostAsJsonAsync("/api/meeting-series", Weekly([], kind: MeetingKind.PersonalBlock, days: WeekDays.Monday | WeekDays.Wednesday));
		var created = (await res.Content.ReadFromJsonAsync<MeetingSeriesResponse>())!;

		Assert.Equal(HttpStatusCode.Created, res.StatusCode);
		Assert.Equal(MeetingKind.PersonalBlock, created.Kind);
		api.WithDb(db => Assert.Equal(api.Team.Sam.Id, db.MeetingSeriesParticipants.Single(p => p.SeriesId == created.Id).EmployeeId));
	}

	[Fact]
	public async Task Une_serie_organisee_par_un_manager_est_un_meeting_d_equipe()
	{
		using var api = new ApiFactory().Start();
		var mark = await api.LoginAsync("mark@test.local");

		var res = await mark.PostAsJsonAsync("/api/meeting-series", Weekly([api.Team.Sam.Id], count: 4));
		var created = (await res.Content.ReadFromJsonAsync<MeetingSeriesResponse>())!;

		api.WithDb(db => Assert.True(db.MeetingSeries.Single(s => s.Id == created.Id).IsTeamMeeting));
	}

	// ─── Occurrences à problème ────────────────────────────────────────────

	[Fact]
	public async Task Un_conge_approuve_d_un_participant_est_signale_puis_la_confirmation_cree_la_serie()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		api.WithDb(db => db.LeaveRequests.Add(Leave(team.Jane, new DateTime(2026, 10, 26))));
		var sam = await api.LoginAsync("sam@test.local");

		var refused = await sam.PostAsJsonAsync("/api/meeting-series", Weekly([team.Jane.Id], count: 10));
		var conflict = (await refused.Content.ReadFromJsonAsync<SeriesConflictResponse>())!;

		Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
		Assert.Equal("1 occurrence pose problème.", conflict.Message);
		var issue = Assert.Single(conflict.Occurrences);
		Assert.Equal(Utc(2026, 10, 26, 14), issue.StartAt);
		Assert.Equal(["Jane Test"], issue.OnLeave);
		Assert.Empty(issue.Conflicts);
		api.WithDb(db => Assert.False(db.MeetingSeries.Any()));

		var confirmed = await sam.PostAsJsonAsync("/api/meeting-series", Weekly([team.Jane.Id], count: 10, confirmConflicts: true));
		var created = (await confirmed.Content.ReadFromJsonAsync<MeetingSeriesResponse>())!;

		Assert.Equal(HttpStatusCode.Created, confirmed.StatusCode);
		Assert.Equal(Utc(2026, 10, 26, 14), Assert.Single(created.Issues).StartAt);
		api.WithDb(db => Assert.Single(db.MeetingSeries));
	}

	[Fact]
	public async Task Le_conge_de_l_organisateur_est_signale_aussi()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		api.WithDb(db => db.LeaveRequests.Add(Leave(team.Sam, new DateTime(2026, 11, 2))));
		var sam = await api.LoginAsync("sam@test.local");

		var res = await sam.PostAsJsonAsync("/api/meeting-series", Weekly([team.Jane.Id], count: 10));
		var conflict = (await res.Content.ReadFromJsonAsync<SeriesConflictResponse>())!;

		Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
		Assert.Equal(["Sam Test"], Assert.Single(conflict.Occurrences).OnLeave);
	}

	[Fact]
	public async Task Un_conflit_apres_le_changement_d_heure_est_trouve_a_la_bonne_heure_utc()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		// Lundi 2 novembre, 10 h à Montréal = 15 h UTC (heure normale) : Jane a déjà un meeting.
		api.WithDb(db => db.Meetings.Add(Meeting(team.Mark, [team.Jane], Utc(2026, 11, 2, 15), Utc(2026, 11, 2, 16))));
		var sam = await api.LoginAsync("sam@test.local");

		var res = await sam.PostAsJsonAsync("/api/meeting-series", Weekly([team.Jane.Id], count: 10));
		var conflict = (await res.Content.ReadFromJsonAsync<SeriesConflictResponse>())!;

		Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
		var issue = Assert.Single(conflict.Occurrences);
		Assert.Equal(Utc(2026, 11, 2, 15), issue.StartAt);
		Assert.Equal(team.Jane.Id, Assert.Single(issue.Conflicts).EmployeeId);
		Assert.Empty(issue.OnLeave);
	}

	[Fact]
	public async Task Un_meeting_qui_touche_une_occurrence_sans_la_chevaucher_n_est_pas_un_conflit()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		// Lundi 19 octobre, 11 h → midi à Montréal : juste après la 1re occurrence (10 h → 11 h).
		api.WithDb(db => db.Meetings.Add(Meeting(team.Mark, [team.Jane], Utc(2026, 10, 19, 15), Utc(2026, 10, 19, 16))));
		var sam = await api.LoginAsync("sam@test.local");

		var res = await sam.PostAsJsonAsync("/api/meeting-series", Weekly([team.Jane.Id], count: 10));

		Assert.Equal(HttpStatusCode.Created, res.StatusCode);
	}

	[Fact]
	public async Task Les_occurrences_hors_horaire_sont_listees_avec_leur_raison()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		api.WithDb(db => db.WorkSchedules.Add(WeekdaySchedule(team.Jane))); // 8 h → 17 h, du lundi au vendredi
		var sam = await api.LoginAsync("sam@test.local");

		// Chaque jour à 9 h à Montréal, du jeudi 15 au samedi 17 octobre : le samedi n'est pas travaillé.
		var res = await sam.PostAsJsonAsync("/api/meeting-series", Series([team.Jane.Id], RecurrenceFrequency.Daily,
			start: "2026-10-15T13:00:00Z", end: "2026-10-15T14:00:00Z", count: 3));
		var conflict = (await res.Content.ReadFromJsonAsync<SeriesConflictResponse>())!;

		Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
		var issue = Assert.Single(conflict.Occurrences);
		Assert.Equal(Utc(2026, 10, 17, 13), issue.StartAt);
		Assert.Equal((team.Jane.Id, OutsideHoursReason.NotWorking), (Assert.Single(issue.OutsideHours).EmployeeId, issue.OutsideHours[0].Reason));
	}

	[Fact]
	public async Task Plusieurs_occurrences_a_probleme_sont_toutes_listees_dans_l_ordre()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		api.WithDb(db => db.LeaveRequests.AddRange(
			Leave(team.Jane, new DateTime(2026, 11, 9)),
			Leave(team.Jane, new DateTime(2026, 10, 26))));
		var sam = await api.LoginAsync("sam@test.local");

		var res = await sam.PostAsJsonAsync("/api/meeting-series", Weekly([team.Jane.Id], count: 10));
		var conflict = (await res.Content.ReadFromJsonAsync<SeriesConflictResponse>())!;

		Assert.Equal("2 occurrences posent problème.", conflict.Message);
		Assert.Equal([Utc(2026, 10, 26, 14), Utc(2026, 11, 9, 15)], conflict.Occurrences.Select(o => o.StartAt));
	}

	[Fact]
	public async Task Seuls_les_12_premiers_mois_d_une_serie_sans_fin_sont_verifies()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		api.WithDb(db => db.LeaveRequests.AddRange(
			Leave(team.Jane, new DateTime(2027, 10, 4)),     // lundi, dans les 12 mois
			Leave(team.Jane, new DateTime(2027, 11, 15))));  // lundi, au-delà
		var sam = await api.LoginAsync("sam@test.local");

		var res = await sam.PostAsJsonAsync("/api/meeting-series", Weekly([team.Jane.Id]));
		var conflict = (await res.Content.ReadFromJsonAsync<SeriesConflictResponse>())!;

		// Le congé du 4 oct. 2027 est signalé, pas celui du 15 nov. ; rien au-delà du 19 oct. 2027.
		Assert.Equal(["Jane Test"], conflict.Occurrences.Single(o => o.StartAt.Date == new DateTime(2027, 10, 4)).OnLeave);
		Assert.All(conflict.Occurrences, o => Assert.True(o.StartAt < Utc(2027, 10, 19, 14)));
	}

	[Fact]
	public async Task Les_feries_du_site_qui_tombent_sur_une_occurrence_sont_signales()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");

		// Chaque lundi pendant 12 mois : lundi de Pâques, Journée nationale des patriotes, fête du Travail, Action de grâce 2027.
		var res = await sam.PostAsJsonAsync("/api/meeting-series", Weekly([team.Jane.Id]));
		var conflict = (await res.Content.ReadFromJsonAsync<SeriesConflictResponse>())!;

		Assert.Equal(
			[new DateTime(2027, 3, 29), new DateTime(2027, 5, 24), new DateTime(2027, 9, 6), new DateTime(2027, 10, 11)],
			conflict.Occurrences.Select(o => o.StartAt.Date));
		Assert.All(conflict.Occurrences, o => Assert.Equal(OutsideHoursReason.Holiday, Assert.Single(o.OutsideHours).Reason));
	}

	[Fact]
	public async Task Un_meeting_d_equipe_recurrent_passe_sur_un_bloc_souple_sans_conflit()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		api.WithDb(db => db.Meetings.Add(new Meeting
		{
			Kind = MeetingKind.PersonalBlock,
			Title = "Focus",
			StartAt = Utc(2026, 10, 19, 14),
			EndAt = Utc(2026, 10, 19, 15),
			OrganizerId = team.Sam.Id,
			IsFlexible = true,
			Participants = [new MeetingParticipant { EmployeeId = team.Sam.Id }],
		}));
		var mark = await api.LoginAsync("mark@test.local");

		var res = await mark.PostAsJsonAsync("/api/meeting-series", Weekly([team.Sam.Id], count: 4));

		Assert.Equal(HttpStatusCode.Created, res.StatusCode);
	}

	// ─── Refus ─────────────────────────────────────────────────────────────

	public static TheoryData<object, string> Refused => new()
	{
		{ Weekly([], kind: MeetingKind.PersonalBlock, interval: 0), "L'intervalle doit être entre 1 et 99." },
		{ Weekly([], kind: MeetingKind.PersonalBlock, count: 5, until: "2026-12-31"), "Choisis une date de fin ou un nombre d'occurrences, pas les deux." },
		{ Weekly([], kind: MeetingKind.PersonalBlock, count: 366), "Le nombre d'occurrences doit être entre 1 et 365." },
		{ Weekly([], kind: MeetingKind.PersonalBlock, until: "2026-10-18"), "La date de fin ne peut pas être avant la première occurrence." },
		{ Weekly([], kind: MeetingKind.PersonalBlock, days: WeekDays.Tuesday), "La première occurrence doit tomber un des jours choisis." },
		{ Weekly([], kind: MeetingKind.PersonalBlock, days: null), "Choisis au moins un jour de la semaine." },
		{ Series([], RecurrenceFrequency.Daily, kind: MeetingKind.PersonalBlock, days: WeekDays.Monday), "Les jours de la semaine ne s'appliquent qu'à une répétition hebdomadaire." },
		{ Series([], RecurrenceFrequency.Weekly, kind: MeetingKind.PersonalBlock, days: (WeekDays)200), "Jours de la semaine inconnus." },
		{ Series([], (RecurrenceFrequency)7, kind: MeetingKind.PersonalBlock), "Fréquence inconnue." },
		{ Weekly([]), "Ajoute au moins un participant." },
		{ Weekly([], kind: MeetingKind.PersonalBlock, start: "2026-10-12T14:00:00Z", end: "2026-10-12T15:00:00Z"), "Cet horaire est déjà passé." },
	};

	[Theory]
	[MemberData(nameof(Refused))]
	public async Task Une_serie_invalide_est_refusee_et_rien_n_est_ecrit(object body, string message)
	{
		using var api = new ApiFactory().Start();
		var sam = await api.LoginAsync("sam@test.local");

		var res = await sam.PostAsJsonAsync("/api/meeting-series", body);

		Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
		Assert.Equal(message, (await res.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("message").GetString());
		api.WithDb(db => Assert.False(db.MeetingSeries.Any()));
	}

	[Fact]
	public async Task La_date_de_fin_peut_etre_le_jour_de_la_premiere_occurrence()
	{
		using var api = new ApiFactory().Start();
		var sam = await api.LoginAsync("sam@test.local");

		var res = await sam.PostAsJsonAsync("/api/meeting-series", Weekly([], kind: MeetingKind.PersonalBlock, until: "2026-10-19"));

		Assert.Equal(HttpStatusCode.Created, res.StatusCode);
	}

	// ─── RecurrenceRules.Validate, sans API ────────────────────────────────

	[Theory]
	[InlineData(WeekDays.Monday)]
	[InlineData(WeekDays.Monday | WeekDays.Thursday)]
	[InlineData(WeekDays.Monday | WeekDays.Tuesday | WeekDays.Wednesday | WeekDays.Thursday | WeekDays.Friday | WeekDays.Saturday | WeekDays.Sunday)]
	public void Une_hebdomadaire_qui_commence_un_lundi_choisi_est_valide(WeekDays days)
	{
		var series = new MeetingSeries
		{
			FirstStartLocal = new DateTime(2026, 10, 19, 10, 0, 0), // lundi
			Frequency = RecurrenceFrequency.Weekly,
			Interval = 1,
			DaysOfWeek = days,
		};

		Assert.Null(RecurrenceRules.Validate(series));
	}

	[Fact]
	public void Une_hebdomadaire_qui_commence_un_dimanche_choisi_est_valide()
	{
		var series = new MeetingSeries
		{
			FirstStartLocal = new DateTime(2026, 10, 18, 10, 0, 0), // dimanche
			Frequency = RecurrenceFrequency.Weekly,
			Interval = 1,
			DaysOfWeek = WeekDays.Sunday,
		};

		Assert.Null(RecurrenceRules.Validate(series));
	}

	// ─── Étape 4 : cette occurrence ────────────────────────────────────────

	[Fact]
	public async Task Deplacer_une_occurrence_cree_son_exception_sans_toucher_aux_autres()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id]);

		// Le lundi 26 octobre passe au mardi 27, de 10 h à 11 h.
		var res = await sam.PutAsJsonAsync(OccurrenceUrl(id, "2026-10-26T10:00:00"), Occurrence(start: "2026-10-27T14:00:00Z", end: "2026-10-27T15:00:00Z"));
		var updated = (await res.Content.ReadFromJsonAsync<SeriesOccurrenceResponse>())!;

		Assert.Equal(HttpStatusCode.OK, res.StatusCode);
		Assert.Equal((id, new DateTime(2026, 10, 26, 10, 0, 0)), (updated.SeriesId, updated.OriginalStartLocal));
		Assert.Equal((Utc(2026, 10, 27, 14), Utc(2026, 10, 27, 15)), (updated.StartAt, updated.EndAt));
		Assert.True(updated.IsException);
		Assert.Equal("Revue", updated.Title);

		api.WithDb(db =>
		{
			var exception = db.MeetingOccurrenceExceptions.Single();
			Assert.Equal((id, new DateTime(2026, 10, 26, 10, 0, 0)), (exception.SeriesId, exception.OriginalStartLocal));
			Assert.Equal(Utc(2026, 10, 27, 14), exception.StartAt);
			Assert.Null(exception.Title); // même titre que la série : pas gardé
			Assert.False(exception.IsCancelled);
		});
	}

	[Fact]
	public async Task Renommer_une_occurrence_garde_sa_place_et_ne_verifie_pas_les_conflits()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id]);
		// Un meeting ajouté après coup chevauche le lundi 26 : renommer ne doit pas le signaler.
		api.WithDb(db => db.Meetings.Add(Meeting(team.Mark, [team.Jane], Utc(2026, 10, 26, 14), Utc(2026, 10, 26, 15))));

		var res = await sam.PutAsJsonAsync(OccurrenceUrl(id, "2026-10-26T10:00:00"), Occurrence(title: "  Revue spéciale ", description: "Avec la direction"));
		var updated = (await res.Content.ReadFromJsonAsync<SeriesOccurrenceResponse>())!;

		Assert.Equal(HttpStatusCode.OK, res.StatusCode);
		Assert.Equal(("Revue spéciale", "Avec la direction", true), (updated.Title, updated.Description, updated.IsException));
		Assert.Equal(Utc(2026, 10, 26, 14), updated.StartAt);
		api.WithDb(db =>
		{
			var exception = db.MeetingOccurrenceExceptions.Single();
			Assert.Equal(("Revue spéciale", "Avec la direction"), (exception.Title, exception.Description));
			Assert.Null(exception.StartAt);
			Assert.Null(exception.EndAt);
		});
	}

	[Fact]
	public async Task Une_occurrence_remise_comme_la_regle_perd_son_exception()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id]);
		await sam.PutAsJsonAsync(OccurrenceUrl(id, "2026-10-26T10:00:00"), Occurrence(title: "Autre", start: "2026-10-27T14:00:00Z", end: "2026-10-27T15:00:00Z"));

		var res = await sam.PutAsJsonAsync(OccurrenceUrl(id, "2026-10-26T10:00:00"), Occurrence());
		var updated = (await res.Content.ReadFromJsonAsync<SeriesOccurrenceResponse>())!;

		Assert.Equal(HttpStatusCode.OK, res.StatusCode);
		Assert.False(updated.IsException);
		Assert.Equal(Utc(2026, 10, 26, 14), updated.StartAt);
		api.WithDb(db => Assert.False(db.MeetingOccurrenceExceptions.Any()));
	}

	[Fact]
	public async Task Remettre_le_titre_de_la_serie_le_retire_de_l_exception_mais_garde_le_deplacement()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id]);
		await sam.PutAsJsonAsync(OccurrenceUrl(id, "2026-10-26T10:00:00"), Occurrence(title: "Autre", start: "2026-10-27T14:00:00Z", end: "2026-10-27T15:00:00Z"));

		await sam.PutAsJsonAsync(OccurrenceUrl(id, "2026-10-26T10:00:00"), Occurrence(start: "2026-10-27T14:00:00Z", end: "2026-10-27T15:00:00Z"));

		api.WithDb(db =>
		{
			var exception = db.MeetingOccurrenceExceptions.Single();
			Assert.Null(exception.Title);
			Assert.Equal(Utc(2026, 10, 27, 14), exception.StartAt);
		});
	}

	[Fact]
	public async Task Deplacer_une_occurrence_sur_un_conge_approuve_est_refuse()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id]);
		api.WithDb(db => db.LeaveRequests.Add(Leave(team.Jane, new DateTime(2026, 10, 27))));

		var res = await sam.PutAsJsonAsync(OccurrenceUrl(id, "2026-10-26T10:00:00"), Occurrence(start: "2026-10-27T14:00:00Z", end: "2026-10-27T15:00:00Z"));

		Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
		Assert.Equal("Jane Test est en congé ce jour-là.", await Message(res));
		api.WithDb(db => Assert.False(db.MeetingOccurrenceExceptions.Any()));
	}

	[Fact]
	public async Task Deplacer_une_occurrence_sur_un_conflit_donne_un_409_puis_la_confirmation_l_enregistre()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id]);
		api.WithDb(db => db.Meetings.Add(Meeting(team.Mark, [team.Jane], Utc(2026, 10, 27, 14), Utc(2026, 10, 27, 15))));

		var refused = await sam.PutAsJsonAsync(OccurrenceUrl(id, "2026-10-26T10:00:00"), Occurrence(start: "2026-10-27T14:00:00Z", end: "2026-10-27T15:00:00Z"));
		var conflict = (await refused.Content.ReadFromJsonAsync<MeetingConflictResponse>())!;

		Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
		Assert.Equal(team.Jane.Id, Assert.Single(conflict.Conflicts).EmployeeId);
		api.WithDb(db => Assert.False(db.MeetingOccurrenceExceptions.Any()));

		var confirmed = await sam.PutAsJsonAsync(OccurrenceUrl(id, "2026-10-26T10:00:00"), Occurrence(start: "2026-10-27T14:00:00Z", end: "2026-10-27T15:00:00Z", confirmConflicts: true));

		Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
		api.WithDb(db => Assert.Single(db.MeetingOccurrenceExceptions));
	}

	[Fact]
	public async Task Deplacer_une_occurrence_dans_le_passe_est_refuse()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id]);

		var res = await sam.PutAsJsonAsync(OccurrenceUrl(id, "2026-10-26T10:00:00"), Occurrence(start: "2026-10-13T14:00:00Z", end: "2026-10-13T15:00:00Z"));

		Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
		Assert.Equal("Cet horaire est déjà passé.", await Message(res));
	}

	[Theory]
	[InlineData("2026-10-27T10:00:00")]   // un mardi
	[InlineData("2026-10-26T10:30:00")]   // pas la bonne heure
	[InlineData("2026-10-12T10:00:00")]   // avant la série
	[InlineData("2026-12-28T10:00:00")]   // après la 10e
	public async Task Une_date_qui_n_est_pas_une_occurrence_donne_404(string originalStart)
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id]);

		var put = await sam.PutAsJsonAsync(OccurrenceUrl(id, originalStart), Occurrence(title: "Autre"));
		var delete = await sam.DeleteAsync(OccurrenceUrl(id, originalStart));

		Assert.Equal(HttpStatusCode.NotFound, put.StatusCode);
		Assert.Equal(HttpStatusCode.NotFound, delete.StatusCode);
	}

	[Fact]
	public async Task Une_occurrence_deja_commencee_ne_peut_plus_etre_modifiee_ni_annulee()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		// Série commencée le lundi 12 octobre (avant « maintenant ») : on l'insère directement.
		var id = 0;
		api.WithDb(db =>
		{
			var series = new MeetingSeries
			{
				Kind = MeetingKind.Meeting,
				Title = "Revue",
				OrganizerId = team.Sam.Id,
				TimeZoneId = "America/Toronto",
				FirstStartLocal = new DateTime(2026, 10, 12, 10, 0, 0),
				DurationMinutes = 60,
				Frequency = RecurrenceFrequency.Weekly,
				Interval = 1,
				DaysOfWeek = WeekDays.Monday,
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
		var sam = await api.LoginAsync("sam@test.local");

		var put = await sam.PutAsJsonAsync(OccurrenceUrl(id, "2026-10-12T10:00:00"), Occurrence(title: "Autre", start: "2026-10-12T14:00:00Z", end: "2026-10-12T15:00:00Z"));
		var delete = await sam.DeleteAsync(OccurrenceUrl(id, "2026-10-12T10:00:00"));
		var next = await sam.DeleteAsync(OccurrenceUrl(id, "2026-10-19T10:00:00"));

		Assert.Equal(HttpStatusCode.BadRequest, put.StatusCode);
		Assert.Equal("Cette occurrence a déjà commencé.", await Message(put));
		Assert.Equal(HttpStatusCode.BadRequest, delete.StatusCode);
		Assert.Equal(HttpStatusCode.NoContent, next.StatusCode);
	}

	[Fact]
	public async Task Annuler_une_occurrence_la_retire_et_une_deuxieme_annulation_donne_404()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id]);

		var first = await sam.DeleteAsync(OccurrenceUrl(id, "2026-10-26T10:00:00"));
		var second = await sam.DeleteAsync(OccurrenceUrl(id, "2026-10-26T10:00:00"));
		var edit = await sam.PutAsJsonAsync(OccurrenceUrl(id, "2026-10-26T10:00:00"), Occurrence(title: "Autre"));

		Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
		Assert.Equal(HttpStatusCode.NotFound, second.StatusCode);
		Assert.Equal(HttpStatusCode.NotFound, edit.StatusCode);
		api.WithDb(db =>
		{
			var exception = db.MeetingOccurrenceExceptions.Single();
			Assert.True(exception.IsCancelled);
			Assert.Equal(new DateTime(2026, 10, 26, 10, 0, 0), exception.OriginalStartLocal);
		});
	}

	[Fact]
	public async Task Annuler_une_occurrence_deplacee_efface_son_deplacement()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id]);
		await sam.PutAsJsonAsync(OccurrenceUrl(id, "2026-10-26T10:00:00"), Occurrence(title: "Autre", start: "2026-10-27T14:00:00Z", end: "2026-10-27T15:00:00Z"));

		var res = await sam.DeleteAsync(OccurrenceUrl(id, "2026-10-26T10:00:00"));

		Assert.Equal(HttpStatusCode.NoContent, res.StatusCode);
		api.WithDb(db =>
		{
			var exception = db.MeetingOccurrenceExceptions.Single();
			Assert.True(exception.IsCancelled);
			Assert.Null(exception.StartAt);
			Assert.Null(exception.Title);
		});
	}

	[Theory]
	[InlineData("jane@test.local", HttpStatusCode.Forbidden)]   // participante : lecture seulement
	[InlineData("mark@test.local", HttpStatusCode.NotFound)]    // ni participant ni Admin
	[InlineData("alex@test.local", HttpStatusCode.OK)]          // Admin du site de l'organisateur
	public async Task Seuls_l_organisateur_et_l_admin_du_site_modifient_une_occurrence(string email, HttpStatusCode expected)
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id]);
		var caller = await api.LoginAsync(email);

		var res = await caller.PutAsJsonAsync(OccurrenceUrl(id, "2026-10-26T10:00:00"), Occurrence(title: "Autre"));

		Assert.Equal(expected, res.StatusCode);
	}

	[Fact]
	public async Task L_admin_du_site_ne_touche_pas_au_bloc_recurrent_d_un_employe()
	{
		using var api = new ApiFactory().Start();
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [], MeetingKind.PersonalBlock);
		var alex = await api.LoginAsync("alex@test.local");

		var put = await alex.PutAsJsonAsync(OccurrenceUrl(id, "2026-10-26T10:00:00"), Occurrence(title: "Autre"));
		var delete = await alex.DeleteAsync(OccurrenceUrl(id, "2026-10-26T10:00:00"));

		Assert.Equal(HttpStatusCode.NotFound, put.StatusCode);
		Assert.Equal(HttpStatusCode.NotFound, delete.StatusCode);
	}

	[Fact]
	public async Task Une_serie_inexistante_donne_404()
	{
		using var api = new ApiFactory().Start();
		var sam = await api.LoginAsync("sam@test.local");

		var res = await sam.DeleteAsync(OccurrenceUrl(999, "2026-10-26T10:00:00"));

		Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
	}

	// ─── Outils ────────────────────────────────────────────────────────────

	/// <summary>Une série hebdomadaire : par défaut chaque lundi de 10 h à 11 h à Montréal, dès le lundi 19 octobre (14 h → 15 h UTC).</summary>
	private static object Weekly(
		int[] participantIds,
		MeetingKind kind = MeetingKind.Meeting,
		string start = "2026-10-19T14:00:00Z",
		string end = "2026-10-19T15:00:00Z",
		WeekDays? days = WeekDays.Monday,
		int interval = 1,
		int? count = null,
		string? until = null,
		string? color = null,
		bool confirmConflicts = false) =>
		Series(participantIds, RecurrenceFrequency.Weekly, kind, start, end, days, interval, count, until, color, confirmConflicts);

	/// <summary>Le corps d'un POST /api/meeting-series.</summary>
	private static object Series(
		int[] participantIds,
		RecurrenceFrequency frequency,
		MeetingKind kind = MeetingKind.Meeting,
		string start = "2026-10-19T14:00:00Z",
		string end = "2026-10-19T15:00:00Z",
		WeekDays? days = null,
		int interval = 1,
		int? count = null,
		string? until = null,
		string? color = null,
		bool confirmConflicts = false) => new
	{
		kind,
		title = "Revue",
		startAt = start,
		endAt = end,
		participantIds,
		color,
		confirmConflicts,
		frequency,
		interval,
		daysOfWeek = (int?)days,
		until,
		count,
	};

	/// <summary>Crée une série hebdomadaire de 10 lundis (10 h → 11 h à Montréal, dès le 19 octobre) et rend son id.</summary>
	private static async Task<int> CreateSeriesAsync(HttpClient client, int[] participantIds, MeetingKind kind = MeetingKind.Meeting)
	{
		var res = await client.PostAsJsonAsync("/api/meeting-series", Weekly(participantIds, kind: kind, count: 10));
		Assert.Equal(HttpStatusCode.Created, res.StatusCode);
		return (await res.Content.ReadFromJsonAsync<MeetingSeriesResponse>())!.Id;
	}

	private static string OccurrenceUrl(int seriesId, string originalStart) =>
		$"/api/meeting-series/{seriesId}/occurrence?originalStart={originalStart}";

	/// <summary>Le corps d'un PUT d'occurrence : par défaut, le lundi 26 octobre tel que la règle le prévoit.</summary>
	private static object Occurrence(
		string title = "Revue",
		string? description = null,
		string start = "2026-10-26T14:00:00Z",
		string end = "2026-10-26T15:00:00Z",
		bool confirmConflicts = false) => new
	{
		title,
		description,
		startAt = start,
		endAt = end,
		confirmConflicts,
	};

	private static async Task<string> Message(HttpResponseMessage res) =>
		(await res.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("message").GetString()!;

	/// <summary>Un meeting simple existant.</summary>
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

	/// <summary>Un congé approuvé d'une journée.</summary>
	private static LeaveRequest Leave(Employee employee, DateTime day) => new()
	{
		EmployeeId = employee.Id,
		StartDate = day,
		EndDate = day,
		Type = LeaveType.Conge,
		Status = LeaveStatus.Approuve,
	};

	/// <summary>Un horaire du lundi au vendredi, 8 h → 17 h, en vigueur depuis le 1er octobre 2026.</summary>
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
