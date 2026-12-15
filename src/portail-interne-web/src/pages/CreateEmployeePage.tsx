import { useEffect, useRef, useState, type SubmitEvent } from "react"
import { Link, useNavigate, useParams } from "react-router-dom"
import {
	createEmployee,
	Role,
	type RoleId,
	Departement,
	type DepartementId,
	DEPARTEMENT_LABELS,
	getAdminEmployee,
	updateEmployee,
	ROLE_LABELS,
} from "../api/admin"
import { ErrorBanner } from "../components/feedback/Banner"
import { TemporaryPasswordDialog } from "../components/dialogs/TemporaryPasswordDialog"
import { EmployeeCombobox } from "../components/employees/EmployeeCombobox"
import { focusRing, primaryButton, secondaryButton } from "../ui/buttons"
import type { EmployeeOption } from "../api/employees"
import { inputClass, labelClass } from "../ui/fields"
import { PageHeader } from "../components/common/PageHeader"
import { AVATAR_SIZES } from "../ui/avatar"
import { EmployeePhoto } from "../components/employees/EmployeePhoto"
import { useAsync } from "../hooks/useAsync"
import { listSites } from "../api/sites"
import { useSession } from "../session/useSession"
import { isGlobalAdmin } from "../session/permission"
import { PhoneInput } from "../components/common/PhoneInput"
import { formatPhone } from "../utils/phone"

const EMAIL_PATTERN = /^[^\s@]+@[^\s@]+\.[^\s@]+$/

