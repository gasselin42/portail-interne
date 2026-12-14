import { focusRing } from "../../ui/buttons"
import { labelClass } from "../../ui/fields"
import { PlaceOutlined } from "@mui/icons-material"
import { looksLikeAddress } from "../../utils/meetings"

export function MeetingLocation({ location }: { location: string }) {
	const isLink = /^https?:\/\//i.test(location)
	const isAddress = looksLikeAddress(location)

	return (
		<div>
			<p className={labelClass}>Lieu</p>
			{isLink
				? (
					<a
						href={location}
						target="_blank"
						rel="noopener noreferrer"
						className={`text-sm font-medium text-sky-700 underline hover:text-sky-800 ${focusRing}`}
					>
						Rejoindre ({new URL(location).hostname})
						<span className="sr-only">(nouvel onglet)</span>
					</a>
				) : (
					<span className="items-center flex gap-1">
						<span className="text-sm text-slate-700 break-words">{location}</span>
						{isAddress &&
							<a 
								href={"https://www.google.com/maps/search/?api=1&query=" + encodeURIComponent(location)}
								target="_blank"
								rel="noopener noreferrer"
								aria-label={`Voir « ${location} » sur Google Maps`}
								className={`inline-flex items-center rounded p-0.5 text-slate-500 hover:text-sky-700 ${focusRing}`}
							>
								<PlaceOutlined fontSize="small" aria-hidden="true" />
								<span className="sr-only">(nouvel onglet)</span>
							</a>
						}
					</span>
				)
			}
		</div>
	)
}