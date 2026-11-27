export type PersonNames = {
	firstName: string
	lastName: string
	preferredName?: string | null
}

export function displayName(person: PersonNames): string {
	return (person.preferredName)
		? `${person.preferredName} ${person.lastName}`
		: `${person.firstName} ${person.lastName}`
}

export function initials(person: PersonNames): string {
	return ((person.preferredName)
		? person.preferredName.charAt(0) + person.lastName.charAt(0)
		: person.firstName.charAt(0) + person.lastName.charAt(0)
	).toLocaleUpperCase()
}