// Types and small pure helpers for the consumer's online journey (requirements 10.3 to 10.7). The API enforces every
// rule; these only help the consumer on screen.

export type ApplicationState =
  | 'Draft' | 'Received' | 'BeingAssessed' | 'Referred' | 'Approved' | 'OfferedLowerAmount' | 'Declined' | 'Expired' | 'Withdrawn' | 'Signed';

export interface JourneyConfig {
  acceptingApplications: boolean;
  holdingMessage: string | null;
  maxAmount: number;
  maxTermMonths: number;
  minAmount: number;
  minTermMonths: number;
  sessionTimeoutMinutes: number;
  warningSeconds: number;
  declarationVersion: string;
  adultText: string;
  courtOrderText: string;
  debtReviewText: string;
  truthText: string;
  maxUploadBytes: number;
  allowedUploadTypes: string[];
}

export interface CostLine { number: number; dueDate: string; total: number }

export interface CostSummary {
  principal: number;
  termMonths: number;
  monthlyRatePercent: number;
  annualEquivalentPercent: number;
  initiationFee: number;
  serviceFeePerMonth: number;
  vatOnFees: number;
  totalInterest: number;
  totalCostOfCredit: number;
  totalRepayable: number;
  firstInstalment: number;
  isFirstLoanOfYear: boolean;
  schedule: CostLine[];
  ruleVersion: string;
  note: string;
}

export interface DraftPersonal {
  firstName: string; lastName: string; maskedId: string; email: string; mobile: string; emailVerified: boolean; mobileVerified: boolean;
  employment: 'Employed' | 'SelfEmployed' | 'Unemployed' | 'Other';
  employerName: string | null; addressLine1: string; addressLine2: string | null; city: string; postalCode: string;
}

export interface DraftFinances {
  incomeType: 'Salaried' | 'NonSalaried' | 'SelfEmployed';
  grossMonthlyIncome: number; payPeriodIncomes: number[] | null; statutoryDeductions: number; declaredExpenses: number;
  declaredObligations: number | null; householdShared: boolean; businessPurpose: boolean; businessRevenueEstimate: number | null; businessBasis: string | null;
}

export interface DraftDeclarations { adult: boolean | null; courtOrder: boolean | null; debtReview: boolean | null; truthConfirmed: boolean; version: string | null; at: string | null }

export interface DraftDocument { id: number; type: string; fileName: string; sizeBytes: number; status: string; uploadedAt: string }

export interface MissingItem { step: number; message: string }

export interface Draft {
  id: number; applicationNumber: string; status: string; amount: number; termMonths: number; purpose: string | null; lastStep: number;
  lastSavedAt: string | null; personal: DraftPersonal; finances: DraftFinances; declarations: DraftDeclarations; documents: DraftDocument[]; missing: MissingItem[];
}

export interface Offer {
  id: number; status: string; originalAmount: number; offeredAmount: number; termMonths: number; monthlyRatePercent: number; initiationFee: number;
  serviceFeePerMonth: number; vatOnFees: number; totalInterest: number; totalCostOfCredit: number; totalRepayable: number; firstInstalment: number;
  expiresOn: string; basis: string;
}

export interface ReasonRequestView { id: number; status: string; dueOn: string; deliveredAt: string | null; deliveredVia: string | null; message: string }

export interface Progress {
  quotationId: number | null; quotationViewed: boolean; insuranceChosen: boolean; quotationAccepted: boolean;
  understanding: 'NotStarted' | 'InProgress' | 'Passed' | 'WaitingForStaff' | 'NotCleared'; marketingDone: boolean; agreementId: number | null;
  agreementViewed: boolean; nextStep: 'quotation' | 'insurance' | 'accept' | 'understanding' | 'marketing' | 'agreement' | 'sign';
}

export interface StatusView {
  id: number; applicationNumber: string; state: ApplicationState; message: string; requestedAmount: number; termMonths: number;
  submittedAt: string | null; decidedAt: string | null; shouldPoll: boolean; canWithdraw: boolean; canAskForReasons: boolean;
  reasonRequest: ReasonRequestView | null; offer: Offer | null; progress: Progress | null; evidenceComplete: boolean; loanId: number | null;
  expectedResponseBusinessDays: number | null;
}

export interface QuotationScreen {
  id: number; quotationNumber: string; status: string; expired: boolean; expiresOn: string; expiresAtUtc: string; presentedAt: string;
  principal: number; termMonths: number; monthlyRatePercent: number; annualEquivalentPercent: number; initiationFee: number; serviceFeePerMonth: number;
  insurance: string; insurancePremiumPerMonth: number; vatOnFees: number; totalInterest: number; totalCostOfCredit: number; totalRepayable: number;
  firstInstalment: number; schedule: CostLine[]; documentText: string; documentHash: string; deliveredAt: string | null; deliveredVia: string | null;
  deliveryProof: string | null; openedAt: string | null; viewedInFullAt: string | null; consumerAcceptedAt: string | null; isTest: boolean;
}

export interface InsuranceOption { cover: 'Life' | 'LifeAndDisability'; name: string; premiumPerMonth: number; commissionPerMonth: number; form21Text: string }

export interface InsuranceScreen {
  quotationId: number; quotationNumber: string; lenderPolicyOffered: boolean; wordingVersion: string; noCoverText: string; ownPolicyText: string;
  lenderOptions: InsuranceOption[];
  current: { choice: 'Declined' | 'LenderPolicy' | 'OwnPolicy'; cover: string; chosenAt: string; form22Text: string | null; form23Text: string | null } | null;
}

export interface InsuranceOutcome { quotationId: number; newQuotationIssued: boolean; message: string }

