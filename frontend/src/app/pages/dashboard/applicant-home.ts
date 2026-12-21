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
import { I18n, TranslatePipe } from '../../core/i18n';
import { MyCheck } from '../../core/models';
import { AccountDocuments } from '../portal/account-documents';
import { AccountRequests } from '../portal/account-requests';

type Tab = 'overview' | 'schedule' | 'payments' | 'documents' | 'requests';

// 10.9: what an applicant sees after signing in. The loan, what is owed, the next payment, the schedule, the payments with
// where each one went, every document, and the requests the law gives the consumer. Nothing here changes the contract.
@Component({
  selector: 'app-applicant-home',
  imports: [RouterLink, DecimalPipe, DatePipe, Badge, AccountDocuments, AccountRequests, TranslatePipe],
  template: `
    <div class="page">
      <div class="page-header">
        <h1>{{ 'home.title' | t }}</h1>
        <span class="spacer"></span>
        <a class="btn" routerLink="/account/inbox">{{ 'nav.messages' | t }} @if (inbox.unread() > 0) { <span>({{ 'home.newCount' | t: { count: inbox.unread() } }})</span> }</a>
        @if (customer()) { <a class="btn primary" routerLink="/apply">{{ 'nav.apply' | t }}</a> }
      </div>

      <div role="alert">@if (error()) { <div class="alert error">{{ error() }}</div> }</div>
      <div role="status" aria-live="polite">@if (notice()) { <div class="alert success">{{ notice() }}</div> }</div>

      @for (check of checks(); track check.id) {
        <section class="card" aria-labelledby="check-title">
          <h2 id="check-title">{{ 'home.checkTitle' | t }}</h2>
          <p>{{ check.message }}</p>
          @if (check.correctionNote) { <p class="muted">{{ 'home.yourNote' | t }} {{ check.correctionNote }}</p> }
          <div class="field">
            <label [attr.for]="'fix' + check.id">{{ 'home.checkLabel' | t }}</label>
            <textarea #fix [id]="'fix' + check.id" rows="3" maxlength="1000"></textarea>
          </div>
          <button class="btn" type="button" (click)="sendCorrection(check.id, fix.value)">{{ 'home.checkSend' | t }}</button>
        </section>
      }

      @if (!loading() && !customer()) {
        <div class="card">
          <h2>{{ 'home.completeProfile' | t }}</h2>
          <p class="muted">{{ 'home.completeProfileText' | t }}</p>
          <div class="actions"><a class="btn primary" routerLink="/customers/new">{{ 'home.createProfile' | t }}</a></div>
        </div>
      }

      @if (customer(); as c) {
        <div class="card">
          <h2>{{ c.firstName }} {{ c.lastName }}</h2>
          <p class="muted">{{ c.email }}</p>
          <div class="actions">
            <a class="btn" [routerLink]="['/customers', c.id]">{{ 'home.profile' | t }}</a>
            <a class="btn" routerLink="/account/preferences">{{ 'home.prefs' | t }}</a>
            <button class="btn" type="button" (click)="askForInformation()">{{ 'home.download' | t }}</button>
          </div>
          <p class="muted">{{ 'home.downloadNote' | t }}</p>
        </div>

        @if (loans().length === 0 && !loading()) {
          <div class="card mt"><h2>{{ 'home.myLoans' | t }}</h2><div class="empty">{{ 'home.noLoans' | t }}</div></div>
        }

        @if (loans().length > 1) {
          <div class="field mt">
            <label for="loan-pick">{{ 'home.pickLoan' | t }}</label>
            <select id="loan-pick" (change)="pick($any($event.target).value)">
              @for (l of loans(); track l.loanId) { <option [value]="l.loanId" [selected]="l.loanId === selectedId()">{{ l.loanNumber }} ({{ l.status }})</option> }
            </select>
          </div>
        }

        @if (selected(); as l) {
          <section class="mt" aria-labelledby="loan-title">
            <div class="page-header">
              <h2 id="loan-title">{{ 'home.loan' | t }} {{ l.loanNumber }}</h2>
              <app-badge [value]="l.status" />
            </div>
            @if (l.isTest) { <div class="alert info">{{ 'home.testLoan' | t }}</div> }

            <div aria-live="polite">
              @if (l.arrears > 0) {
                <div class="alert warn" role="alert">
                  <strong>{{ 'home.behind' | t }}</strong> {{ l.arrearsMessage }}
                  <div class="actions"><a class="btn primary" [routerLink]="['/loans', l.loanId, 'pay']">{{ 'home.payNow' | t }}</a> <a class="btn" routerLink="/account/inbox">{{ 'home.seeMessages' | t }}</a></div>
                </div>
              }
            </div>

            <div class="stats">
              <div class="stat"><div class="label">{{ 'home.borrowed' | t }}</div><div class="value">R{{ l.principal | number: '1.2-2' }}</div></div>
              <div class="stat"><div class="label">{{ 'home.owe' | t }}</div><div class="value">R{{ l.balance | number: '1.2-2' }}</div></div>
              <div class="stat" [class.bad]="l.arrears > 0">
                <div class="label">{{ 'home.arrears' | t }}</div>
                <div class="value">R{{ l.arrears | number: '1.2-2' }}</div>
                @if (l.arrears > 0) { <div class="muted">{{ 'home.daysOverdue' | t: { days: l.daysInArrears } }}</div> } @else { <div class="muted">{{ 'home.nothingOverdue' | t }}</div> }
              </div>
              <div class="stat">
                <div class="label">{{ 'home.next' | t }}</div>
                @if (l.nextInstalment !== null && l.nextDueDate) {
                  <div class="value">R{{ l.nextInstalment | number: '1.2-2' }}</div><div class="muted">{{ 'home.due' | t }} {{ l.nextDueDate | date: 'mediumDate' }}</div>
                } @else { <div class="value">-</div><div class="muted">{{ 'home.nothingDue' | t }}</div> }
              </div>
              <div class="stat"><div class="label">{{ 'home.settleToday' | t }}</div><div class="value">R{{ l.settlementToday | number: '1.2-2' }}</div></div>
            </div>
            <p>{{ nextText(l) }}</p>
            @if (l.canPay) {
              <div class="actions">
                <a class="btn primary" [routerLink]="['/loans', l.loanId, 'pay']">{{ 'home.payNow' | t }}</a>
                <a class="btn" [routerLink]="['/loans', l.loanId, 'settle']">{{ 'home.settle' | t }}</a>
              </div>
            }

            <div class="tabs mt" role="tablist" [attr.aria-label]="'home.about' | t">
              @for (t of tabs; track t.key) {
                <button type="button" class="tab" role="tab" [id]="'tab-' + t.key" [class.active]="tab() === t.key" [attr.aria-selected]="tab() === t.key"
                  [attr.aria-controls]="'panel-' + t.key" (click)="open(t.key)">{{ t.label | t }}</button>
              }
            </div>

            <div role="tabpanel" [id]="'panel-' + tab()" [attr.aria-labelledby]="'tab-' + tab()">
              @switch (tab()) {
                @case ('overview') {
                  <div class="card">
                    <h3>{{ 'home.costTitle' | t }}</h3>
                    <table class="table">
                      <caption class="muted">{{ 'home.costCaption' | t }}</caption>
                      <tbody>
                        <tr><th scope="row">{{ 'home.costPrincipal' | t }}</th><td class="num">R{{ l.principal | number: '1.2-2' }}</td></tr>
                        <tr><th scope="row">{{ 'home.costInterest' | t }}</th><td class="num">R{{ l.totalInterest | number: '1.2-2' }}</td></tr>
                        <tr><th scope="row">{{ 'home.costFees' | t }}</th><td class="num">R{{ l.totalFees | number: '1.2-2' }}</td></tr>
                        <tr><th scope="row">{{ 'home.costInsurance' | t }}</th><td class="num">R{{ l.totalInsurance | number: '1.2-2' }}</td></tr>
                        <tr><th scope="row">{{ 'home.costTotal' | t }}</th><td class="num"><strong>R{{ l.totalRepayable | number: '1.2-2' }}</strong></td></tr>
                      </tbody>
                    </table>
                    <p class="muted">{{ 'home.costTerms' | t: { months: l.termMonths, instalment: (l.monthlyInstalment | number: '1.2-2'), rate: (l.monthlyRatePercent | number: '1.0-4') } }}</p>
                    <div class="actions">
                      <a class="btn" [routerLink]="['/loans', l.loanId]">{{ 'home.detail' | t }}</a>
                      <a class="btn" [routerLink]="['/loans', l.loanId, 'debit-order']">{{ (l.hasDebitOrder ? 'home.myDebitOrder' : 'home.setDebitOrder') | t }}</a>
                    </div>
                  </div>
                }
                @case ('schedule') {
                  <div class="card table-wrap">
                    <table class="table">
                      <caption class="muted">{{ 'home.scheduleCaption' | t }}</caption>
                      <thead><tr><th scope="col">{{ 'home.colNo' | t }}</th><th scope="col">{{ 'home.colDue' | t }}</th><th scope="col" class="num">{{ 'home.colAmountDue' | t }}</th><th scope="col" class="num">{{ 'home.colPaid' | t }}</th><th scope="col" class="num">{{ 'home.colToPay' | t }}</th><th scope="col">{{ 'home.colStatus' | t }}</th></tr></thead>
                      <tbody>
                        @for (r of schedule(); track r.number) {
                          <tr [class.overdue]="r.overdue">
                            <td>{{ r.number }}</td><td>{{ r.dueDate | date: 'mediumDate' }}</td>
                            <td class="num">{{ r.totalDue | number: '1.2-2' }}</td><td class="num">{{ r.paid | number: '1.2-2' }}</td><td class="num">{{ r.outstanding | number: '1.2-2' }}</td>
                            <td>{{ r.status }}@if (r.overdue) { <strong> ({{ 'home.overdue' | t }})</strong> }</td>
                          </tr>
                        }
                      </tbody>
                    </table>
                  </div>
                }
                @case ('payments') {
                  <div class="card table-wrap">
                    <p>{{ 'home.allocation' | t }}</p>
                    @if (payments().length === 0) {
                      <div class="empty">{{ 'home.noPayments' | t }}</div>
                    } @else {
                      <table class="table">
                        <caption class="muted">{{ 'home.paymentsCaption' | t }}</caption>
                        <thead><tr><th scope="col">{{ 'home.colDate' | t }}</th><th scope="col">{{ 'home.colHow' | t }}</th><th scope="col">{{ 'home.colStatus' | t }}</th><th scope="col" class="num">{{ 'home.colAmount' | t }}</th><th scope="col">{{ 'home.colWent' | t }}</th></tr></thead>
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
                    <div class="actions"><a class="btn primary" [routerLink]="['/loans', l.loanId, 'pay']">{{ 'home.makePayment' | t }}</a></div>
                  </div>
                }
                @case ('documents') { <app-account-documents /> }
                @case ('requests') { <app-account-requests [loanId]="l.loanId" [declined]="declined()" /> }
              }
            </div>
          </section>
        }

        <div class="card mt">
          <h2>{{ 'nav.myApplications' | t }}</h2>
          @if (applications().length === 0) {
            <div class="empty">{{ 'home.noApplications' | t }}</div>
          } @else {
            <table class="table">
              <caption class="sr-only">{{ 'nav.myApplications' | t }}</caption>
              <thead><tr><th scope="col">{{ 'home.colNumber' | t }}</th><th scope="col" class="num">{{ 'home.colAmount' | t }}</th><th scope="col">{{ 'home.colStatus' | t }}</th></tr></thead>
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
  private readonly i18n = inject(I18n);
  protected readonly inbox = inject(InboxState);

  protected readonly tabs: { key: Tab; label: string }[] = [
    { key: 'overview', label: 'home.tabOverview' }, { key: 'schedule', label: 'home.tabSchedule' }, { key: 'payments', label: 'home.tabPayments' },
    { key: 'documents', label: 'home.tabDocuments' }, { key: 'requests', label: 'home.tabRequests' },
  ];
  protected readonly notice = signal<string | null>(null);
  protected readonly checks = signal<MyCheck[]>([]);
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
    this.loadChecks();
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

  private loadChecks(): void {
    this.api.getJson<MyCheck[]>('fraud/my-checks').subscribe({ next: (r) => this.checks.set(r), error: () => undefined });
  }

  // A route to correct a mistake: the consumer writes a note that a credit officer reads.
  protected sendCorrection(id: number, note: string): void {
    this.error.set(null);
    this.api.postJson(`fraud/my-checks/${id}/correction`, { note }).subscribe({
      next: () => { this.notice.set(this.i18n.t('home.checkSent')); this.loadChecks(); },
      error: (e: unknown) => this.error.set(apiError(e)),
    });
  }

  // A copy of the personal information we hold (POPIA access request). It is free and has a due date.
  protected askForInformation(): void {
    this.error.set(null);
    this.api.postJson<{ message: string }>('portal/requests/information').subscribe({
      next: (r) => this.notice.set(r.message),
      error: (e: unknown) => this.error.set(apiError(e)),
    });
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
