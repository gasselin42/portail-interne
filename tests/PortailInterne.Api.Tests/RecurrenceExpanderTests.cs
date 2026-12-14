using PortailInterne.Api.Models;
using PortailInterne.Api.Services;

namespace PortailInterne.Api.Tests;

/// <summary>
/// Phase 3.5, étape 2 : RecurrenceExpander calcule les occurrences d'une série sur une fenêtre [from, to],
/// en heure locale du fuseau de l'organisateur (Montréal = America/Toronto), exceptions appliquées.
/// Changements d'heure 2026 à Montréal : passage à l'heure d'été le 8 mars, retour à l'heure normale le 1er novembre.
/// </summary>
public class RecurrenceExpanderTests
{
	// ─── Heure locale et changements d'heure ───────────────────────────────

	[Fact]
	public void Dix_heures_reste_dix_heures_apres_le_retour_a_l_heure_normale()
	{
		var series = Series(RecurrenceFrequency.Weekly, new DateTime(2026, 10, 26, 10, 0, 0), days: WeekDays.Monday);

		var occurrences = RecurrenceExpander.Expand(series, Utc(2026, 10, 26), Utc(2026, 11, 3));

		Assert.Equal([Utc(2026, 10, 26, 14), Utc(2026, 11, 2, 15)], occurrences.Select(o => o.StartAt));
		Assert.All(occurrences, o => Assert.Equal(TimeSpan.FromHours(1), o.EndAt - o.StartAt));
	}

	[Fact]
	public void Une_heure_qui_n_existe_pas_est_avancee_d_une_heure()
	{
		// Le 8 mars 2026, on passe de 2:00 à 3:00 : 2:30 n'existe pas et devient 3:30 (heure d'été, UTC−4).
		var series = Series(RecurrenceFrequency.Daily, new DateTime(2026, 3, 7, 2, 30, 0), count: 3);

		var occurrences = RecurrenceExpander.Expand(series, Utc(2026, 3, 1), Utc(2026, 3, 31));

		Assert.Equal([Utc(2026, 3, 7, 7, 30), Utc(2026, 3, 8, 7, 30), Utc(2026, 3, 9, 6, 30)], occurrences.Select(o => o.StartAt));
	}

	// ─── Fréquences ────────────────────────────────────────────────────────

	[Fact]
	public void Quotidienne_tous_les_deux_jours()
	{
		var series = Series(RecurrenceFrequency.Daily, new DateTime(2026, 12, 7, 10, 0, 0), interval: 2, count: 4);

		Assert.Equal(
			[Local(2026, 12, 7), Local(2026, 12, 9), Local(2026, 12, 11), Local(2026, 12, 13)],
			RecurrenceExpander.LocalStarts(series));
	}

	[Fact]
	public void Hebdomadaire_une_semaine_sur_deux_le_lundi_et_le_mercredi()
	{
		var series = Series(RecurrenceFrequency.Weekly, new DateTime(2026, 12, 7, 10, 0, 0), interval: 2, days: WeekDays.Monday | WeekDays.Wednesday, count: 4);

		Assert.Equal(
			[Local(2026, 12, 7), Local(2026, 12, 9), Local(2026, 12, 21), Local(2026, 12, 23)],
			RecurrenceExpander.LocalStarts(series));
	}

	[Fact]
	public void Hebdomadaire_creee_un_mercredi_ne_rend_pas_le_lundi_precedent()
	{
		var series = Series(RecurrenceFrequency.Weekly, new DateTime(2026, 12, 9, 10, 0, 0), days: WeekDays.Monday | WeekDays.Wednesday, count: 3);

		Assert.Equal([Local(2026, 12, 9), Local(2026, 12, 14), Local(2026, 12, 16)], RecurrenceExpander.LocalStarts(series));
	}

	[Fact]
	public void Mensuelle_le_31_tombe_le_dernier_jour_des_mois_plus_courts_sans_glisser()
	{
		var series = Series(RecurrenceFrequency.Monthly, new DateTime(2027, 1, 31, 10, 0, 0), count: 4);

		Assert.Equal(
			[Local(2027, 1, 31), Local(2027, 2, 28), Local(2027, 3, 31), Local(2027, 4, 30)],
			RecurrenceExpander.LocalStarts(series));
	}

	[Fact]
	public void Mensuelle_tous_les_deux_mois_le_31()
	{
		var series = Series(RecurrenceFrequency.Monthly, new DateTime(2026, 12, 31, 10, 0, 0), interval: 2, count: 4);

		Assert.Equal(
			[Local(2026, 12, 31), Local(2027, 2, 28), Local(2027, 4, 30), Local(2027, 6, 30)],
			RecurrenceExpander.LocalStarts(series));
	}

	[Fact]
	public void Mensuelle_le_29_fevrier_d_une_annee_bissextile()
	{
		var series = Series(RecurrenceFrequency.Monthly, new DateTime(2028, 1, 29, 10, 0, 0), count: 3);

		Assert.Equal([Local(2028, 1, 29), Local(2028, 2, 29), Local(2028, 3, 29)], RecurrenceExpander.LocalStarts(series));
	}

