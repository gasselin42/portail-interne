import { useState, type SubmitEvent } from "react"
import { createSite, updateSite, type SaveSiteRequest, type Site } from "../../api/sites"
import { inputClass, labelClass } from "../../ui/fields"
import { Modal } from "../dialogs/Modal"
import { ErrorBanner } from "../feedback/Banner"
import { primaryButton, secondaryButton } from "../../ui/buttons"
import type { CountryCode } from "libphonenumber-js"
import { CountrySelect } from "../common/CountrySelect"
import { PhoneInput } from "../common/PhoneInput"

type Props = {
	open: boolean
	site: Site | null
	onClose: () => void
	onSaved: () => void
}

export function SiteDialog({ open, site, onClose, onSaved }: Props) {
	return (
		<Modal open={open} title={site === null ? "Nouveau site" : "Modifier un site"} onClose={onClose}>
			<SiteForm site={site} onClose={onClose} onSaved={onSaved} />
		</Modal>
	)
}

function SiteForm({ site, onSaved, onClose }: { site: Site | null, onClose: () => void, onSaved: () => void }) {
	const [name, setName] = useState<string>(site?.name ?? "")
	const [timeZoneId, setTimeZoneId] = useState<string>(site?.timeZoneId ?? "")
	const [countryCode, setCountryCode] = useState<CountryCode | null>(site?.countryCode ?? null)
	const [mainPhoneNumber, setMainPhoneNumber] = useState<string>(site?.mainPhoneNumber ?? "")
	const [busy, setBusy] = useState(false)
	const [error, setError] = useState<string | null>(null)

	async function handleSubmit(e: SubmitEvent<HTMLFormElement>) {
		e.preventDefault()
		setError(null)
		const request: SaveSiteRequest = { name, timeZoneId, countryCode: countryCode!, mainPhoneNumber}
		try {
			setBusy(true)
			if (site === null) await createSite(request)
			else await updateSite(site.id, request)
			onSaved()
		} catch (e) {
			setError(e instanceof Error ? e.message : "Impossible d'enregistrer le site.")
		} finally {
			setBusy(false)
		}
	}

	return (
		<>
			{error &&
				<div className="mt-3">
					<ErrorBanner message={error} />
				</div>
			}
			
			<form onSubmit={handleSubmit}>
				<section className="pt-2">
					<div className="grid gap-5 sm:grid-cols-2">
						<div>
							<label
								htmlFor="name"
								className={labelClass}
							>
								Nom
							</label>
							<input
								type="text"
								id="name"
								required
								value={name}
								maxLength={100}
								className={inputClass}
								onChange={(e) => setName(e.target.value)}
							/>
						</div>
						<div>
							<label
								htmlFor="timeZoneId"
								className={labelClass}
							>
								Fuseau horaire
							</label>
							<input
								id="timeZoneId"
								list="time-zones"
								required
								value={timeZoneId}
								className={inputClass}
								onChange={(e) => setTimeZoneId(e.target.value)}
							/>
							<datalist id="time-zones">
								{Intl.supportedValuesOf("timeZone").map((tz) => <option key={tz} value={tz} />)}
							</datalist>
						</div>
					</div>
					<div className="grid gap-5 sm:grid-cols-2 mt-3">
						<div>
							<label
								htmlFor="country"
								className={labelClass}
							>
								Pays
							</label>
							<CountrySelect id="country" value={countryCode} onChange={(c) => setCountryCode(c)} required placeholder="Choisir…" />
						</div>
						<div>
							<label
								htmlFor="mainPhoneNumber"
								className={labelClass}
							>
								Numéro principal
							</label>
							<PhoneInput
								key={countryCode ?? "CA"}
								id="mainPhoneNumber"
								value={mainPhoneNumber}
								defaultCountry={countryCode ?? "CA"}
								onChange={(p) => setMainPhoneNumber(p)}
								disabled={countryCode === null}
							/>
						</div>
					</div>
				</section>
				<div className="mt-6 flex justify-end gap-3">
					<button
						type="button"
						onClick={onClose}
						disabled={busy}
						className={secondaryButton}
					>
						Annuler
					</button>
					<button
						type="submit"
						disabled={busy}
						className={primaryButton}
					>
						<span className="grid">
							<span className={`col-start-1 row-start-1 ${busy ? "invisible" : ""}`}>
								{site === null ? "Créer" : "Enregistrer"}
							</span>
							<span className={`col-start-1 row-start-1 ${busy ? "" : "invisible"}`}>
								{site === null ? "Création…" : "Enregistrement…"}
							</span>
						</span>
					</button>
				</div>
			</form>
		</>
	)
}