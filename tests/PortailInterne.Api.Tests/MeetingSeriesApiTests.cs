using Microsoft.EntityFrameworkCore;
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
/// Étape 5 : PUT et DELETE /api/meeting-series/{id}?from=… coupent la série (cette occurrence et les suivantes) ; DELETE sans from la supprime.
/// Étape 6 : sans from, toute la série — sur place si elle n'a pas commencé ou si seuls titre / description changent ;
/// sinon coupée à la prochaine occurrence (le passé garde son heure et ses participants).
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

	// ─── Étape 5 : cette occurrence et les suivantes ───────────────────────

	[Fact]
	public async Task Couper_une_serie_arrete_l_ancienne_la_veille_et_cree_la_suite()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id], color: "teal");

		// À partir du lundi 9 novembre : 14 h au lieu de 10 h (19 h UTC, heure normale), titre changé, 5 occurrences.
		var res = await sam.PutAsJsonAsync(SeriesUrl(id, "2026-11-09T10:00:00"),
			SeriesEdit([team.Jane.Id], title: "Revue (après-midi)", start: "2026-11-09T19:00:00Z", end: "2026-11-09T20:30:00Z", count: 5));
		var created = (await res.Content.ReadFromJsonAsync<MeetingSeriesResponse>())!;

		Assert.Equal(HttpStatusCode.Created, res.StatusCode);
		Assert.NotEqual(id, created.Id);
		Assert.Equal(("Revue (après-midi)", 5), (created.Title, created.Count));
		Assert.Equal((Utc(2026, 11, 9, 19), new DateTime(2026, 11, 9, 20, 30, 0, DateTimeKind.Utc)), (created.FirstStartAt, created.FirstEndAt));

		api.WithDb(db =>
		{
			var old = db.MeetingSeries.Single(s => s.Id == id);
			Assert.Equal((new DateOnly(2026, 11, 8), (int?)null), (old.Until, old.Count)); // la veille ; le nombre remplacé par la date
			Assert.Equal("Revue", old.Title);

			var next = db.MeetingSeries.Single(s => s.Id == created.Id);
			Assert.Equal(new DateTime(2026, 11, 9, 14, 0, 0), next.FirstStartLocal);
			Assert.Equal(90, next.DurationMinutes);
			Assert.Equal(team.Sam.Id, next.OrganizerId);

			var organizer = db.MeetingSeriesParticipants.Single(p => p.SeriesId == created.Id && p.EmployeeId == team.Sam.Id);
			Assert.Equal((ParticipantResponse.Accepte, "teal"), (organizer.Response, organizer.Color)); // couleur reprise
		});
	}

	[Fact]
	public async Task Apres_la_coupe_les_occurrences_passees_restent_inchangees()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id]);

		await sam.PutAsJsonAsync(SeriesUrl(id, "2026-11-09T10:00:00"),
			SeriesEdit([team.Jane.Id], start: "2026-11-09T19:00:00Z", end: "2026-11-09T20:00:00Z", count: 5));

		api.WithDb(db =>
		{
			var all = db.MeetingSeries.Include(s => s.Exceptions).ToList()
				.SelectMany(s => RecurrenceExpander.Expand(s, Utc(2026, 10, 1, 0), Utc(2027, 3, 1, 0)))
				.OrderBy(o => o.StartAt)
				.Select(o => o.StartAt)
				.ToList();

			// 10 lundis au total : 3 à 10 h (19, 26 oct., 2 nov.), puis 5 à 14 h dès le 9 nov. ; le 10e lundi d'origine n'existe plus.
			Assert.Equal(
				[Utc(2026, 10, 19, 14), Utc(2026, 10, 26, 14), Utc(2026, 11, 2, 15),
				 Utc(2026, 11, 9, 19), Utc(2026, 11, 16, 19), Utc(2026, 11, 23, 19), Utc(2026, 11, 30, 19), Utc(2026, 12, 7, 19)],
				all);
		});
	}

	[Fact]
	public async Task Avec_le_meme_horaire_les_exceptions_de_la_suite_passent_a_la_nouvelle_serie()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id]);
		await sam.DeleteAsync(OccurrenceUrl(id, "2026-10-26T10:00:00"));                                               // avant la coupe
		await sam.DeleteAsync(OccurrenceUrl(id, "2026-11-16T10:00:00"));                                               // annulée après
		await sam.PutAsJsonAsync(OccurrenceUrl(id, "2026-11-23T10:00:00"), Occurrence(title: "Spéciale", start: "2026-11-23T15:00:00Z", end: "2026-11-23T16:00:00Z")); // renommée après

		// Même règle et même heure ; seul le titre de la série change.
		var res = await sam.PutAsJsonAsync(SeriesUrl(id, "2026-11-09T10:00:00"),
			SeriesEdit([team.Jane.Id], title: "Nouveau titre", start: "2026-11-09T15:00:00Z", end: "2026-11-09T16:00:00Z", count: 7));
		var created = (await res.Content.ReadFromJsonAsync<MeetingSeriesResponse>())!;

		Assert.Equal(HttpStatusCode.Created, res.StatusCode);
		api.WithDb(db =>
		{
			Assert.Equal([new DateTime(2026, 10, 26, 10, 0, 0)],
				db.MeetingOccurrenceExceptions.Where(e => e.SeriesId == id).Select(e => e.OriginalStartLocal));

			var moved = db.MeetingOccurrenceExceptions.Where(e => e.SeriesId == created.Id).OrderBy(e => e.OriginalStartLocal).ToList();
			Assert.Equal([new DateTime(2026, 11, 16, 10, 0, 0), new DateTime(2026, 11, 23, 10, 0, 0)], moved.Select(e => e.OriginalStartLocal));
			Assert.True(moved[0].IsCancelled);
			Assert.Equal("Spéciale", moved[1].Title);
		});
	}

	[Fact]
	public async Task Si_l_heure_change_les_exceptions_de_la_suite_disparaissent()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id]);
		await sam.DeleteAsync(OccurrenceUrl(id, "2026-11-16T10:00:00"));
		await sam.PutAsJsonAsync(OccurrenceUrl(id, "2026-11-23T10:00:00"), Occurrence(title: "Spéciale"));

		// 14 h au lieu de 10 h : le 23 nov. reprend l'horaire de la suite ; l'annulation du 16 nov. est perdue,
		// car la nouvelle règle ne produit plus de début à 10 h ce jour-là.
		var res = await sam.PutAsJsonAsync(SeriesUrl(id, "2026-11-09T10:00:00"),
			SeriesEdit([team.Jane.Id], start: "2026-11-09T19:00:00Z", end: "2026-11-09T20:00:00Z", count: 7));
		var created = (await res.Content.ReadFromJsonAsync<MeetingSeriesResponse>())!;

		Assert.Equal(HttpStatusCode.Created, res.StatusCode);
		api.WithDb(db => Assert.False(db.MeetingOccurrenceExceptions.Any()));
	}

	[Fact]
	public async Task Si_les_jours_changent_a_la_meme_heure_seules_les_annulations_passent()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id]);
		await sam.DeleteAsync(OccurrenceUrl(id, "2026-11-16T10:00:00"));
		await sam.PutAsJsonAsync(OccurrenceUrl(id, "2026-11-23T10:00:00"), Occurrence(title: "Spéciale"));

		// Lundi et mercredi, toujours à 10 h : la règle change, l'annulation du 16 nov. passe, le titre spécial du 23 disparaît.
		var body = new
		{
			title = "Revue",
			startAt = "2026-11-09T15:00:00Z",
			endAt = "2026-11-09T16:00:00Z",
			participantIds = new[] { team.Jane.Id },
			frequency = RecurrenceFrequency.Weekly,
			interval = 1,
			daysOfWeek = (int)(WeekDays.Monday | WeekDays.Wednesday),
			count = 8,
		};
		var res = await sam.PutAsJsonAsync(SeriesUrl(id, "2026-11-09T10:00:00"), body);
		var created = (await res.Content.ReadFromJsonAsync<MeetingSeriesResponse>())!;

		Assert.Equal(HttpStatusCode.Created, res.StatusCode);
		api.WithDb(db =>
		{
			var exception = db.MeetingOccurrenceExceptions.Single();
			Assert.Equal((created.Id, new DateTime(2026, 11, 16, 10, 0, 0), true), (exception.SeriesId, exception.OriginalStartLocal, exception.IsCancelled));
		});
	}

	[Fact]
	public async Task La_suite_ne_peut_pas_commencer_avant_l_occurrence_choisie()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id]);

		var res = await sam.PutAsJsonAsync(SeriesUrl(id, "2026-11-09T10:00:00"),
			SeriesEdit([team.Jane.Id], start: "2026-11-02T15:00:00Z", end: "2026-11-02T16:00:00Z"));

		Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
		Assert.Equal("La suite ne peut pas commencer avant l'occurrence choisie.", await Message(res));
		api.WithDb(db => Assert.Null(db.MeetingSeries.Single().Until));
	}

	[Fact]
	public async Task Un_conflit_de_la_suite_donne_un_409_et_ne_coupe_rien()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id]);
		api.WithDb(db => db.LeaveRequests.Add(Leave(team.Jane, new DateTime(2026, 11, 16))));

		var refused = await sam.PutAsJsonAsync(SeriesUrl(id, "2026-11-09T10:00:00"),
			SeriesEdit([team.Jane.Id], start: "2026-11-09T19:00:00Z", end: "2026-11-09T20:00:00Z", count: 5));
		var conflict = (await refused.Content.ReadFromJsonAsync<SeriesConflictResponse>())!;

		Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
		Assert.Equal(["Jane Test"], Assert.Single(conflict.Occurrences).OnLeave);
		api.WithDb(db =>
		{
			Assert.Single(db.MeetingSeries);
			Assert.Null(db.MeetingSeries.Single().Until);
		});

		var confirmed = await sam.PutAsJsonAsync(SeriesUrl(id, "2026-11-09T10:00:00"),
			SeriesEdit([team.Jane.Id], start: "2026-11-09T19:00:00Z", end: "2026-11-09T20:00:00Z", count: 5, confirmConflicts: true));

		Assert.Equal(HttpStatusCode.Created, confirmed.StatusCode);
	}

	[Fact]
	public async Task L_admin_qui_coupe_la_serie_garde_l_organisateur()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id]);
		var alex = await api.LoginAsync("alex@test.local");

		var res = await alex.PutAsJsonAsync(SeriesUrl(id, "2026-11-09T10:00:00"),
			SeriesEdit([team.Jane.Id], start: "2026-11-09T19:00:00Z", end: "2026-11-09T20:00:00Z", count: 5));
		var created = (await res.Content.ReadFromJsonAsync<MeetingSeriesResponse>())!;

		Assert.Equal(HttpStatusCode.Created, res.StatusCode);
		api.WithDb(db =>
		{
			Assert.Equal(team.Sam.Id, db.MeetingSeries.Single(s => s.Id == created.Id).OrganizerId);
			Assert.Equal([team.Sam.Id, team.Jane.Id],
				db.MeetingSeriesParticipants.Where(p => p.SeriesId == created.Id).OrderBy(p => p.EmployeeId).Select(p => p.EmployeeId));
		});
	}

	[Theory]
	[InlineData("2026-11-10T10:00:00", HttpStatusCode.NotFound)]   // pas une occurrence
	[InlineData("jane", HttpStatusCode.Forbidden)]                 // participante
	public async Task Couper_refuse_une_date_invalide_ou_un_participant(string fromOrCaller, HttpStatusCode expected)
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id]);
		var caller = fromOrCaller == "jane" ? await api.LoginAsync("jane@test.local") : sam;
		var from = fromOrCaller == "jane" ? "2026-11-09T10:00:00" : fromOrCaller;

		var put = await caller.PutAsJsonAsync(SeriesUrl(id, from), SeriesEdit([team.Jane.Id], start: "2026-11-09T19:00:00Z", end: "2026-11-09T20:00:00Z"));
		var delete = await caller.DeleteAsync(SeriesUrl(id, from));

		Assert.Equal(expected, put.StatusCode);
		Assert.Equal(expected, delete.StatusCode);
	}

	[Fact]
	public async Task Annuler_les_suivantes_coupe_la_serie_et_retire_les_exceptions_d_apres()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id]);
		await sam.DeleteAsync(OccurrenceUrl(id, "2026-10-26T10:00:00"));
		await sam.DeleteAsync(OccurrenceUrl(id, "2026-11-16T10:00:00"));

		var res = await sam.DeleteAsync(SeriesUrl(id, "2026-11-09T10:00:00"));

		Assert.Equal(HttpStatusCode.NoContent, res.StatusCode);
		api.WithDb(db =>
		{
			var series = db.MeetingSeries.Single();
			Assert.Equal((new DateOnly(2026, 11, 8), (int?)null), (series.Until, series.Count));
			Assert.Equal([new DateTime(2026, 10, 26, 10, 0, 0)], db.MeetingOccurrenceExceptions.Select(e => e.OriginalStartLocal));
		});
	}

	[Theory]
	[InlineData(null)]
	[InlineData("2026-10-19T10:00:00")] // la 1re occurrence = toute la série
	public async Task Annuler_toute_la_serie_la_supprime_avec_ses_participants_et_exceptions(string? from)
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id]);
		await sam.DeleteAsync(OccurrenceUrl(id, "2026-10-26T10:00:00"));

		var res = await sam.DeleteAsync(SeriesUrl(id, from));

		Assert.Equal(HttpStatusCode.NoContent, res.StatusCode);
		api.WithDb(db =>
		{
			Assert.False(db.MeetingSeries.Any());
			Assert.False(db.MeetingSeriesParticipants.Any());
			Assert.False(db.MeetingOccurrenceExceptions.Any());
		});
	}

	// ─── Étape 6 : toute la série ──────────────────────────────────────────

	[Fact]
	public async Task Une_serie_pas_encore_commencee_est_modifiee_sur_place()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id], color: "teal");
		api.WithDb(db => db.MeetingSeriesParticipants.Single(p => p.SeriesId == id && p.EmployeeId == team.Jane.Id).Response = ParticipantResponse.Accepte);
		await sam.DeleteAsync(OccurrenceUrl(id, "2026-10-26T10:00:00"));                                                  // annulation : la date existe encore
		await sam.DeleteAsync(OccurrenceUrl(id, "2026-11-02T10:00:00"));                                                  // annulation : plus de 9e lundi… mais le 2 nov. existe
		await sam.PutAsJsonAsync(OccurrenceUrl(id, "2026-11-09T10:00:00"), Occurrence(title: "Spéciale", start: "2026-11-09T15:00:00Z", end: "2026-11-09T16:00:00Z"));

		// 14 h au lieu de 10 h, Mark ajouté.
		var res = await sam.PutAsJsonAsync(SeriesUrl(id, null),
			SeriesEdit([team.Jane.Id, team.Mark.Id], start: "2026-10-19T18:00:00Z", end: "2026-10-19T19:00:00Z", count: 10));
		var updated = (await res.Content.ReadFromJsonAsync<MeetingSeriesResponse>())!;

		Assert.Equal(HttpStatusCode.OK, res.StatusCode);
		Assert.Equal(id, updated.Id);
		Assert.Equal(Utc(2026, 10, 19, 18), updated.FirstStartAt);
		api.WithDb(db =>
		{
			Assert.Single(db.MeetingSeries);
			var series = db.MeetingSeries.Single();
			Assert.Equal(new DateTime(2026, 10, 19, 14, 0, 0), series.FirstStartLocal);

			// L'heure change : les annulations restent seulement si la règle produit encore ce début (14 h) → aucune ;
			// l'occurrence renommée et déplacée reprend l'horaire de la série.
			Assert.False(db.MeetingOccurrenceExceptions.Any());

			var participants = db.MeetingSeriesParticipants.Where(p => p.SeriesId == id).ToList();
			Assert.Equal(new[] { team.Mark.Id, team.Sam.Id, team.Jane.Id }.Order(), participants.Select(p => p.EmployeeId).Order());
			Assert.Equal(ParticipantResponse.EnAttente, participants.Single(p => p.EmployeeId == team.Jane.Id).Response); // horaire changé
			Assert.Equal(ParticipantResponse.EnAttente, participants.Single(p => p.EmployeeId == team.Mark.Id).Response);
			var organizer = participants.Single(p => p.EmployeeId == team.Sam.Id);
			Assert.Equal((ParticipantResponse.Accepte, "teal"), (organizer.Response, organizer.Color));
		});
	}

	[Fact]
	public async Task Changer_les_jours_a_la_meme_heure_garde_les_annulations_qui_existent_encore()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id]);
		await sam.DeleteAsync(OccurrenceUrl(id, "2026-10-26T10:00:00"));
		await sam.PutAsJsonAsync(OccurrenceUrl(id, "2026-11-02T10:00:00"), Occurrence(title: "Spéciale", start: "2026-11-02T15:00:00Z", end: "2026-11-02T16:00:00Z"));

		var body = new
		{
			title = "Revue",
			startAt = "2026-10-19T14:00:00Z",
			endAt = "2026-10-19T15:00:00Z",
			participantIds = new[] { team.Jane.Id },
			frequency = RecurrenceFrequency.Weekly,
			interval = 1,
			daysOfWeek = (int)(WeekDays.Monday | WeekDays.Thursday),
			count = 10,
		};
		var res = await sam.PutAsJsonAsync(SeriesUrl(id, null), body);

		Assert.Equal(HttpStatusCode.OK, res.StatusCode);
		api.WithDb(db =>
		{
			var exception = db.MeetingOccurrenceExceptions.Single();
			Assert.Equal((new DateTime(2026, 10, 26, 10, 0, 0), true), (exception.OriginalStartLocal, exception.IsCancelled));
		});
	}

	[Fact]
	public async Task Renommer_toute_la_serie_garde_les_exceptions_et_les_reponses()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id]);
		api.WithDb(db => db.MeetingSeriesParticipants.Single(p => p.SeriesId == id && p.EmployeeId == team.Jane.Id).Response = ParticipantResponse.Accepte);
		await sam.PutAsJsonAsync(OccurrenceUrl(id, "2026-10-26T10:00:00"), Occurrence(title: "Comité", start: "2026-10-27T14:00:00Z", end: "2026-10-27T15:00:00Z"));
		await sam.PutAsJsonAsync(OccurrenceUrl(id, "2026-11-02T10:00:00"), Occurrence(title: "Spéciale"));

		// La série prend le titre « Comité » : l'occurrence du 26 n'a plus de titre à elle, mais reste déplacée.
		var res = await sam.PutAsJsonAsync(SeriesUrl(id, null),
			SeriesEdit([team.Jane.Id], title: "Comité", start: "2026-10-19T14:00:00Z", end: "2026-10-19T15:00:00Z", count: 10));

		Assert.Equal(HttpStatusCode.OK, res.StatusCode);
		api.WithDb(db =>
		{
			Assert.Equal("Comité", db.MeetingSeries.Single().Title);
			var exceptions = db.MeetingOccurrenceExceptions.OrderBy(e => e.OriginalStartLocal).ToList();
			Assert.Equal(2, exceptions.Count);
			Assert.Equal((null, Utc(2026, 10, 27, 14)), (exceptions[0].Title, exceptions[0].StartAt));
			Assert.Equal("Spéciale", exceptions[1].Title);
			Assert.Equal(ParticipantResponse.Accepte, db.MeetingSeriesParticipants.Single(p => p.EmployeeId == team.Jane.Id).Response);
		});
	}

	[Fact]
	public async Task Une_serie_pas_encore_commencee_en_conflit_donne_un_409_sans_rien_modifier()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id]);
		await sam.DeleteAsync(OccurrenceUrl(id, "2026-10-26T10:00:00"));
		api.WithDb(db => db.LeaveRequests.Add(Leave(team.Mark, new DateTime(2026, 11, 2))));

		var refused = await sam.PutAsJsonAsync(SeriesUrl(id, null),
			SeriesEdit([team.Jane.Id, team.Mark.Id], start: "2026-10-19T14:00:00Z", end: "2026-10-19T15:00:00Z", count: 10));
		var conflict = (await refused.Content.ReadFromJsonAsync<SeriesConflictResponse>())!;

		Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
		Assert.Equal(["Mark Test"], Assert.Single(conflict.Occurrences).OnLeave);
		api.WithDb(db =>
		{
			Assert.Single(db.MeetingSeriesParticipants.Where(p => p.EmployeeId == team.Jane.Id));
			Assert.False(db.MeetingSeriesParticipants.Any(p => p.EmployeeId == team.Mark.Id));
			Assert.Single(db.MeetingOccurrenceExceptions);
		});

		var confirmed = await sam.PutAsJsonAsync(SeriesUrl(id, null),
			SeriesEdit([team.Jane.Id, team.Mark.Id], start: "2026-10-19T14:00:00Z", end: "2026-10-19T15:00:00Z", count: 10, confirmConflicts: true));

		Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
		api.WithDb(db => Assert.True(db.MeetingSeriesParticipants.Any(p => p.EmployeeId == team.Mark.Id)));
	}

	[Fact]
	public async Task Une_serie_commencee_peut_etre_renommee_sur_place_passe_compris()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var id = SeedStartedSeries(api);
		var sam = await api.LoginAsync("sam@test.local");

		// Le front envoie la 1re occurrence (lundi 12 oct., déjà passée) : ce n'est pas un refus, rien ne bouge.
		var res = await sam.PutAsJsonAsync(SeriesUrl(id, null),
			SeriesEdit([team.Jane.Id], title: "Revue hebdo", start: "2026-10-12T14:00:00Z", end: "2026-10-12T15:00:00Z", count: 10));

		Assert.Equal(HttpStatusCode.OK, res.StatusCode);
		api.WithDb(db =>
		{
			var series = db.MeetingSeries.Single();
			Assert.Equal(("Revue hebdo", new DateTime(2026, 10, 12, 10, 0, 0), 10), (series.Title, series.FirstStartLocal, series.Count ?? 0));
			Assert.Null(series.Until);
		});
	}

	[Fact]
	public async Task Changer_l_heure_d_une_serie_commencee_la_coupe_a_la_prochaine_occurrence()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var id = SeedStartedSeries(api);
		var sam = await api.LoginAsync("sam@test.local");

		// Toute la série à 14 h, 10 occurrences comptées depuis le 12 oct. : la suite commence le lundi 19 oct., avec 9 occurrences.
		var res = await sam.PutAsJsonAsync(SeriesUrl(id, null),
			SeriesEdit([team.Jane.Id], start: "2026-10-12T18:00:00Z", end: "2026-10-12T19:00:00Z", count: 10));
		var created = (await res.Content.ReadFromJsonAsync<MeetingSeriesResponse>())!;

		Assert.Equal(HttpStatusCode.Created, res.StatusCode);
		Assert.Equal((Utc(2026, 10, 19, 18), 9), (created.FirstStartAt, created.Count ?? 0));
		api.WithDb(db =>
		{
			var old = db.MeetingSeries.Single(s => s.Id == id);
			Assert.Equal((new DateOnly(2026, 10, 18), new DateTime(2026, 10, 12, 10, 0, 0)), (old.Until!.Value, old.FirstStartLocal)); // le passé garde 10 h
			Assert.Equal(new DateTime(2026, 10, 19, 14, 0, 0), db.MeetingSeries.Single(s => s.Id == created.Id).FirstStartLocal);
		});
	}

	[Fact]
	public async Task Changer_les_participants_d_une_serie_commencee_la_coupe_aussi()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var id = SeedStartedSeries(api);
		var sam = await api.LoginAsync("sam@test.local");

		var res = await sam.PutAsJsonAsync(SeriesUrl(id, null),
			SeriesEdit([team.Jane.Id, team.Mark.Id], start: "2026-10-12T14:00:00Z", end: "2026-10-12T15:00:00Z", count: 10));
		var created = (await res.Content.ReadFromJsonAsync<MeetingSeriesResponse>())!;

		Assert.Equal(HttpStatusCode.Created, res.StatusCode);
		api.WithDb(db =>
		{
			Assert.False(db.MeetingSeriesParticipants.Any(p => p.SeriesId == id && p.EmployeeId == team.Mark.Id)); // le passé garde ses participants
			Assert.True(db.MeetingSeriesParticipants.Any(p => p.SeriesId == created.Id && p.EmployeeId == team.Mark.Id));
		});
	}

	[Fact]
	public async Task Une_serie_terminee_ne_peut_plus_etre_modifiee_ni_annulee()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var id = SeedStartedSeries(api, count: 1); // seulement le lundi 12 oct., passé
		var sam = await api.LoginAsync("sam@test.local");

		var put = await sam.PutAsJsonAsync(SeriesUrl(id, null),
			SeriesEdit([team.Jane.Id], start: "2026-10-12T18:00:00Z", end: "2026-10-12T19:00:00Z", count: 1));
		var delete = await sam.DeleteAsync(SeriesUrl(id, null));

		Assert.Equal(HttpStatusCode.BadRequest, put.StatusCode);
		Assert.Equal("Cette série est terminée.", await Message(put));
		Assert.Equal(HttpStatusCode.BadRequest, delete.StatusCode);
		Assert.Equal("Cette série est terminée.", await Message(delete));
		api.WithDb(db => Assert.Single(db.MeetingSeries));
	}

	[Fact]
	public async Task Annuler_toute_une_serie_commencee_garde_le_passe()
	{
		using var api = new ApiFactory().Start();
		var id = SeedStartedSeries(api);
		var sam = await api.LoginAsync("sam@test.local");

		var res = await sam.DeleteAsync(SeriesUrl(id, null));

		Assert.Equal(HttpStatusCode.NoContent, res.StatusCode);
		api.WithDb(db =>
		{
			var series = db.MeetingSeries.Single();
			Assert.Equal((new DateOnly(2026, 10, 18), (int?)null), (series.Until, series.Count));
		});
	}

	[Fact]
	public async Task La_suite_d_une_serie_commencee_dans_le_passe_reste_refusee_si_la_regle_n_a_plus_rien_a_venir()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var id = SeedStartedSeries(api);
		var sam = await api.LoginAsync("sam@test.local");

		// Nouvelle règle : 1 seule occurrence (le 12 oct., passée) → rien à partir du 19.
		var res = await sam.PutAsJsonAsync(SeriesUrl(id, null),
			SeriesEdit([team.Jane.Id], start: "2026-10-12T18:00:00Z", end: "2026-10-12T19:00:00Z", count: 1));

		Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
		Assert.Equal("La nouvelle règle n'a plus d'occurrence à venir.", await Message(res));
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
	private static async Task<int> CreateSeriesAsync(HttpClient client, int[] participantIds, MeetingKind kind = MeetingKind.Meeting, string? color = null)
	{
		var res = await client.PostAsJsonAsync("/api/meeting-series", Weekly(participantIds, kind: kind, count: 10, color: color));
		Assert.Equal(HttpStatusCode.Created, res.StatusCode);
		return (await res.Content.ReadFromJsonAsync<MeetingSeriesResponse>())!.Id;
	}

	/// <summary>Une série déjà commencée : chaque lundi 10 h → 11 h à Montréal depuis le lundi 12 octobre (avant « maintenant »), Sam et Jane.</summary>
	private static int SeedStartedSeries(ApiFactory api, int count = 10)
	{
		var team = api.Team;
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
				Count = count,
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

	private static string SeriesUrl(int seriesId, string? from) =>
		from is null ? $"/api/meeting-series/{seriesId}" : $"/api/meeting-series/{seriesId}?from={from}";

	/// <summary>Le corps d'un PUT de série : hebdomadaire le lundi, par défaut sans fin.</summary>
	private static object SeriesEdit(
		int[] participantIds,
		string title = "Revue",
		string start = "2026-11-09T15:00:00Z",
		string end = "2026-11-09T16:00:00Z",
		int? count = null,
		bool confirmConflicts = false) => new
	{
		title,
		startAt = start,
		endAt = end,
		participantIds,
		confirmConflicts,
		frequency = RecurrenceFrequency.Weekly,
		interval = 1,
		daysOfWeek = (int)WeekDays.Monday,
		count,
	};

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
