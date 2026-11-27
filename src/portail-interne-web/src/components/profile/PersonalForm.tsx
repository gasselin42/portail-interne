import type { CountryCode } from "libphonenumber-js"
import type { PrivateDetails, UpdateProfileRequest } from "../../api/employees"
import { useState, type SubmitEvent } from "react"
import { ErrorBanner } from "../feedback/Banner"
import { inputClass, labelClass, sectionTitle } from "../../ui/fields"
import { primaryButton, secondaryButton } from "../../ui/buttons"
import { PhoneInput } from "../common/PhoneInput"
import { countryNames, flagOf, OTHER_COUNTRIES, PRIMARY_COUNTRIES } from "../../utils/countries"
import { ExpandMoreOutlined } from "@mui/icons-material"

type PersonalFormProps = {
	details: PrivateDetails
	siteCountry: CountryCode
	onSave: (request: Partial<UpdateProfileRequest>) => Promise<void>
	onCancel: () => void
}

export function PersonalForm({ details, siteCountry, onSave, onCancel } : PersonalFormProps) {
	const [form, setForm] = useState<PrivateDetails>(details)

	const [busy, setBusy] = useState(false)
	const [error, setError] = useState<string | null>(null)
	
	async function handleSubmit(e: SubmitEvent<HTMLFormElement>) {
		e.preventDefault()
		setError(null)
		try {
			setBusy(true)
			await onSave({ details: {...form}})
		} catch (e) {
			setError(e instanceof Error ? e.message : "Impossible d'enregistrer les modifications.")
		} finally {
			setBusy(false)
		}
	}

	function update<K extends keyof PrivateDetails>(field: K, value: PrivateDetails[K]) {
		setForm((current) => ({ ...current, [field]: value }))
	}

	function getMonths() {
		const formatter = new Intl.DateTimeFormat("fr-CA", { month: "long", timeZone: "UTC" })
		return Array.from({ length: 12}, (_, i) => formatter.format(new Date(Date.UTC(2024, i, 1))))
	}

	function getDays(month: number) {
		return new Date(2024, month, 0).getDate()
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
					<div>
						<h4 className={sectionTitle}>Contact</h4>
						<div className="grid sm:grid-cols-2 mt-2 gap-2">
							<div>
								<label
									htmlFor="mobilePhone"
									className={labelClass}
								>
									Cellulaire
								</label>
								<PhoneInput key={form.country ?? siteCountry} id="mobilePhone" value={form.personalMobilePhone ?? ""} defaultCountry={form.country ?? siteCountry} onChange={(e) => update("personalMobilePhone", e)} />
							</div>
							<div>
								<label
									htmlFor="email"
									className={labelClass}
								>
									Courriel
								</label>
								<input
									type="email"
									id="email"
									value={form.personalEmail ?? ""}
									maxLength={254}
									className={inputClass}
									onChange={(e) => update("personalEmail", e.target.value)}
								/>
							</div>
						</div>
					</div>

					<div className="mt-6">
						<h4 className={sectionTitle}>Adresse</h4>
						<div className="mt-2">
							<label
								htmlFor="addressLine1"
								className={labelClass}
							>
								Ligne 1
							</label>
							<input
								type="text"
								id="addressLine1"
								value={form.addressLine1 ?? ""}
								maxLength={100}
								className={inputClass}
								onChange={(e) => update("addressLine1", e.target.value)}
							/>
						</div>
						<div className="mt-3">
							<label
								htmlFor="addressLine2"
								className={labelClass}
							>
								Ligne 2
							</label>
							<input
								type="text"
								id="addressLine2"
								value={form.addressLine2 ?? ""}
								maxLength={100}
								className={inputClass}
								onChange={(e) => update("addressLine2", e.target.value)}
							/>
						</div>
						<div className="grid sm:grid-cols-2 mt-3 gap-2">
							<div>
								<label
									htmlFor="city"
									className={labelClass}
								>
									Ville
								</label>
								<input
									type="text"
									id="city"
									value={form.city ?? ""}
									maxLength={100}
									className={inputClass}
									onChange={(e) => update("city", e.target.value)}
								/>
							</div>
							<div>
								<label
									htmlFor="region"
									className={labelClass}
								>
									Région
								</label>
								<input
									type="text"
									id="region"
									value={form.region ?? ""}
									maxLength={100}
									className={inputClass}
									onChange={(e) => update("region", e.target.value)}
								/>
							</div>
						</div>
						<div className="grid sm:grid-cols-2 mt-3 gap-2">
							<div>
								<label
									htmlFor="postalCode"
									className={labelClass}
								>
									Code postal
								</label>
								<input
									type="text"
									id="postalCode"
									value={form.postalCode ?? ""}
									maxLength={10}
									className={inputClass}
									onChange={(e) => update("postalCode", e.target.value)}
								/>
							</div>
							<div>
								<label
									htmlFor="country"
									className={labelClass}
								>
									Pays
								</label>
								<div className="relative">
									<select
										id="country"
										value={form.country ?? ""}
										onChange={(e) => update("country", e.target.value === "" ? null : e.target.value as CountryCode)}
										className={`${inputClass} appearance-none pr-8`}
									>
										<option key="no_country" value="">—</option>
										{PRIMARY_COUNTRIES.map((country) => (
											<option key={country} value={country}>
												{flagOf(country)} {countryNames.of(country)}
											</option>
										))}
										<hr />
										{OTHER_COUNTRIES.map((country) => (
											<option key={country} value={country}>
												{flagOf(country)} {countryNames.of(country)}
											</option>
										))}
									</select>
									<span className="pointer-events-none absolute inset-y-0 right-2 flex items-center">
										<ExpandMoreOutlined fontSize="small" className="text-slate-500" />
									</span>
								</div>
							</div>
						</div>
					</div>

					<div className="mt-6">
						<h4 className={sectionTitle}>Anniversaire</h4>
						<div className="grid sm:grid-cols-[1fr_1fr_auto] mt-2 gap-2 sm:items-end">
							<div>
								<label
									htmlFor="month"
									className={labelClass}
								>
									Mois
								</label>
								<div className="relative">
									<select
										id="month"
										value={form.birthMonth ?? ""}
										onChange={(e) => {
											update("birthMonth", e.target.value === "" ? null : Number(e.target.value))
											if (e.target.value === "" || (form.birthDay !== null && form.birthDay > getDays(Number(e.target.value))))
												update("birthDay", null)
										}}
										className={`${inputClass} appearance-none pr-8`}
									>
										<option key="no_day" value="">—</option>
										{getMonths().map((month, i) => (
											<option key={month} value={String(i + 1)}>
												{month.charAt(0).toLocaleUpperCase() + month.slice(1)}
											</option>
										))}
									</select>
									<span className="pointer-events-none absolute inset-y-0 right-2 flex items-center">
										<ExpandMoreOutlined fontSize="small" className="text-slate-500" />
									</span>
								</div>
							</div>
							<div>
								<label
									htmlFor="day"
									className={labelClass}
								>
									Jour
								</label>
								<div className="relative">
									<select
										id="day"
										value={form.birthDay ?? ""}
										disabled={form.birthMonth === null}
										onChange={(e) => update("birthDay", e.target.value === "" ? null : Number(e.target.value))}
										className={`${inputClass} appearance-none pr-8`}
									>
										<option key="no_month" value="">—</option>
										{Array.from({ length: getDays(form.birthMonth ?? 1)}).map((_, i) => (
											<option key={i + 1} value={i + 1}>
												{i + 1}
											</option>
										))}
									</select>
									<span className="pointer-events-none absolute inset-y-0 right-2 flex items-center">
										<ExpandMoreOutlined fontSize="small" className="text-slate-500" />
									</span>
								</div>
							</div>
							<label className="flex items-center gap-2 font-normal text-sm text-slate-900 sm:py-3 whitespace-nowrap">
								<input
									type="checkbox"
									checked={form.showBirthday && form.birthDay !== null && form.birthMonth !== null}
									disabled={form.birthDay === null || form.birthMonth === null}
									onChange={(e) => update("showBirthday", e.target.checked)}
									className="size-4 accent-sky-600 shrink-0"
								/>
								Visible par les collègues
							</label>
						</div>
					</div>
				</section>
	
				<div className="mt-6 flex justify-end gap-3">
					<button
						type="button"
						onClick={onCancel}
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
								Enregistrer
							</span>
							<span className={`col-start-1 row-start-1 ${busy ? "" : "invisible"}`}>
								Enregistrement…
							</span>
						</span>
					</button>
				</div>
			</form>
		</>
	)
}