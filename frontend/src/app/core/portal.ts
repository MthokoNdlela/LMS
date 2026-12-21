// Requirements 10.9 and 10.11: models and small pure helpers for the account dashboard, the requests page and the inbox.

import { PaymentHistoryRow } from './payments';

export interface LoanSummary {
  loanId: number; loanNumber: string; status: string; isTest: boolean; principal: number; totalInterest: number; totalFees: number; totalInsurance: number;
  totalRepayable: number; balance: number; arrears: number; daysInArrears: number; nextInstalment: number | null; nextDueDate: string | null;
  settlementToday: number; termMonths: number; monthlyRatePercent: number; monthlyInstalment: number; canPay: boolean; arrearsMessage: string | null;
  hasDebitOrder: boolean; asOf: string;
}

export interface PortalScheduleRow {
  number: number; dueDate: string; principal: number; interest: number; fees: number; totalDue: number; paid: number; outstanding: number; status: string; overdue: boolean;
}

export type PortalPaymentRow = PaymentHistoryRow;

export interface LibraryItem {
  key: string; category: string; title: string; reference: string; date: string; loanNumber: string | null; isCourtesyCopy: boolean; note: string | null;
}
export interface LibraryResponse { formatNote: string; items: LibraryItem[] }

export interface PortalRequest {
  kind: string; id: number; reference: string; title: string; status: string; requestedAt: string; dueOn: string | null; overdue: boolean;
  loanNumber: string | null; detail: string;
}
export interface RequestResult { kind: string; id: number; reference: string; status: string; dueOn: string | null; message: string; confirmationSent: boolean }
export interface RequestOptions { complaintCategories: string[]; restructureSubjects: string[]; formatNote: string }
export interface MarketingChoices { optOutTelemarketing: boolean; optOutListSharing: boolean; optOutMassMessages: boolean; declineLimitIncreases: boolean; chosenAt: string | null }

export type InboxKind = 'Document' | 'Statement' | 'Receipt' | 'Notice' | 'Reminder' | 'ArrearsMessage' | 'Marketing' | 'Confirmation' | 'Alert';
export interface InboxItem {
  id: number; kind: InboxKind; subject: string; preview: string; isCourtesyCopy: boolean; isRequiredNotice: boolean; channel: string; status: string;
  createdAt: string; sentAt: string | null; deliveredAt: string | null; readAt: string | null;
}
export interface InboxMessage extends Omit<InboxItem, 'preview'> { body: string; routeNote: string | null; documentType: string | null; documentId: number | null }
export interface InboxPage { total: number; unread: number; items: InboxItem[] }

const KIND_LABELS: Record<string, string> = {
  Document: 'Document', Statement: 'Statement', Receipt: 'Receipt or letter', Notice: 'Notice', Reminder: 'Payment reminder', ArrearsMessage: 'Overdue amount',
  Marketing: 'Offer', Confirmation: 'Request received', Alert: 'Alert',
};

export function inboxKindLabel(kind: string): string {
  return KIND_LABELS[kind] ?? kind;
}

// The channel in words a consumer uses. WebPage means the message is only in the inbox.
export function channelLabel(channel: string): string {
  switch (channel) {
    case 'Email': return 'Email';
    case 'Sms': return 'SMS';
    case 'Post': return 'Post';
    case 'InPerson': return 'Handed to you';
    case 'WebPage': return 'This website';
    default: return channel;
  }
}

export function unreadLabel(count: number): string {
  if (count <= 0) return 'No unread messages';
  return count === 1 ? '1 unread message' : `${count} unread messages`;
}

// "Due 20 May" with a plain word, never just a colour, when the date has passed.
export function dueText(dueOn: string | null, overdue: boolean): string {
  if (!dueOn) return 'No due date';
  return overdue ? `Overdue since ${dueOn}` : `Due ${dueOn}`;
}

export function daysBetween(fromIso: string, toIso: string): number {
  const from = Date.parse(`${fromIso.slice(0, 10)}T00:00:00Z`);
  const to = Date.parse(`${toIso.slice(0, 10)}T00:00:00Z`);
  return Math.round((to - from) / 86_400_000);
}

export function isOpenLoan(status: string): boolean {
  return !['Settled', 'WrittenOff', 'Terminated', 'Closed'].includes(status);
}

// What the dashboard tells a consumer about the next payment, in plain words.
export function nextPaymentText(loan: Pick<LoanSummary, 'nextInstalment' | 'nextDueDate' | 'arrears' | 'status'>, todayIso: string): string {
  if (!isOpenLoan(loan.status)) return 'This loan is paid up.';
  if (loan.arrears > 0) return 'You are behind on your payments. Please pay what you can as soon as you can.';
  if (loan.nextInstalment === null || !loan.nextDueDate) return 'You have nothing due right now.';
  const days = daysBetween(todayIso, loan.nextDueDate);
  if (days <= 0) return 'Your next instalment is due today.';
  return days === 1 ? 'Your next instalment is due tomorrow.' : `Your next instalment is due in ${days} days.`;
}

export function filenameFor(item: Pick<LibraryItem, 'reference'>): string {
  return `${item.reference.replace(/[^A-Za-z0-9._-]+/g, '-')}.html`;
}

// A restructure can only ask about the length of the loan or the instalment. Rate and fees are never offered.
export const RESTRUCTURE_CHOICES: { value: string; label: string }[] = [
  { value: 'ExtendTerm', label: 'More time to repay' },
  { value: 'ReduceInstalment', label: 'A smaller monthly instalment' },
  { value: 'ShortenTerm', label: 'Repay sooner' },
  { value: 'Other', label: 'Something else' },
];
