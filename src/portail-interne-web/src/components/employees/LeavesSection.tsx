import { getEmployeeLeaves, LEAVE_TYPE_LABELS, LeaveStatus, type LeaveRequestResponse } from "../../api/leaves";
import { useAsync } from "../../hooks/useAsync";
import { sectionTitle } from "../../ui/fields";
import { addDays, formatRange, todayIso } from "../../utils/date";
import { ErrorBanner } from "../feedback/Banner";
import { LeaveBalanceCard } from "../leaves/LeaveBalanceCard";
import { LeaveDaysNote } from "../leaves/LeaveDaysNote";
import { StatusBadge } from "../leaves/StatusBadge";

export function LeavesSection({ employeeId }: { employeeId: number }) {
	const { data: leaves, loading, error, retry } = useAsync(
		(signal) => getEmployeeLeaves(employeeId, signal),
		[employeeId]
	)

	const visible = (leaves ?? []).filter(l => l.status !== LeaveStatus.Annule)
	const upcoming = visible.filter(l => l.endDate >= todayIso())
	const latest = visible.filter(l => l.endDate < todayIso() && l.endDate >= addDays(todayIso(), -90)).reverse()

	return (
		<div className="w-full mt-4 overflow-hidden rounded-2xl border border-edge bg-white p-6 shadow-sm shadow-slate-200/50">
			<h2 className={sectionTitle}>Congés</h2>
			<div className="mt-2">
				<LeaveBalanceCard employeeId={employeeId} embedded />
			</div>

			{error ? (
				<ErrorBanner message={error} onRetry={retry} />
			) : loading ? (
				<p role="status" className="text-sm text-slate-500">Chargement…</p>
			) : (
				<div className="mt-3">
					<h3 className="font-medium text-slate-500">À venir</h3>
					<LeaveList leaves={upcoming} upcoming />
					<h3 className="font-medium text-slate-500 pt-3">Récents</h3>
					<LeaveList leaves={latest} />
				</div>
			)}
		</div>
	)
}

function LeaveList({ leaves, upcoming = false } : { leaves: LeaveRequestResponse[], upcoming?: boolean }) {
	const today = todayIso()

	return (
		<ul className="divide-y divide-divider">
			{leaves.length === 0
				? <li className="py-2"><p className="text-sm text-slate-500">{upcoming ? "Aucun congé à venir." : "Aucun congé récent."}</p></li>
				: leaves.map((l) => (
					<li
						key={l.id}
						className="flex items-center justify-between py-2"
					>
						<div>
							<p className="text-sm font-medium text-slate-900">
								{LEAVE_TYPE_LABELS[l.type]}
								{upcoming && today >= l.startDate.slice(0, 10) && (
									<span className="ml-2 rounded bg-sky-50 px-1.5 py-0.5 text-xs font-medium text-sky-700">En cours</span>
								)}
							</p>
							<p className="text-xs text-slate-500">{formatRange(l.startDate, l.endDate)}</p>
							<LeaveDaysNote workingDays={l.workingDays} unpaidDates={l.unpaidDates} />
						</div>
						<StatusBadge status={l.status} />
					</li>
				))
			}
		</ul>
	)
}