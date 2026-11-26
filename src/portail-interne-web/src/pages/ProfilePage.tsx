import { Link } from "react-router-dom"
import { DEPARTEMENT_LABELS, ROLE_LABELS } from "../api/admin"
import type { Me } from "../api/auth"
import { getEmployee, getPrivateInfo, type EmergencyContactResponse, type EmployeeDetail, type PrivateDetails } from "../api/employees"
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
			<dl className={dlClass}>
				<dt className="text-slate-500">Prénom d'usage</dt>
					<dd className="text-slate-900">{me.preferredName ?? "—"}</dd>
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
				<dt className="text-slate-500">Langues</dt>
					<dd className="text-slate-900">{me.languages.length === 0 ? "—" : me.languages.map(l => LANGUAGE_LABELS[l]).join(", ")}</dd>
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

function PersonalDetails({ me, details } : { me: Me, details: PrivateDetails | null }) {
	const countryNames = new Intl.DisplayNames(["fr"], { type: "region" })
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
		<dl className={dlClass}>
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
		return <p className="text-sm text-slate-500">Aucun contact d'urgence</p>

	return (
		<ul className="space-y-1 text-sm">
			{contacts.map((c) => (
				<li key={c.sortOrder} className="text-slate-900">
					<span className="font-medium">{c.name}</span>
					<span className="text-slate-500"> ({c.relationship}) · </span>
					<a href={telHref(c.phoneNumber)} className={textLink}>
						{formatPhone(c.phoneNumber, me.siteCountryCode)}
					</a>
				</li>
			))}
		</ul>
	)
}

export function ProfilePage() {
	const { me } = useSession()
	const year = Number(todayIso().slice(0, 4))
	const { data, error, loading, retry } = useAsync(
		(signal) => Promise.all([getEmployee(me!.employeeId, signal), listSites(signal), getLeaveBalance(year, signal), getPrivateInfo(me!.employeeId, signal)]),
		[],
	)

	return (
		<div className="mx-auto max-w-6xl px-6 py-10">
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
				<>
					<h3 className={`${sectionTitle} mb-2`}>Informations professionnelles</h3>
					<ProfessionalDetails me={me} year={year} employee={data[0]} sites={data[1]} balance={data[2]} />
					<h3 className={`${sectionTitle} mt-6 mb-2`}>Coordonnées personnelles</h3>
					<PersonalDetails me={me} details={data[3].details} />
					<h3 className={`${sectionTitle} mt-6 mb-2`}>Contacts d'urgence</h3>
					<EmergencyContacts me={me} contacts={data[3].emergencyContacts} />
				</>
			}
		</div>
	)
}