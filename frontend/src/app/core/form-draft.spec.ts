import { clearFormDraft, draftValues, loadFormDraft, saveFormDraft } from './form-draft';

function memory() {
  const data = new Map<string, string>();
  return {
    setItem: (k: string, v: string) => void data.set(k, v),
    getItem: (k: string) => data.get(k) ?? null,
    removeItem: (k: string) => void data.delete(k),
    data,
  };
}

describe('form drafts', () => {
  it('never keeps a password, a code, a PIN or a token', () => {
    const kept = draftValues({ firstName: 'Sipho', password: 'x', newPassword: 'y', code: '123456', stepUpToken: 't', pin: '1', otp: '2' });

    expect(kept).toEqual({ firstName: 'Sipho' });
  });

  it('keeps a postal code, which is not a secret', () => {
    expect(draftValues({ postalCode: '4001', code: '123456' })).toEqual({ postalCode: '4001' });
  });

  it('leaves out the fields a form names, and empty ones', () => {
    expect(draftValues({ a: '1', idNumber: '9001', b: '  ' }, ['idNumber'])).toEqual({ a: '1' });
  });

  it('saves and restores what was typed', () => {
    const s = memory();

    saveFormDraft(s, 'register', { firstName: 'Sipho', password: 'secret-Pass-1' }, [], 1000);

    expect(s.data.get('lm.form.register')).not.toContain('secret');
    expect(loadFormDraft(s, 'register', 24, 2000)).toEqual({ firstName: 'Sipho' });
  });

  it('forgets a draft that is older than the limit', () => {
    const s = memory();
    saveFormDraft(s, 'prefs', { city: 'Durban' }, [], 0);

    expect(loadFormDraft(s, 'prefs', 1, 2 * 3_600_000)).toBeNull();
  });

  it('removes the draft once nothing is left to keep, and when cleared', () => {
    const s = memory();
    saveFormDraft(s, 'f', { a: 'x' });
    saveFormDraft(s, 'f', { a: '' });
    expect(s.data.size).toBe(0);

    saveFormDraft(s, 'f', { a: 'x' });
    clearFormDraft(s, 'f');
    expect(loadFormDraft(s, 'f')).toBeNull();
  });

  it('survives broken stored data and a blocked store', () => {
    const s = memory();
    s.setItem('lm.form.f', '{not json');

    expect(loadFormDraft(s, 'f')).toBeNull();
    expect(() => saveFormDraft({ setItem: () => { throw new Error('blocked'); }, removeItem: () => undefined }, 'f', { a: 'x' })).not.toThrow();
  });
});
