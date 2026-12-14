import { useState } from "react"
import { findSlots, type FindSlotsRequest, type FindSlotsResponse } from "../../api/meetings"
import { focusRing, secondaryButton } from "../../ui/buttons"
import { ErrorBanner } from "../feedback/Banner"
import { formatShortDay, utcToZoned } from "../../utils/date"
import { formatMinutes } from "../../utils/meetings"

export function SlotSuggestions({ request, onPick }: { request: FindSlotsRequest, onPick: (startAt: string, endAt: string) => void }) {
	const [slots, setSlots] = useState<{ response: FindSlotsResponse, requestKey: string } | null>(null)
	const [error, setError] = useState<string | null>(null)
	const [busy, setBusy] = useState(false)

	const draftKey = JSON.stringify(request)
	// Les propositions ne valent que pour la requête exacte qui l'a reçu.
	const current = slots?.requestKey === draftKey ? slots.response : null
	
	async function handleSearch()
	{
		setBusy(true)
		setError(null)
		try {
			const result = await findSlots(request)
			setSlots({ response: result, requestKey: draftKey })
		} catch (e) {
			setError(e instanceof Error ? e.message : "Impossible de trouver les créneaux libres")
		} finally {
			setBusy(false)
		}
	}

	return (
		<div className="mt-3">
			<div className="flex flex-wrap items-center gap-2">
				<button
					type="button"
					disabled={busy}
					onClick={handleSearch}
					className={secondaryButton}
				>
					<span className="grid">
						<span className={`col-start-1 row-start-1 ${busy ? "invisible" : ""}`}>
							Trouver un créneau
						</span>
						<span className={`col-start-1 row-start-1 ${busy ? "" : "invisible"}`}>
							Recherche…
						</span>
					</span>
				</button>
				{current !== null && current.slots.map((s) => {
					const start = utcToZoned(s.startAt)
					return (
						<button
							key={s.startAt}
							type="button"
							onClick={() => onPick(s.startAt, s.endAt)}
							className={`text-sm px-3 py-1.5 rounded-full border border-edge bg-white shadow-sm hover:bg-slate-50 ${focusRing}`}
						>
							{formatShortDay(start.date)}, {formatMinutes(start.minutes)}
						</button>
					)
				})}
			</div>
			<div role="status" className="px-2 pt-2 text-sm text-slate-500">
				{current !== null && current.slots.length > 0 && <span className="sr-only">{current.slots.length} {current.slots.length > 1 ? "créneaux proposés" : "créneau proposé"}</span>}
				{current?.message}
			</div>
			{error &&
				<div className="mt-2">
					<ErrorBanner message={error} />
				</div>
			}
		</div>
	)
}