import type { EffectiveDay } from "../../api/calendar"
import type { MeetingResponse } from "../../api/meetings"
import { CalendarDensity, type CalendarDensityId, type CalendarHourRangeId } from "../../api/preferences"
import type { LeaveSegment } from "../../utils/calendar"
import { dayNote } from "../../utils/timeGrid"
import { LeaveBand } from "../leaves/LeaveBand"
import { TimeGrid } from "./TimeGrid"

type Props = {
	segments: LeaveSegment[]
	effectiveDay?: EffectiveDay
	meetings?: MeetingResponse[]
	range?: CalendarHourRangeId
	density?: CalendarDensityId
	onOpenMeeting?: (meeting: MeetingResponse) => void
	/** Dans une carte (un widget) : sans bordure ni ombre, pour éviter la double bordure. */
	embedded?: boolean
}

export function DayView({ segments, effectiveDay, meetings, range, density = CalendarDensity.Normal, onOpenMeeting, embedded = false }: Props) {
	const note = effectiveDay ? dayNote(effectiveDay) : null
	return (
		<div className={`overflow-hidden bg-white ${embedded ? "border-t border-divider" : "rounded-xl border border-edge shadow-sm shadow-slate-200/50"}`}>
			<ul aria-label="Absences du jour" className="min-h-12 space-y-1.5 py-2">
				{segments.map((segment) => (
					<LeaveBand key={segment.leave.id} segment={segment} />
				))}
			</ul>
			{note && <p className="text-[11px] font-medium text-violet-700 border-t border-divider px-3 py-2">{note}</p>}
			{effectiveDay && range !== undefined && <TimeGrid days={[effectiveDay]} range={range} density={density} meetings={meetings ?? []} onOpenMeeting={onOpenMeeting} />}
		</div>
	)
}