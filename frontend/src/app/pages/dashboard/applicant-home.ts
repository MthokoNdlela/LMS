import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { forkJoin } from 'rxjs';
import { Api } from '../../core/api';
import { apiError } from '../../core/errors';
import { InboxState } from '../../core/inbox-state';
import { today } from '../../core/format';
import { Customer, LoanApplication } from '../../core/models';
import { PaymentHistoryRow, allocationParts, paymentStatusText } from '../../core/payments';
import { LoanSummary, PortalScheduleRow, isOpenLoan, nextPaymentText } from '../../core/portal';
import { Badge } from '../../shared/badge';
import { AccountDocuments } from '../portal/account-documents';
import { AccountRequests } from '../portal/account-requests';

type Tab = 'overview' | 'schedule' | 'payments' | 'documents' | 'requests';

// 10.9: what an applicant sees after signing in. The loan, what is owed, the next payment, the schedule, the payments with
// where each one went, every document, and the requests the law gives the consumer. Nothing here changes the contract.
@Component({
  selector: 'app-applicant-home',
  imports: [RouterLink, DecimalPipe, DatePipe, Badge, AccountDocuments, AccountRequests],
  template: `
    <div class="page">
      <div class="page-header">
        <h1>My account</h1>
        <span class="spacer"></span>
        <a class="btn" routerLink="/account/inbox">Messages @if (inbox.unread() > 0) { <span>({{ inbox.unread() }} new)</span> }</a>
        @if (customer()) { <a class="btn primary" routerLink="/apply">Apply for a loan</a> }
      </div>

      @if (error()) { <div class="alert error" role="alert">{{ error() }}</div> }

      @if (!loading() && !customer()) {
        <div class="card">
          <h2>Complete your profile</h2>
          <p class="muted">Before you can apply for a loan we need your personal details and contact information.</p>
          <div class="actions"><a class="btn primary" routerLink="/customers/new">Create my profile</a></div>
        </div>
      }

      @if (customer(); as c) {
        <div class="card">
          <h2>{{ c.firstName }} {{ c.lastName }}</h2>
          <p class="muted">{{ c.email }}</p>
          <div class="actions">
            <a class="btn" [routerLink]="['/customers', c.id]">My profile and documents</a>
            <a class="btn" routerLink="/account/preferences">My details and preferences</a>
          </div>
        </div>

        @if (loans().length === 0 && !loading()) {
          <div class="card mt"><h2>My loans</h2><div class="empty">You have no loans yet. When you sign an agreement, your loan appears here.</div></div>
        }

        @if (loans().length > 1) {
          <div class="field mt">
            <label for="loan-pick">Which loan do you want to see?</label>
            <select id="loan-pick" (change)="pick($any($event.target).value)">
              @for (l of loans(); track l.loanId) { <option [value]="l.loanId" [selected]="l.loanId === selectedId()">{{ l.loanNumber }} ({{ l.status }})</option> }
            </select>
          </div>
        }

        @if (selected(); as l) {
          <section class="mt" aria-labelledby="loan-title">
            <div class="page-header">
              <h2 id="loan-title">Loan {{ l.loanNumber }}</h2>
              <app-badge [value]="l.status" />
            </div>
            @if (l.isTest) { <div class="alert info">TEST: this is a practice loan. No real money moves.</div> }

            <div aria-live="polite">
              @if (l.arrears > 0) {
                <div class="alert warn" role="alert">
                  <strong>You are behind on your payments.</strong> {{ l.arrearsMessage }}
                  <div class="actions"><a class="btn primary" [routerLink]="['/loans', l.loanId, 'pay']">Pay now</a> <a class="btn" routerLink="/account/inbox">See my messages</a></div>
                </div>
              }
            </div>

            <div class="stats">
              <div class="stat"><div class="label">I borrowed</div><div class="value">R{{ l.principal | number: '1.2-2' }}</div></div>
              <div class="stat"><div class="label">I still owe</div><div class="value">R{{ l.balance | number: '1.2-2' }}</div></div>
              <div class="stat" [class.bad]="l.arrears > 0">
                <div class="label">Behind by (arrears)</div>
                <div class="value">R{{ l.arrears | number: '1.2-2' }}</div>
                @if (l.arrears > 0) { <div class="muted">{{ l.daysInArrears }} days overdue</div> } @else { <div class="muted">Nothing overdue</div> }
              </div>
              <div class="stat">
                <div class="label">Next instalment</div>
                @if (l.nextInstalment !== null && l.nextDueDate) {
                  <div class="value">R{{ l.nextInstalment | number: '1.2-2' }}</div><div class="muted">due {{ l.nextDueDate | date: 'mediumDate' }}</div>
                } @else { <div class="value">-</div><div class="muted">Nothing due</div> }
              </div>
              <div class="stat"><div class="label">To settle today</div><div class="value">R{{ l.settlementToday | number: '1.2-2' }}</div></div>
            </div>
            <p>{{ nextText(l) }}</p>
            @if (l.canPay) {
              <div class="actions">
                <a class="btn primary" [routerLink]="['/loans', l.loanId, 'pay']">Pay now</a>
                <a class="btn" [routerLink]="['/loans', l.loanId, 'settle']">Settle my loan</a>
              </div>
            }

            <div class="tabs mt" role="tablist" aria-label="About this loan">
              @for (t of tabs; track t.key) {
                <button type="button" class="tab" role="tab" [id]="'tab-' + t.key" [class.active]="tab() === t.key" [attr.aria-selected]="tab() === t.key"
                  [attr.aria-controls]="'panel-' + t.key" (click)="open(t.key)">{{ t.label }}</button>
              }
            </div>

            <div role="tabpanel" [id]="'panel-' + tab()" [attr.aria-labelledby]="'tab-' + tab()">
              @switch (tab()) {
                @case ('overview') {
                  <div class="card">
                    <h3>What this loan costs</h3>
                    <table class="table">
                      <caption class="muted">All the amounts are in rand. They are the amounts in your agreement.</caption>
                      <tbody>
                        <tr><th scope="row">Amount you borrowed</th><td class="num">R{{ l.principal | number: '1.2-2' }}</td></tr>
                        <tr><th scope="row">Interest</th><td class="num">R{{ l.totalInterest | number: '1.2-2' }}</td></tr>
                        <tr><th scope="row">Fees</th><td class="num">R{{ l.totalFees | number: '1.2-2' }}</td></tr>
                        <tr><th scope="row">Credit life insurance</th><td class="num">R{{ l.totalInsurance | number: '1.2-2' }}</td></tr>
                        <tr><th scope="row">Total to repay</th><td class="num"><strong>R{{ l.totalRepayable | number: '1.2-2' }}</strong></td></tr>
                      </tbody>
                    </table>
                    <p class="muted">{{ l.termMonths }} monthly instalments of about R{{ l.monthlyInstalment | number: '1.2-2' }}. Interest rate: {{ l.monthlyRatePercent | number: '1.0-4' }}% a month. These terms can only change as your agreement and the law allow.</p>
                    <div class="actions">
                      <a class="btn" [routerLink]="['/loans', l.loanId]">See the loan in detail</a>
                      <a class="btn" [routerLink]="['/loans', l.loanId, 'debit-order']">{{ l.hasDebitOrder ? 'My debit order' : 'Set up a debit order' }}</a>
                    </div>
                  </div>
                }
                @case ('schedule') {
                  <div class="card table-wrap">
                    <table class="table">
                      <caption class="muted">Your repayment schedule</caption>
                      <thead><tr><th scope="col">No.</th><th scope="col">Due date</th><th scope="col" class="num">Amount due</th><th scope="col" class="num">Paid</th><th scope="col" class="num">Still to pay</th><th scope="col">Status</th></tr></thead>
                      <tbody>
                        @for (r of schedule(); track r.number) {
                          <tr [class.overdue]="r.overdue">
                            <td>{{ r.number }}</td><td>{{ r.dueDate | date: 'mediumDate' }}</td>
                            <td class="num">{{ r.totalDue | number: '1.2-2' }}</td><td class="num">{{ r.paid | number: '1.2-2' }}</td><td class="num">{{ r.outstanding | number: '1.2-2' }}</td>
                            <td>{{ r.status }}@if (r.overdue) { <strong> (overdue)</strong> }</td>
                          </tr>
                        }
                      </tbody>
                    </table>
                  </div>
                }
                @case ('payments') {
                  <div class="card table-wrap">
                    <p>We apply what you pay to interest first, then fees, then the amount you borrowed.</p>
                    @if (payments().length === 0) {
                      <div class="empty">No payments yet.</div>
                    } @else {
                      <table class="table">
                        <caption class="muted">Your payments and where each one went</caption>
                        <thead><tr><th scope="col">Date</th><th scope="col">How</th><th scope="col">Status</th><th scope="col" class="num">Amount</th><th scope="col">Where it went</th></tr></thead>
                        <tbody>
                          @for (p of payments(); track $index) {
                            <tr>
                              <td>{{ p.date | date: 'mediumDate' }}</td><td>{{ p.method }}</td><td>{{ statusText(p.status) }}</td>
                              <td class="num">R{{ p.amount | number: '1.2-2' }}</td>
                              <td>
                                @if (p.interest !== null) { @for (part of parts({ interest: p.interest ?? 0, fees: p.fees ?? 0, principal: p.principal ?? 0 }); track part.label) { <span class="nowrap">{{ part.label }} R{{ part.amount | number: '1.2-2' }}; </span> } } @else { - }
                              </td>
                            </tr>
                          }
                        </tbody>
                      </table>
                    }
                    <div class="actions"><a class="btn primary" [routerLink]="['/loans', l.loanId, 'pay']">Make a payment</a></div>
                  </div>
                }
                @case ('documents') { <app-account-documents /> }
                @case ('requests') { <app-account-requests [loanId]="l.loanId" [declined]="declined()" /> }
              }
            </div>
          </section>
        }

        <div class="card mt">
          <h2>My applications</h2>
          @if (applications().length === 0) {
            <div class="empty">You have not applied for a loan yet.</div>
          } @else {
            <table class="table">
              <thead><tr><th scope="col">Number</th><th scope="col" class="num">Amount</th><th scope="col">Status</th></tr></thead>
              <tbody>
                @for (a of applications(); track a.id) {
                  <tr>
                    <td><a [routerLink]="['/applications', a.id]">{{ a.applicationNumber }}</a></td>
                    <td class="num">{{ a.requestedAmount | number: '1.2-2' }}</td>
                    <td><app-badge [value]="a.status" /></td>
                  </tr>
                }
              </tbody>
            </table>
          }
        </div>
      }
    </div>
  `,
})
export class ApplicantHome {
  private readonly api = inject(Api);
  protected readonly inbox = inject(InboxState);

