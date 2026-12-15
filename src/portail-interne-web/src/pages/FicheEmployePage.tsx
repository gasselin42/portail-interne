import { useEffect, useState } from "react"
import { Link, useParams } from "react-router-dom"
import { DEPARTEMENT_LABELS } from "../api/admin"
import { buildProfileRequest, getEmployee, getPrivateInfo, updateProfile, type EmployeeDetail, type UpdateProfileRequest } from "../api/employees"
import { ErrorBanner, SuccessBanner } from "../components/feedback/Banner"
import { EmployeePhoto } from "../components/employees/EmployeePhoto"
import { useSession } from "../session/useSession"
import { secondaryButton, textLink } from "../ui/buttons"
import { DeclareSickLeaveDialog } from "../components/leaves/DeclareSickLeaveDialog"
import { formatDate, formatHireDate, formatRange, todayIso } from "../utils/date"
import { ExpandMoreOutlined, ScheduleOutlined } from "@mui/icons-material"
import { useAsync } from "../hooks/useAsync"
import { listSchedules } from "../api/schedules"
import { WorkPhones } from "../components/employees/WorkPhones"
import { sectionClass, sectionTitle } from "../ui/fields"
import { SectionHeader } from "../components/profile/SectionHeader"
import { PersonalForm } from "../components/profile/PersonalForm"
import { PersonalDetails } from "../components/profile/PersonalDetails"
import { EmergencyContacts } from "../components/profile/EmergencyContacts"
import { ContactsForm } from "../components/profile/ContactsForm"
import { displayName } from "../utils/names"
import { LANGUAGE_LABELS } from "../utils/languages"
import { AccountSection } from "../components/employees/AccountSection"
import { LeavesSection } from "../components/employees/LeavesSection"

