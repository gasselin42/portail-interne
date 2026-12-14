import type { Me } from "../../api/auth"
import type { PrivateDetails } from "../../api/employees"
import { dlClass } from "../../ui/fields"
import { countryNames } from "../../utils/countries"
import { formatShortDay } from "../../utils/date"
import { formatPhone } from "../../utils/phone"

export function PersonalDetails({ me, details } : { me: Me, details: PrivateDetails | null }) {
	const birthdayDate = (!details?.birthDay || !details?.birthMonth)
		? null
		: `2024-${String(details.birthMonth).padStart(2, "0")}-${String(details.birthDay).padStart(2, "0")}`

	const cityLine = [details?.city, details?.region && `(${details.region})`, details?.postalCode]
		.filter(Boolean)
		.join(" ")

	const addressLines = [
		details?.addressLine1,
		details?.addressLine2,
		cityLine,
		details?.country ? countryNames.of(details.country) : null,
	].filter(Boolean)

	return (
		<dl className={`${dlClass} mt-4`}>
			<dt className="text-slate-500">Cellulaire</dt>
				<dd className="text-slate-900">{details && details.personalMobilePhone ? formatPhone(details.personalMobilePhone, me.siteCountryCode) : "—"}</dd>
			<dt className="text-slate-500">Courriel</dt>
				<dd className="text-slate-900">{details?.personalEmail ?? "—"}</dd>
			<dt className="text-slate-500">Adresse</dt>
				<dd className="text-slate-900">
					{addressLines.length === 0
						? "—"
						: addressLines.map((line) => <span key={line} className="block">{line}</span>)}
				</dd>
			<dt className="text-slate-500">Anniversaire</dt>
				<dd className="text-slate-900">{birthdayDate === null ? "—" : formatShortDay(birthdayDate) + " · " + (details?.showBirthday ? "visible par les collègues" : "privé")}</dd>
		</dl>
	)
}