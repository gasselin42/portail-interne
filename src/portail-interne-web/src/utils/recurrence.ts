import { DAY_NAMES, RecurrenceFrequency, type RecurrenceRule } from "../api/meetingSeries"
import { formatShortDay, formatTime } from "./date"

export function describeRecurrence(rule: RecurrenceRule, date: string, start: number) {
	const days = rule.daysOfWeek
	const daysOfWeek = days === null ? [] : [0, 1, 2, 3, 4, 5, 6].filter(i => (days & (1 << i)) !== 0).map(i => "le " + DAY_NAMES[i])
	const n = rule.interval
	const until = rule.until
	const count = rule.count
	let result = ""

	switch (rule.frequency) {
		case RecurrenceFrequency.Daily:
			result = (n === 1) ? "Chaque jour" : `Tous les ${n} jours`
			break;
	
		case RecurrenceFrequency.Weekly: {
			const daysText = daysOfWeek.length === 0 ? "(choisis au moins un jour)"
				: daysOfWeek.length === 1
					? daysOfWeek[0]
					: daysOfWeek.slice(0, -1).join(", ") + " et " + daysOfWeek[daysOfWeek.length - 1]
			
			result = (n === 1 ? "Chaque semaine" : `Toutes les ${n} semaines`) + " " + daysText
			break;
		}

		case RecurrenceFrequency.Monthly: {
			const day = Number(date.slice(8, 10))
			result = (n === 1 ? "Chaque mois" : `Tous les ${n} mois`) + ` le ${(day === 1 ? "1er" : day)}` + `${(day >= 29 ? " (ou le dernier jour du mois)" : "")}`
			break;
		}
		
		default:
			break;
	}

	result += " à " + formatTime(`${Math.floor(start / 60)}:${String(start % 60).padStart(2, "0")}`)

	if (until !== null) {
		result += ", jusqu'au " + formatShortDay(until)
	} else if (count != null) {
		result += `, ${count} fois.`
	}
	else {
		result += "."
	}

	return result
}