export interface UnderstandingQuestion { id: number; text: string; options: string[] }
export interface UnderstandingView {
  id: number; quotationId: number; questions: UnderstandingQuestion[]; completed: boolean; passed: boolean | null; correctCount: number;
  questionCount: number; staffCleared: boolean | null; reviewNote: string | null;
}

export interface MarketingScreen {
  wordingVersion: string; intro: string; options: { key: string; text: string }[]; completed: boolean;
  telemarketing: boolean; listSharing: boolean; massMessages: boolean; limitIncreases: boolean;
}

export interface AgreementScreen {
  id: number; agreementNumber: string; status: string; fullText: string; documentHash: string; viewedInFullAt: string | null; isTest: boolean;
  signatureNote: string; sections: { title: string; body: string }[];
  keyTerms: {
    quotationNumber: string; agreementNumber: string; principal: number; termMonths: number; monthlyRatePercent: number; initiationFee: number;
    serviceFeePerMonth: number; insurancePremiumPerMonth: number; totalCostOfCredit: number; totalRepayable: number; firstInstalment: number; schedule: CostLine[];
  };
}

// ---- Pure helpers ----

export interface Limits { maxAmount: number; maxTermMonths: number; minAmount: number; minTermMonths: number }

// Mirrors the API's message so the consumer sees the problem before sending; the API still decides.
export function amountTermError(amount: number | null, term: number | null, limits: Limits): string | null {
  if (amount === null || Number.isNaN(amount) || term === null || Number.isNaN(term)) return 'Enter how much you want and for how many months.';
  if (amount > limits.maxAmount) return `You can borrow at most R${limits.maxAmount.toFixed(2)} with us. Please choose a smaller amount.`;
  if (term > limits.maxTermMonths) return `You can repay over at most ${limits.maxTermMonths} months with us. Please choose a shorter time.`;
  if (amount < limits.minAmount) return `The smallest loan we offer is R${limits.minAmount.toFixed(2)}.`;
  if (term < limits.minTermMonths) return `The shortest time we offer is ${limits.minTermMonths} month${limits.minTermMonths === 1 ? '' : 's'}.`;
  return null;
}

export type IdleState = 'active' | 'warning' | 'expired';

// Where the idle timer stands: active, in its warning period, or over.
export function idleState(lastActivity: number, now: number, timeoutMinutes: number, warningSeconds: number): IdleState {
  const timeout = timeoutMinutes * 60_000;
  const idle = now - lastActivity;
  if (idle >= timeout) return 'expired';
  return idle >= timeout - warningSeconds * 1000 ? 'warning' : 'active';
}

export function secondsLeft(lastActivity: number, now: number, timeoutMinutes: number): number {
  return Math.max(0, Math.ceil((lastActivity + timeoutMinutes * 60_000 - now) / 1000));
}

export interface Countdown { expired: boolean; days: number; hours: number; minutes: number; seconds: number; text: string }

export function countdown(expiresAtUtc: string | number, now: number): Countdown {
  const end = typeof expiresAtUtc === 'number' ? expiresAtUtc : Date.parse(expiresAtUtc);
  const left = Math.max(0, end - now);
  const days = Math.floor(left / 86_400_000);
  const hours = Math.floor((left % 86_400_000) / 3_600_000);
  const minutes = Math.floor((left % 3_600_000) / 60_000);
  const seconds = Math.floor((left % 60_000) / 1000);
  const expired = left === 0;
  const text = expired ? 'Expired' : days > 0 ? `${days}d ${hours}h ${minutes}m` : `${hours}h ${minutes}m ${seconds}s`;
  return { expired, days, hours, minutes, seconds, text };
}

// The Sign button is only available once every section has been opened.
export function allSectionsOpened(opened: ReadonlySet<number>, total: number): boolean {
  return total > 0 && opened.size >= total;
}

const DRAFT_KEY = 'lm.apply.draft';

// What the consumer has typed is also kept on this device, so a dropped connection does not lose it.
export interface LocalDraft { user: string; applicationId: number | null; savedAt: number; values: Record<string, unknown>; submissionKey: string }

export function saveLocalDraft(storage: Pick<Storage, 'setItem'>, draft: LocalDraft): void {
  try { storage.setItem(DRAFT_KEY, JSON.stringify(draft)); } catch { /* storage may be full or blocked; the server copy still exists */ }
}

export function loadLocalDraft(storage: Pick<Storage, 'getItem'>, user: string): LocalDraft | null {
  try {
    const raw = storage.getItem(DRAFT_KEY);
    if (!raw) return null;
    const draft = JSON.parse(raw) as LocalDraft;
    return draft.user === user ? draft : null;
  } catch {
    return null;
  }
}

export function clearLocalDraft(storage: Pick<Storage, 'removeItem'>): void {
  try { storage.removeItem(DRAFT_KEY); } catch { /* nothing to clear */ }
}

export function newSubmissionKey(): string {
  return typeof crypto !== 'undefined' && 'randomUUID' in crypto ? crypto.randomUUID().replace(/-/g, '') : `k${Date.now().toString(36)}${Math.random().toString(36).slice(2, 10)}`;
}

// The page that carries on an application from where it stopped.
export function nextRoute(status: Pick<StatusView, 'id' | 'state' | 'progress'>): string[] {
  if (status.state === 'Draft') return ['/apply'];
  if (status.state === 'Approved' || status.state === 'Expired') {
    return status.progress?.nextStep === 'agreement' || status.progress?.nextStep === 'sign'
      ? ['/applications', String(status.id), 'sign']
      : ['/applications', String(status.id), 'offer'];
  }
  return ['/applications', String(status.id)];
}
