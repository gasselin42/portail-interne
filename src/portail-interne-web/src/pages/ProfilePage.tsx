import { useState } from "react"
import { Link } from "react-router-dom"
import { DEPARTEMENT_LABELS, ROLE_LABELS } from "../api/admin"
import type { Me } from "../api/auth"
import { getEmployee, getPrivateInfo, updateProfile, type EmergencyContactResponse, type EmployeeDetail, type PrivateDetails, type UpdateProfileRequest } from "../api/employees"
import { getLeaveBalance, type LeaveBalance } from "../api/leaves"
import { listSites, type Site } from "../api/sites"
import { PageHeader } from "../components/common/PageHeader"
import { WorkPhones } from "../components/employees/WorkPhones"
import { ErrorBanner } from "../components/feedback/Banner"
import { useAsync } from "../hooks/useAsync"
import { useSession } from "../session/useSession"
import { textLink } from "../ui/buttons"
import { dlClass, sectionTitle } from "../ui/fields"
import { formatLongDate, formatShortDay, todayIso } from "../utils/date"
import { LANGUAGE_LABELS } from "../utils/languages"
import { formatPhone, telHref } from "../utils/phone"
import { IdentityForm } from "../components/profile/IdentityForm"
import { ContactsForm } from "../components/profile/ContactsForm"
import { countryNames } from "../utils/countries"
import { PersonalForm } from "../components/profile/PersonalForm"

type ModificationType = "identity" | "personal" | "contacts"

const sectionClass = "mt-6 overflow-hidden rounded-2xl border border-edge bg-white p-6 shadow-sm shadow-slate-200/50"

type ProfessionalDetailsProps = {
	me: Me
	year: number
	employee: EmployeeDetail
	sites: Site[]
	balance: LeaveBalance
}

type SectionHeaderProps = {
	title: string
	modificationType: ModificationType
	showButton: boolean
	onEdit: (type: ModificationType) => void
}

const EMPTY_DETAILS: PrivateDetails = {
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
				<dt className="text-slate-500">Depuis le</dt>
					<dd className="text-slate-900 first-letter:uppercase">{formatLongDate(me.hireDate)}</dd>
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

function PersonalDetails({ me, details } : { me: Me, details: PrivateDetails | null }) {
	const birthdayDate = (!details?.birthDay || !details?.birthMonth)
		? null
		: `2024-${String(details.birthMonth).padStart(2, "0")}-${String(details.birthDay).padStart(2, "0")}`

	const cityLine = [details?.city, details?.region && `(${details.region})`, details?.postalCode]
		.filter(Boolean)
		.join(" ")

	const addressLines = [
		details?.addressLine1,
		details?.addressLine2,
		cityLine,
		details?.country ? countryNames.of(details.country) : null,
	].filter(Boolean)

	return (
		<dl className={`${dlClass} mt-4`}>
			<dt className="text-slate-500">Cellulaire</dt>
				<dd className="text-slate-900">{details && details.personalMobilePhone ? formatPhone(details.personalMobilePhone, me.siteCountryCode) : "—"}</dd>
			<dt className="text-slate-500">Courriel</dt>
				<dd className="text-slate-900">{details?.personalEmail ?? "—"}</dd>
			<dt className="text-slate-500">Adresse</dt>
				<dd className="text-slate-900">
					{addressLines.length === 0
						? "—"
						: addressLines.map((line) => <span key={line} className="block">{line}</span>)}
				</dd>
			<dt className="text-slate-500">Anniversaire</dt>
				<dd className="text-slate-900">{birthdayDate === null ? "—" : formatShortDay(birthdayDate) + " · " + (details?.showBirthday ? "visible par mes collègues" : "privé")}</dd>
		</dl>
	)
}

function EmergencyContacts({ me, contacts } : { me: Me, contacts: EmergencyContactResponse[] }) {
	if (contacts.length === 0)
		return <p className="text-sm text-slate-500 mt-4">Aucun contact d'urgence</p>

	return (
		<ul className="space-y-1 text-sm mt-4">
			{contacts.map((c) => (
				<li key={c.sortOrder} className="flex items-center gap-2 text-slate-900">
					<span className="font-medium">{c.name}</span>
					<span className="text-slate-500"> ({c.relationship})</span>
					<span className="text-slate-500"> · </span>
					<a href={telHref(c.phoneNumber)} className={textLink}>
						{formatPhone(c.phoneNumber, me.siteCountryCode)}
					</a>
				</li>
			))}
		</ul>
	)
}

function SectionHeader({ title, modificationType, showButton, onEdit } : SectionHeaderProps) {
	return (
		<div className="flex items-center mb-2 justify-between">
			<h3 className={sectionTitle}>{title}</h3>
			{showButton &&
				<button
					type="button"
					className={textLink}
					onClick={() => onEdit(modificationType)}
				>
					Modifier
				</button>
			}
		</div>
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

	async function saveProfile(changes: Partial<UpdateProfileRequest>): Promise<void> {
		if (!data || !me) return
		const request: UpdateProfileRequest = {
			preferredName: me.preferredName,
			languages: me.languages,
			details: data[3].details ?? EMPTY_DETAILS,
			emergencyContacts: data[3].emergencyContacts.map(({ name, relationship, phoneNumber }) => ({ name, relationship, phoneNumber })),
			...changes
		} 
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
					<section className={sectionClass}>
						<SectionHeader title="Informations professionnelles" modificationType="identity" showButton={editing === null} onEdit={(type) => setEditing(type)} />
						{editing === "identity" 
							? <IdentityForm preferredName={me.preferredName} languages={me.languages} onSave={saveProfile} onCancel={() => setEditing(null)}/> 
							: <IdentityDetails me={me} />
						}
						<ProfessionalDetails me={me} year={year} employee={data[0]} sites={data[1]} balance={data[2]} />
					</section>
					
					<section className={sectionClass}>
						<SectionHeader title="Coordonnées personnelles" modificationType="personal" showButton={editing === null} onEdit={(type) => setEditing(type)} />
						{editing === "personal"
							? <PersonalForm details={data[3].details ?? EMPTY_DETAILS} siteCountry={me.siteCountryCode} onSave={saveProfile} onCancel={() => setEditing(null)} />
							: <PersonalDetails me={me} details={data[3].details} />
						}
					</section>
					
					<section className={sectionClass}>
						<SectionHeader title="Contacts d'urgence" modificationType="contacts" showButton={editing === null} onEdit={(type) => setEditing(type)} />
						{editing === "contacts"
							? <ContactsForm contacts={data[3].emergencyContacts} defaultCountry={me.siteCountryCode} onSave={saveProfile} onCancel={() => setEditing(null)} />
							: <EmergencyContacts me={me} contacts={data[3].emergencyContacts} />
						}
					</section>
				</div>
			}
		</div>
	)
}
