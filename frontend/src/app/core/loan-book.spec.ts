import { Loan, LoanStatus } from './models';
import { summarizeLoanBook } from './loan-book';

function loan(status: LoanStatus, principal: number, outstandingPrincipal: number, interest: number, fees: number): Loan {
  return {
    status,
    principalAmount: principal,
    outstandingPrincipal,
    outstandingInterest: interest,
    outstandingFees: fees,
    totalOutstanding: outstandingPrincipal + interest + fees,
  } as Loan;
}

describe('summarizeLoanBook', () => {
  it('is empty for no loans', () => {
    const book = summarizeLoanBook([]);
    expect(book.total).toBe(0);
    expect(book.openCount).toBe(0);
    expect(book.defaultedShare).toBe(0);
    expect(book.lines.map((l) => l.status)).toEqual(['Active', 'Defaulted', 'Settled', 'WrittenOff']);
  });

  it('counts only active and defaulted loans in the book', () => {
    const book = summarizeLoanBook([
      loan('Active', 20000, 17000, 1500, 600),
      loan('Defaulted', 10000, 9000, 900, 300),
      loan('Settled', 5000, 0, 0, 0),
      loan('WrittenOff', 8000, 7000, 1000, 748.81),
    ]);

    expect(book.openCount).toBe(2);
    expect(book.total).toBe(29300);
    expect(book.principalLent).toBe(30000);
    expect(book.outstandingPrincipal).toBe(26000);
    expect(book.outstandingInterest).toBe(2400);
    expect(book.outstandingFees).toBe(900);
  });

  it('breaks the book down by status and flags what is outside it', () => {
    const book = summarizeLoanBook([
      loan('Active', 20000, 17000, 1500, 600),
      loan('Settled', 5000, 0, 0, 0),
      loan('WrittenOff', 8000, 7000, 1000, 748.81),
    ]);
    const byStatus = Object.fromEntries(book.lines.map((l) => [l.status, l]));

    expect(byStatus['Active']).toMatchObject({ inBook: true, count: 1, principal: 20000, outstanding: 19100 });
    expect(byStatus['Settled']).toMatchObject({ inBook: false, count: 1, outstanding: 0 });
    expect(byStatus['WrittenOff']).toMatchObject({ inBook: false, count: 1, outstanding: 8748.81 });
  });

  it('works out the share of the book that is defaulted', () => {
    const book = summarizeLoanBook([loan('Active', 1000, 750, 0, 0), loan('Defaulted', 1000, 250, 0, 0)]);
    expect(book.defaultedShare).toBe(25);
  });
});
