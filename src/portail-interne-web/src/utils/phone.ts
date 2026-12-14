import parsePhoneNumberFromString, { type CountryCode } from "libphonenumber-js";

export function formatPhone(e164: string, viewerCountry: CountryCode): string {
	const phoneNumber = parsePhoneNumberFromString(e164, viewerCountry)
	if (phoneNumber === undefined || !phoneNumber.isValid())
		return e164
	return (phoneNumber.country === viewerCountry) ? phoneNumber.formatNational() : phoneNumber.formatInternational()
}

export function telHref(e164: string, extension?: string | null): string {
	return "tel:" + e164 + (extension ? "," + extension : "")
}