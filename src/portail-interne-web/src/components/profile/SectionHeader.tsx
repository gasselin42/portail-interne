import { textLink } from "../../ui/buttons"
import { sectionTitle } from "../../ui/fields"

type ModificationType = "identity" | "personal" | "contacts"

type SectionHeaderProps = {
	title: string
	modificationType: ModificationType
	showButton: boolean
	onEdit?: (type: ModificationType) => void
}

export function SectionHeader({ title, modificationType, showButton, onEdit } : SectionHeaderProps) {
	return (
		<div className="flex items-center mb-2 justify-between">
			<h3 className={sectionTitle}>{title}</h3>
			{showButton &&
				<button
					type="button"
					className={textLink}
					onClick={() => onEdit?.(modificationType)}
				>
					Modifier
				</button>
			}
		</div>
	)
}