import { ExpandMoreOutlined } from "@mui/icons-material"
import { inputClass } from "../../ui/fields"
import { countryNames, flagOf, OTHER_COUNTRIES, PRIMARY_COUNTRIES } from "../../utils/countries"
import type { CountryCode } from "libphonenumber-js"

type Props = {
	id: string
	value: CountryCode | null
	onChange: (country: CountryCode | null) => void
	required?: boolean
	placeholder?: string
}

export function CountrySelect({ id, value, onChange, required = false, placeholder = "—" } : Props) {
	return (
		<div className="relative">
			<select
				id={id}
				value={value ?? ""}
				required={required}
				onChange={(e) => onChange(e.target.value === "" ? null : e.target.value as CountryCode)}
				className={`${inputClass} appearance-none pr-8`}
			>
				<option key="no_country" value="">{placeholder}</option>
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
	)
}