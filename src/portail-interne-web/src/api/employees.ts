import type { CountryCode } from "libphonenumber-js"
import type { DepartementId, RoleId } from "./admin"
import { apiFetch, readApiError } from "./client"

export type EmployeeListItem = {
	id: number
	firstName: string
	preferredName: string | null
	lastName: string
	email: string
	siteName: string
	siteMainPhoneNumber: string | null
	siteCountryCode: CountryCode
	jobTitle: string
	departement: DepartementId
	officeLocation: string | null
	workPhone: string | null
	phoneExtension: string | null
	photoUrl: string | null
	annualLeaveDays: number
	languages: string[]
	hireDate: string
}

export type EmployeeDetail = EmployeeListItem & {
	managerId: number | null
	managerFirstName: string | null
	managerLastName: string | null
	canAdminister: boolean
	canManage: boolean
	isActive: boolean
}

export type EmployeeEdition = EmployeeDetail & {
	role: RoleId
	siteId: number
	userAccountId: number
	accountIsActive: boolean
	mustChangePassword: boolean
}

/** Le minimum pour afficher une personne sélectionnée. */
export type EmployeeOption = {
	id: number
	firstName: string
	lastName: string
	preferredName?: string | null
}

/** Un résultat de recherche : une option, avec de quoi la reconnaître. */
export type EmployeeLookupItem = EmployeeOption & {
	preferredName: string | null
	jobTitle: string
	departement: DepartementId
}

export type EmployeeLookupResult = {
	items: EmployeeLookupItem[]
	hasMore: boolean
}

export type PrivateDetails = {
	personalMobilePhone: string | null
	personalEmail: string | null
	addressLine1: string | null
	addressLine2: string | null
	city: string | null
	region: string | null
	postalCode: string | null
	country: CountryCode | null
	birthMonth: number | null
	birthDay: number | null
	showBirthday: boolean
}

export const EMPTY_DETAILS: PrivateDetails = {
	personalMobilePhone: null,
	personalEmail: null,
	addressLine1: null,
	addressLine2: null,
	city: null,
	region: null,
	postalCode: null,
	country: null,
	birthMonth: null,
	birthDay: null,
	showBirthday: false
}

export type EmergencyContactResponse = EmergencyContactRequest & {
	sortOrder: number
}

export type EmergencyContactRequest = {
	name: string
	relationship: string
	phoneNumber: string
}

export type PrivateInfo = {
	details: PrivateDetails | null
	emergencyContacts: EmergencyContactResponse[]
}

export type UpdateProfileRequest = {
	preferredName: string | null
	languages: string[]
	details: PrivateDetails
	emergencyContacts: EmergencyContactRequest[]
}

export type ListEmployeesFilters = {
	search?: string
	siteId?: number
	language?: string
}

export type Birthday = {
	employeeId: number
	firstName: string
	lastName: string
	photoUrl: string | null
	date: string
}

export async function listEmployees({ search, siteId, language }: ListEmployeesFilters, signal?: AbortSignal): Promise<EmployeeListItem[]> {
	const query = new URLSearchParams()

	if (search?.trim())
		query.set("search", search.trim())

	if (siteId !== undefined)
		query.set("siteId", String(siteId))

	if (language?.trim())
		query.set("language", language.trim())

	const res = await apiFetch(`/api/employees${query.size > 0 ? "?" + query : ""}`, { signal })

	if (!res.ok) {
		throw new Error(await readApiError(res, "Impossible de charger l'annuaire"))
	}

	return (await res.json()) as EmployeeListItem[]
}

export async function getEmployee(id: number, signal?: AbortSignal): Promise<EmployeeDetail> {
	const res = await apiFetch(`/api/employees/${id}`, { signal })

	if (!res.ok) {
		throw new Error(await readApiError(res, "Impossible de charger l'employé"))
	}

	return (await res.json()) as EmployeeDetail
}

export async function lookupEmployees(
	params: { search: string; limit?: number; excludeTeamOf?: number; siteId?: number },
	signal?: AbortSignal,
): Promise<EmployeeLookupResult> {
	const query = new URLSearchParams()

	if (params.search.trim().length > 0) query.set("search", params.search.trim())

	if (params.limit !== undefined) query.set("limit", params.limit.toString())

	if (params.excludeTeamOf !== undefined)
		query.set("excludeTeamOf", params.excludeTeamOf.toString())

	if (params.siteId !== undefined)
		query.set("siteId", params.siteId.toString())

	const res = await apiFetch(`/api/employees/lookup?${query}`, { signal })

	if (!res.ok) {
		throw new Error(await readApiError(res, "Impossible de charger les employés"))
	}

	return (await res.json()) as EmployeeLookupResult
}

export async function getPrivateInfo(id: number, signal?: AbortSignal): Promise<PrivateInfo | null> {
	const res = await apiFetch(`/api/employees/${id}/private`, { signal })

	if (res.status === 404)
		return null

	if (!res.ok) {
		throw new Error(await readApiError(res, "Impossible de charger les détails privés de l'employé"))
	}

	return (await res.json()) as PrivateInfo
}

export async function updateProfile(id: number, request: UpdateProfileRequest) {
	const res = await apiFetch(`/api/employees/${id}/profile`, {
		method: "PUT",
		body: JSON.stringify(request),
	})

	if (!res.ok) {
		throw new Error(await readApiError(res, "Impossible de mettre à jour les détails de l'employé"))
	}
}

export async function getBirthdays(signal?: AbortSignal): Promise<Birthday[]> {
	const res = await apiFetch("/api/employees/birthdays", { signal })

	if (!res.ok) {
		throw new Error(await readApiError(res, "Impossible de charger les anniversaires"))
	}

	return (await res.json()) as Birthday[]
}

export function buildProfileRequest(current: { preferredName: string | null; languages: string[]; privateInfo: PrivateInfo }, changes: Partial<UpdateProfileRequest>): UpdateProfileRequest {
	return {
		preferredName: current.preferredName,
		languages: current.languages,
		details: current.privateInfo.details ?? EMPTY_DETAILS,
		emergencyContacts: current.privateInfo.emergencyContacts.map(({ name, relationship, phoneNumber }) => ({ name, relationship, phoneNumber })),
		...changes
	}
}
