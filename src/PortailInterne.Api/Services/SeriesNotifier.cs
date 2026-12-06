using System.Globalization;
using PortailInterne.Api.Data;
using PortailInterne.Api.Dtos;
using PortailInterne.Api.Models;

namespace PortailInterne.Api.Services;

public class SeriesNotifier
{
	private readonly AppDbContext _db;

	public SeriesNotifier(AppDbContext db, TimeProvider time) => _db = db;

	public void SeriesCreated(MeetingSeries series, PersonInfo organizer, List<PersonInfo> participants, List<SeriesOccurrenceIssue> issues)
	{
		foreach (var p in participants)
			Invite(series, organizer, p, issues);
	}

	public void OccurrenceUpdated(MeetingSeries series, PersonInfo actor, PersonInfo organizer, List<PersonInfo> participants, Occurrence oldOccurrence, Occurrence newOccurrence, List<MeetingConflict> conflicts)
	{
		var timeChanged = oldOccurrence.StartAt != newOccurrence.StartAt || oldOccurrence.EndAt != newOccurrence.EndAt;
		var titleChanged = oldOccurrence.Title != newOccurrence.Title;

		if (timeChanged || titleChanged)
		{
			var recipients = participants;
			if (actor.Id != organizer.Id)
				recipients = [.. recipients, organizer];

			foreach (var p in recipients)
			{
				string text;

				if (titleChanged && timeChanged)
					text = $"{actor.FullName} a renommé" + (p.Id == organizer.Id ? " une occurrence de ta série" : "") + $" « {oldOccurrence.Title} » en « {newOccurrence.Title} » et déplacé du {MeetingTexts.FormatWhen(oldOccurrence.StartAt, p.Zone)} au {MeetingTexts.FormatWhen(newOccurrence.StartAt, p.Zone)}.";
				else if (titleChanged)
					text = $"{actor.FullName} a renommé" + (p.Id == organizer.Id ? " une occurrence de ta série" : "") + $" « {oldOccurrence.Title} » du {MeetingTexts.FormatWhen(newOccurrence.StartAt, p.Zone)} en « {newOccurrence.Title} ».";
				else
					text = $"{actor.FullName} a déplacé" + (p.Id == organizer.Id ? " une occurrence de ta série" : "") + $" « {newOccurrence.Title} » du {MeetingTexts.FormatWhen(oldOccurrence.StartAt, p.Zone)} au {MeetingTexts.FormatWhen(newOccurrence.StartAt, p.Zone)}.";

				if (timeChanged && conflicts.Any(c => c.EmployeeId == p.Id))
					text += " Ça chevauche un autre de tes événements." + (series.IsTeamMeeting ? " Meeting d'équipe : il a priorité." : "");

				AddNotification(p.Id, NotificationType.MeetingUpdated, newOccurrence.StartAt, p.Zone, text);
			}
		}
	}

	public void OccurrenceCancelled(MeetingSeries series, PersonInfo actor, PersonInfo organizer, List<PersonInfo> participants, Occurrence cancelledOccurrence)
	{
		var recipients = participants;
		if (actor.Id != organizer.Id)
			recipients = [.. recipients, organizer];

		foreach (var p in recipients)
		{
			string text = $"{actor.FullName} a annulé" + (p.Id == organizer.Id ? " une occurrence de ta série" : "") + $" « {cancelledOccurrence.Title} » du {MeetingTexts.FormatWhen(cancelledOccurrence.StartAt, p.Zone)}.";
			AddNotification(p.Id, NotificationType.MeetingCancelled, cancelledOccurrence.StartAt, p.Zone, text);
		}
	}

	public void SeriesCancelled(MeetingSeries series, PersonInfo actor, PersonInfo organizer, List<PersonInfo> participants, DateTime? from)
	{
		var fr = new CultureInfo("fr-CA");
		var recipients = participants;
		if (actor.Id != organizer.Id)
			recipients = [.. recipients, organizer];

		var zone = TimeZoneInfo.FindSystemTimeZoneById(series.TimeZoneId);
		var startUtc = RecurrenceExpander.ToUtc(from ?? series.FirstStartLocal, zone);

		foreach (var p in recipients)
		{
			string text = $"{actor.FullName} a annulé" + (p.Id == organizer.Id ? " ta série" : "") + $" « {series.Title} » ({SeriesTexts.Describe(series, p.Zone)})" + (from is not null ? $" à partir du {TimeZoneInfo.ConvertTimeFromUtc(startUtc,p.Zone).ToString("dddd d MMMM", fr)}" : "") + ".";
			AddNotification(p.Id, NotificationType.MeetingCancelled, startUtc, p.Zone, text);
		}
	}

