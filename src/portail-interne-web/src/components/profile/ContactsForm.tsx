import { useState, type SubmitEvent } from "react"
import type { CountryCode } from "libphonenumber-js"
import type { EmergencyContactRequest, EmergencyContactResponse, UpdateProfileRequest } from "../../api/employees"
import { formatPhone, telHref } from "../../utils/phone"
import { primaryButton, rowIconButton, rowIconDangerButton, secondaryButton, textLink } from "../../ui/buttons"
import { DeleteOutlined, EditOutlined } from "@mui/icons-material"
import { ErrorBanner } from "../feedback/Banner"
import { inputClass, labelClass } from "../../ui/fields"
import { PhoneInput } from "../common/PhoneInput"
import { ConfirmDialog } from "../dialogs/ConfirmDialog"

type ContactDraft = EmergencyContactRequest & {
	id: string
}

type ContactsFormProps = { 
	contacts: EmergencyContactResponse[]
	defaultCountry: CountryCode
	onSave: (request: Partial<UpdateProfileRequest>) => Promise<void>
	onCancel: () => void
}

type EmergencyContactsProps = {
	contacts: ContactDraft[]
	defaultCountry: CountryCode
	onEdit: (c: ContactDraft) => void
	onDelete: (c: ContactDraft) => void
}

function EmergencyContacts({ contacts, defaultCountry, onEdit, onDelete } : EmergencyContactsProps) {
	if (contacts.length === 0)
		return <p className="text-sm text-slate-500 mt-4">Aucun contact d'urgence</p>

	return (
		<ul className="space-y-1 text-sm mt-4">
			{contacts.map((c) => (
				<li key={c.id} className="flex items-center gap-2 text-slate-900">
					<span className="font-medium">{c.name}</span>
					<span className="text-slate-500"> ({c.relationship})</span>
					<span className="text-slate-500"> · </span>
					<a href={telHref(c.phoneNumber)} className={textLink}>
						{formatPhone(c.phoneNumber, defaultCountry)}
					</a>
					<span className="flex items-center gap-1">
						<button
							type="button"
							onClick={() => onEdit(c)}
							aria-label={`Modifier ${c.name}`}
							title="Modifier"
							className={rowIconButton}
						>
							<EditOutlined fontSize="small" />
						</button>
						<button
							type="button"
							onClick={() => onDelete(c)}
							aria-label={`Supprimer ${c.name}`}
							title="Supprimer"
							className={rowIconDangerButton}
						>
							<DeleteOutlined fontSize="small" />
						</button>
					</span>
				</li>
			))}
		</ul>
	)
}

