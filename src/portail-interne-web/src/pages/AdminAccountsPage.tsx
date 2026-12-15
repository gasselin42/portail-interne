import { useState } from "react"
import { Link } from "react-router-dom"
import WarningAmber from "@mui/icons-material/WarningAmber"
import { ContactPage } from "@mui/icons-material"
import { listAccounts, setAccountActive, DEPARTEMENT_LABELS, type AccountListItem } from "../api/admin"
import { RoleBadge } from "../components/accounts/RoleBadge"
import { ErrorBanner } from "../components/feedback/Banner"
import { primaryButton, rowIconButton } from "../ui/buttons"
import { PageHeader } from "../components/common/PageHeader"
import { SearchBar } from "../components/common/SearchBar"
import { useAsync } from "../hooks/useAsync"
import { AccountActiveToggle } from "../components/accounts/AccountActiveToggle"

export function AdminAccountsPage() {
	const [search, setSearch] = useState("")
	const [query, setQuery] = useState("")
	const [searchRun, setSearchRun] = useState(0)
	const [actionError, setActionError] = useState<string | null>(null)
	const [togglingId, setTogglingId] = useState<number | null>(null)

	const { data, error, loading, retry, setData } = useAsync((signal) => listAccounts(query || undefined, signal), [query, searchRun])
	const accounts = data ?? []

	function handleSearch() {
		setActionError(null)
		setQuery(search.trim())
		setSearchRun((n) => n + 1)
	}

	async function handleToggle(account: AccountListItem, next: boolean) {
		setActionError(null)
		setTogglingId(account.userAccountId)
		try {
			await setAccountActive(account.userAccountId, next)
			setData((prev) =>
				prev.map((a) =>
					a.userAccountId === account.userAccountId
						? { ...a, accountIsActive: next, employeeIsActive: next }
						: a,
				),
			)
		} catch (e) {
			setActionError(e instanceof Error ? e.message : "Impossible de modifier le compte")
		} finally {
			setTogglingId(null)
		}
	}

	return (
		<div className="mx-auto max-w-6xl px-6 py-10">
			<PageHeader
				eyebrow="Administration"
				title="Comptes"
				description="Gère les accès et l'activation des employés."
				actions={
					<Link to="/admin/employees/new" className={primaryButton}>
						Crée un employé
					</Link>
				}
			/>

			<SearchBar
				value={search}
				onChange={setSearch}
				onSubmit={handleSearch}
				label="Rechercher un compte"
				placeholder="Nom, email, poste, rôle, département…"
			/>

			{actionError &&
				<ErrorBanner message={actionError} dismissible onDismiss={() => setActionError(null)} />
			}

			<section className="overflow-hidden rounded-2xl border border-edge bg-white shadow-sm shadow-slate-200/50">
				{error ? (
					<div className="p-4">
						<ErrorBanner message={error} onRetry={retry} />
					</div>
				) : loading ? (
					<p className="px-6 py-12 text-center text-sm text-slate-500">Chargement des comptes...</p>
				) : accounts.length === 0 ? (
					<p className="px-6 py-12 text-center text-sm text-slate-500">
						{`Aucun compte ne correspond à « ${query} »`}
					</p>
				) : (
					<div className="overflow-x-auto">
						<table className="w-full min-w-[720px] border-collapse text-left">
							<thead>
								<tr className="border-b border-divider bg-slate-50/80">
									<th className="px-5 py-3.5 text-xs font-semibold tracking-wide text-slate-500 uppercase">
										Nom
									</th>
									<th className="px-5 py-3.5 text-xs font-semibold tracking-wide text-slate-500 uppercase">
										Prénom
									</th>
									<th className="px-5 py-3.5 text-xs font-semibold tracking-wide text-slate-500 uppercase">
										Email
									</th>
									<th className="px-5 py-3.5 text-xs font-semibold tracking-wide text-slate-500 uppercase">
										Rôle
									</th>
									<th className="px-5 py-3.5 text-xs font-semibold tracking-wide text-slate-500 uppercase">
										Département
									</th>
									<th className="px-5 py-3.5 text-xs font-semibold tracking-wide text-slate-500 uppercase">
										Actif
									</th>
									<th className="w-0 px-5 py-3.5 text-xs font-semibold tracking-wide whitespace-nowrap text-slate-500 uppercase">
										Actions
									</th>
								</tr>
							</thead>
							<tbody>
								{accounts.map((account) => (
									<tr
										key={account.userAccountId}
										className="border-b border-divider transition last:border-b-0 hover:bg-slate-50/70"
									>
										<td className="px-5 py-3.5 text-sm font-medium text-slate-900">
											{account.lastName}
										</td>
										<td className="px-5 py-3.5 text-sm text-slate-700">{account.firstName}</td>
										<td className="px-5 py-3.5 text-sm text-slate-600">{account.email}</td>
										<td className="px-5 py-3.5">
											<RoleBadge role={account.role} />
										</td>
										<td className="px-5 py-3.5 text-sm text-slate-600">
											{DEPARTEMENT_LABELS[account.departement]}
										</td>
										<td className="px-5 py-3.5">
											<AccountActiveToggle
												label={`Compte de ${account.firstName} ${account.lastName} actif`}
												checked={account.accountIsActive}
												disabled={togglingId === account.userAccountId}
												onChange={(next) => handleToggle(account, next)}
											/>
										</td>
										<td className="w-0 px-5 py-3.5 whitespace-nowrap">
											<div className="flex items-center gap-2">
												<Link
													to={`/employees/${account.employeeId}`}
													title="Voir la fiche"
													aria-label={`Voir la fiche de ${account.firstName} ${account.lastName}`}
													className={rowIconButton}
												>
													<ContactPage fontSize="small" />
												</Link>
												{account.mustChangePassword && (
													<span
														title="Mot de passe temporaire à changer"
														className="inline-flex text-amber-500"
													>
														<WarningAmber fontSize="small" />
													</span>
												)}
											</div>
										</td>
									</tr>
								))}
							</tbody>
						</table>
					</div>
				)}
			</section>
		</div>
	)
}
