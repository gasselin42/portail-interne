import { Link } from "react-router-dom"
import { getBirthdays } from "../../api/employees"
import { useAsync } from "../../hooks/useAsync"
import { formatWeekday, todayIso } from "../../utils/date"
import { EmployeePhoto } from "../employees/EmployeePhoto"
import { ErrorBanner } from "../feedback/Banner"
import { Widget, WidgetMessage } from "./Widget"

export function BirthdaysWidget() {
	const { data, error, loading, retry } = useAsync((signal) => getBirthdays(signal), [])
	
	return (
		<Widget title="Anniversaires de la semaine">
			{error ? (
				<ErrorBanner message={error} onRetry={retry} />
			) : loading ? (
				<WidgetMessage role="status" message="Chargement…" />
			) : !data || data.length === 0 ? (
				<WidgetMessage message="Aucun anniversaire cette semaine." />
			) : (
				<ul className="divide-y divide-divider">
					{data.map((birthday) => (
							<li key={birthday.employeeId}>
								<div className="flex items-center justify-between gap-3 py-1">
									<div className="min-w-0 flex items-center gap-4">
										<EmployeePhoto photoUrl={birthday.photoUrl} firstName={birthday.firstName} lastName={birthday.lastName} size="sm" />
										<Link to={`/employees/${birthday.employeeId}`} className="text-sm font-medium text-slate-900 hover:underline hover:text-sky-800 truncate">
											{birthday.firstName} {birthday.lastName}
										</Link>
									</div>
									<p className="text-xs text-slate-500 first-letter:uppercase">
										{todayIso() === birthday.date ? "Aujourd'hui" : formatWeekday(birthday.date)}
									</p>
								</div>
							</li>
						)
					)}
				</ul>
			)}
		</Widget>
	)
}