export function ContactsForm({ contacts, defaultCountry, onSave, onCancel }: ContactsFormProps) {
	const [drafts] = useState<ContactDraft[]>(contacts.map((c) => ({
		name: c.name,
		relationship: c.relationship,
		phoneNumber: c.phoneNumber,
		id: crypto.randomUUID()
	})))

	const [name, setName] = useState<string>("")
	const [relationship, setRelationship] = useState<string>("")
	const [phoneNumber, setPhoneNumber] = useState<string>("")
	const [busy, setBusy] = useState(false)
	const [error, setError] = useState<string | null>(null)

	const [editingId, setEditingId] = useState<string | null>(null)
	const [toDelete, setToDelete] = useState<ContactDraft | null>(null)
	const [confirmOpen, setConfirmOpen] = useState(false)

	async function handleSubmit(e: SubmitEvent<HTMLFormElement>) {
		e.preventDefault()
		setError(null)

		const contact = { name: name, relationship: relationship, phoneNumber: phoneNumber }
		const newDrafts = 
			(editingId === "new")
				? [...drafts, { ...contact, id: crypto.randomUUID() }]
				: drafts.map((d) => d.id === editingId ? { ...d, name: name, relationship: relationship, phoneNumber: phoneNumber } : d)
		
		try {
			setBusy(true)
			await onSave({ emergencyContacts: newDrafts.map((d) => ({ name: d.name, relationship: d.relationship, phoneNumber: d.phoneNumber }))})
		} catch (e) {
			setError(e instanceof Error ? e.message : "Impossible d'enregistrer les modifications.")
		} finally {
			setBusy(false)
		}
	}

	async function handleDelete(contact: ContactDraft) {
		setError(null)
		try {
			setBusy(true)
			const newDrafts = drafts.filter((d) => d.id !== contact.id)
			await onSave({ emergencyContacts: newDrafts.map((d) => ({ name: d.name, relationship: d.relationship, phoneNumber: d.phoneNumber }))})
		} catch (e) {
			setError(e instanceof Error ? e.message : "Impossible d'enregistrer les modifications.")
			setConfirmOpen(false)
		} finally {
			setBusy(false)
		}
	}

	function setStates(contact: ContactDraft | null) {
		setName(contact?.name ?? "")
		setRelationship(contact?.relationship ?? "")
		setPhoneNumber(contact?.phoneNumber ?? "")
	}

	return (
		<>
			{error &&
				<div className="mt-3">
					<ErrorBanner message={error} />
				</div>
			}

			<EmergencyContacts contacts={drafts} defaultCountry={defaultCountry} onDelete={(c) => { setToDelete(c); setConfirmOpen(true) }} onEdit={(c) => { setEditingId(c.id); setStates(c) }} />
			
			<form onSubmit={handleSubmit}>
				{editingId !== null &&
					<section className="pt-2">
						<div className="mt-3 grid grid-cols-1 sm:grid-cols-[1fr_1fr_1.5fr] gap-2">
							<div>
								<label
									htmlFor="name"
									className={labelClass}
								>
									Nom
								</label>
								<input
									type="text"
									id="name"
									value={name}
									required
									maxLength={100}
									className={inputClass}
									onChange={(e) => setName(e.target.value)}
								/>
							</div>
							<div>
								<label
									htmlFor="relationship"
									className={labelClass}
								>
									Relation
								</label>
								<input
									type="text"
									id="relationship"
									value={relationship}
									required
									maxLength={50}
									className={inputClass}
									onChange={(e) => setRelationship(e.target.value)}
								/>
							</div>
							<div>
								<label
									htmlFor="phoneNumber"
									className={labelClass}
								>
									Téléphone
								</label>
								<PhoneInput key={editingId} id="phoneNumber" value={phoneNumber} defaultCountry={defaultCountry} onChange={setPhoneNumber} />
							</div>
						</div>
					</section>
				}
				<div className="mt-6 flex justify-end gap-3">
					{editingId === null &&
						<>
							{drafts.length >= 2 && (
								<p className="mr-auto self-center text-xs text-slate-500">Maximum 2 contacts d'urgence.</p>
							)}
							<button
								type="button"
								onClick={onCancel}
								disabled={busy}
								className={secondaryButton}
							>
								<span className="grid">
									<span className="col-start-1 row-start-1">
										Fermer
									</span>
									<span className="col-start-1 row-start-1 invisible">
										Annuler
									</span>
								</span>
							</button>
							<button
								type="button"
								disabled={busy || drafts.length >= 2}
								onClick={() => { setStates(null); setEditingId("new") }}
								className={primaryButton}
							>
								<span className="grid">
									<span className="col-start-1 row-start-1">
										Ajouter
									</span>
									<span className="col-start-1 row-start-1 invisible">
										Enregistrement…
									</span>
								</span>
							</button>
						</>
					}
					{editingId !== null &&
						<>
							<button
								type="button"
								onClick={() => setEditingId(null)}
								disabled={busy}
								className={secondaryButton}
							>
								<span className="grid">
									<span className="col-start-1 row-start-1 invisible">
										Fermer
									</span>
									<span className="col-start-1 row-start-1">
										Annuler
									</span>
								</span>
							</button>
							<button
								type="submit"
								disabled={busy}
								className={primaryButton}
							>
								<span className="grid">
									<span className={`col-start-1 row-start-1 ${busy ? "invisible" : ""}`}>
										Enregistrer
									</span>
									<span className={`col-start-1 row-start-1 ${busy ? "" : "invisible"}`}>
										Enregistrement…
									</span>
								</span>
							</button>
						</>
					}
				</div>
			</form>
			<ConfirmDialog
				open={confirmOpen}
				title="Supprimer ce contact ?"
				message={`${toDelete?.name ?? ""} ne sera plus un de tes contacts d'urgence.`}
				confirmLabel="Supprimer"
				busyLabel="Suppression…"
				destructive
				onConfirm={() => handleDelete(toDelete!)}
				onClose={() => setConfirmOpen(false)}
				onAfterClose={() => setToDelete(null)}
			/>
		</>
	)
}