	public void SeriesUpdated(MeetingSeries before, MeetingSeries after, PersonInfo actor, PersonInfo organizer, List<PersonInfo> keeps, List<PersonInfo> added, List<PersonInfo> removed, List<SeriesOccurrenceIssue> issues, bool scheduleChanged)
	{
		var titleChanged = before.Title != after.Title;
		var fr = new CultureInfo("fr-CA");

		// 1. Retirés : l'ancien titre et l'ancienne heure, ceux qu'ils connaissaient
		foreach (var p in removed)
		{
			var zone = TimeZoneInfo.FindSystemTimeZoneById(before.TimeZoneId);
			var firstUtc = RecurrenceExpander.ToUtc(before.FirstStartLocal, zone);
			AddNotification(p.Id, NotificationType.MeetingCancelled, firstUtc, p.Zone,
				$"{actor.FullName} t'a retiré de « {before.Title} », {SeriesTexts.Describe(before, p.Zone)}.");
		}

		// 2. Ajoutés : une invitation, comme à la création
		foreach (var p in added)
			Invite(after, actor, p, issues);

		// 3. Conservés : seulement si l'heure ou le titre change
		if (scheduleChanged || titleChanged)
		{
			foreach (var p in keeps)
			{
				var firstUtc = RecurrenceExpander.ToUtc(after.FirstStartLocal, TimeZoneInfo.FindSystemTimeZoneById(after.TimeZoneId));
				var local = TimeZoneInfo.ConvertTimeFromUtc(firstUtc, p.Zone);

				var when = $"{SeriesTexts.Describe(after, p.Zone)}, à partir du {local.ToString("dddd d MMMM", fr)}";
				string text;

				if (titleChanged && scheduleChanged)
					text = $"{actor.FullName} a renommé « {before.Title} » en « {after.Title} » : désormais {when}.";
				else if (titleChanged)
					text = $"{actor.FullName} a renommé « {before.Title} » en « {after.Title} ».";
				else
					text = $"{actor.FullName} a modifié « {after.Title} » : désormais {when}.";

				var nbIssues = issues.Where(i => i.Conflicts.Any(c => c.EmployeeId == p.Id) || i.OutsideHours.Any(o => o.EmployeeId == p.Id) || i.OnLeave.Contains(p.FullName)).Count();

				if (scheduleChanged && nbIssues > 0)
					text += $" {nbIssues} occurrence" + (nbIssues > 1 ? "s chevauchent" : " chevauche") + " tes autres événements.";

				AddNotification(p.Id, NotificationType.MeetingUpdated, firstUtc, p.Zone, text);
			}
		}

		// 4. Organisateur : prévenu quand un Admin agit à sa place
		if (actor.Id != organizer.Id)
		{
			var zone = TimeZoneInfo.FindSystemTimeZoneById(after.TimeZoneId);
			var firstUtc = RecurrenceExpander.ToUtc(after.FirstStartLocal, zone);
			var local = TimeZoneInfo.ConvertTimeFromUtc(firstUtc, organizer.Zone);
			var when = $"{SeriesTexts.Describe(after, organizer.Zone)}, à partir du {local.ToString("dddd d MMMM", fr)}";
			AddNotification(organizer.Id, NotificationType.MeetingUpdated, firstUtc, organizer.Zone,
				$"{actor.FullName} a modifié ta série « {after.Title} », {when}.");
		}
	}

	public void SeriesDeclined(MeetingSeries series, PersonInfo organizer, PersonInfo participant, Occurrence next)
	{
		AddNotification(organizer.Id, NotificationType.MeetingDeclined, next.StartAt, organizer.Zone, $"{participant.FullName} a décliné « {series.Title} » ({SeriesTexts.Describe(series, organizer.Zone)}).");
	}

	public void SeriesDeclinedWithdrawn(MeetingSeries series, PersonInfo organizer, PersonInfo participant, Occurrence next)
	{
		AddNotification(organizer.Id, NotificationType.MeetingDeclinedWithdrawn, next.StartAt, organizer.Zone, $"{participant.FullName} participera finalement à « {series.Title} » ({SeriesTexts.Describe(series, organizer.Zone)}).");
	}

	private void Invite(MeetingSeries series, PersonInfo actor, PersonInfo participant, List<SeriesOccurrenceIssue> issues)
	{
		var fr = new CultureInfo("fr-CA");
		var zone = participant.Zone;
		var firstUtc = RecurrenceExpander.ToUtc(series.FirstStartLocal, TimeZoneInfo.FindSystemTimeZoneById(series.TimeZoneId));
		var local = TimeZoneInfo.ConvertTimeFromUtc(firstUtc, zone);
		NotificationType type = NotificationType.MeetingInvitation;
		string note = "";

		var nbIssues = issues.Where(i => i.Conflicts.Any(c => c.EmployeeId == participant.Id) || i.OutsideHours.Any(o => o.EmployeeId == participant.Id) || i.OnLeave.Contains(participant.FullName)).Count();

		if (nbIssues > 0)
			note = $" {nbIssues} occurrence" + (nbIssues > 1 ? "s chevauchent" : " chevauche") + " tes autres événements.";

		AddNotification(participant.Id, type, firstUtc, zone, $"{actor.FullName} t'invite à « {series.Title} », {SeriesTexts.Describe(series, zone)}, à partir du {local.ToString("dddd d MMMM", fr)}.{note}");
	}

	private void AddNotification(int recipientId, NotificationType type, DateTime start, TimeZoneInfo zone, string message)
	{
		_db.Notifications.Add(MeetingTexts.Notification(recipientId, type, start, zone, message));
	}
}