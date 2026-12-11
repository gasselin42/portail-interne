import { useState } from "react"
import { DAY_NAMES, RecurrenceFrequency, type RecurrenceFrequencyId, type RecurrenceRule } from "../../api/meetingSeries"
import { inlineInputClass, labelClass, sectionTitle } from "../../ui/fields"
import { getWeekDay } from "../../utils/date"
import { focusRing } from "../../ui/buttons"
import { describeRecurrence } from "../../utils/recurrence"

type Props = {
	rule: RecurrenceRule | null
	date: string 
	start: number
	locked: boolean
	onChange: (rule: RecurrenceRule | null) => void
}

const FREQUENCY_LABEL: Record<RecurrenceFrequencyId, string> = {
	[RecurrenceFrequency.Daily]: "jour",
	[RecurrenceFrequency.Weekly]: "semaine",
	[RecurrenceFrequency.Monthly]: "mois",
}

export function RecurrenceFields({ rule, date, start, locked, onChange }: Props) {
	const [intervalText, setIntervalText] = useState(String(rule?.interval ?? 1))
	const [dateText, setDateText] = useState(rule?.until ?? date)
	const [occurrencesText, setOccurrencesText] = useState(String(rule?.count ?? 10))
	const dateDay = 1 << ((getWeekDay(date) + 6) % 7)

	return (
		<div className="mt-5">
			<fieldset>
				<legend className={sectionTitle}>Répétition</legend>
				<div className="flex items-center gap-1">
					<label className="flex items-center gap-2 font-normal text-slate-900 min-h-8">
						<input
							type="checkbox"
							checked={rule !== null || locked}
							disabled={locked}
							onChange={(e) => {
								setIntervalText("1")
								onChange(e.target.checked
									? { frequency : RecurrenceFrequency.Weekly, interval : 1, daysOfWeek : dateDay, until : null, count : null }
									: null
								)
							}}
							className="size-4 accent-sky-600"
						/>
						Répéter
					</label>
					{rule !== null &&
						<div className="flex items-center gap-2">
							<span className="whitespace-nowrap shrink-0">: {rule.frequency === RecurrenceFrequency.Weekly ? "toutes" : "tous"} les</span>
							<div className="w-10">
								<input
									type="text"
									inputMode="numeric"
									aria-label="Intervalle"
									value={intervalText}
									onChange={(e) => {
										const text = e.target.value.replace(/\D/g, "").slice(0, 2)
										setIntervalText(text)

										const interval = Number(text)
										if (interval >= 1 && interval <= 99)
											onChange({ ...rule, interval })
									}}
									onBlur={() => {
										if (Number(intervalText) < 1)
											setIntervalText(String(rule.interval))
									}}
									className={`${inlineInputClass} text-center`}
								/>
							</div>
							<div className="w-32">
								<select
									id="frequency"
									value={rule.frequency}
									onChange={(e) => {
										const frequency = Number(e.target.value) as RecurrenceFrequencyId
										onChange({ ...rule, frequency : frequency, daysOfWeek: frequency === RecurrenceFrequency.Weekly ? dateDay : null })
									}}
									className={`${inlineInputClass}`}
								>
									{Object.entries(FREQUENCY_LABEL).map(([key, label]) => (
										<option key={key} value={key}>
											{label + `${rule.interval > 1 && label !== "mois" ? "s" : ""}`}
										</option>
									))}
								</select>
							</div>
						</div>
					}
				</div>

				{rule !== null && rule.frequency === RecurrenceFrequency.Weekly && (
					<div className="flex gap-1.5 mt-2">
						{DAY_NAMES.map((d, i) => (
							<button
								type="button"
								aria-pressed={rule.daysOfWeek !== null && (rule.daysOfWeek & (1 << i)) !== 0}
								aria-label={d}
								onClick={() => {
									// Refuser le clic qui décocherait le dernier jour de la semaine
									// Refuser le clic qui décocherait la journée de la 1re occurrence
									if (((rule.daysOfWeek ?? 0) ^ (1 << i)) !== 0 && (1 << i) != dateDay)
										onChange({ ...rule, daysOfWeek : (rule.daysOfWeek ?? 0) ^ (1 << i)})
								}}
								className={`rounded-full size-8 inline-flex items-center justify-center text-sm border-edge border font-semibold hover:bg-slate-100 aria-pressed:hover:bg-sky-700 aria-pressed:bg-sky-600 aria-pressed:text-white aria-pressed:border-sky-600 ${focusRing}`}
							>
								{d[0].toLocaleUpperCase()}
							</button>
						))}
					</div>
				)}

				{rule !== null && (
					<>
						<fieldset className="space-y-1.5 mt-3">
							<legend className={labelClass}>Se termine</legend>
							<label className="flex items-center gap-2 font-normal text-slate-900 min-h-8">
								<input
									type="radio"
									name="seriesEnd"
									checked={rule.until === null && rule.count === null}
									onChange={() => {
										onChange({ ...rule, count: null, until: null })
									}}
								/>
								Jamais
							</label>

							<label className="flex items-center gap-2 font-normal text-slate-900 min-h-8">
								<input
									type="radio"
									name="seriesEnd"
									checked={rule.until !== null}
									onChange={() => {
										onChange({ ...rule, count: null, until: dateText > date ? dateText : date })
									}}
								/>
								Le
								<div className="w-32">
									<input
										type="date"
										min={date}
										aria-label="Date de fin"
										value={rule.until ?? dateText}
										disabled={rule.until === null}
										onChange={(e) => {
											const newDate = e.target.value
											if (newDate === "") return
											setDateText(newDate)
											onChange({ ...rule, until: newDate })
										}}
										className={inlineInputClass}
									/>
								</div>
							</label>

							<label className="flex items-center gap-2 font-normal text-slate-900 min-h-8">
								<input
									type="radio"
									name="seriesEnd"
									checked={rule.count !== null}
									onChange={() => {
										onChange({ ...rule, count: Number(occurrencesText), until: null })
									}}
								/>
								Après
								<div className="w-12">
									<input
										type="text"
										inputMode="numeric"
										aria-label="Occurrences"
										value={occurrencesText}
										disabled={rule.count === null}
										onChange={(e) => {
											const text = e.target.value.replace(/\D/g, "").slice(0, 3)
											setOccurrencesText(text)

											const count = Number(text)
											if (count >= 1 && count <= 365)
												onChange({ ...rule, count })
										}}
										onBlur={() => {
											if (Number(occurrencesText) < 1)
												setOccurrencesText(String(rule.count))
										}}
										className={`${inlineInputClass} text-center`}
									/>
								</div>
								occurrences
							</label>
						</fieldset>
						<div className="mt-1">
							<p
								aria-live="polite"
								className="text-sm text-slate-500"
							>
								{describeRecurrence(rule, date, start)}
							</p>
						</div>
					</>
				)}
			</fieldset>
		</div>
	)
}