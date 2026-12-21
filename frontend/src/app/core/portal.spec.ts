import { RESTRUCTURE_CHOICES, channelLabel, daysBetween, dueText, filenameFor, inboxKindLabel, isOpenLoan, nextPaymentText, unreadLabel } from './portal';

describe('inbox wording', () => {
  it('labels each kind in plain words', () => {
    expect(inboxKindLabel('ArrearsMessage')).toBe('Overdue amount');
    expect(inboxKindLabel('Confirmation')).toBe('Request received');
    expect(inboxKindLabel('Unknown')).toBe('Unknown');
  });

  it('says where a message went', () => {
    expect(channelLabel('Sms')).toBe('SMS');
    expect(channelLabel('WebPage')).toBe('This website');
  });

  it('counts unread messages in words', () => {
    expect(unreadLabel(0)).toBe('No unread messages');
    expect(unreadLabel(1)).toBe('1 unread message');
    expect(unreadLabel(4)).toBe('4 unread messages');
  });
});

describe('due dates', () => {
  it('uses a word, not only a colour, for an overdue request', () => {
    expect(dueText('2026-05-20', false)).toBe('Due 2026-05-20');
    expect(dueText('2026-05-20', true)).toBe('Overdue since 2026-05-20');
    expect(dueText(null, false)).toBe('No due date');
  });

  it('counts the days between two dates', () => {
    expect(daysBetween('2026-05-01', '2026-05-04')).toBe(3);
    expect(daysBetween('2026-05-04T10:00:00Z', '2026-05-01')).toBe(-3);
  });
});

describe('next payment text', () => {
  const base = { nextInstalment: 100, nextDueDate: '2026-05-10', arrears: 0, status: 'Active' };

  it('tells the consumer how long is left', () => {
    expect(nextPaymentText(base, '2026-05-10')).toBe('Your next instalment is due today.');
    expect(nextPaymentText(base, '2026-05-09')).toBe('Your next instalment is due tomorrow.');
    expect(nextPaymentText(base, '2026-05-05')).toBe('Your next instalment is due in 5 days.');
  });

  it('warns in plain language about arrears and does not threaten', () => {
    const text = nextPaymentText({ ...base, arrears: 50 }, '2026-05-05');
    expect(text).toContain('behind on your payments');
    expect(text).not.toMatch(/court|arrest|legal action|blacklist/i);
  });

  it('says so when the loan is paid up or nothing is due', () => {
    expect(nextPaymentText({ ...base, status: 'Settled' }, '2026-05-05')).toBe('This loan is paid up.');
    expect(nextPaymentText({ ...base, nextInstalment: null, nextDueDate: null }, '2026-05-05')).toBe('You have nothing due right now.');
    expect(isOpenLoan('Closed')).toBe(false);
    expect(isOpenLoan('InArrears')).toBe(true);
  });
});

describe('documents and restructure requests', () => {
  it('makes a safe file name from a reference', () => {
    expect(filenameFor({ reference: 'ST-000012' })).toBe('ST-000012.html');
    expect(filenameFor({ reference: 'a b/c' })).toBe('a-b-c.html');
  });

  it('never offers a change to the rate or the fees', () => {
    const values = RESTRUCTURE_CHOICES.map((c) => c.value);
    expect(values).toEqual(['ExtendTerm', 'ReduceInstalment', 'ShortenTerm', 'Other']);
    expect(values.join(' ')).not.toMatch(/rate|fee/i);
  });
});
