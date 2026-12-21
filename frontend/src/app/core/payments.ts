// Requirements 10.8 and 10.10: models and small pure helpers for the bank, payout and online payment pages.

export type BankVerificationStatus = 'Pending' | 'Verified' | 'Failed';
export type BankAccountType = 'Cheque' | 'Savings' | 'Transmission';
export const BANK_ACCOUNT_TYPES: { value: BankAccountType; label: string }[] = [
  { value: 'Cheque', label: 'Cheque or current account' }, { value: 'Savings', label: 'Savings account' }, { value: 'Transmission', label: 'Transmission account' },
];

export interface BankAccountView {
  id: number; bankName: string; branchCode: string; accountType: BankAccountType; holderName: string; accountMasked: string;
  status: BankVerificationStatus; verifiedAt: string | null; message: string | null; verifiedInTestMode: boolean; createdAt: string;
}
export interface BankAccountScreen { current: BankAccountView | null; changeNeedsStepUp: boolean; earlierAccounts: number; notice: string }

export type RepaymentChoice = 'DebitOrder' | 'OnlinePayment';
export interface DebitOrderScreen {
  loanId: number; loanNumber: string; mandatory: boolean; accountReady: boolean; accountProblem: string | null; bankName: string | null;
  accountMasked: string | null; holderName: string | null; accountType: string | null; obligation: string; maxAmount: number; amountText: string;
  dates: string[]; wordingVersion: string; wordingText: string; authorityId: number | null; consentedAt: string | null; form27Sent: boolean;
  choice: RepaymentChoice | null; alternativeText: string;
}

export interface PayoutStep { key: string; met: boolean; message: string }
export type PayoutStatus = 'Pending' | 'Paid' | 'Failed' | 'Retrying';
export interface ConsumerPayout {
  loanId: number; loanNumber: string; amount: number; isTest: boolean; headline: string; steps: PayoutStep[]; status: PayoutStatus | null;
  accountMasked: string | null; paidAt: string | null; nextAttemptAt: string | null; reference: string | null;
}
export interface StaffPayout {
  id: number; loanId: number; loanNumber: string; customer: string; amount: number; status: PayoutStatus; attempts: number; maxAttempts: number;
  reference: string; gatewayReference: string | null; failureReason: string | null; isTest: boolean; accountMasked: string; createdAt: string;
  lastAttemptAt: string | null; nextAttemptAt: string | null; paidAt: string | null;
}

export type OnlineMethod = 'InstantEft' | 'Card';
export const ONLINE_METHODS: { value: OnlineMethod; label: string }[] = [{ value: 'InstantEft', label: 'Instant EFT' }, { value: 'Card', label: 'Card' }];
export type OnlinePaymentStatus = 'Pending' | 'Succeeded' | 'Failed' | 'Reversed' | 'NeedsReview';

export interface PayOptions {
  loanId: number; loanNumber: string; status: string; canPay: boolean; cannotPayReason: string | null; outstanding: number; settlementToday: number;
  arrears: number; nextInstalment: number | null; nextDueDate: string | null; allocationOrder: string; noFeeStatement: string; testMode: boolean; methods: OnlineMethod[];
}
export interface BalanceSnapshot { interest: number; fees: number; principal: number; total: number }
export interface AllocationLine { instalment: number; dueDate: string; interest: number; fees: number; principal: number }
export interface AllocationPreview {
  amount: number; date: string; interest: number; fees: number; principal: number; settles: boolean; before: BalanceSnapshot; after: BalanceSnapshot;
  lines: AllocationLine[]; orderText: string; noFeeStatement: string;
}
export interface OnlinePaymentView {
  id: number; loanId: number; amount: number; method: OnlineMethod; status: OnlinePaymentStatus; reference: string; isSettlement: boolean; message: string;
  interest: number; fees: number; principal: number; loanSettled: boolean; isTest: boolean; createdAt: string; completedAt: string | null;
}
export interface PaymentHistoryRow {
  kind: string; date: string; amount: number; method: string; status: string; reference: string | null; interest: number | null; fees: number | null;
  principal: number | null; onlinePaymentId: number | null;
}
export interface SettlementStatement { id: number; number: string; settlementDate: string; total: number; validUntil: string | null; status: string; payable: boolean; text: string }
export interface SettlementPreview {
  date: string; principal: number; interest: number; fees: number; total: number; unearnedWaived: number; explanation: string; statements: SettlementStatement[];
}

// "1 250,50" and "1250.50" are both read as 1250.5. Anything else, or more than two decimals, is not an amount.
export function parseAmount(text: string | null | undefined): number | null {
  const cleaned = (text ?? '').replace(/[\s R]/g, '').replace(',', '.');
  if (!/^\d+(\.\d{1,2})?$/.test(cleaned)) return null;
  const value = Number(cleaned);
  return value > 0 ? value : null;
}

// What is wrong with an amount, in plain words, or null when it can be paid.
export function amountError(text: string | null | undefined, mostOwed: number): string | null {
  const amount = parseAmount(text);
  if (amount === null) return 'Enter an amount above zero, with at most two decimal places.';
  if (amount > mostOwed) return `That is more than you owe today. The most you can pay is R${mostOwed.toFixed(2)}.`;
  return null;
}

// A new key for each payment screen submit, so a double click or a retry cannot charge twice.
export function newPaymentKey(): string {
  const c = globalThis.crypto as Crypto | undefined;
  return c?.randomUUID ? c.randomUUID() : `${Date.now().toString(36)}-${Math.random().toString(36).slice(2, 12)}`;
}

export function addDays(iso: string, days: number): string {
  const d = new Date(`${iso}T00:00:00`);
  d.setDate(d.getDate() + days);
  const month = String(d.getMonth() + 1).padStart(2, '0');
  const day = String(d.getDate()).padStart(2, '0');
  return `${d.getFullYear()}-${month}-${day}`;
}

// The settlement date can be today or up to 30 days ahead.
export const SETTLEMENT_DAYS_AHEAD = 30;
export function settlementDateError(date: string, todayIso: string): string | null {
  if (!date) return 'Choose a date.';
  if (date < todayIso) return 'Choose today or a later date.';
  if (date > addDays(todayIso, SETTLEMENT_DAYS_AHEAD)) return `Choose a date within the next ${SETTLEMENT_DAYS_AHEAD} days.`;
  return null;
}

// The words shown for a payment's status. Never colour alone: each state has its own text.
export function paymentStatusText(status: string): string {
  switch (status) {
    case 'Succeeded': case 'Received': return 'Paid and applied';
    case 'Pending': return 'Waiting for confirmation';
    case 'Failed': return 'Did not go through';
    case 'Reversed': return 'Returned and reversed';
    case 'NeedsReview': return 'Being checked by our staff';
    default: return status;
  }
}

// The three parts of a payment, in the order the law applies them.
export function allocationParts(a: { interest: number; fees: number; principal: number }): { label: string; amount: number }[] {
  return [{ label: 'Interest', amount: a.interest }, { label: 'Fees', amount: a.fees }, { label: 'The amount you borrowed', amount: a.principal }];
}

// Whether every step before a payout is done.
export function stepsLeft(steps: PayoutStep[]): PayoutStep[] {
  return steps.filter((s) => !s.met);
}
