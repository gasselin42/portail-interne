import { getCountries, type CountryCode } from "libphonenumber-js"

export const PRIMARY_COUNTRIES: CountryCode[] = ["CA", "US", "FR"]

export const countryNames = new Intl.DisplayNames(["fr"], { type: "region" })

export const OTHER_COUNTRIES = getCountries()
	.filter((c) => !PRIMARY_COUNTRIES.includes(c))
	.sort((a, b) => countryNames.of(a)!.localeCompare(countryNames.of(b)!, "fr"))

/** "CA" → 🇨🇦 : chaque lettre devient sa « lettre régionale » Unicode. */
export function flagOf(country: string): string {
	return String.fromCodePoint(
		...[...country].map((letter) => 0x1f1e6 + letter.charCodeAt(0) - 65),
	)
}