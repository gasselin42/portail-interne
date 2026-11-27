import { PersonOutlined } from "@mui/icons-material"
import { AVATAR_SIZES, type AvatarSize } from "../../ui/avatar"
import { initials } from "../../utils/names"

type Props = {
	firstName: string
	lastName: string
	preferredName?: string | null
	size?: AvatarSize
}

export function Avatar({ firstName, lastName, preferredName, size = "md" }: Props) {
	return (
		<span className={`${AVATAR_SIZES[size].box} ${AVATAR_SIZES[size].text} shrink-0 rounded-full flex items-center justify-center bg-sky-100 text-sky-700 font-semibold`} aria-hidden="true">
			{initials({ firstName, lastName, preferredName }) || <PersonOutlined fontSize="inherit" />}
		</span>
	)
}