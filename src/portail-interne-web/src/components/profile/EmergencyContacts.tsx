import type { Me } from "../../api/auth"
import type { EmergencyContactResponse } from "../../api/employees"
import { textLink } from "../../ui/buttons"
import { formatPhone, telHref } from "../../utils/phone"

export function EmergencyContacts({ me, contacts } : { me: Me, contacts: EmergencyContactResponse[] }) {
	if (contacts.length === 0)
		return <p className="text-sm text-slate-500 mt-4">Aucun contact d'urgence</p>

	return (
		<ul className="space-y-1 text-sm mt-4">
			{contacts.map((c) => (
				<li key={c.sortOrder} className="flex items-center gap-2 text-slate-900">
					<span className="font-medium">{c.name}</span>
					<span className="text-slate-500"> ({c.relationship})</span>
					<span className="text-slate-500"> · </span>
					<a href={telHref(c.phoneNumber)} className={textLink}>
						{formatPhone(c.phoneNumber, me.siteCountryCode)}
					</a>
				</li>
			))}
		</ul>
	)
}