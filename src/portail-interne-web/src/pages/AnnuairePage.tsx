import { useState } from "react"
import { Link, useSearchParams } from "react-router-dom"
import { DEPARTEMENT_LABELS } from "../api/admin"
import { listEmployees } from "../api/employees"
import { ErrorBanner } from "../components/feedback/Banner"
import { ContactPage } from "@mui/icons-material"
import { rowIconButton } from "../ui/buttons"
import { PageHeader } from "../components/common/PageHeader"
import { SearchBar } from "../components/common/SearchBar"
import { useAsync } from "../hooks/useAsync"
import { listSites } from "../api/sites"
import { inputClass } from "../ui/fields"
import { WorkPhones } from "../components/employees/WorkPhones"
import { displayName } from "../utils/names"
import { LANGUAGE_LABELS } from "../utils/languages"

export function AnnuairePage() {
	const [searchParams, setSearchParams] = useSearchParams()
	const [search, setSearch] = useState("")
	const [query, setQuery] = useState("")
	const [searchRun, setSearchRun] = useState(0)

	let siteId: number | undefined = Number(searchParams.get("site"))
	if (!(Number.isInteger(siteId) && siteId > 0)) siteId = undefined

	const languageParam = searchParams.get("langue")
	const language = languageParam !== null && languageParam in LANGUAGE_LABELS ? languageParam : undefined
	
	const {
		data: employeesData,
		loading: employeesLoading,
		error: employeesError,
		retry: employeesRetry
	} = useAsync((signal) => listEmployees({search: query || undefined, siteId, language}, signal), [query, siteId, language, searchRun])
	const employees = employeesData ?? []

	const { data: sites } = useAsync((signal) => listSites(signal), [])
	
	function handleSearch() {
		setQuery(search.trim())
		setSearchRun((n) => n + 1)
	}

	return (
		<div className="mx-auto max-w-6xl px-6 py-10">
			<PageHeader
				eyebrow="Équipe"
				title="Annuaire"
				description="Recherche un employé par nom, email, poste ou département."
			/>

			<SearchBar
				value={search}
				onChange={setSearch}
				onSubmit={handleSearch}
				label="Rechercher un employé"
				placeholder="Nom, email, poste, département…"
			>
				{sites && sites.length > 1 && (
					<div className="w-48">
						<select
							aria-label="Site"
							value={siteId ?? ""}
							onChange={(e) => setSearchParams((params) => {
								if (e.target.value === "")
									params.delete("site")
								else
									params.set("site", e.target.value)
								return params
							})}
							className={inputClass}
						>
							<option value="">Tous les sites</option>
							{sites.map((site) => (
								<option key={site.id} value={site.id}>
									{site.name}
								</option>
							))}
						</select>
					</div>
				)}
				<div className="w-48">
					<select
						aria-label="Langue"
						value={language ?? ""}
						onChange={(e) => setSearchParams((params) => {
							if (e.target.value === "")
								params.delete("langue")
							else
								params.set("langue", e.target.value)
							return params
						})}
						className={inputClass}
					>
						<option value="">Toutes les langues</option>
						{Object.entries(LANGUAGE_LABELS).sort((a, b) => a[1].localeCompare(b[1], "fr")).map(([code, langue]) => (
							<option key={code} value={code}>
								{langue}
							</option>
						))}
					</select>
				</div>
			</SearchBar>


			<section className="overflow-hidden rounded-2xl border border-edge bg-white shadow-sm shadow-slate-200/50">
				{employeesError ? (
					<div className="p-4">
						<ErrorBanner message={employeesError} onRetry={employeesRetry} />
					</div>
				) : employeesLoading ? (
					<p className="px-6 py-12 text-center text-sm text-slate-500">
						Chargement de l'annuaire...
					</p>
				) : employees.length === 0 ? (
					<p className="px-6 py-12 text-center text-sm text-slate-500">
						{query !== ""
							? `Aucun employé ne correspond à « ${query} ».`
							: siteId !== undefined || language !== undefined
								? "Aucun employé ne correspond à ces filtres."
								: "Aucun employé."
						}
					</p>
				) : (
					<div className="overflow-x-auto">
						<table className="w-full min-w-180 border-collapse text-left table-fixed">
							<thead>
								<tr className="border-b border-divider bg-slate-50/80">
									<th className="w-[24%] px-5 py-3.5 text-sm font-semibold tracking-wide text-slate-500 uppercase">
										Employé
									</th>
									<th className="w-[26%] px-5 py-3.5 text-sm font-semibold tracking-wide text-slate-500 uppercase">
										Email
									</th>
									<th className="w-[20%] px-5 py-3.5 text-sm font-semibold tracking-wide text-slate-500 uppercase">
										Téléphone
									</th>
									<th className="w-[16%] px-5 py-3.5 text-sm font-semibold tracking-wide text-slate-500 uppercase hidden lg:table-cell">
										Département
									</th>
									<th className="w-[10%] px-5 py-3.5 text-sm font-semibold tracking-wide text-slate-500 uppercase">
										Site
									</th>
									<th className="w-16 px-5 py-3.5" />
								</tr>
							</thead>
							<tbody>
								{employees.map((employee) => (
									<tr
										key={employee.id}
										className="border-b border-divider transition last:border-b-0 hover:bg-slate-50/70"
									>
										<td className="px-5 py-3.5 text-sm">
											<span className="font-semibold text-slate-900">{displayName(employee)}</span>
											{employee.jobTitle !== "" && (
												<span className="block text-xs font-normal text-slate-500">
													{employee.jobTitle}
												</span>
											)}
										</td>
										<td title={employee.email} className="px-5 py-3.5 text-sm text-slate-600 truncate">{employee.email}</td>
										<td className="px-5 py-3.5 text-sm text-slate-600">
											<WorkPhones workPhone={employee.workPhone} siteMainPhoneNumber={employee.siteMainPhoneNumber} phoneExtension={employee.phoneExtension}/>
										</td>
										<td className="px-5 py-3.5 text-sm text-slate-600 hidden lg:table-cell">
											{DEPARTEMENT_LABELS[employee.departement]}
										</td>
										<td className="px-5 py-3.5 text-sm text-slate-600">
											{employee.siteName}
										</td>
										<td className="w-0 px-5 py-3.5">
											<Link
												to={`/employees/${employee.id}`}
												title="Voir la fiche"
												className={rowIconButton}
											>
												<ContactPage fontSize="small" />
											</Link>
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
