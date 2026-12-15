import { Role, ROLE_LABELS, type RoleId } from "../../api/admin"

const ROLE_BADGE_STYLES: Record<RoleId, string> = {
	[Role.GlobalAdmin]: "bg-indigo-100 text-indigo-800",
	[Role.Admin]: "bg-sky-100 text-sky-800",
	[Role.Employé]: "bg-zinc-100 text-zinc-700",
}

export function RoleBadge({ role }: { role: RoleId }) {
	return (
		<span className={`inline-flex whitespace-nowrap rounded-full px-2.5 py-0.5 text-xs font-medium ${ROLE_BADGE_STYLES[role]}`}>
			{ROLE_LABELS[role]}
		</span>
	)
}