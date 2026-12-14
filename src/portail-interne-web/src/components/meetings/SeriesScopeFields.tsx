import type { SeriesScope } from "../../api/meetingSeries"
import { labelClass } from "../../ui/fields"

export function SeriesScopeFields({ value, onChange }: { value: SeriesScope, onChange: (value: SeriesScope) => void}) {
	return (
		<>
			<fieldset className="space-y-1.5 mt-3">
				<legend className={labelClass}>Appliquer à</legend>
				<label className="flex items-center gap-2 font-normal text-slate-900 min-h-8">
					<input
						type="radio"
						name="applyTo"
						checked={value === "occurrence"}
						onChange={() => { onChange("occurrence") }}
					/>
					Cette occurrence
				</label>

				<label className="flex items-center gap-2 font-normal text-slate-900 min-h-8">
					<input
						type="radio"
						name="applyTo"
						checked={value === "following"}
						onChange={() => { onChange("following") }}
					/>
					Cette occurrence et les suivantes
				</label>

				<label className="flex items-center gap-2 font-normal text-slate-900 min-h-8">
					<input
						type="radio"
						name="applyTo"
						checked={value === "all"}
						onChange={() => { onChange("all") }}
					/>
					Toutes les occurrences
				</label>
			</fieldset>
			<div className="mt-1">
				<p className="text-sm text-slate-500">
					Les occurrences passées ne changent pas.
				</p>
			</div>
		</>
	)
}