export function CreateEmployeePage() {
	const [firstName, setFirstName] = useState<string>("")
	const [lastName, setLastName] = useState<string>("")
	const [email, setEmail] = useState<string>("")
	const [departement, setDepartement] = useState<DepartementId | null>(null)
	const [officeLocation, setOfficeLocation] = useState<string>("")
	const [role, setRole] = useState<RoleId | null>(null)
	const [jobTitle, setJobTitle] = useState<string>("")
	const [leaveDays, setLeaveDays] = useState(20)
	const [workPhone, setWorkPhone] = useState<string>("")
	const [phoneExtension, setPhoneExtension] = useState<string>("")
	const [manager, setManager] = useState<EmployeeOption | null>(null)
	const [hireDate, setHireDate] = useState<string>("")

	const [photo, setPhoto] = useState<File | null>(null)
	const [photoPreview, setPhotoPreview] = useState<string | null>(null)
	const [existingPhotoUrl, setExistingPhotoUrl] = useState<string | null>(null)
	const [photoError, setPhotoError] = useState<string | null>(null)
	
	const [enCours, setEnCours] = useState<boolean>(false)
	const [erreur, setErreur] = useState<string | null>(null)
	const errorRef = useRef<HTMLDivElement>(null)
	
	const [createdId, setCreatedId] = useState<number | null>(null)
	const [temporaryPassword, setTemporaryPassword] = useState<string>("")
	const [passwordDialogOpen, setPasswordDialogOpen] = useState(false)
	
	const { me } = useSession()
	const canChooseSite = isGlobalAdmin(me)
	const canGrantGlobalAdmin = isGlobalAdmin(me)
	const roleOptions = Object.values(Role).filter((id) => canGrantGlobalAdmin || id !== Role.GlobalAdmin)
	const [siteId, setSiteId] = useState<number | null>(() => (isGlobalAdmin(me) ? null : (me?.siteId ?? null)))
	const [originalSiteId, setOriginalSiteId] = useState<number | null>(null)
	const siteChanged = originalSiteId !== null && siteId !== originalSiteId

	const { id } = useParams()
	const employeeId = id ? Number(id) : null
	const enEdition = employeeId !== null
	const isSelf = enEdition && employeeId === me?.employeeId

	const navigate = useNavigate()
	const photoInputRef = useRef<HTMLInputElement>(null)

	const sites = useAsync((signal) => listSites(signal), [])
	const site = sites.data?.find((s) => s.id === siteId)
	const workPhoneCountry = (site?.countryCode ?? me?.siteCountryCode ?? "CA")

	useEffect(() => {
		if (!enEdition || employeeId === null) return

		getAdminEmployee(employeeId)
			.then((employee) => {
				setFirstName(employee.firstName)
				setLastName(employee.lastName)
				setEmail(employee.email)
				setDepartement(employee.departement)
				setOfficeLocation(employee.officeLocation ?? "")
				setRole(employee.role)
				setJobTitle(employee.jobTitle)
				setWorkPhone(employee.workPhone ?? "")
				setPhoneExtension(employee.phoneExtension ?? "")
				setLeaveDays(employee.annualLeaveDays)
				setSiteId(employee.siteId)
				setOriginalSiteId(employee.siteId)
				setHireDate(employee.hireDate)
				setManager(
					employee.managerId !== null
						? {
								id: employee.managerId,
								firstName: employee.managerFirstName ?? "",
								lastName: employee.managerLastName ?? "",
							}
						: null,
				)
				setExistingPhotoUrl(employee.photoUrl)
			})
			.catch((e) => setErreur(e instanceof Error ? e.message : "Employé introuvable"))
	}, [enEdition, employeeId])

	useEffect(() => {
		if (erreur) errorRef.current?.focus()
	}, [erreur])

	async function handleSubmit(e: SubmitEvent<HTMLFormElement>) {
		e.preventDefault()
		setErreur(null)

		try {
			if (firstName.trim() === "") {
				setErreur("Veuillez inscrire un prénom")
				return
			} else if (lastName.trim() === "") {
				setErreur("Veuillez inscrire un nom")
				return
			} else if (!EMAIL_PATTERN.test(email.trim())) {
				setErreur("Veuillez saisir un email valide")
				return
			} else if (departement === null) {
				setErreur("Veuillez choisir un département")
				return
			} else if (role === null) {
				setErreur("Veuillez choisir un rôle")
				return
			} else if (leaveDays < 0 || leaveDays > 60) {
				setErreur("Veuillez choisir entre 0 et 60 jours de congé")
				return
			} else if (siteId === null) {
				setErreur("Veuillez choisir un site")
				return
			}


			setEnCours(true)

			if (enEdition && employeeId !== null) {
				await updateEmployee(
					employeeId,
					{
						firstName,
						lastName,
						departement,
						officeLocation,
						role,
						jobTitle,
						workPhone,
						phoneExtension,
						managerId: manager?.id,
						leaveDays,
						siteId: siteId!,
						hireDate
					},
					photo,
				)
				navigate(`/employees/${employeeId}`)
				return
			}

			const data = await createEmployee(
				{
					firstName,
					lastName,
					email,
					departement: departement,
					officeLocation,
					role: role,
					jobTitle,
					workPhone,
					phoneExtension,
					managerId: manager?.id,
					leaveDays,
					siteId: siteId!,
					hireDate
				},
				photo,
			)

			setCreatedId(data.employeeId)
			setTemporaryPassword(data.temporaryPassword)
			setPasswordDialogOpen(true)
		} catch (e) {
			setErreur(e instanceof Error ? e.message : "Erreur à la création du compte")
		} finally {
			setEnCours(false)
		}
	}

	function handlePhoto(file: File | undefined) {
		setPhotoError(null)

		if (!file) {
			setPhoto(null)
			setPhotoPreview(null)
			return
		}

		if (!["image/jpeg", "image/png", "image/webp"].includes(file.type)) {
			setPhotoError("Format non supporté : choisis une image JPEG, PNG ou WebP.")
			if (photoInputRef.current) photoInputRef.current.value = ""
			return
		}
		
		if (file.size > 2 * 1024 * 1024) {
			setPhotoError("L'image ne doit pas dépasser 2 Mo.")
			if (photoInputRef.current) photoInputRef.current.value = ""
			return
		}
		
		if (photoPreview) URL.revokeObjectURL(photoPreview)
		setPhoto(file)
		setPhotoPreview(URL.createObjectURL(file))
	}

	function handleRemovePhoto() {
		if (photoPreview) URL.revokeObjectURL(photoPreview)
		setPhoto(null)
		setPhotoPreview(null)
		setPhotoError(null)
		if (photoInputRef.current) photoInputRef.current.value = ""
	}

	function slugify(value: string): string {
		return value
			.normalize("NFD")
			.replace(/\p{M}/gu, "")
			.toLowerCase()
			.replace(/[^a-z0-9]+/g, "")
	}

	function buildEmail(firstName: string, lastName: string): string {
		const prenom = slugify(firstName)
		const nom = slugify(lastName)
		if (!prenom || !nom) return ""
		return `${prenom}.${nom}@portail.local`
	}

	return (
		<div className="mx-auto max-w-2xl px-6 py-10">
			<PageHeader
				eyebrow="Administration"
				title={enEdition ? "Modifier l'employé" : "Nouvel employé"}
				description={enEdition 
					? "Modifie les informations de l'employé." 
					: "Crée un employé et noter le mot de passe temporaire."
				}
				actions={
					enEdition ? (
						<Link to={`/employees/${employeeId}`} className={secondaryButton}>
							Retour à la fiche
						</Link>
					) : (
						<Link to="/admin/accounts" className={secondaryButton}>
							Retour aux comptes
						</Link>
					)
				}
			/>

			<div ref={errorRef} tabIndex={-1} className="outline-none">
				{erreur && <ErrorBanner message={erreur} dismissible onDismiss={() => setErreur(null)} />}
			</div>

			<section className="overflow-hidden rounded-2xl border border-edge bg-white p-6 shadow-sm shadow-slate-200/50">
				<form noValidate onSubmit={handleSubmit} className="space-y-5">
					<p className="text-sm text-slate-500">
						Les champs marqués d’un <span className="text-red-600">*</span> sont obligatoires.
					</p>
					<div>
						<label htmlFor="photo" className={labelClass}>
							Photo
						</label>
						<div className="flex items-center gap-4">
							{photoPreview ? (
								<img src={photoPreview} alt="" className={`${AVATAR_SIZES["lg"].box} h-16 w-16 rounded-full object-cover`} />
							) : (
								<EmployeePhoto
									photoUrl={existingPhotoUrl}
									firstName={firstName}
									lastName={lastName}
									size="lg"
								/>
							)}
							<div className="min-w-0 flex-1">
								<div className="flex items-center gap-3">
									<input
										id="photo"
										type="file"
										ref={photoInputRef}
										accept="image/jpeg,image/png,image/webp"
										onChange={(e) => handlePhoto(e.target.files?.[0])}
										aria-describedby={photoError ? "photo-hint photo-error" : "photo-hint"}
										className={`block w-full text-sm text-slate-600 file:mr-4 file:rounded-lg file:border file:border-edge file:bg-white file:px-4 file:py-2 file:text-sm file:font-medium file:text-slate-700 file:cursor-pointer file:shadow-sm file:transition hover:file:bg-slate-100 ${focusRing}`}
									/>
									{photo && (
										<button
											type="button"
											onClick={handleRemovePhoto}
											className={`shrink-0 text-sm text-slate-500 transition hover:text-red-600 ${focusRing}`}
										>
											Retirer
										</button>
									)}
								</div>

								<p id="photo-hint" className="mt-1.5 text-xs text-slate-500">
									JPEG, PNG ou WebP, 2 Mo maximum.
								</p>

								{photoError && (
									<p id="photo-error" role="alert" className="mt-1.5 text-sm text-red-600">
										{photoError}
									</p>
								)}
							</div>
						</div>
					</div>
					<div className="grid gap-5 sm:grid-cols-2">
						<div>
							<label
								htmlFor="firstName"
								className={labelClass}
							>
								Prénom
								<span className="ml-0.5 text-red-600" aria-hidden="true">
									*
								</span>
							</label>
							<input
								id="firstName"
								type="text"
								required
								value={firstName}
								onChange={(e) => {
									const next = e.target.value
									setFirstName(next)
									if (!enEdition) setEmail(buildEmail(next, lastName))
								}}
								className={inputClass}
							/>
						</div>
						<div>
							<label htmlFor="lastName" className={labelClass}>
								Nom
								<span className="ml-0.5 text-red-600" aria-hidden="true">
									*
								</span>
							</label>
							<input
								id="lastName"
								type="text"
								required
								value={lastName}
								onChange={(e) => {
									const next = e.target.value
									setLastName(next)
									if (!enEdition) setEmail(buildEmail(firstName, next))
								}}
								className={inputClass}
							/>
						</div>
					</div>

					<div className="grid gap-5 sm:grid-cols-2">
						<div>
							<label htmlFor="email" className={labelClass}>
								Email
								<span className="ml-0.5 text-red-600" aria-hidden="true">
									*
								</span>
							</label>
							<input
								id="email"
								type="email"
								required
								value={email}
								readOnly={enEdition}
								onChange={(e) => setEmail(e.target.value)}
								className={`${inputClass}`}
							/>
						</div>
						<div>
							<label htmlFor="site" className={labelClass}>
								Site
								<span className="ml-0.5 text-red-600" aria-hidden="true">
									*
								</span>
							</label>
							<select
								id="site"
								required
								disabled={sites.loading || !canChooseSite}
								value={siteId ?? ""}
								onChange={(e) => {
									setSiteId(e.target.value === "" ? null : Number(e.target.value))
									setManager(null)
								}}
								aria-describedby={!canChooseSite ? "site-help" : siteChanged ? "site-warning" : undefined}
								className={inputClass}
							>
								<option value="">{sites.loading ? "Chargement…" : "Choisir…"}</option>
								{(sites.data ?? []).map((site) => (
									<option key={site.id} value={site.id}>
										{site.name}
									</option>
								))}
							</select>
							{!canChooseSite && (
								<p id="site-help" className="mt-1 text-xs text-slate-500">
									Seul un Admin global peut choisir un autre site.
								</p>
							)}
							{siteChanged && (
								<p id="site-warning" className="mt-1 text-xs text-amber-700">
									Changer de site retire le manager de cet employé. S'il gère d'autres employés, réassigne-les d'abord.
								</p>
							)}
							{sites.error && <p className="mt-1 text-xs text-red-600">{sites.error}</p>}
						</div>
					</div>

					<div className="grid gap-5 sm:grid-cols-2">
						<div>
							<label
								htmlFor="departement"
								className={labelClass}
							>
								Département
								<span className="ml-0.5 text-red-600" aria-hidden="true">
									*
								</span>
							</label>
							<select
								id="departement"
								required
								value={departement ?? ""}
								onChange={(e) =>
									setDepartement(
										e.target.value === "" ? null : (Number(e.target.value) as DepartementId),
									)
								}
								className={inputClass}
							>
								<option value="">Choisir…</option>
								{Object.entries(Departement).map(([, id]) => (
									<option key={id} value={id}>
										{DEPARTEMENT_LABELS[id]}
									</option>
								))}
							</select>
						</div>
						<div>
							<label htmlFor="role" className={labelClass}>
								Rôle
								<span className="ml-0.5 text-red-600" aria-hidden="true">
									*
								</span>
							</label>
							<select
								id="role"
								aria-describedby={isSelf ? "self-alert" : ""}
								required
								disabled={isSelf}
								value={role ?? ""}
								onChange={(e) =>
									setRole(e.target.value === "" ? null : (Number(e.target.value) as RoleId))
								}
								className={inputClass}
							>
								<option value="">Choisir…</option>
								{roleOptions.map((id) => (
									<option key={id} value={id}>
										{ROLE_LABELS[id]}
									</option>
								))}
							</select>
							{isSelf && (
								<p id="self-alert" className="mt-1 text-xs text-slate-500">
									Un autre admin doit changer ton rôle.
								</p>
							)}
						</div>
					</div>

					<div className="grid gap-5 sm:grid-cols-[1fr_10rem]">
						<div>
							<label htmlFor="jobTitle" className={labelClass}>
								Titre de poste
							</label>
							<input
								id="jobTitle"
								type="text"
								value={jobTitle}
								onChange={(e) => setJobTitle(e.target.value)}
								className={inputClass}
							/>
						</div>
						<div>
							<label htmlFor="annualLeaveDays" className={labelClass}>
								Congés par année
							</label>
							<input
								id="annualLeaveDays"
								type="number"
								min={0} max={60}
								value={leaveDays}
								onChange={(e) => setLeaveDays(Number(e.target.value))}
								className={inputClass}
							/>
						</div>
					</div>

					<div className="grid gap-5 sm:grid-cols-2">
						<div>
							<label htmlFor="officeLocation" className={labelClass}>
								Local
							</label>
							<input
								id="officeLocation"
								type="text"
								value={officeLocation}
								onChange={(e) => setOfficeLocation(e.target.value)}
								className={inputClass}
							/>
						</div>
						<div>
							<label htmlFor="hireDate" className={labelClass}>
								Date d'embauche
								<span className="ml-0.5 text-red-600" aria-hidden="true">
									*
								</span>
							</label>
							<input
								id="hireDate"
								type="date"
								required
								min="1950-01-01"
								value={hireDate}
								onChange={(e) => setHireDate(e.target.value)}
								className={inputClass}
							/>
						</div>
					</div>

					<div>
						<div className="grid grid-cols-[1fr_6rem] gap-3">
							<div>
								<label htmlFor="workPhone" className={labelClass}>
									Ligne directe
								</label>
								<PhoneInput id="workPhone" key={`${workPhoneCountry}-${originalSiteId ?? "nouveau"}`} value={workPhone} defaultCountry={workPhoneCountry} onChange={setWorkPhone} />
							</div>
							<div>
								<label htmlFor="phoneExtension" className={labelClass}>
									Poste
								</label>
								<input
									id="phoneExtension"
									type="text"
									inputMode="numeric"
									maxLength={6}
									value={phoneExtension}
									onChange={(e) => setPhoneExtension(e.target.value)}
									className={inputClass}
								/>
							</div>
						</div>
						{site && (
							<p className="mt-1.5 text-xs text-slate-500">
								{site.mainPhoneNumber
									? `Le poste se compose au numéro principal du site, ${formatPhone(site.mainPhoneNumber, workPhoneCountry)}, et non à la ligne directe.`
									: "Le site n'a pas de numéro principal : le poste s'affichera seul."}
							</p>
						)}
					</div>

					<div>
						<div>
							<label htmlFor="manager" className={labelClass}>
								Manager
							</label>
							<EmployeeCombobox
								id="manager"
								value={manager}
								onChange={setManager}
								excludeTeamOf={employeeId ?? undefined}
								siteId={siteId ?? undefined}
								clearLabel="Retirer le manager"
							/>
						</div>
					</div>

					<button type="submit" disabled={enCours} className={`${primaryButton} w-full`}>
						{enCours ? "Enregistrement..." : enEdition ? "Enregistrer" : "Créer l'employé"}
					</button>
				</form>
			</section>
			<TemporaryPasswordDialog
				key={temporaryPassword}
				open={passwordDialogOpen}
				title="Compte créé"
				password={temporaryPassword}
				employeeName={`${firstName} ${lastName}`}
				onClose={() => {
					navigate(`/employees/${createdId}`)
				}}
				closeLabel="Voir sa fiche"
			/>
		</div>
	)
}
