// Offline tolerant forms (10.12): what a person typed is kept on this device while the connection is poor, and removed once it is sent.
// Nothing secret is ever kept: names that look like passwords, codes, PINs or tokens are dropped, and a form can name more fields to leave out.

const SECRET = /password|passcode|^pin$|pin$|^code$|verif\w*code|^otp|cvv|secret|token/i;

export interface FormDraft { form: string; savedAt: number; values: Record<string, string> }

const key = (form: string) => `lm.form.${form}`;

export function draftValues(values: Record<string, unknown>, omit: string[] = []): Record<string, string> {
  const kept: Record<string, string> = {};
  for (const [name, value] of Object.entries(values)) {
    if (SECRET.test(name) || omit.includes(name)) continue;
    if (typeof value === 'string' && value.trim() !== '') kept[name] = value;
  }
  return kept;
}

export function saveFormDraft(storage: Pick<Storage, 'setItem' | 'removeItem'>, form: string, values: Record<string, unknown>, omit: string[] = [], now = Date.now()): void {
  const kept = draftValues(values, omit);
  try {
    if (Object.keys(kept).length === 0) storage.removeItem(key(form));
    else storage.setItem(key(form), JSON.stringify({ form, savedAt: now, values: kept } satisfies FormDraft));
  } catch { /* storage may be full or blocked; the form still works */ }
}

export function loadFormDraft(storage: Pick<Storage, 'getItem'>, form: string, maxAgeHours = 24 * 7, now = Date.now()): Record<string, string> | null {
  try {
    const raw = storage.getItem(key(form));
    if (!raw) return null;
    const draft = JSON.parse(raw) as FormDraft;
    if (draft.form !== form || now - draft.savedAt > maxAgeHours * 3_600_000) return null;
    return draftValues(draft.values);
  } catch {
    return null;
  }
}

export function clearFormDraft(storage: Pick<Storage, 'removeItem'>, form: string): void {
  try { storage.removeItem(key(form)); } catch { /* nothing to clear */ }
}
