import { OutsideHoursReason, type MeetingResponse, type OutsideHoursReasonId } from "../api/meetings"
import { addDays, formatTime, nowTime, todayIso, utcToZoned } from "./date"

/** Pourquoi un créneau tombe hors de l'horaire de quelqu'un, en mots simples. */
export const REASON_LABELS: Record<OutsideHoursReasonId, string> = {
	[OutsideHoursReason.NotWorking]: "jour non travaillé",
	[OutsideHoursReason.Holiday]: "jour férié",
	[OutsideHoursReason.OutsideHours]: "hors des heures de travail",
	[OutsideHoursReason.Absence]: "absence prévue",
}

export function minutesToTime(minutes: number): string {
	return Math.floor(minutes / 60).toString().padStart(2, "0") + ":" + (minutes % 60).toString().padStart(2, "0")
}

export function formatMinutes(minutes: number): string {
	if (minutes === 1440) return "minuit"
	return formatTime(minutesToTime(minutes))
}

export function formatOptionTime(minutes: number): string {
	if (minutes === 1440) return "minuit"
	return Math.floor(minutes / 60).toString() + " h " + (minutes % 60).toString().padStart(2, "0")
}

export function formatDuration(minutes: number): string {
	if (minutes < 60) return `${minutes} min`
	if (minutes % 60 === 0) return `${Math.floor(minutes / 60)} h`
	return `${Math.floor(minutes / 60)} h ${(minutes % 60).toString().padStart(2, "0")}`
}

export function startOptions(): number[] {
	return Array.from({ length: 96 }, (_, i) => i * 15)
}

export function endOptions(start: number): { value: number, label: string }[] {
	const length = Math.floor((1440 - start) / 15)
	return Array.from({ length }, (_, i) => {
		const value = start + (i + 1) * 15
		return { value, label: `${formatOptionTime(value)} (${formatDuration(value - start)})` }
	})
}

export function earliestStart(date: string): number {
	if (date === todayIso()) {
		const now = nowTime()
		const [hours, minutes] = now.split(":").map(Number)
		const nowMinutes = hours * 60 + minutes
		return Math.floor(nowMinutes / 15) * 15 + 15
	}
	return 0
}

export function firstBookableDate(): string {
	const today = todayIso()
	return earliestStart(today) < 1440 ? today : addDays(today, 1)
}

export function minutesOnDate(iso: string, date: string): number {
	const dayTime = utcToZoned(iso)
	if (dayTime.date < date) return 0
	if (dayTime.date > date) return 1440
	return dayTime.minutes
}

export function meetingSlice(meeting: MeetingResponse, date: string): { from: number, to: number} | null {
	const startAt = minutesOnDate(meeting.startAt, date)
	const endAt = minutesOnDate(meeting.endAt, date)
	return startAt === endAt ? null : { from: startAt, to: endAt }
}

export function meetingTimes({ startAt, endAt }: { startAt: string, endAt: string }): { date: string, start: number, end: number } {
	const start = utcToZoned(startAt)
	const end = utcToZoned(endAt)
	const endMinutes = end.date !== start.date ? 1440 : end.minutes
	return { date: start.date, start: start.minutes, end: endMinutes }
}

// Un numéro (« 1000 », « 25B », « 310, »), jusqu'à 3 mots (le nom de rue en anglais), puis un type de rue.
const STREET_NUMBER = /\b\d+[a-z]?,?\s+(?:[\p{L}'.-]+\s+){0,3}(rue|avenue|av\.?|boulevard|boul\.?|blvd|bd|chemin|ch\.|place|pl\.|route|rte|rang|côte|allée|impasse|quai|street|st\.?|road|rd\.?|drive|dr\.?|lane|way)(?=[\s,.]|$)/iu

// Un code postal canadien (« H3B 2X4 », « H3B2X4 ») ou à 5 chiffres (France, États-Unis).
const POSTAL_CODE = /\b[a-z]\d[a-z]\s?\d[a-z]\d\b|\b\d{5}\b/i

export function looksLikeAddress(location: string): boolean {
	return (STREET_NUMBER.test(location) || POSTAL_CODE.test(location))
}