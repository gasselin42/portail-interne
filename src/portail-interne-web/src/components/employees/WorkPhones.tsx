import { useSession } from "../../session/useSession"
import { textLink } from "../../ui/buttons"
import { formatPhone, telHref } from "../../utils/phone"

type Props = {
	workPhone: string | null
	siteMainPhoneNumber: string | null
	phoneExtension: string | null
}

export function WorkPhones({ workPhone, siteMainPhoneNumber, phoneExtension } : Props) {
	const { me } = useSession()

	if (me === null)
		return ""

	return <>
		{workPhone && (
			<span className="block"><a className={textLink} href={telHref(workPhone)}>{formatPhone(workPhone, me.siteCountryCode)}</a></span>
		)}
	
		{(siteMainPhoneNumber && phoneExtension) && (
			<span className="block"><a className={textLink} href={telHref(siteMainPhoneNumber, phoneExtension)}>{formatPhone(siteMainPhoneNumber, me.siteCountryCode)}{", poste " + phoneExtension}</a></span>
		)}
		
		{phoneExtension && !siteMainPhoneNumber && (
			<span className="block">{"Poste " + phoneExtension}</span>
		)}
	
		{!workPhone && !phoneExtension && (
			"—"
		)}
	</>
}