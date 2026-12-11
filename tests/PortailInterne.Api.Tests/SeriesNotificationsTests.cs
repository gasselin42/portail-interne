using System.Net;
using System.Net.Http.Json;
using PortailInterne.Api.Dtos;
using PortailInterne.Api.Models;
using PortailInterne.Api.Services;

namespace PortailInterne.Api.Tests;

/// <summary>
/// Phase 3.5, étape 8 : notifications des séries (création, occurrence modifiée ou annulée, série modifiée ou annulée),
/// réponse d'un participant à une série, avis de priorité sur une occurrence, congé qui tombe sur une occurrence.
/// SeriesTexts.Describe : la règle en français, dans le fuseau de chacun.
/// « Maintenant » = mercredi 14 octobre 2026, 16 h UTC. Série de test : chaque lundi 10 h → 11 h à Montréal dès le 19 octobre,
/// 10 occurrences, organisée par Sam avec Jane.
/// </summary>
public class SeriesNotificationsTests
{
	private const string Rule = "chaque semaine le lundi à 10 h";

	// ─── SeriesTexts.Describe ──────────────────────────────────────────────

	[Theory]
	[InlineData(RecurrenceFrequency.Weekly, 1, WeekDays.Monday, "America/Toronto", "chaque semaine le lundi à 10 h")]
	[InlineData(RecurrenceFrequency.Weekly, 1, WeekDays.Monday, "Europe/Paris", "chaque semaine le lundi à 16 h")]
	[InlineData(RecurrenceFrequency.Weekly, 2, WeekDays.Monday | WeekDays.Thursday, "America/Toronto", "toutes les 2 semaines le lundi et le jeudi à 10 h")]
	[InlineData(RecurrenceFrequency.Weekly, 1, WeekDays.Monday | WeekDays.Wednesday | WeekDays.Friday, "America/Toronto", "chaque semaine le lundi, le mercredi et le vendredi à 10 h")]
	[InlineData(RecurrenceFrequency.Daily, 1, null, "America/Toronto", "chaque jour à 10 h")]
	[InlineData(RecurrenceFrequency.Daily, 3, null, "America/Toronto", "tous les 3 jours à 10 h")]
	[InlineData(RecurrenceFrequency.Monthly, 1, null, "America/Toronto", "chaque mois le 19 à 10 h")]
	[InlineData(RecurrenceFrequency.Monthly, 2, null, "America/Toronto", "tous les 2 mois le 19 à 10 h")]
	public void Describe_decrit_la_regle_dans_le_fuseau_de_la_personne(RecurrenceFrequency frequency, int interval, WeekDays? days, string zone, string expected)
	{
		var series = new MeetingSeries
		{
			TimeZoneId = "America/Toronto",
			FirstStartLocal = new DateTime(2026, 10, 19, 10, 0, 0),
			Frequency = frequency,
			Interval = interval,
			DaysOfWeek = days,
		};

		Assert.Equal(expected, SeriesTexts.Describe(series, TimeZoneInfo.FindSystemTimeZoneById(zone)));
	}

	[Fact]
	public void Describe_decale_les_jours_quand_le_fuseau_change_de_date()
	{
		// Lundi 21 h à Montréal = mardi 3 h à Paris.
		var series = new MeetingSeries
		{
			TimeZoneId = "America/Toronto",
			FirstStartLocal = new DateTime(2026, 10, 19, 21, 0, 0),
			Frequency = RecurrenceFrequency.Weekly,
			Interval = 1,
			DaysOfWeek = WeekDays.Monday | WeekDays.Sunday,
		};

		Assert.Equal("chaque semaine le lundi et le mardi à 3 h", SeriesTexts.Describe(series, TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris")));
	}

	// ─── Création ──────────────────────────────────────────────────────────

	[Fact]
	public async Task Les_participants_recoivent_une_invitation_avec_la_regle()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");

		await CreateSeriesAsync(sam, [team.Jane.Id]);

		api.WithDb(db =>
		{
			var notification = Assert.Single(db.Notifications);
			Assert.Equal((team.Jane.Id, NotificationType.MeetingInvitation), (notification.RecipientId, notification.Type));
			Assert.Equal($"Sam Test t'invite à « Revue », {Rule}, à partir du lundi 19 octobre.", notification.Message);
			Assert.Equal("/calendar?vue=jour&date=2026-10-19", notification.Link);
		});
	}

	[Fact]
	public async Task L_invitation_compte_les_occurrences_qui_posent_probleme_a_la_personne()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		api.WithDb(db => db.LeaveRequests.AddRange(Leave(team.Jane, 26), Leave(team.Jane, 2, month: 11)));
		var sam = await api.LoginAsync("sam@test.local");

		await CreateSeriesAsync(sam, [team.Jane.Id], confirmConflicts: true);

		api.WithDb(db => Assert.EndsWith("à partir du lundi 19 octobre. 2 occurrences chevauchent tes autres événements.",
			db.Notifications.Single(n => n.RecipientId == team.Jane.Id).Message));
	}

