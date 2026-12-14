import { useState } from "react"
import { Link } from "react-router-dom"
import { DEPARTEMENT_LABELS, ROLE_LABELS } from "../api/admin"
import type { Me } from "../api/auth"
import { buildProfileRequest, EMPTY_DETAILS, getEmployee, getPrivateInfo, updateProfile, type EmployeeDetail, type UpdateProfileRequest } from "../api/employees"
import { getLeaveBalance, type LeaveBalance } from "../api/leaves"
import { listSites, type Site } from "../api/sites"
import { PageHeader } from "../components/common/PageHeader"
import { WorkPhones } from "../components/employees/WorkPhones"
import { ErrorBanner } from "../components/feedback/Banner"
import { useAsync } from "../hooks/useAsync"
import { useSession } from "../session/useSession"
import { focusRing, textLink } from "../ui/buttons"
import { dlClass, sectionClass } from "../ui/fields"
import { formatHireDate, todayIso } from "../utils/date"
import { LANGUAGE_LABELS } from "../utils/languages"
import { IdentityForm } from "../components/profile/IdentityForm"
import { ContactsForm } from "../components/profile/ContactsForm"
import { PersonalForm } from "../components/profile/PersonalForm"
import { SectionHeader } from "../components/profile/SectionHeader"
import { PersonalDetails } from "../components/profile/PersonalDetails"
import { EmergencyContacts } from "../components/profile/EmergencyContacts"

type ModificationType = "identity" | "personal" | "contacts"

type ProfessionalDetailsProps = {
	me: Me
	year: number
	employee: EmployeeDetail
	sites: Site[]
	balance: LeaveBalance
}

function ProfessionalDetails({ me, year, employee, sites, balance }: ProfessionalDetailsProps) {
	const jobTitle = me.jobTitle.length === 0 ? "—" : me.jobTitle
	const site = sites.find(s => s.id === me.siteId)
	const manager = employee.managerId === null ? "—" : `${employee.managerFirstName} ${employee.managerLastName}`
	const days = balance.remainingDays
	const remainingDays = `${days} jour${days > 1 ? "s" : ""} restant${days > 1 ? "s" : ""} sur ${balance.annualDays} en ${year}`

	return (
		<>
			<dl className={`${dlClass} mt-2`}>
				<dt className="text-slate-500">Poste</dt>
					<dd className="text-slate-900">{jobTitle}</dd>
				<dt className="text-slate-500">Département</dt>
					<dd className="text-slate-900">{DEPARTEMENT_LABELS[me.departement]}</dd>
				<dt className="text-slate-500">Courriel</dt>
					<dd className="text-slate-900">{me.email}</dd>
				<dt className="text-slate-500">Téléphone</dt>
					<dd className="text-slate-900"><WorkPhones workPhone={me.workPhone} siteMainPhoneNumber={me.siteMainPhoneNumber} phoneExtension={me.phoneExtension} /></dd>
				<dt className="text-slate-500">Local</dt>
					<dd className="text-slate-900">{me.officeLocation ?? "—"}</dd>
				<dt className="text-slate-500">Site</dt>
					<dd className="text-slate-900">{site?.name} ({site?.timeZoneId})</dd>
				<dt className="text-slate-500">Manager</dt>
					<dd className="text-slate-900">{manager}</dd>
				<dt className="text-slate-500">Rôle</dt>
					<dd className="text-slate-900">{ROLE_LABELS[me.role]}</dd>
				<dt className="text-slate-500">Solde {year}</dt>
					<dd className="text-slate-900">{remainingDays}</dd>
				<dt className="text-slate-500">Ancienneté</dt>
					<dd className="text-slate-900">{formatHireDate(me.hireDate)}</dd>
			</dl>
			<div className="mt-2">
				<Link to="/leaves" className={textLink}>
					Voir mes congés
				</Link>
			</div>
		</>
	)
}

