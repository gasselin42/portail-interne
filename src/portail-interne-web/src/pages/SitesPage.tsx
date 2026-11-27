import { useState } from "react"
import { Navigate, Link } from "react-router-dom"
import { isGlobalAdmin } from "../session/permission"
import { useSession } from "../session/useSession"
import { useAsync } from "../hooks/useAsync"
import { listSites, TEAM_VISIBILITY_LABELS } from "../api/sites"
import { PageHeader } from "../components/common/PageHeader"
import { secondaryButton } from "../ui/buttons"
import { ErrorBanner } from "../components/feedback/Banner"
import { SiteDialog } from "../components/sites/SiteDialog"
import { countryNames, flagOf } from "../utils/countries"
import { formatPhone } from "../utils/phone"

export function SitesPage() {
	const [open, setOpen] = useState(false)

	const { me } = useSession()

	const { data, loading, error, retry } = useAsync((signal) => listSites(signal), [])

	if (!isGlobalAdmin(me)) {
		return <Navigate to={`/admin/sites/${me?.siteId}`} replace />
	}

	return (
		<div className="mx-auto max-w-6xl px-6 py-10">
			<PageHeader
				title="Sites"
				actions={
					<button type="button" className={secondaryButton} onClick={() => setOpen(true)}>
						Nouveau site
					</button>
				}
			/>

			<section className="overflow-hidden rounded-2xl border border-edge bg-white shadow-sm shadow-slate-200/50">
				{error ? (
					<div className="p-4">
						<ErrorBanner message={error} onRetry={retry} />
					</div>
				) : loading ? (
					<p className="px-6 py-12 text-center text-sm text-slate-500">Chargement des sites…</p>
				) : (
					<ul>
						{(data ?? []).map((site) => (
							<li key={site.id} className="border-b border-divider last:border-0">
								<Link
									to={`/admin/sites/${site.id}`}
									className="flex items-center justify-between gap-3 px-5 py-4 hover:bg-slate-50"
								>
									<div className="flex items-center gap-4">
										<span className="text-xl" title={countryNames.of(site.countryCode)} aria-hidden="true">
											{flagOf(site.countryCode)}
										</span>
										<div>
											<p className="text-sm font-medium text-slate-900">{site.name}</p>
											<p className="text-xs text-slate-500">{site.timeZoneId}</p>
										</div>
										{site.mainPhoneNumber && (
											<p className="text-sm text-slate-600">
												{formatPhone(site.mainPhoneNumber, me!.siteCountryCode)}
											</p>
										)}
									</div>
									<p className="text-xs text-slate-600">
										Visibilité : {TEAM_VISIBILITY_LABELS[site.teamVisibility]}
									</p>
								</Link>
							</li>
						))}
					</ul>
				)}
			</section>
			<SiteDialog open={open} site={null} onClose={() => setOpen(false)} onSaved={() => { setOpen(false); retry() }} />
		</div>
	)
}