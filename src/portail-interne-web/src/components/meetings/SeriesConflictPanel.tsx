import type { SeriesConflictResponse } from "../../api/meetingSeries"
import { formatShortDay, utcToZoned } from "../../utils/date"
import { REASON_LABELS } from "../../utils/meetings"

export function SeriesConflictPanel({ conflict, myId }: {conflict: SeriesConflictResponse, myId: number | undefined }) {
	function personName(employeeId: number, firstName: string, lastName: string): string {
		return employeeId === myId ? "Toi" : (firstName + " " + lastName)
	}
	
	return (
		<div role="status" className="mt-2 rounded-lg border border-amber-200 bg-amber-50 p-4 text-sm text-amber-900">
			<p className="font-semibold">Avant de créer cette série</p>
			<p className="mt-3">{conflict.message}</p>
			<ul className="mt-2 max-h-60 space-y-2 overflow-y-auto">
				{conflict.occurrences.map((o) => (
					<li key={o.startAt}>
						<p className="font-medium">{formatShortDay(utcToZoned(o.startAt).date)}</p>
						<ul className="list-disc space-y-0.5 pl-5">
							{o.onLeave.map((name) => (
								<li key={`leave-${name}`}>{name} : en congé</li>
							))}
							{o.conflicts.map((c) => (
								<li key={`conflict-${c.employeeId}`}>
									{personName(c.employeeId, c.firstName, c.lastName)}
									{" : "}
									{c.withTeamMeeting ? <strong>un meeting d'équipe</strong> : "un autre événement"}
								</li>
							))}
							{o.outsideHours.map((h) => (
								<li key={`hours-${h.employeeId}`}>
									{personName(h.employeeId, h.firstName, h.lastName)}
									{" : "}
									{REASON_LABELS[h.reason]}
								</li>
							))}
						</ul>
					</li>
				))}
			</ul>
			<p className="mt-3">Tu peux changer le créneau ou créer la série quand même.</p>
		</div>
	)
}