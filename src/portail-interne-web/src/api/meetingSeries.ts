import { apiFetch, readApiError } from "./client"
import type { CreateMeetingRequest, MeetingColor, MeetingConflict, MeetingConflictResponse, MeetingFormRequest, MeetingKindId, MeetingOutsideHours, MeetingPerson, ParticipantResponseId } from "./meetings"

export const RecurrenceFrequency = {
	Daily: 0,
	Weekly: 1,
	Monthly: 2
} as const

export type RecurrenceFrequencyId = (typeof RecurrenceFrequency)[keyof typeof RecurrenceFrequency]

export const WeekDays = {
	Monday: 1,
	Tuesday: 2,
	Wednesday: 4,
	Thursday: 8,
	Friday: 16,
	Saturday: 32,
	Sunday: 64
} as const

export type WeekDaysId = (typeof WeekDays)[keyof typeof WeekDays]

export const DAY_NAMES = ["lundi", "mardi", "mercredi", "jeudi", "vendredi", "samedi", "dimanche"]

export type CreateMeetingSeriesRequest = RecurrenceRule & CreateMeetingRequest

export type MeetingSeriesResponse = {
	id: number
	organizerId: number
	kind: MeetingKindId
	title: string
	description: string | null
	location: string | null
	isTeamMeeting: boolean
	isFlexible: boolean
	frequency: RecurrenceFrequencyId
	interval: number
	daysOfWeek: number | null
	until: string | null
	count: number | null
	firstStartAt: string
	firstEndAt: string
	issues: SeriesOccurrenceIssue[]
}

export type MeetingSeriesDetailResponse = {
	series: MeetingSeriesResponse
	ruleText: string
	organizer: MeetingPerson
	participants: MeetingPerson[]
	myColor: MeetingColor | null
	myResponse: ParticipantResponseId | null
	lastDate: string | null
	canEdit: boolean
}

export type SeriesOccurrenceIssue = {
	startAt: string
	endAt: string
	onLeave: string[]
	conflicts: MeetingConflict[]
	outsideHours: MeetingOutsideHours[]
}

export type SeriesConflictResponse = {
	message: string
	occurrences: SeriesOccurrenceIssue[]
}

export type UpdateOccurrenceRequest = {
	title: string
	description: string | null
	startAt: string
	endAt: string
	location: string | null
	confirmConflicts: boolean
}

export type UpdateMeetingSeriesRequest = RecurrenceRule & MeetingFormRequest

export type RecurrenceRule = {
	frequency: RecurrenceFrequencyId
	interval: number
	daysOfWeek: number | null
	until: string | null
	count: number | null
}

export type SeriesScope = "occurrence" | "following" | "all"

export type CreateMeetingSeriesResult =
	| { status: "created"; meeting: MeetingSeriesResponse }
	| { status: "conflict"; conflict: SeriesConflictResponse }
	| { status: "saved" }

export type UpdateOccurrenceResult =
	| { status: "conflict"; conflict: MeetingConflictResponse }
	| { status: "saved" }

export type UpdateSeriesResult =
	| { status: "conflict"; conflict: SeriesConflictResponse }
	| { status: "saved" }

export async function createMeetingSeries(request: CreateMeetingSeriesRequest): Promise<CreateMeetingSeriesResult> {
	const res = await apiFetch("/api/meeting-series", {
		method: "POST",
		body: JSON.stringify(request)
	})
	
	if (res.status === 409) {
		return { status: "conflict", conflict: (await res.json()) as SeriesConflictResponse }
	}
	else if (!res.ok) {
		throw new Error(await readApiError(res, "Impossible de créer la série"))
	}

	return { status: "created", meeting: (await res.json()) as MeetingSeriesResponse }
}

export async function getMeetingSeries(id: number, signal?: AbortSignal): Promise<MeetingSeriesDetailResponse> {
	const res = await apiFetch(`/api/meeting-series/${id}`, { signal })
	if (!res.ok) {
		throw new Error(await readApiError(res, "Impossible de charger la série"))
	}
	return (await res.json()) as MeetingSeriesDetailResponse
}

export async function respondToSeries(id: number, response: ParticipantResponseId): Promise<void> {
	const res = await apiFetch(`/api/meeting-series/${id}/response`, {
		method: "PUT",
		body: JSON.stringify({ response })
	})
	if (!res.ok) {
		throw new Error(await readApiError(res, "Impossible d'enregistrer ta réponse"))
	}
}

export async function changeSeriesColor(id: number, color: MeetingColor): Promise<void> {
	const res = await apiFetch(`/api/meeting-series/${id}/color`, {
		method: "PUT",
		body: JSON.stringify({ color })
	})
	if (!res.ok) {
		throw new Error(await readApiError(res, "Impossible de changer la couleur"))
	}
}

export async function updateOccurrence(id: number, originalStart: string, request: UpdateOccurrenceRequest): Promise<UpdateOccurrenceResult> {
	const query = new URLSearchParams()

	query.set("originalStart", originalStart)
	
	const res = await apiFetch(`/api/meeting-series/${id}/occurrence?${query}`, {
		method: "PUT",
		body: JSON.stringify(request)
	})
	
	if (res.status === 409) {
		return { status: "conflict", conflict: (await res.json()) as MeetingConflictResponse }
	}
	else if (!res.ok) {
		throw new Error(await readApiError(res, "Impossible de modifier l'événement"))
	}

	return { status: "saved" }
}

export async function deleteOccurrence(id: number, originalStart: string): Promise<void> {
	const query = new URLSearchParams()

	query.set("originalStart", originalStart)

	const res = await apiFetch(`/api/meeting-series/${id}/occurrence?${query}`, {
		method: "DELETE",
	})
	
	if (!res.ok) {
		throw new Error(await readApiError(res, "Impossible de supprimer l'événement"))
	}
}

export async function updateSeries(id: number, request: UpdateMeetingSeriesRequest, from: string | null): Promise<UpdateSeriesResult> {
	const query = new URLSearchParams()

	if (from !== null)
		query.set("from", from)
	
	const res = await apiFetch(`/api/meeting-series/${id}${from !== null ? `?${query}` : ""}`, {
		method: "PUT",
		body: JSON.stringify(request)
	})
	
	if (res.status === 409) {
		return { status: "conflict", conflict: (await res.json()) as SeriesConflictResponse }
	}
	else if (!res.ok) {
		throw new Error(await readApiError(res, "Impossible de changer la série"))
	}

	return { status: "saved" }
}

export async function deleteSeries(id: number, from: string | null): Promise<void> {
	const query = new URLSearchParams()

	if (from !== null)
		query.set("from", from)

	const res = await apiFetch(`/api/meeting-series/${id}${from !== null ? `?${query}` : ""}`, {
		method: "DELETE",
	})
	
	if (!res.ok) {
		throw new Error(await readApiError(res, "Impossible de supprimer la série"))
	}
}