	[Fact]
	public async Task Un_bloc_recurrent_ne_previent_personne()
	{
		using var api = new ApiFactory().Start();
		var sam = await api.LoginAsync("sam@test.local");

		var res = await sam.PostAsJsonAsync("/api/meeting-series", Body([], kind: MeetingKind.PersonalBlock));

		Assert.Equal(HttpStatusCode.Created, res.StatusCode);
		api.WithDb(db => Assert.Empty(db.Notifications));
	}

	// ─── Cette occurrence ──────────────────────────────────────────────────

	[Fact]
	public async Task Deplacer_une_occurrence_previent_les_participants()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id]);
		ClearNotifications(api);

		await sam.PutAsJsonAsync(OccurrenceUrl(id, "2026-10-26T10:00:00"), new { title = "Revue", startAt = "2026-10-27T14:00:00Z", endAt = "2026-10-27T15:00:00Z" });

		api.WithDb(db =>
		{
			var notification = Assert.Single(db.Notifications);
			Assert.Equal((team.Jane.Id, NotificationType.MeetingUpdated), (notification.RecipientId, notification.Type));
			Assert.Equal("Sam Test a modifié l'horaire de « Revue » du lundi 26 octobre à 10 h : désormais mardi 27 octobre à 10 h.", notification.Message);
			Assert.Equal("/calendar?vue=jour&date=2026-10-27", notification.Link);
		});
	}

	[Fact]
	public async Task Renommer_une_occurrence_previent_les_participants()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id]);
		ClearNotifications(api);

		await sam.PutAsJsonAsync(OccurrenceUrl(id, "2026-10-26T10:00:00"), new { title = "Revue spéciale", startAt = "2026-10-26T14:00:00Z", endAt = "2026-10-26T15:00:00Z" });

		api.WithDb(db => Assert.Equal("Sam Test a renommé « Revue » du lundi 26 octobre à 10 h en « Revue spéciale ».", Assert.Single(db.Notifications).Message));
	}

	[Fact]
	public async Task Changer_seulement_la_description_d_une_occurrence_ne_previent_personne()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id]);
		ClearNotifications(api);

		await sam.PutAsJsonAsync(OccurrenceUrl(id, "2026-10-26T10:00:00"), new { title = "Revue", description = "Ordre du jour", startAt = "2026-10-26T14:00:00Z", endAt = "2026-10-26T15:00:00Z" });

		api.WithDb(db => Assert.Empty(db.Notifications));
	}

	[Fact]
	public async Task Une_occurrence_deplacee_sur_un_conflit_le_signale_au_participant()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id]);
		api.WithDb(db => db.Meetings.Add(SimpleMeeting(team.Mark, [team.Jane], Utc(2026, 10, 27, 14), Utc(2026, 10, 27, 15))));
		ClearNotifications(api);

		await sam.PutAsJsonAsync(OccurrenceUrl(id, "2026-10-26T10:00:00"),
			new { title = "Revue", startAt = "2026-10-27T14:00:00Z", endAt = "2026-10-27T15:00:00Z", confirmConflicts = true });

		api.WithDb(db => Assert.EndsWith(" Ça chevauche un autre de tes événements.", db.Notifications.Single(n => n.RecipientId == team.Jane.Id).Message));
	}

	[Fact]
	public async Task Annuler_une_occurrence_previent_les_participants()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id]);
		ClearNotifications(api);

		await sam.DeleteAsync(OccurrenceUrl(id, "2026-10-26T10:00:00"));

		api.WithDb(db =>
		{
			var notification = Assert.Single(db.Notifications);
			Assert.Equal((team.Jane.Id, NotificationType.MeetingCancelled), (notification.RecipientId, notification.Type));
			Assert.Equal("Sam Test a annulé « Revue » du lundi 26 octobre à 10 h.", notification.Message);
		});
	}

	[Fact]
	public async Task Quand_l_admin_annule_une_occurrence_l_organisateur_est_prevenu_aussi()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id]);
		ClearNotifications(api);
		var alex = await api.LoginAsync("alex@test.local");

		await alex.DeleteAsync(OccurrenceUrl(id, "2026-10-26T10:00:00"));

		api.WithDb(db =>
		{
			Assert.Equal("Alex Test a annulé « Revue » du lundi 26 octobre à 10 h.", db.Notifications.Single(n => n.RecipientId == team.Jane.Id).Message);
			Assert.Equal("Alex Test a annulé une occurrence de ta série « Revue » du lundi 26 octobre à 10 h.", db.Notifications.Single(n => n.RecipientId == team.Sam.Id).Message);
		});
	}

	// ─── Toute la série, les suivantes ─────────────────────────────────────

	[Fact]
	public async Task Modifier_la_serie_previent_les_gardes_invite_les_ajoutes_et_previent_les_retires()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id, team.Alex.Id]);
		ClearNotifications(api);

		// 14 h au lieu de 10 h ; Alex retiré, Mark ajouté.
		var res = await sam.PutAsJsonAsync($"/api/meeting-series/{id}", Body([team.Jane.Id, team.Mark.Id], start: "2026-10-19T18:00:00Z", end: "2026-10-19T19:00:00Z"));

		Assert.Equal(HttpStatusCode.OK, res.StatusCode);
		api.WithDb(db =>
		{
			Assert.Equal("Sam Test a modifié l'horaire de « Revue » : désormais chaque semaine le lundi à 14 h, à partir du lundi 19 octobre.",
				db.Notifications.Single(n => n.RecipientId == team.Jane.Id).Message);
			Assert.Equal("Sam Test t'invite à « Revue », chaque semaine le lundi à 14 h, à partir du lundi 19 octobre.",
				db.Notifications.Single(n => n.RecipientId == team.Mark.Id).Message);
			var removed = db.Notifications.Single(n => n.RecipientId == team.Alex.Id);
			Assert.Equal((NotificationType.MeetingCancelled, $"Sam Test t'a retiré de « Revue », {Rule}."), (removed.Type, removed.Message));
			Assert.False(db.Notifications.Any(n => n.RecipientId == team.Sam.Id));
		});
	}

	[Fact]
	public async Task Renommer_la_serie_previent_les_participants()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id]);
		ClearNotifications(api);

		await sam.PutAsJsonAsync($"/api/meeting-series/{id}", Body([team.Jane.Id], title: "Comité"));

		api.WithDb(db => Assert.Equal("Sam Test a renommé « Revue » en « Comité ».", Assert.Single(db.Notifications).Message));
	}

	[Fact]
	public async Task Changer_seulement_la_description_de_la_serie_ne_previent_personne()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id]);
		ClearNotifications(api);

		await sam.PutAsJsonAsync($"/api/meeting-series/{id}", Body([team.Jane.Id], description: "Ordre du jour"));

		api.WithDb(db => Assert.Empty(db.Notifications));
	}

	[Fact]
	public async Task Couper_la_serie_previent_les_participants_avec_la_date_de_depart()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id]);
		ClearNotifications(api);

		await sam.PutAsJsonAsync($"/api/meeting-series/{id}?from=2026-11-09T10:00:00", Body([team.Jane.Id], start: "2026-11-09T19:00:00Z", end: "2026-11-09T20:00:00Z", count: 5));

		api.WithDb(db => Assert.Equal("Sam Test a modifié l'horaire de « Revue » : désormais chaque semaine le lundi à 14 h, à partir du lundi 9 novembre.",
			Assert.Single(db.Notifications).Message));
	}

	[Fact]
	public async Task Quand_l_admin_modifie_la_serie_l_organisateur_est_prevenu()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id]);
		ClearNotifications(api);
		var alex = await api.LoginAsync("alex@test.local");

		await alex.PutAsJsonAsync($"/api/meeting-series/{id}", Body([team.Jane.Id], title: "Comité"));

		api.WithDb(db =>
		{
			Assert.Equal("Alex Test a renommé « Revue » en « Comité ».", db.Notifications.Single(n => n.RecipientId == team.Jane.Id).Message);
			Assert.StartsWith("Alex Test a modifié ta série « Comité »", db.Notifications.Single(n => n.RecipientId == team.Sam.Id).Message);
		});
	}

	[Fact]
	public async Task Annuler_toute_la_serie_previent_les_participants()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id]);
		ClearNotifications(api);

		await sam.DeleteAsync($"/api/meeting-series/{id}");

		api.WithDb(db =>
		{
			var notification = Assert.Single(db.Notifications);
			Assert.Equal((team.Jane.Id, NotificationType.MeetingCancelled), (notification.RecipientId, notification.Type));
			Assert.Equal($"Sam Test a annulé « Revue » ({Rule}).", notification.Message);
		});
	}

	[Fact]
	public async Task Annuler_les_suivantes_previent_avec_la_date_de_depart()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id]);
		ClearNotifications(api);

		await sam.DeleteAsync($"/api/meeting-series/{id}?from=2026-11-09T10:00:00");

		api.WithDb(db =>
		{
			var notification = Assert.Single(db.Notifications);
			Assert.Equal($"Sam Test a annulé « Revue » ({Rule}) à partir du lundi 9 novembre.", notification.Message);
			Assert.Equal("/calendar?vue=jour&date=2026-11-09", notification.Link);
		});
	}

	// ─── Répondre à une série ──────────────────────────────────────────────

	[Fact]
	public async Task Decliner_puis_accepter_une_serie_previent_l_organisateur()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id]);
		ClearNotifications(api);
		var jane = await api.LoginAsync("jane@test.local");

		var declined = await jane.PutAsJsonAsync($"/api/meeting-series/{id}/response", new { response = ParticipantResponse.Decline });

		Assert.Equal(HttpStatusCode.NoContent, declined.StatusCode);
		api.WithDb(db =>
		{
			Assert.Equal(ParticipantResponse.Decline, db.MeetingSeriesParticipants.Single(p => p.EmployeeId == team.Jane.Id).Response);
			var notification = Assert.Single(db.Notifications);
			Assert.Equal((team.Sam.Id, NotificationType.MeetingDeclined), (notification.RecipientId, notification.Type));
			Assert.Equal($"Jane Test a décliné « Revue » ({Rule}).", notification.Message);
		});

		await jane.PutAsJsonAsync($"/api/meeting-series/{id}/response", new { response = ParticipantResponse.Accepte });

		api.WithDb(db =>
		{
			var withdrawn = db.Notifications.Single(n => n.Type == NotificationType.MeetingDeclinedWithdrawn);
			Assert.Equal($"Jane Test participera finalement à « Revue » ({Rule}).", withdrawn.Message);
		});
	}

	[Fact]
	public async Task Accepter_une_premiere_fois_ne_previent_personne_et_repondre_pareil_ne_change_rien()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id]);
		ClearNotifications(api);
		var jane = await api.LoginAsync("jane@test.local");

		await jane.PutAsJsonAsync($"/api/meeting-series/{id}/response", new { response = ParticipantResponse.Accepte });
		var again = await jane.PutAsJsonAsync($"/api/meeting-series/{id}/response", new { response = ParticipantResponse.Accepte });

		Assert.Equal(HttpStatusCode.NoContent, again.StatusCode);
		api.WithDb(db =>
		{
			Assert.Empty(db.Notifications);
			Assert.Equal(ParticipantResponse.Accepte, db.MeetingSeriesParticipants.Single(p => p.EmployeeId == team.Jane.Id).Response);
		});
	}

	[Theory]
	[InlineData("sam@test.local", ParticipantResponse.Decline, HttpStatusCode.BadRequest)]     // l'organisateur
	[InlineData("mark@test.local", ParticipantResponse.Decline, HttpStatusCode.NotFound)]      // pas participant
	[InlineData("jane@test.local", ParticipantResponse.EnAttente, HttpStatusCode.BadRequest)]  // réponse inconnue
	public async Task Une_reponse_impossible_est_refusee(string email, ParticipantResponse response, HttpStatusCode expected)
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var sam = await api.LoginAsync("sam@test.local");
		var id = await CreateSeriesAsync(sam, [team.Jane.Id]);
		var caller = await api.LoginAsync(email);

		var res = await caller.PutAsJsonAsync($"/api/meeting-series/{id}/response", new { response });

		Assert.Equal(expected, res.StatusCode);
	}

	[Fact]
	public async Task On_ne_repond_plus_a_une_serie_terminee()
	{
		using var api = new ApiFactory().Start();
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
				Count = 1,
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
		var jane = await api.LoginAsync("jane@test.local");

		var res = await jane.PutAsJsonAsync($"/api/meeting-series/{id}/response", new { response = ParticipantResponse.Decline });

		Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
		Assert.Equal("Cette série est terminée.", (await res.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("message").GetString());
	}

	// ─── Priorité et congés ────────────────────────────────────────────────

	[Fact]
	public async Task Un_meeting_d_equipe_sur_une_occurrence_previent_l_organisateur_de_la_serie()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		var jane = await api.LoginAsync("jane@test.local");
		await CreateSeriesAsync(jane, [team.Sam.Id]); // série ordinaire de Jane avec Sam
		ClearNotifications(api);
		var mark = await api.LoginAsync("mark@test.local"); // manager de Sam : meeting d'équipe

		var res = await mark.PostAsJsonAsync("/api/meetings", new
		{
			kind = MeetingKind.Meeting,
			title = "Équipe",
			startAt = "2026-10-26T14:00:00Z",
			endAt = "2026-10-26T15:00:00Z",
			participantIds = new[] { team.Sam.Id },
			confirmConflicts = true,
		});

		Assert.Equal(HttpStatusCode.Created, res.StatusCode);
		api.WithDb(db =>
		{
			var notice = db.Notifications.Single(n => n.RecipientId == team.Jane.Id);
			Assert.Equal(NotificationType.MeetingConflict, notice.Type);
			Assert.Equal("Sam Test a un meeting d'équipe prioritaire pendant « Revue », lundi 26 octobre à 10 h.", notice.Message);
		});
	}

	[Fact]
	public async Task Un_conge_approuve_sur_une_occurrence_previent_l_organisateur_et_l_employe()
	{
		using var api = new ApiFactory().Start();
		var team = api.Team;
		api.WithDb(db => db.WorkSchedules.Add(WeekdaySchedule(team.Sam)));
		var jane = await api.LoginAsync("jane@test.local");
		await CreateSeriesAsync(jane, [team.Sam.Id]);
		ClearNotifications(api);
		var sam = await api.LoginAsync("sam@test.local");
		var mark = await api.LoginAsync("mark@test.local");

		var leave = await sam.PostAsJsonAsync("/api/leaves", new { startDate = "2026-10-26", endDate = "2026-10-26", type = LeaveType.Conge });
		var leaveId = (await leave.Content.ReadFromJsonAsync<LeaveRequestResponse>())!.Id;
		await mark.PostAsJsonAsync($"/api/leaves/{leaveId}/review", new { status = LeaveStatus.Approuve });

		api.WithDb(db =>
		{
			var notifications = db.Notifications.Where(n => n.Type == NotificationType.LeaveOverlapsMeeting).ToList();
			Assert.Equal("Sam Test sera en congé pendant « Revue », lundi 26 octobre à 10 h.", notifications.Single(n => n.RecipientId == team.Jane.Id).Message);
			Assert.Equal("Tu seras en congé pendant « Revue », lundi 26 octobre à 10 h.", notifications.Single(n => n.RecipientId == team.Sam.Id).Message);
		});
	}

	// ─── Outils ────────────────────────────────────────────────────────────

	private static void ClearNotifications(ApiFactory api) => api.WithDb(db => db.Notifications.RemoveRange(db.Notifications));

	private static string OccurrenceUrl(int seriesId, string originalStart) =>
		$"/api/meeting-series/{seriesId}/occurrence?originalStart={originalStart}";

	private static async Task<int> CreateSeriesAsync(HttpClient client, int[] participantIds, bool confirmConflicts = false)
	{
		var res = await client.PostAsJsonAsync("/api/meeting-series", Body(participantIds, confirmConflicts: confirmConflicts));
		Assert.Equal(HttpStatusCode.Created, res.StatusCode);
		return (await res.Content.ReadFromJsonAsync<MeetingSeriesResponse>())!.Id;
	}

	/// <summary>Le corps d'une série (POST ou PUT) : chaque lundi 10 h → 11 h à Montréal dès le 19 octobre, 10 occurrences.</summary>
	private static object Body(
		int[] participantIds,
		MeetingKind kind = MeetingKind.Meeting,
		string title = "Revue",
		string? description = null,
		string start = "2026-10-19T14:00:00Z",
		string end = "2026-10-19T15:00:00Z",
		int count = 10,
		bool confirmConflicts = false) => new
	{
		kind,
		title,
		description,
		startAt = start,
		endAt = end,
		participantIds,
		confirmConflicts,
		frequency = RecurrenceFrequency.Weekly,
		interval = 1,
		daysOfWeek = (int)WeekDays.Monday,
		count,
	};

	private static LeaveRequest Leave(Employee employee, int day, int month = 10) => new()
	{
		EmployeeId = employee.Id,
		StartDate = new DateTime(2026, month, day),
		EndDate = new DateTime(2026, month, day),
		Type = LeaveType.Conge,
		Status = LeaveStatus.Approuve,
	};

	private static Meeting SimpleMeeting(Employee organizer, Employee[] participants, DateTime start, DateTime end) => new()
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