export function FicheEmployePage() {
	const { id } = useParams()
	const { me } = useSession()
	const [employee, setEmployee] = useState<EmployeeDetail | null>(null)
	const [loading, setLoading] = useState(true)
	const [error, setError] = useState<string | null>(null)
	const [success, setSuccess] = useState<string | null>(null)
	const [declareLeaveOpen, setDeclareLeaveOpen] = useState(false)
	const [formRun, setFormRun] = useState(0)

	const [privateOpen, setPrivateOpen] = useState(false)
	const [editing, setEditing] = useState<"personal" | "contacts" | null>(null) 

	const employeeId = Number(id)
	const idInvalide = !Number.isInteger(employeeId) || employeeId <= 0

	const canDeclare =
			employee !== null &&
			me !== null &&
			employee.id !== me.employeeId &&
			employee.canManage

	useEffect(() => {
		if (idInvalide) return

		getEmployee(employeeId)
			.then(setEmployee)
			.catch((e) => setError(e instanceof Error ? e.message : "Erreur"))
			.finally(() => setLoading(false))
	}, [employeeId, idInvalide])

	const { data: schedules } = useAsync(
		(signal) => (employee?.canManage ? listSchedules(employee.id, signal) : Promise.resolve([])),
		[employee?.id, employee?.canManage]
	)

	const { data: privateInfo, retry: reloadPrivate } = useAsync(
		(signal) => (employee ? getPrivateInfo(employee.id, signal) : Promise.resolve(null)),
		[employee?.id]
	)

	const siteCountry = employee?.siteCountryCode

	const hasCurrent = schedules?.some(s => s.effectiveFrom <= todayIso())
	const nextStart = schedules?.map((s) => s.effectiveFrom).sort()[0] ?? null

	async function saveProfile(changes: Partial<UpdateProfileRequest>): Promise<void> {
		if (!employee || !privateInfo) return
		const request: UpdateProfileRequest = buildProfileRequest({ preferredName: employee.preferredName, languages: employee.languages, privateInfo: privateInfo }, changes)
		await updateProfile(employee.id, request)
		reloadPrivate()
		setEditing(null)
	}

	return (
		<div className="mx-auto max-w-2xl px-6 py-10">
			<Link to="/employees" className="text-sm font-medium text-sky-700 hover:underline">
				Retour à l'annuaire
			</Link>

			{success && (
				<div className="mt-6">
					<SuccessBanner message={success} dismissible onDismiss={() => setSuccess(null)} />
				</div>
			)}

			{idInvalide ? (
				<div className="mt-6">
					<ErrorBanner message="Employé introuvable" />
				</div>
			) : loading ? (
				<p className="mt-8 text-sm text-slate-500">Chargement...</p>
			) : error ? (
				<div className="mt-6">
					<ErrorBanner message={error} />
				</div>
			) : (
				employee && me && (
					<>
						<section className="mt-6 overflow-hidden rounded-2xl border border-edge bg-white p-6 shadow-sm shadow-slate-200/50">
							{!employee.isActive && (
								<div role="note" className="rounded-lg border border-slate-200 bg-slate-50 px-4 py-3 mb-6">
									<p className="font-medium text-sm text-slate-800">
										Compte désactivé.
									</p>
									<p className="text-sm text-slate-800">
										Cet employé ne peut plus se connecter et n'apparaît plus dans l'annuaire.
									</p>
								</div>
							)}
							
							{/* Rangée du haut : photo, nom, action */}
							<div className="flex flex-wrap items-center gap-5">
								<EmployeePhoto
									photoUrl={employee.photoUrl}
									firstName={employee.firstName}
									lastName={employee.lastName}
									preferredName={employee.preferredName}
									size="xl"
								/>
								<div className="min-w-0">
									<h1 className="text-3xl font-semibold tracking-tight text-slate-900">
										{displayName(employee)}
									</h1>
									<p className="mt-1 text-sm text-slate-500">{employee.jobTitle || "-"}</p>
								</div>
								<div className="ml-auto flex gap-3">
									{employee.canManage &&
										<Link
											to={`/employees/${employee.id}/schedule`}
											className={`${secondaryButton} inline-flex items-center gap-2`}
										>
											<ScheduleOutlined fontSize="small" />Horaire
										</Link>
									}
									{canDeclare &&
										<button
											type="button"
											className={secondaryButton}
											onClick={() => {
												setFormRun((n) => n + 1)
												setDeclareLeaveOpen(true)
											}}
										>
											Déclarer un congé maladie
										</button>
									}
								</div>
							</div>

							{employee.canManage && schedules && !hasCurrent && (
								<p role="note" className="rounded-lg border border-amber-200 bg-amber-50 px-4 py-3 mt-6 text-sm text-amber-800">
									{nextStart
										? `Aucun horaire en vigueur avant le ${formatDate(nextStart)}. `
										: "Aucun horaire défini. "
									}
									<Link to={`/employees/${employee.id}/schedule`} className={`${textLink} text-amber-800 underline`}>
										Définir l'horaire
									</Link>
								</p>
							)}

							{/* Informations, sous la rangée */}
							<dl className="mt-8 grid gap-4 text-sm sm:grid-cols-2">
								<div>
									<dt className="font-medium text-slate-500">Email</dt>
									<dd className="text-slate-900">{employee.email}</dd>
								</div>
								<div>
									<dt className="font-medium text-slate-500">Département</dt>
									<dd className="text-slate-900">{DEPARTEMENT_LABELS[employee.departement]}</dd>
								</div>
								<div>
									<dt className="font-medium text-slate-500">Téléphone</dt>
									<dd className="text-slate-900"><WorkPhones workPhone={employee.workPhone} siteMainPhoneNumber={employee.siteMainPhoneNumber} phoneExtension={employee.phoneExtension}/></dd>
								</div>
								<div>
									<dt className="font-medium text-slate-500">Manager</dt>
									<dd className="text-slate-900">
										{employee.managerFirstName && employee.managerLastName
											? `${employee.managerFirstName} ${employee.managerLastName}`
											: "-"}
									</dd>
								</div>
								<div>
									<dt className="font-medium text-slate-500">Local</dt>
									<dd className="text-slate-900">{employee.officeLocation ?? "—"}</dd>
								</div>
								<div>
									<dt className="font-medium text-slate-500">Langues</dt>
									<dd className="text-slate-900">{employee.languages.length === 0 ? "—" : employee.languages.map(l => LANGUAGE_LABELS[l]).join(", ")}</dd>
								</div>
								<div className="col-span-2">
									<dt className="font-medium text-slate-500">Ancienneté</dt>
									<dd className="text-slate-900">{formatHireDate(employee.hireDate)}</dd>
								</div>
							</dl>
						</section>

						{employee.canAdminister &&
							<AccountSection employeeId={employee.id} employeeName={displayName(employee)} onActiveChanged={(value) => setEmployee((e) => e === null ? null :({ ...e, isActive: value }))} isSelf={employee.id === me.employeeId} />
						}

						{employee.canManage &&
							<LeavesSection employeeId={employee.id} />
						}

						{privateInfo?.details && siteCountry && (
							<div className="w-full mt-4 overflow-hidden rounded-2xl border border-edge bg-white p-6 shadow-sm shadow-slate-200/50">
								<button
									type="button"
									onClick={() => setPrivateOpen((value) => !value)}
									aria-expanded={privateOpen}
									aria-controls="private-sections"
									className={`w-full flex justify-between items-center ${sectionTitle}`}
								>
									Informations personnelles
									<span className={`inline-flex transition-transform duration-200 ${privateOpen ? "rotate-180" : ""}`}>
										<ExpandMoreOutlined fontSize="small" />
									</span>
								</button>

								{privateOpen && (
									<div id="private-sections" className="mt-4 space-y-6">
										<section className={`${sectionClass} mt-6`}>
											<SectionHeader title="Coordonnées personnelles" modificationType="personal" showButton={editing === null} onEdit={() => setEditing("personal")} />
											{editing === "personal"
												? <PersonalForm details={privateInfo.details} siteCountry={siteCountry} onSave={saveProfile} onCancel={() => setEditing(null)} />
												: <PersonalDetails me={me} details={privateInfo.details} />
											}
										</section>
										
										<section className={`${sectionClass} mt-6`}>
											<SectionHeader title="Contacts d'urgence" modificationType="contacts" showButton={editing === null} onEdit={() => setEditing("contacts")} />
											{editing === "contacts"
												? <ContactsForm contacts={privateInfo.emergencyContacts} defaultCountry={siteCountry} onSave={saveProfile} onCancel={() => setEditing(null)} />
												: <EmergencyContacts me={me} contacts={privateInfo.emergencyContacts} />
											}
										</section>
									</div>
								)}
							</div>
						)}
						{privateInfo && privateInfo.details === null && (
							<section className={`${sectionClass} mt-4`}>
								<SectionHeader title="Contacts d'urgence" modificationType="contacts" showButton={false} />
								<EmergencyContacts me={me} contacts={privateInfo.emergencyContacts} />
							</section>
						)}
					</>
				)
			)}
			{employee &&
				<DeclareSickLeaveDialog
					key={formRun}
					open={declareLeaveOpen}
					employee={employee}
					onClose={() => setDeclareLeaveOpen(false)}
					onDeclared={(leave) => {
						setDeclareLeaveOpen(false)
						setSuccess(`Congé maladie déclaré pour ${displayName(employee)}, ${formatRange(leave.startDate, leave.endDate)}.`)
					}}
				/>
			}
		</div>
	)
}
