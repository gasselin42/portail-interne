export function AccountActiveToggle({
	label,
	checked,
	disabled,
	onChange,
	size = "md"
}: {
	label: string
	checked: boolean
	disabled?: boolean
	onChange: (next: boolean) => void
	size?: "sm" | "md"
}) {
	return (
		<label className={`relative inline-block ${size === "sm" ? "h-6 w-10" : "h-[34px] w-[60px]"} ${disabled ? "opacity-50" : ""}`}>
			<input
				type="checkbox"
				aria-label={label}
				className="peer sr-only"
				checked={checked}
				disabled={disabled}
				onChange={(e) => onChange(e.target.checked)}
			/>
			<span className={`peer-focus-visible:ring-2 peer-focus-visible:ring-sky-300 absolute inset-0 cursor-pointer rounded-full bg-zinc-300 transition peer-checked:bg-sky-500 peer-disabled:cursor-not-allowed before:absolute before:bottom-1 before:left-1 ${size === "sm" ? "before:size-4 peer-checked:before:translate-x-4" : "before:h-[26px] before:w-[26px] peer-checked:before:translate-x-[26px]"} before:rounded-full before:bg-white before:shadow-sm before:transition before:content-['']`} />
		</label>
	)
}