  protected readonly tabs: { key: Tab; label: string }[] = [
    { key: 'overview', label: 'Overview' }, { key: 'schedule', label: 'Schedule' }, { key: 'payments', label: 'Payments' },
    { key: 'documents', label: 'Documents' }, { key: 'requests', label: 'Requests' },
  ];
  protected readonly loading = signal(true);
  protected readonly error = signal<string | null>(null);
  protected readonly customer = signal<Customer | null>(null);
  protected readonly applications = signal<LoanApplication[]>([]);
  protected readonly loans = signal<LoanSummary[]>([]);
  protected readonly selectedId = signal<number | null>(null);
  protected readonly tab = signal<Tab>('overview');
  protected readonly schedule = signal<PortalScheduleRow[]>([]);
  protected readonly payments = signal<PaymentHistoryRow[]>([]);
  protected readonly parts = allocationParts;
  protected readonly statusText = paymentStatusText;

  protected readonly selected = computed(() => this.loans().find((l) => l.loanId === this.selectedId()) ?? null);
  protected readonly declined = computed(() => this.applications().filter((a) => a.status === 'Declined').map((a) => ({ id: a.id, number: a.applicationNumber })));

  constructor() {
    this.inbox.refresh();
    forkJoin({
      customers: this.api.customers(), applications: this.api.applications(), loans: this.api.getJson<LoanSummary[]>('portal/loans'),
    }).subscribe({
      next: (data) => {
        this.customer.set(data.customers[0] ?? null);
        this.applications.set(data.applications);
        this.loans.set(data.loans);
        this.selectedId.set((data.loans.find((l) => isOpenLoan(l.status)) ?? data.loans[0])?.loanId ?? null);
        this.loading.set(false);
      },
      error: (e: unknown) => {
        this.error.set(apiError(e));
        this.loading.set(false);
      },
    });
  }

  protected nextText(l: LoanSummary): string {
    return nextPaymentText(l, today());
  }

  protected pick(value: string): void {
    this.selectedId.set(Number(value));
    this.tab.set('overview');
    this.schedule.set([]);
    this.payments.set([]);
  }

  protected open(tab: Tab): void {
    this.tab.set(tab);
    const id = this.selectedId();
    if (id === null) return;
    if (tab === 'schedule') this.api.getJson<PortalScheduleRow[]>(`portal/loans/${id}/schedule`).subscribe({ next: (r) => this.schedule.set(r), error: (e: unknown) => this.error.set(apiError(e)) });
    if (tab === 'payments') this.api.getJson<PaymentHistoryRow[]>(`portal/loans/${id}/payments`).subscribe({ next: (r) => this.payments.set(r), error: (e: unknown) => this.error.set(apiError(e)) });
  }
}