	// ─── Fins ──────────────────────────────────────────────────────────────

	[Fact]
	public void Une_serie_de_10_occurrences_s_arrete_apres_la_10e()
	{
		var series = Series(RecurrenceFrequency.Weekly, new DateTime(2026, 12, 7, 10, 0, 0), days: WeekDays.Monday | WeekDays.Thursday, count: 10);

		var occurrences = RecurrenceExpander.Expand(series, Utc(2026, 12, 1), Utc(2027, 12, 31));

		Assert.Equal(10, occurrences.Count);
		Assert.Equal(Local(2027, 1, 7), occurrences[^1].OriginalStartLocal); // 5 semaines, lundi et jeudi : la 10e est le jeudi 7 janv.
	}

	[Fact]
	public void Une_occurrence_annulee_compte_dans_le_nombre()
	{
		var series = Series(RecurrenceFrequency.Weekly, new DateTime(2026, 12, 7, 10, 0, 0), days: WeekDays.Monday, count: 3);
		series.Exceptions.Add(new MeetingOccurrenceException { OriginalStartLocal = Local(2026, 12, 14), IsCancelled = true });

		var occurrences = RecurrenceExpander.Expand(series, Utc(2026, 12, 1), Utc(2027, 12, 31));

		Assert.Equal([Local(2026, 12, 7), Local(2026, 12, 21)], occurrences.Select(o => o.OriginalStartLocal));
	}

	[Fact]
	public void La_date_de_fin_est_incluse()
	{
		var series = Series(RecurrenceFrequency.Daily, new DateTime(2026, 12, 7, 10, 0, 0), until: new DateOnly(2026, 12, 10));

		Assert.Equal(
			[Local(2026, 12, 7), Local(2026, 12, 8), Local(2026, 12, 9), Local(2026, 12, 10)],
			RecurrenceExpander.LocalStarts(series));
	}

	[Fact]
	public void Une_serie_sans_fin_rend_seulement_la_fenetre_demandee()
	{
		var series = Series(RecurrenceFrequency.Weekly, new DateTime(2026, 12, 7, 10, 0, 0), days: WeekDays.Monday);

		var occurrences = RecurrenceExpander.Expand(series, Utc(2030, 6, 1), Utc(2030, 6, 30));

		Assert.Equal([3, 10, 17, 24], occurrences.Select(o => o.OriginalStartLocal.Day));
	}

	[Theory]
	[InlineData(RecurrenceFrequency.Weekly, 1, null)]   // hebdomadaire sans jour
	[InlineData(RecurrenceFrequency.Weekly, 1, 0)]      // hebdomadaire, aucun jour coché
	[InlineData(RecurrenceFrequency.Daily, 0, null)]    // intervalle invalide
	public void Une_serie_mal_formee_ne_rend_rien_et_ne_boucle_pas(RecurrenceFrequency frequency, int interval, int? days)
	{
		var series = Series(frequency, new DateTime(2026, 12, 7, 10, 0, 0), interval: interval, days: (WeekDays?)days);

		Assert.Empty(RecurrenceExpander.Expand(series, Utc(2026, 12, 1), Utc(2027, 12, 31)));
	}

	// ─── Fenêtre ───────────────────────────────────────────────────────────

	[Fact]
	public void Une_occurrence_qui_touche_la_fenetre_sans_la_chevaucher_est_exclue()
	{
		// Lundi 7 déc. 10:00–11:00 à Montréal = 15:00Z–16:00Z.
		var series = Series(RecurrenceFrequency.Weekly, new DateTime(2026, 12, 7, 10, 0, 0), days: WeekDays.Monday, count: 1);

		Assert.Empty(RecurrenceExpander.Expand(series, Utc(2026, 12, 7, 16), Utc(2026, 12, 8)));
		Assert.Empty(RecurrenceExpander.Expand(series, Utc(2026, 12, 7), Utc(2026, 12, 7, 15)));
		Assert.Single(RecurrenceExpander.Expand(series, Utc(2026, 12, 7, 15, 59), Utc(2026, 12, 8)));
	}

	// ─── Exceptions ────────────────────────────────────────────────────────

	[Fact]
	public void Une_occurrence_deplacee_apparait_a_sa_nouvelle_place_et_plus_a_l_ancienne()
	{
		// Le lundi 7 déc. est déplacé au mardi 15 déc. 14:00–15:00 (19:00Z–20:00Z).
		var series = Series(RecurrenceFrequency.Weekly, new DateTime(2026, 12, 7, 10, 0, 0), days: WeekDays.Monday);
		series.Exceptions.Add(new MeetingOccurrenceException
		{
			OriginalStartLocal = Local(2026, 12, 7),
			StartAt = Utc(2026, 12, 15, 19),
			EndAt = Utc(2026, 12, 15, 20),
		});

		var weekOf7 = RecurrenceExpander.Expand(series, Utc(2026, 12, 7), Utc(2026, 12, 14));
		var weekOf14 = RecurrenceExpander.Expand(series, Utc(2026, 12, 14), Utc(2026, 12, 21));

		Assert.Empty(weekOf7);
		Assert.Equal([Utc(2026, 12, 14, 15), Utc(2026, 12, 15, 19)], weekOf14.Select(o => o.StartAt)); // triées
		Assert.False(weekOf14[0].IsException);
		Assert.True(weekOf14[1].IsException);
		Assert.Equal(Local(2026, 12, 7), weekOf14[1].OriginalStartLocal);
	}

