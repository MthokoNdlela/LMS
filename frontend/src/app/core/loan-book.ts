import { Loan, LoanStatus } from './models';
import { round2 } from './format';

export interface BookLine {
  status: LoanStatus;
  inBook: boolean;
  count: number;
  principal: number;
  outstanding: number;
}

export interface LoanBook {
  // Owed on loans that are still on the books: Active and Defaulted. Settled and written-off loans are excluded.
  total: number;
  openCount: number;
  principalLent: number;
  outstandingPrincipal: number;
  outstandingInterest: number;
  outstandingFees: number;
  defaultedShare: number;
  lines: BookLine[];
}

const ORDER: { status: LoanStatus; inBook: boolean }[] = [
  { status: 'Active', inBook: true },
  { status: 'Defaulted', inBook: true },
  { status: 'Settled', inBook: false },
  { status: 'WrittenOff', inBook: false },
];

export function summarizeLoanBook(loans: Loan[]): LoanBook {
  const lines = ORDER.map(({ status, inBook }) => {
    const matching = loans.filter((l) => l.status === status);
    return {
      status,
      inBook,
      count: matching.length,
      principal: round2(matching.reduce((sum, l) => sum + l.principalAmount, 0)),
      outstanding: round2(matching.reduce((sum, l) => sum + l.totalOutstanding, 0)),
    };
  });

  const open = loans.filter((l) => l.status === 'Active' || l.status === 'Defaulted');
  const total = round2(open.reduce((sum, l) => sum + l.totalOutstanding, 0));
  const defaulted = lines.find((l) => l.status === 'Defaulted')!.outstanding;

  return {
    total,
    openCount: open.length,
    principalLent: round2(open.reduce((sum, l) => sum + l.principalAmount, 0)),
    outstandingPrincipal: round2(open.reduce((sum, l) => sum + l.outstandingPrincipal, 0)),
    outstandingInterest: round2(open.reduce((sum, l) => sum + l.outstandingInterest, 0)),
    outstandingFees: round2(open.reduce((sum, l) => sum + l.outstandingFees, 0)),
    defaultedShare: total > 0 ? round2((defaulted / total) * 100) : 0,
    lines,
  };
}
