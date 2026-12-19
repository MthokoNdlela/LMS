import {
  allSectionsOpened, amountTermError, clearLocalDraft, countdown, idleState, loadLocalDraft, nextRoute, saveLocalDraft, secondsLeft, LocalDraft,
} from './journey';

const limits = { maxAmount: 8000, maxTermMonths: 6, minAmount: 500, minTermMonths: 1 };

function memory() {
  const data = new Map<string, string>();
  return {
    setItem: (k: string, v: string) => void data.set(k, v),
    getItem: (k: string) => data.get(k) ?? null,
    removeItem: (k: string) => void data.delete(k),
  };
}

describe('amountTermError', () => {
  it('blocks an amount above the limit with a clear message', () => {
    expect(amountTermError(8001, 3, limits)).toContain('R8000.00');
  });

  it('blocks a term above the limit', () => {
    expect(amountTermError(2000, 7, limits)).toContain('6 months');
  });

  it('accepts the limits themselves', () => {
    expect(amountTermError(8000, 6, limits)).toBeNull();
    expect(amountTermError(500, 1, limits)).toBeNull();
  });

  it('asks for both values when one is missing', () => {
    expect(amountTermError(null, 3, limits)).toContain('Enter');
    expect(amountTermError(2000, Number.NaN, limits)).toContain('Enter');
  });

  it('blocks an amount below the smallest loan', () => {
    expect(amountTermError(100, 3, limits)).toContain('smallest loan');
  });
});

describe('idleState', () => {
  const start = 1_000_000;

  it('is active, then warns, then expires', () => {
    expect(idleState(start, start + 60_000, 15, 120)).toBe('active');
    expect(idleState(start, start + 13 * 60_000 + 1000, 15, 120)).toBe('warning');
    expect(idleState(start, start + 15 * 60_000, 15, 120)).toBe('expired');
  });

  it('counts the seconds left and never goes below zero', () => {
    expect(secondsLeft(start, start + 14 * 60_000, 15)).toBe(60);
    expect(secondsLeft(start, start + 20 * 60_000, 15)).toBe(0);
  });
});

describe('countdown', () => {
  const now = Date.parse('2026-03-02T10:00:00Z');

  it('shows days, hours and minutes while there is time', () => {
    const c = countdown('2026-03-04T12:30:00Z', now);
    expect(c.expired).toBe(false);
    expect(c.days).toBe(2);
    expect(c.text).toBe('2d 2h 30m');
  });

  it('shows seconds in the last day', () => {
    expect(countdown('2026-03-02T11:01:05Z', now).text).toBe('1h 1m 5s');
  });

  it('says expired when the time has passed', () => {
    const c = countdown('2026-03-01T10:00:00Z', now);
    expect(c.expired).toBe(true);
    expect(c.text).toBe('Expired');
  });
});

describe('allSectionsOpened', () => {
  it('needs every section', () => {
    expect(allSectionsOpened(new Set([0, 1]), 3)).toBe(false);
    expect(allSectionsOpened(new Set([0, 1, 2]), 3)).toBe(true);
    expect(allSectionsOpened(new Set(), 0)).toBe(false);
  });
});

describe('local draft', () => {
  const draft: LocalDraft = { user: 'a@b.co', applicationId: 4, savedAt: 1, values: { amount: 2000 }, submissionKey: 'k' };

  it('keeps what was typed for the same person only', () => {
    const storage = memory();
    saveLocalDraft(storage, draft);
    expect(loadLocalDraft(storage, 'a@b.co')).toEqual(draft);
    expect(loadLocalDraft(storage, 'someone@else.co')).toBeNull();
  });

  it('can be cleared', () => {
    const storage = memory();
    saveLocalDraft(storage, draft);
    clearLocalDraft(storage);
    expect(loadLocalDraft(storage, 'a@b.co')).toBeNull();
  });

  it('survives storage that is broken', () => {
    const broken = { setItem: () => { throw new Error('full'); }, getItem: () => '{not json' };
    expect(() => saveLocalDraft(broken, draft)).not.toThrow();
    expect(loadLocalDraft(broken, 'a@b.co')).toBeNull();
  });
});

describe('nextRoute', () => {
  it('sends a draft to the wizard and an approved application to the right screen', () => {
    expect(nextRoute({ id: 3, state: 'Draft', progress: null })).toEqual(['/apply']);
    expect(nextRoute({ id: 3, state: 'Approved', progress: { nextStep: 'insurance' } as never })).toEqual(['/applications', '3', 'offer']);
    expect(nextRoute({ id: 3, state: 'Approved', progress: { nextStep: 'sign' } as never })).toEqual(['/applications', '3', 'sign']);
    expect(nextRoute({ id: 3, state: 'Declined', progress: null })).toEqual(['/applications', '3']);
  });
});
