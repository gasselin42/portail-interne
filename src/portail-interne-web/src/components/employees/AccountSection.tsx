import { useState } from "react"
import { Link } from "react-router-dom"
import { getAdminEmployee, resetAccountPassword, setAccountActive } from "../../api/admin"
import { useAsync } from "../../hooks/useAsync"
import { sectionTitle } from "../../ui/fields"
import { AccountActiveToggle } from "../accounts/AccountActiveToggle"
import { RoleBadge } from "../accounts/RoleBadge"
import { ErrorBanner } from "../feedback/Banner"
import { Edit, LockReset, WarningAmber } from "@mui/icons-material"
import { smallSecondaryButton, textLink } from "../../ui/buttons"
import { ConfirmDialog } from "../dialogs/ConfirmDialog"
import type { EmployeeEdition } from "../../api/employees"
import { TemporaryPasswordDialog } from "../dialogs/TemporaryPasswordDialog"

type Props = {
	employeeId: number
	employeeName: string
	onActiveChanged: (isActive: boolean) => void
	isSelf: boolean
}

export function AccountSection({ employeeId, employeeName, onActiveChanged, isSelf } : Props) {
	const [toggling, setToggling] = useState(false)
	const [resetting, setResetting] = useState(false)
	const [confirmOpen, setConfirmOpen] = useState(false)
	const [actionError, setActionError] = useState<string | null>(null)
	const [temporaryPassword, setTemporaryPassword] = useState<string | null>(null)
	const [passwordDialogOpen, setPasswordDialogOpen] = useState(false)

	const { data: employee, loading, error, retry, setData } = useAsync(
		(signal) => getAdminEmployee(employeeId, signal),
		[employeeId]
	)

	const resetMessage = employee
		? `Un mot de passe temporaire sera généré pour ${employeeName}. Son mot de passe actuel ne fonctionnera plus, et ${employee.firstName} devra en choisir un nouveau à sa prochaine connexion.`
		: ""

	async function handleToggle(account: EmployeeEdition, next: boolean) {
		setActionError(null)
		setToggling(true)
		try {
			await setAccountActive(account.userAccountId, next)
			setData((d) => ({ ...d, isActive: next, accountIsActive: next }))
			onActiveChanged(next)
		} catch (e) {
			setActionError(e instanceof Error ? e.message : "Impossible de modifier le compte")
		} finally {
			setToggling(false)
		}
	}

	async function handleResetPassword(account: EmployeeEdition) {
		setActionError(null)
		setTemporaryPassword(null)
		setPasswordDialogOpen(false)
		setResetting(true)
		try {
			const data = await resetAccountPassword(account.userAccountId)
			setTemporaryPassword(data.temporaryPassword)
			setData((d) => ({ ...d, mustChangePassword: true }))
		} catch (e) {
			setActionError(e instanceof Error ? e.message : "Impossible de réinitialiser le mot de passe")
		} finally {
			setResetting(false)
		}
	}

	return (
		<div className="w-full mt-4 overflow-hidden rounded-2xl border border-edge bg-white p-6 shadow-sm shadow-slate-200/50">
			<div className="flex items-center justify-between gap-3">
				<h2 className={sectionTitle}>Compte</h2>
				<Link to={`/admin/employees/${employeeId}/edit`} className={`${textLink} inline-flex items-center gap-1`}>
					<Edit fontSize="small" aria-hidden="true" />
					Modifier l'employé
				</Link>
			</div>
			
			{actionError &&
				<ErrorBanner message={actionError} dismissible onDismiss={() => setActionError(null)} />
			}
			
			{error ? (
				<div className="mt-6">
					<ErrorBanner message={error} onRetry={retry} />
				</div>
			) : loading ? (
				<p className="mt-8 text-sm text-slate-500">Chargement...</p>
			) : employee && (
				<dl className="mt-4 divide-y divide-divider text-sm">
					<div className="flex flex-wrap items-center justify-between gap-2 py-3 last:pb-0">
						<dt className="font-medium text-slate-500">Rôle</dt>
						<dd><RoleBadge role={employee.role} /></dd>
					</div>

					{!isSelf && (
						<>
							<div className="flex flex-wrap items-center justify-between gap-2 py-3 last:pb-0">
								<dt className="font-medium text-slate-500">Compte</dt>
								<dd className="flex items-center gap-3">
									<span className={employee.accountIsActive ? "text-slate-900" : "text-slate-600"}>
										{employee.accountIsActive ? "Actif" : "Désactivé"}
									</span>
									<AccountActiveToggle
										label={`Compte de ${employeeName} actif`}
										checked={employee.accountIsActive}
										disabled={toggling}
										onChange={(next) => handleToggle(employee, next)}
										size="sm"
									/>
								</dd>
							</div>

							<div className="flex flex-wrap items-center justify-between gap-2 py-3 last:pb-0">
								<dt className="font-medium text-slate-500">Mot de passe</dt>
								<dd className="flex items-center gap-3">
									{employee.mustChangePassword &&
										<span className="inline-flex items-center gap-1 text-amber-600">
											<WarningAmber fontSize="small" aria-hidden="true" />
											Temporaire
										</span>
									}
									<button
										type="button"
										disabled={resetting}
										onClick={() => setConfirmOpen(true)}
										className={smallSecondaryButton}
									>
										<LockReset fontSize="small" aria-hidden="true" />
										{resetting ? "Réinitialisation…" : "Réinitialiser"}
									</button>
								</dd>
							</div>
						</>
					)}
				</dl>
			)}

			{employee &&
				<>
					<ConfirmDialog
						open={confirmOpen}
						title="Réinitialiser le mot de passe ?"
						message={resetMessage}
						confirmLabel="Réinitialiser"
						busyLabel="Réinitialisation…"
						onConfirm={async () => { await handleResetPassword(employee); setConfirmOpen(false) }}
						onClose={() => setConfirmOpen(false)}
						onAfterClose={() => {
							if (temporaryPassword) setPasswordDialogOpen(true)
						}}
					/>
					<TemporaryPasswordDialog
						key={temporaryPassword ?? "aucun"}
						open={passwordDialogOpen}
						password={temporaryPassword ?? ""}
						employeeName={employeeName}
						onClose={() => {
							setPasswordDialogOpen(false)
						}}
						onAfterClose={() => {
							setTemporaryPassword(null)
						}}
					/>
				</>
			}
		</div>
	)
}