	[Fact]
	public void Une_occurrence_renommee_reste_a_sa_place_avec_ses_textes()
	{
		var series = Series(RecurrenceFrequency.Weekly, new DateTime(2026, 12, 7, 10, 0, 0), days: WeekDays.Monday, count: 2);
		series.Exceptions.Add(new MeetingOccurrenceException
		{
			OriginalStartLocal = Local(2026, 12, 14),
			Title = "Revue spéciale",
			Description = "Avec la direction",
		});

		var occurrences = RecurrenceExpander.Expand(series, Utc(2026, 12, 1), Utc(2026, 12, 31));

		Assert.Equal(["Revue", "Revue spéciale"], occurrences.Select(o => o.Title));
		Assert.Equal([null, "Avec la direction"], occurrences.Select(o => o.Description));
		Assert.Equal([false, true], occurrences.Select(o => o.IsException));
		Assert.Equal(Utc(2026, 12, 14, 15), occurrences[1].StartAt);
	}

	// ─── Find (étape 4) ────────────────────────────────────────────────────

	[Fact]
	public void Find_retrouve_une_occurrence_par_sa_place_d_origine()
	{
		var series = Series(RecurrenceFrequency.Weekly, new DateTime(2026, 12, 7, 10, 0, 0), days: WeekDays.Monday);

		var occurrence = RecurrenceExpander.Find(series, Local(2026, 12, 21));

		Assert.NotNull(occurrence);
		Assert.Equal(Utc(2026, 12, 21, 15), occurrence.StartAt);
		Assert.False(occurrence.IsException);
	}

	[Fact]
	public void Find_rend_null_hors_de_la_regle_ou_pour_une_occurrence_annulee()
	{
		var series = Series(RecurrenceFrequency.Weekly, new DateTime(2026, 12, 7, 10, 0, 0), days: WeekDays.Monday, count: 3);
		series.Exceptions.Add(new MeetingOccurrenceException { OriginalStartLocal = Local(2026, 12, 14), IsCancelled = true });

		Assert.Null(RecurrenceExpander.Find(series, Local(2026, 12, 8)));                       // un mardi
		Assert.Null(RecurrenceExpander.Find(series, new DateTime(2026, 12, 7, 10, 30, 0)));     // pas la bonne heure
		Assert.Null(RecurrenceExpander.Find(series, Local(2026, 11, 30)));                      // avant la série
		Assert.Null(RecurrenceExpander.Find(series, Local(2026, 12, 28)));                      // après la 3e
		Assert.Null(RecurrenceExpander.Find(series, Local(2026, 12, 14)));                      // annulée
		Assert.NotNull(RecurrenceExpander.Find(series, Local(2026, 12, 21)));
	}

	[Fact]
	public void Find_rend_une_occurrence_deplacee_a_sa_nouvelle_place()
	{
		var series = Series(RecurrenceFrequency.Weekly, new DateTime(2026, 12, 7, 10, 0, 0), days: WeekDays.Monday);
		series.Exceptions.Add(new MeetingOccurrenceException
		{
			OriginalStartLocal = Local(2026, 12, 7),
			StartAt = Utc(2026, 12, 8, 19),
			EndAt = Utc(2026, 12, 8, 20),
			Title = "Déplacée",
		});

		var occurrence = RecurrenceExpander.Find(series, Local(2026, 12, 7));

		Assert.NotNull(occurrence);
		Assert.Equal((Utc(2026, 12, 8, 19), "Déplacée", true), (occurrence.StartAt, occurrence.Title, occurrence.IsException));
	}

	// ─── Outils ────────────────────────────────────────────────────────────

	private static MeetingSeries Series(
		RecurrenceFrequency frequency, DateTime firstStartLocal, int interval = 1, WeekDays? days = null,
		int? count = null, DateOnly? until = null) => new()
	{
		Kind = MeetingKind.Meeting,
		Title = "Revue",
		TimeZoneId = "America/Toronto",
		FirstStartLocal = firstStartLocal,
		DurationMinutes = 60,
		Frequency = frequency,
		Interval = interval,
		DaysOfWeek = days,
		Count = count,
		Until = until,
	};

	/// <summary>Un début local à 10:00 (l'heure des séries de test).</summary>
	private static DateTime Local(int year, int month, int day) => new(year, month, day, 10, 0, 0);

	private static DateTime Utc(int year, int month, int day, int hour = 0, int minute = 0) =>
		new(year, month, day, hour, minute, 0, DateTimeKind.Utc);
}
