import { getAbsences } from "../../api/absences";
import { LEAVE_TYPE_LABELS, listLeaves } from "../../api/leaves";
import { useAsync } from "../../hooks/useAsync";
import { useSession } from "../../session/useSession";
import { formatDayHeader, formatRange, formatTime, nowTime, todayIso } from "../../utils/date";
import { toUpcoming } from "../../utils/upcoming";
import { ErrorBanner } from "../feedback/Banner";
import { WidgetMessage } from "../home/Widget";
import { StatusBadge } from "../leaves/StatusBadge";

export function UpcomingList({ limit = 3 }: { limit?: number }) {
	const { me } = useSession()
	const today = todayIso()
	const now = nowTime()
	const { data, error, loading, retry } = useAsync(
		(signal) => Promise.all([listLeaves(signal), getAbsences(me!.employeeId, signal)]),
		[],
	)
	const items = data ? toUpcoming(data[0], data[1], today, now).slice(0, limit) : []

	return (
		<div className="flex flex-1 flex-col">
			{error ? (
				<ErrorBanner message={error} onRetry={retry} />
			) : loading ? (
				<WidgetMessage role="status" message="Chargement…" />
			) : items.length === 0 ? (
				<WidgetMessage message="Rien de prévu." />
			) : (
				<ul className="divide-y divide-divider">
					{items.map((item) => (
						<li
							key={`${item.kind}-${item.kind === "absence" ? item.absence.id : item.leave.id}`}
							className="flex items-center justify-between py-2"
						>
							{item.kind === "leave" && (
								<>
									<div>
										<p className="text-sm font-medium text-slate-900">
											{LEAVE_TYPE_LABELS[item.leave.type]}
											{today >= item.leave.startDate.slice(0, 10) && (
												<span className="ml-2 rounded bg-sky-50 px-1.5 py-0.5 text-xs font-medium text-sky-700">En cours</span>
											)}
										</p>
										<p className="text-xs text-slate-500">{formatRange(item.leave.startDate, item.leave.endDate)}</p>
									</div>
									<StatusBadge status={item.leave.status} />
								</>
							)}
							{item.kind === "absence" && (
								<>
									<div>
										<p className="text-sm font-medium text-slate-900">
											Absence
										</p>
										<p className="text-xs text-slate-500">{formatDayHeader(item.absence.date)} · {formatTime(item.absence.start)} – {formatTime(item.absence.end!)}{item.absence.reason !== null && item.absence.reason.trim() !== "" ? ` · ${item.absence.reason.trim()}` : ""}</p>
									</div>
									<StatusBadge status={item.absence.status} />
								</>
							)}
						</li>
					))}
				</ul>
			)
		}
		</div>
	)
}