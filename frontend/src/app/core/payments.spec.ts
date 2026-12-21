import { addDays, allocationParts, amountError, newPaymentKey, parseAmount, paymentStatusText, settlementDateError, stepsLeft } from './payments';

describe('parseAmount', () => {
  it('reads amounts with a point or a comma', () => {
    expect(parseAmount('1250.50')).toBe(1250.5);
    expect(parseAmount('1 250,5')).toBe(1250.5);
    expect(parseAmount('R100')).toBe(100);
    expect(parseAmount(' 0.01 ')).toBe(0.01);
  });

  it('refuses zero, negatives, words and more than two decimals', () => {
    for (const bad of ['0', '-5', 'abc', '', '10.005', '1.2.3', null, undefined]) expect(parseAmount(bad as string)).toBeNull();
  });
});

describe('amountError', () => {
  it('accepts any amount up to what is owed, including a very small one', () => {
    expect(amountError('0.01', 500)).toBeNull();
    expect(amountError('500', 500)).toBeNull();
  });

  it('refuses more than is owed and says what the most is', () => {
    expect(amountError('500.01', 500)).toContain('R500.00');
  });

  it('refuses something that is not an amount', () => {
    expect(amountError('ten', 500)).toContain('two decimal places');
  });
});

describe('newPaymentKey', () => {
  it('gives a different key each time', () => {
    expect(newPaymentKey()).not.toBe(newPaymentKey());
    expect(newPaymentKey().length).toBeGreaterThan(8);
  });
});

describe('settlementDateError', () => {
  it('accepts today and up to thirty days ahead', () => {
    expect(settlementDateError('2026-03-10', '2026-03-10')).toBeNull();
    expect(settlementDateError('2026-04-09', '2026-03-10')).toBeNull();
  });

  it('refuses the past, too far ahead and no date', () => {
    expect(settlementDateError('2026-03-09', '2026-03-10')).toContain('today');
    expect(settlementDateError('2026-04-10', '2026-03-10')).toContain('30 days');
    expect(settlementDateError('', '2026-03-10')).toContain('date');
  });

  it('adds days across a month end', () => {
    expect(addDays('2026-01-31', 1)).toBe('2026-02-01');
  });
});

describe('payment display helpers', () => {
  it('shows each status in words', () => {
    expect(paymentStatusText('Succeeded')).toBe('Paid and applied');
    expect(paymentStatusText('Pending')).toBe('Waiting for confirmation');
    expect(paymentStatusText('Failed')).toBe('Did not go through');
    expect(paymentStatusText('Reversed')).toContain('reversed');
    expect(paymentStatusText('NeedsReview')).toContain('checked');
  });

  it('lists the allocation as interest, then fees, then principal with no fee line', () => {
    const parts = allocationParts({ interest: 10, fees: 5, principal: 85 });
    expect(parts.map((p) => p.label)).toEqual(['Interest', 'Fees', 'The amount you borrowed']);
    expect(parts.reduce((s, p) => s + p.amount, 0)).toBe(100);
    expect(parts.some((p) => /processing|surcharge|charge/i.test(p.label))).toBe(false);
  });

  it('finds the steps still to do before a payout', () => {
    expect(stepsLeft([{ key: 'a', met: true, message: '' }, { key: 'b', met: false, message: '' }]).map((s) => s.key)).toEqual(['b']);
  });
});