function IdentityDetails({ me } : { me: Me}) {
	return (
		<dl className={`${dlClass} mt-4`}>
			<dt className="text-slate-500">Prénom d'usage</dt>
				<dd className="text-slate-900">{me.preferredName ?? "—"}</dd>
			<dt className="text-slate-500">Langues</dt>
				<dd className="text-slate-900">{me.languages.length === 0 ? "—" : me.languages.map(l => LANGUAGE_LABELS[l]).join(", ")}</dd>
		</dl>
	)
}

export function ProfilePage() {
	const [editing, setEditing] = useState<ModificationType | null>(null)

	const { me, refresh } = useSession()
	const year = Number(todayIso().slice(0, 4))
	const { data, error, loading, retry } = useAsync(
		(signal) => Promise.all([getEmployee(me!.employeeId, signal), listSites(signal), getLeaveBalance(year, signal), getPrivateInfo(me!.employeeId, signal)]),
		[],
	)

	const privateInfo = data?.[3] ?? { details: EMPTY_DETAILS, emergencyContacts: [] }

	async function saveProfile(changes: Partial<UpdateProfileRequest>): Promise<void> {
		if (!data || !me) return
		const request: UpdateProfileRequest = buildProfileRequest({ preferredName: me.preferredName, languages: me.languages, privateInfo: privateInfo }, changes)
		await updateProfile(me.employeeId, request)
		retry()
		refresh()
		setEditing(null)
	}

	return (
		<div className="mx-auto max-w-2xl px-6 py-10">
			<PageHeader
				eyebrow="Compte"
				title="Mon profil"
				description="Vois et modifie tes informations professionnelles et personnelles"
			/>

			{error ? (
				<ErrorBanner message={error} onRetry={retry} />
			) : loading ? (
				<p role="status" className="text-center text-sm text-slate-500">
					Chargement…
				</p>
			) : data && me &&
				<div className="space-y-6">
					<section className={`${sectionClass} mt-6`}>
						<SectionHeader title="Informations professionnelles" modificationType="identity" showButton={editing === null} onEdit={(type) => setEditing(type)} />
						{editing === "identity" 
							? <IdentityForm preferredName={me.preferredName} languages={me.languages} onSave={saveProfile} onCancel={() => setEditing(null)}/> 
							: <IdentityDetails me={me} />
						}
						<ProfessionalDetails me={me} year={year} employee={data[0]} sites={data[1]} balance={data[2]} />
					</section>
					
					<section className={`${sectionClass} mt-6`}>
						<SectionHeader title="Coordonnées personnelles" modificationType="personal" showButton={editing === null} onEdit={(type) => setEditing(type)} />
						{editing === "personal"
							? <PersonalForm details={privateInfo.details ?? EMPTY_DETAILS} siteCountry={me.siteCountryCode} onSave={saveProfile} onCancel={() => setEditing(null)} />
							: <PersonalDetails me={me} details={privateInfo.details} />
						}
					</section>
					
					<section className={`${sectionClass} mt-6`}>
						<SectionHeader title="Contacts d'urgence" modificationType="contacts" showButton={editing === null} onEdit={(type) => setEditing(type)} />
						{editing === "contacts"
							? <ContactsForm contacts={privateInfo.emergencyContacts} defaultCountry={me.siteCountryCode} onSave={saveProfile} onCancel={() => setEditing(null)} />
							: privateInfo.emergencyContacts.length === 0
								? (
									<p role="note" className="mt-4 rounded-lg border border-amber-200 bg-amber-50 px-4 py-3 text-sm text-amber-800">
										Aucun contact d'urgence. Indique une personne à joindre en cas de problème : seuls ton manager et l'Admin du site la verront.
										{editing === null && (
											<>
												{" "}
												<button type="button" onClick={() => setEditing("contacts")} className={`rounded font-medium text-amber-900 underline hover:text-amber-950 ${focusRing}`}>
													Ajouter un contact
												</button>
											</>
										)}
									</p>
								)
								: <EmergencyContacts me={me} contacts={privateInfo.emergencyContacts} />
						}
					</section>
				</div>
			}
		</div>
	)
}
