import { useState, type SubmitEvent } from "react"
import type { UpdateProfileRequest } from "../../api/employees"
import { ErrorBanner } from "../feedback/Banner"
import { inputClass, labelClass } from "../../ui/fields"
import { LANGUAGE_LABELS } from "../../utils/languages"
import { primaryButton, secondaryButton } from "../../ui/buttons"

type IdentityFormProps = { 
	preferredName: string | null
	languages: string[]
	onSave: (request: Partial<UpdateProfileRequest>) => Promise<void>
	onCancel: () => void
}

export function IdentityForm({ preferredName, languages, onSave, onCancel }: IdentityFormProps) {
	const [name, setName] = useState<string>(preferredName ?? "")
	const [newLanguages, setNewLanguages] = useState<string[]>(languages)
	const [busy, setBusy] = useState(false)
	const [error, setError] = useState<string | null>(null)

	async function handleSubmit(e: SubmitEvent<HTMLFormElement>) {
		e.preventDefault()
		setError(null)
		try {
			setBusy(true)
			await onSave({ preferredName: name, languages: newLanguages })
		} catch (e) {
			setError(e instanceof Error ? e.message : "Impossible d'enregistrer les modifications.")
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
			
			<form onSubmit={handleSubmit} className="border-b border-divider pb-6 mb-6">
				<section className="pt-2">
					<div className="space-y-5">
						<div className="max-w-xs">
							<label
								htmlFor="preferredName"
								className={labelClass}
							>
								Prénom d'usage
							</label>
							<input
								type="text"
								id="preferredName"
								value={name}
								maxLength={100}
								className={inputClass}
								onChange={(e) => setName(e.target.value)}
							/>
						</div>
						<fieldset>
							<legend className={labelClass}>Langues</legend>
							<div className="grid grid-cols-2 sm:grid-cols-3 md:grid-cols-4 gap-2">
								{Object.entries(LANGUAGE_LABELS).sort((a, b) => a[1].localeCompare(b[1], "fr")).map(([code, country]) => (
									<label key={code} className="flex items-center gap-2 font-normal text-sm text-slate-900">
										<input
											type="checkbox"
											checked={newLanguages.includes(code)}
											onChange={(e) =>
												setNewLanguages((current) =>
													e.target.checked ? [...current, code] : current.filter((c) => c !== code),
												)
											}
											className="size-4 accent-sky-600 shrink-0"
										/>
										{country}
									</label>
								))}
							</div>
						</fieldset>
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